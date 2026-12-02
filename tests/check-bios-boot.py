"""Check firmware services and optionally an official GRUB cold-boot disk."""
import argparse
import pathlib
import queue
import shutil
import subprocess
import tempfile
import threading
import time


def boot(options, *, name, disk, memory, markers):
    launcher = [options.app.resolve()] if options.app else [options.dotnet, options.cli]
    command = [*launcher, "--bios", options.bios, "--memory", memory]
    if disk is not None:
        command.extend(["--disk", disk])
    with subprocess.Popen(command, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.STDOUT) as guest:
        chunks = queue.Queue()

        def read_console():
            while chunk := guest.stdout.read1(65536):
                chunks.put(chunk)
            chunks.put(None)

        reader = threading.Thread(target=read_console, daemon=True)
        reader.start()
        data = bytearray()
        deadline = time.monotonic() + options.timeout
        try:
            position = 0
            for marker in markers:
                while (found := data.find(marker, position)) < 0:
                    try:
                        chunk = chunks.get(timeout=max(0, deadline - time.monotonic()))
                    except queue.Empty:
                        raise RuntimeError(f"Timed out waiting for {marker!r} in {name}") from None
                    if chunk is None:
                        raise RuntimeError(f"SD-X86 stopped before {marker!r} in {name}")
                    data.extend(chunk)
                position = found + len(marker)
        finally:
            if guest.poll() is None:
                guest.kill()
            reader.join(5)
            while not chunks.empty():
                chunk = chunks.get_nowait()
                if chunk is not None:
                    data.extend(chunk)
            if options.log_directory:
                (options.log_directory / f"{name}.log").write_bytes(data)
            print(data.decode("ascii", errors="backslashreplace")[-3000:])
    print(f"PASS {name}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("bios", type=pathlib.Path)
    launcher = parser.add_mutually_exclusive_group()
    launcher.add_argument("--cli", type=pathlib.Path)
    launcher.add_argument("--app", type=pathlib.Path, help="Run the published standalone executable")
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--nasm", default="nasm")
    parser.add_argument("--service-disk", type=pathlib.Path, help="Preassembled BIOS service test disk")
    parser.add_argument("--grub-disk", type=pathlib.Path, help="Disposable disk fixture built by build-grub-reference-disk.py")
    parser.add_argument("--require-shell", action="store_true", help="Also require BusyBox after loading through GRUB")
    parser.add_argument("--timeout", type=float, default=420)
    parser.add_argument("--log-directory", type=pathlib.Path)
    options = parser.parse_args()
    if options.require_shell and not options.grub_disk:
        parser.error("--require-shell requires --grub-disk")
    root = pathlib.Path(__file__).resolve().parents[1]
    options.cli = options.cli or root / "src/SDx86.Host/bin/Release/net10.0/sd-x86.dll"
    if options.log_directory:
        options.log_directory.mkdir(parents=True, exist_ok=True)

    post = b"SDx86-BIOS POST"
    boot_drive = b"SDx86-BIOS boot drive 80h"
    with tempfile.TemporaryDirectory() as directory:
        work = pathlib.Path(directory)
        boot(options, name="bios-no-disk", disk=None, memory="48M", markers=[post, b"SDx86-BIOS no ATA disk"])
        bad = work / "bad.img"
        bad.write_bytes(bytes(512))
        boot(options, name="bios-bad-signature", disk=bad, memory="48M",
             markers=[post, b"SDx86-BIOS invalid boot signature"])
        services = work / "services.img"
        if options.service_disk:
            shutil.copyfile(options.service_disk, services)
        else:
            subprocess.run([options.nasm, "-f", "bin", str(root / "tests/fixtures/sd-bios-services.asm"),
                            "-o", str(services)], check=True)
        boot(options, name="bios-services", disk=services, memory="48M",
             markers=[post, boot_drive, b"PASS BIOS services"])
        if options.grub_disk:
            disk = work / "grub.img"
            shutil.copyfile(options.grub_disk, disk)
            markers = [post, boot_drive, b"GRUB loading", b"SDX86_GRUB_SERIAL_READY"]
            if options.require_shell:
                markers.extend([b"BusyBox v1.36.1", b"\n# "])
            boot(options, name="bios-grub", disk=disk, memory="256M", markers=markers)


if __name__ == "__main__":
    main()
