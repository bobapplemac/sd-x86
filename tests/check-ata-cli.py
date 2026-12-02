"""Write and reopen a disposable two-sector ATA image through guest PIO."""
import argparse
import hashlib
import os
import pathlib
import queue
import subprocess
import tempfile
import threading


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


def check_file_safety(options, cli, work):
    # This ROM announces that the host opened the disk, then waits with the file still open.
    rom = bytearray(65536)
    program = bytes.fromhex("bafb03 b083 ee baf803 b001 ee bafb03 b003 ee baf803 b04c ee ebfe")
    rom[:len(program)] = program
    rom[0xfff0:0xfff5] = bytes.fromhex("ea000000f0")
    rom_path = work / "hold-image.bin"
    rom_path.write_bytes(rom)
    command = [options.dotnet, cli, "--bios", rom_path, "--memory", "2M", "--clock", options.clock, "--disk"]

    def reject(path, diagnostic):
        result = subprocess.run([*command, path], stdin=subprocess.DEVNULL, capture_output=True, timeout=10)
        if result.returncode != 1 or not result.stderr.startswith(b"sd-x86: ") or diagnostic not in result.stderr:
            raise SystemExit(f"Raw image rejection failed for {path.name}: "
                             f"exit {result.returncode}, stderr {result.stderr!r}")

    image = work / "owned.img"
    payload = b"safe raw image".ljust(SECTOR_BYTES, b"\0")
    image.write_bytes(payload)
    reject(work, b"raw disk image")
    if hasattr(os, "mkfifo"):
        fifo = work / "special-file"
        os.mkfifo(fifo)
        reject(fifo, b"raw image")
    try:
        link = work / "image-link"
        link.symlink_to(image)
    except OSError as error:
        if os.name != "nt" or error.winerror is None or error.winerror != 1314:
            raise
        print("SKIP final-component symlink check: Windows lacks symlink creation privilege")
    else:
        reject(link, b"ordinary file")

    with subprocess.Popen([*command, image], stdin=subprocess.DEVNULL, stdout=subprocess.PIPE,
                          stderr=subprocess.PIPE) as holder:
        serial = queue.Queue()
        reader = threading.Thread(target=lambda: serial.put(holder.stdout.read(1)), daemon=True)
        reader.start()
        try:
            if serial.get(timeout=10) != b"L":
                raise SystemExit("The first instance did not signal that the raw image was open")
            reject(image, b"owned.img")
        finally:
            holder.terminate()
            holder.wait(timeout=10)
            reader.join(timeout=10)
    if image.read_bytes() != payload:
        raise SystemExit("The raw image safety checks changed the original image")
    print("PASS raw image path checks and cooperating-process exclusive open")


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
        check_file_safety(options, cli, work)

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
