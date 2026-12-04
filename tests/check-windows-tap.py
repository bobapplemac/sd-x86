"""Check Windows TAP frames against the independent Windows ARP implementation."""

import argparse
import ctypes
from ctypes import wintypes
from pathlib import Path
import queue
import socket
import subprocess
import threading
import time
import uuid


def resolve_guest():
    send_arp = ctypes.WinDLL("iphlpapi.dll").SendARP
    send_arp.argtypes = [wintypes.DWORD, wintypes.DWORD, ctypes.c_void_p, ctypes.POINTER(wintypes.ULONG)]
    send_arp.restype = wintypes.DWORD
    destination = int.from_bytes(socket.inet_aton("192.0.2.2"), "little")
    source = int.from_bytes(socket.inet_aton("192.0.2.1"), "little")
    hardware = (ctypes.c_ubyte * 8)()
    size = wintypes.ULONG(len(hardware))
    status = send_arp(destination, source, hardware, ctypes.byref(size))
    if status:
        raise ctypes.WinError(status)
    return bytes(hardware[:size.value])


def read_console(guest, chunks):
    while value := guest.stdout.read(1):
        chunks.put(value)
    chunks.put(None)


def read_bytes(chunks, count):
    data = bytearray()
    try:
        for _ in range(count):
            value = chunks.get(timeout=15)
            if value is None:
                raise RuntimeError("The TAP probe exited before reporting")
            data.extend(value)
    except queue.Empty:
        raise RuntimeError("Timed out awaiting the TAP guest report") from None
    return bytes(data)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--rom", required=True, type=Path, help="Assembled tests/fixtures/windows-tap-arp.asm")
    parser.add_argument("--cli", required=True, type=Path)
    parser.add_argument("--adapter", required=True, type=uuid.UUID, help="Dedicated 192.0.2.1/30 TAP adapter GUID")
    parser.add_argument("--host-mac", required=True, help="MAC of the dedicated TAP adapter")
    parser.add_argument("--acknowledge-exposure", required=True, action="store_true", help="Confirm the qualification TAP is isolated")
    parser.add_argument("--clock", choices=("deterministic", "realtime"), default="deterministic")
    args = parser.parse_args()
    host = bytes.fromhex(args.host_mac.replace("-", "").replace(":", ""))
    if len(host) != 6:
        parser.error("Expected a six-byte TAP hardware address")
    command = ["dotnet", args.cli, "--bios", args.rom, "--memory", "2M",
               "--network", f"tap-windows:{args.adapter}", "--acknowledge-exposure", "--clock", args.clock, "--steps"]

    with subprocess.Popen([*command, "80000000"], stdin=subprocess.PIPE, stdout=subprocess.PIPE) as guest:
        chunks = queue.Queue()
        reader = threading.Thread(target=read_console, args=(guest, chunks), daemon=True)
        reader.start()
        try:
            if read_bytes(chunks, 1) != b"R":
                raise RuntimeError("Expected the guest NE2000 ready marker")
            # Media indication and Windows address activation occur asynchronously.
            deadline = time.monotonic() + 12
            while True:
                try:
                    resolved = resolve_guest()
                    break
                except OSError:
                    if time.monotonic() >= deadline:
                        raise
                    time.sleep(0.25)
            if resolved != bytes.fromhex("02 53 44 58 38 36"):
                raise RuntimeError(f"Windows resolved an unexpected MAC {resolved.hex(':')}")
            if read_bytes(chunks, 7) != b"T" + host:
                raise RuntimeError("The guest did not receive the independent Windows host ARP frame")
            if guest.wait(timeout=90) != 0:
                raise RuntimeError("The CLI did not close its TAP handle at the step limit")
        finally:
            if guest.poll() is None:
                guest.kill()
            reader.join(5)

    subprocess.run([*command, "100"], stdout=subprocess.PIPE, check=True, timeout=15)
    print("PASS Windows ARP request and guest NE2000 reply on native TAP")
    print("PASS bounded CLI exit and TAP reopen with no outstanding handle")


if __name__ == "__main__":
    main()
