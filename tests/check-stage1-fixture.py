"""Boot the unmodified Stage 1 fixtures in network-disabled QEMU on a Linux host."""
import argparse
import os
import pathlib
import re
import selectors
import subprocess
import time


def check_fixture(options):
    command = [
        options.qemu, "-machine", "pc,accel=tcg", "-cpu", "pentium2", "-m", "256",
        "-no-reboot", "-nodefaults", "-vga", "none", "-display", "none", "-nic", "none",
        "-monitor", "none", "-serial", "stdio", "-kernel", options.fixture / "bzImage",
        "-initrd", options.fixture / "rootfs.cpio.gz",
        "-append", "console=ttyS0,115200 loglevel=4 panic=-1",
    ]
    if options.qemu_data:
        command.extend(["-L", options.qemu_data])
    if options.bios:
        command.extend(["-bios", options.bios])

    with subprocess.Popen(command, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                          stderr=subprocess.STDOUT) as guest:
        data = bytearray()
        try:
            with selectors.DefaultSelector() as reader:
                reader.register(guest.stdout, selectors.EVENT_READ)

                def receive_until(pattern):
                    deadline = time.monotonic() + 45
                    while re.search(pattern, data) is None:
                        remaining = deadline - time.monotonic()
                        if remaining <= 0 or not reader.select(remaining):
                            raise RuntimeError(f"Timed out waiting for {pattern!r}")
                        chunk = os.read(guest.stdout.fileno(), 65536)
                        if not chunk:
                            raise RuntimeError("QEMU stopped before the expected shell output")
                        data.extend(chunk)

                receive_until(rb"(?:^|\n)# ")
                guest.stdin.write(b"uname -m; cat /proc/uptime > /tmp/ticks; cat /tmp/ticks\n")
                guest.stdin.flush()
                receive_until(rb"\ni686\r?\n[0-9]+\.[0-9]+ [0-9]+\.[0-9]+")
                print("PASS independent QEMU serial shell, uname and RAM file round-trip")
        finally:
            if options.log:
                options.log.write_bytes(data)
            print(data.decode(errors="replace")[-3800:])
            guest.kill()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("fixture", type=pathlib.Path)
    parser.add_argument("--qemu", default="qemu-system-i386")
    parser.add_argument("--qemu-data")
    parser.add_argument("--bios")
    parser.add_argument("--log", type=pathlib.Path)
    check_fixture(parser.parse_args())


if __name__ == "__main__":
    main()
