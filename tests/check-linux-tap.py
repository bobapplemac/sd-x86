"""Exchange an Ethernet frame with the production NIC in a private Linux namespace."""
import argparse
import pathlib
import select
import socket
import subprocess
import tempfile
import time


def expect_serial(guest, marker):
    ready, _, _ = select.select([guest.stdout], [], [], 10)
    if not ready or guest.stdout.read(1) != marker:
        raise RuntimeError(f"NIC ROM did not report {marker!r}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("tap", help="An up TAP in a private namespace containing only the TAP and loopback")
    parser.add_argument("--nasm", default="nasm")
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--cli", type=pathlib.Path)
    parser.add_argument("--clock", choices=("deterministic", "realtime"), default="deterministic")
    options = parser.parse_args()
    if {name for _, name in socket.if_nameindex()} != {"lo", options.tap}:
        parser.error("Run the TAP test inside an unconnected namespace with only loopback and the selected TAP")
    root = pathlib.Path(__file__).resolve().parents[1]
    cli = options.cli or root / "src/SDx86.Host/bin/Release/net10.0/sd-x86.dll"
    mac = bytes.fromhex("02 53 44 58 38 36")
    payload = bytes(range(60 - 15))
    incoming = mac + bytes.fromhex("02 00 00 00 00 01 88 b5 5a") + payload
    expected = bytes([255]) * 6 + mac + bytes.fromhex("88 b5 a5") + payload

    with tempfile.TemporaryDirectory() as directory:
        rom = pathlib.Path(directory) / "tap.bin"
        subprocess.run([options.nasm, "-f", "bin", str(root / "tests/fixtures/ne2000-tap.asm"), "-o", str(rom)],
                       check=True)
        with socket.socket(socket.AF_PACKET, socket.SOCK_RAW, socket.htons(3)) as peer:
            peer.bind((options.tap, 0))
            with subprocess.Popen(
                [options.dotnet, cli, "--memory", "2M", "--bios", rom, "--network", f"tap:{options.tap}",
                 "--acknowledge-exposure", "--clock", options.clock],
                stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
            ) as guest:
                try:
                    expect_serial(guest, b"R")
                    peer.send(incoming)
                    deadline = time.monotonic() + 10
                    while time.monotonic() < deadline:
                        peer.settimeout(max(0.01, deadline - time.monotonic()))
                        frame, address = peer.recvfrom(2048)
                        if address[2] != socket.PACKET_OUTGOING and frame == expected:
                            break
                    else:
                        raise RuntimeError("The independently received Ethernet frame did not match")
                    expect_serial(guest, b"T")
                finally:
                    if guest.poll() is None:
                        guest.kill()
                    guest.wait()
                    diagnostic = guest.stderr.read()
                    if diagnostic:
                        print(diagnostic.decode(errors="replace"))
    print("PASS bidirectional Ethernet traffic through Linux TAP and guest NE2000")


if __name__ == "__main__":
    main()
