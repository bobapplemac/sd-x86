"""Check the Stage 1 serial shell in isolated QEMU or through the SD-X86 CLI."""
import argparse
import pathlib
import queue
import re
import subprocess
import threading
import time

DEFAULT_COMMAND_LINE = "console=ttyS0,115200 loglevel=4 panic=-1"


def boot_command(options):
    kernel = options.fixture / "bzImage"
    initrd = options.initrd or options.fixture / "rootfs.cpio.gz"
    if options.cli:
        return [
            options.dotnet, options.cli, "--kernel", kernel, "--initrd", initrd,
            "--append", options.command_line,
        ]

    command = [
        options.qemu, "-machine", "pc,accel=tcg", "-cpu", "pentium2", "-m", "256",
        "-no-reboot", "-nodefaults", "-vga", "none", "-display", "none", "-nic", "none",
        "-monitor", "none", "-serial", "stdio", "-kernel", kernel, "-initrd", initrd,
        "-append", options.command_line,
    ]
    if options.qemu_data:
        command.extend(["-L", options.qemu_data])
    if options.bios:
        command.extend(["-bios", options.bios])
    return command


def copy_output(stream, chunks):
    while chunk := stream.read1(65536):
        chunks.put(chunk)
    chunks.put(None)


def check_fixture(options):
    with subprocess.Popen(boot_command(options), stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                          stderr=subprocess.STDOUT) as guest:
        chunks = queue.Queue()
        reader = threading.Thread(target=copy_output, args=(guest.stdout, chunks), daemon=True)
        data = bytearray()
        reader.start()

        def receive_until(pattern, start=0):
            deadline = time.monotonic() + options.timeout
            expression = re.compile(pattern, re.MULTILINE)
            while (match := expression.search(data, start)) is None:
                remaining = deadline - time.monotonic()
                if remaining <= 0:
                    raise RuntimeError(f"Timed out waiting for {pattern!r}")
                try:
                    chunk = chunks.get(timeout=remaining)
                except queue.Empty:
                    raise RuntimeError(f"Timed out waiting for {pattern!r}") from None
                if chunk is None:
                    raise RuntimeError(f"Guest stopped before producing {pattern!r}")
                data.extend(chunk)
            return match.end()

        def send(command):
            start = len(data)
            guest.stdin.write(command + b"\n")
            guest.stdin.flush()
            return start

        try:
            prompt = rb"^# $"
            receive_until(prompt)
            start = send(b"uname -m; cat /proc/uptime > /tmp/ticks; cat /tmp/ticks")
            end = receive_until(rb"\ni686\r?\n[0-9]+\.[0-9]+ [0-9]+\.[0-9]+", start)
            receive_until(prompt, end)
            print("PASS serial shell, uname and RAM file round-trip", flush=True)
            if options.check_userspace:
                start = send(b"cat /proc/interrupts")
                end = receive_until(rb"^ *0: +[1-9][0-9]* +[^\n]*\btimer\b", start)
                receive_until(prompt, end)
                print("PASS guest timer IRQ accounting", flush=True)
                start = send(b"ulimit -c 0; /bin/sdx86-user-checks")
                receive_until(rb"^(?:# )?SDX86 userspace integer, x87 and privilege checks passed\r?$", start)
                print("PASS guest integer and x87 results, fork, wait, process isolation and CPL3 protection", flush=True)
        finally:
            if guest.poll() is None:
                guest.kill()
            reader.join(timeout=5)
            while not chunks.empty():
                chunk = chunks.get_nowait()
                if chunk is not None:
                    data.extend(chunk)
            if options.log:
                options.log.write_bytes(data)
            print(data.decode("ascii", errors="backslashreplace")[-3800:])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("fixture", type=pathlib.Path)
    parser.add_argument("--qemu", default="qemu-system-i386")
    parser.add_argument("--qemu-data")
    parser.add_argument("--bios")
    parser.add_argument("--cli", type=pathlib.Path, help="Use the built SDX86.Cli.dll instead of QEMU")
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--initrd", type=pathlib.Path, help="Boot with an alternate initrd archive")
    parser.add_argument("--check-userspace", action="store_true", help="Run the guest check supplied by the validation initrd")
    parser.add_argument("--command-line", default=DEFAULT_COMMAND_LINE)
    parser.add_argument("--timeout", type=float, default=300, help="Per-check host timeout in seconds")
    parser.add_argument("--log", type=pathlib.Path)
    options = parser.parse_args()
    if options.check_userspace and options.initrd is None:
        parser.error("--check-userspace requires the validation archive via --initrd")
    check_fixture(options)


if __name__ == "__main__":
    main()
