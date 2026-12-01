"""Exchange a complete Ethernet frame with SD-X86 over a Windows or Linux loopback socket."""

import argparse
from pathlib import Path
import queue
import socket
import subprocess
import threading


def read_serial(guest, console):
    while value := guest.stdout.read(1):
        console.put(value)
    console.put(None)


def expect_serial(console, value):
    try:
        actual = console.get(timeout=15)
    except queue.Empty:
        raise RuntimeError(f"Guest ROM timed out awaiting {value!r}") from None
    if actual != value:
        raise RuntimeError(f"Guest ROM produced {actual!r} while awaiting {value!r}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--rom", required=True, type=Path, help="Assembled tests/fixtures/ne2000-tap.asm")
    parser.add_argument("--cli", required=True, type=Path)
    parser.add_argument("--dotnet", default="dotnet")
    args = parser.parse_args()

    host = "127.0.0.1"
    mac = bytes.fromhex("02 53 44 58 38 36")
    payload = bytes(range(45))
    incoming = mac + bytes.fromhex("02 00 00 00 00 01 88 b5 5a") + payload
    expected = bytes([255]) * 6 + mac + bytes.fromhex("88 b5 a5") + payload
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as peer:
        peer.bind((host, 0))
        peer.settimeout(15)
        with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as reservation:
            reservation.bind((host, 0))
            guest_port = reservation.getsockname()[1]

        peer.connect((host, guest_port))
        address = f"loopback:{guest_port}:{peer.getsockname()[1]}"
        command = [args.dotnet, args.cli, "--memory", "2M", "--bios", args.rom, "--network", address]
        with subprocess.Popen(command, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                              stderr=subprocess.PIPE) as guest:
            console = queue.Queue()
            reader = threading.Thread(target=read_serial, args=(guest, console), daemon=True)
            reader.start()
            try:
                expect_serial(console, b"R")
                peer.send(b"")
                peer.send(b"X" * 4096)
                peer.send(incoming)
                if peer.recv(2048) != expected:
                    raise RuntimeError("The independently received Ethernet frame did not match")
                expect_serial(console, b"T")
            finally:
                if guest.poll() is None:
                    guest.kill()
                guest.wait()
                reader.join(5)
                diagnostic = guest.stderr.read()
                if diagnostic:
                    print(diagnostic.decode(errors="replace"))
    print("PASS bidirectional Ethernet through the production loopback backend and independent UDP socket")


if __name__ == "__main__":
    main()
