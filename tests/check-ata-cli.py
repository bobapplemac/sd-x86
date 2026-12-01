"""Write and reopen a disposable two-sector ATA image through guest PIO."""
import argparse
import hashlib
import pathlib
import subprocess
import tempfile


SECTOR_BYTES = 512
IMAGE_BYTES = 4096 * SECTOR_BYTES
TARGET = 3 * SECTOR_BYTES
PAYLOAD = bytes.fromhex("a5 58") * 256 + bytes.fromhex("5c 39") * 256


def boot(command, success_code, expected_output):
    result = subprocess.run(command, stdin=subprocess.DEVNULL, capture_output=True, timeout=25)
    if result.returncode != success_code or result.stdout != expected_output or result.stderr:
        raise SystemExit(f"ATA fixture failed: exit {result.returncode}, "
                         f"stdout {result.stdout!r}, stderr {result.stderr!r}")


def check_file(image, command, success_code):
    initial = bytearray(IMAGE_BYTES)
    for lba in (2, 5):
        start = lba * SECTOR_BYTES
        initial[start:start + SECTOR_BYTES] = bytes(range(256)) * 2
    image.write_bytes(initial)
    boot(command, success_code, b"W")
    initial[TARGET:TARGET + len(PAYLOAD)] = PAYLOAD
    actual = image.read_bytes()
    if actual != initial:
        raise SystemExit("The persisted disk differs from the two expected sectors and surrounding sentinels")
    boot(command, success_code, b"R")
    if image.read_bytes() != initial:
        raise SystemExit("Reopening and reading the disk changed its content")
    print(f"PASS two sectors survived flush and reopen, image SHA-256 {hashlib.sha256(actual).hexdigest()}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--nasm", default="nasm")
    parser.add_argument("--rom", type=pathlib.Path, help="Use an already assembled ata-persistence ROM")
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--cli", type=pathlib.Path)
    parser.add_argument("--clock", choices=("deterministic", "realtime"), default="deterministic")
    parser.add_argument("--qemu")
    parser.add_argument("--qemu-data")
    options = parser.parse_args()
    root = pathlib.Path(__file__).resolve().parents[1]
    cli = options.cli or root / "src/SDX86.Cli/bin/Release/net10.0/SDX86.Cli.dll"
    with tempfile.TemporaryDirectory() as directory:
        work = pathlib.Path(directory)
        rom = options.rom or work / "persistence.bin"
        image = work / "raw.img"
        if options.rom is None:
            subprocess.run([options.nasm, "-f", "bin", str(root / "tests/fixtures/ata-persistence.asm"),
                            "-o", str(rom)], check=True)
        command = [options.dotnet, cli, "--bios", rom, "--disk", image, "--memory", "2M",
                   "--steps", "20000000", "--clock", options.clock]
        check_file(image, command, 0)
        image.write_bytes(b"\0" * 511)
        invalid = subprocess.run(command, stdin=subprocess.DEVNULL, capture_output=True, timeout=10)
        if invalid.returncode != 1 or b"whole number of LBA28 sectors" not in invalid.stderr:
            raise SystemExit(f"CLI accepted an invalid raw image: {invalid.stderr!r}")
        print("PASS CLI rejects incomplete sectors before boot")

        if options.qemu:
            qemu = [options.qemu, "-machine", "pc,accel=tcg", "-cpu", "pentium2", "-m", "16", "-nodefaults",
                    "-display", "none", "-nic", "none", "-serial", "stdio", "-monitor", "none", "-bios", str(rom),
                    "-device", "isa-debug-exit,iobase=0x501,iosize=1",
                    "-drive", f"file={image},format=raw,if=ide"]
            if options.qemu_data:
                qemu.extend(["-L", options.qemu_data])
            print("QEMU ATA reference")
            check_file(image, qemu, 1)


if __name__ == "__main__":
    main()
