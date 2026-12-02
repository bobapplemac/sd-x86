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
    if options.cli or options.app:
        launcher = [options.app.resolve()] if options.app else [options.dotnet, options.cli]
        return [
            *launcher, "--kernel", kernel, "--initrd", initrd,
            "--append", options.command_line, "--clock", options.clock,
        ]

    command = [
        options.qemu, "-machine", options.qemu_machine, "-cpu", options.qemu_cpu, "-m", "256",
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
        chunks.put((time.monotonic(), chunk))
    chunks.put(None)


def check_fixture(options):
    boot_start = time.monotonic()
    with subprocess.Popen(boot_command(options), stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                          stderr=subprocess.STDOUT) as guest:
        chunks = queue.Queue()
        reader = threading.Thread(target=copy_output, args=(guest.stdout, chunks), daemon=True)
        data = bytearray()
        received_at = boot_start
        reader.start()

        def receive_until(pattern, start=0):
            nonlocal received_at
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
                received_at, content = chunk
                data.extend(content)
            return match.end()

        def send(command):
            start = len(data)
            guest.stdin.write(command + b"\n")
            guest.stdin.flush()
            return start

        try:
            prompt = rb"^# $"
            receive_until(prompt)
            print(f"Host monotonic boot to prompt {time.monotonic() - boot_start:.3f} s", flush=True)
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
                end = receive_until(rb"^(?:# )?SDX86 userspace integer, x87 and privilege checks passed\r?$", start)
                print("PASS guest integer and x87 results, fork, wait, process isolation and CPL3 protection", flush=True)
            if options.measure_sleep:
                if options.check_userspace:
                    # Consume the prompt after the userspace checker.
                    receive_until(prompt, end)
                start = send(b"/bin/sdx86-sleep")
                end = receive_until(rb"^SDX86 nanosleep begin\r?$", start)
                before = received_at
                result = rb"^SDX86 nanosleep (?:end ([0-9a-f ]{35})|failed)\r?$"
                result_start = end
                end = receive_until(result, result_start)
                host_elapsed = received_at - before
                values = re.search(result, data[result_start:end], re.M).group(1)
                if values is None:
                    raise RuntimeError("Guest nanosleep or clock_gettime failed")
                start_s, start_ns, end_s, end_ns = (int(value, 16) for value in values.split())
                guest_elapsed = (end_s - start_s) + (end_ns - start_ns) / 1_000_000_000
                if guest_elapsed < 2:
                    raise RuntimeError(f"Linux nanosleep returned early after {guest_elapsed:.6f} s")
                print(f"Two-second nanosleep took {guest_elapsed:.6f} guest monotonic s"
                      f" and {host_elapsed:.3f} host s between serial markers", flush=True)
            if options.observe_watchdog:
                receive_until(prompt, end)
                start = send(b"sleep 8; cat /sys/devices/system/clocksource/clocksource0/current_clocksource")
                end = receive_until(rb"^(?:tsc|tsc-early|pit|jiffies|refined-jiffies)\r?$", start)
                selected = re.findall(rb"^(tsc|tsc-early|pit|jiffies|refined-jiffies)\r?$", data[start:end], re.M)
                print(f"Clocksource after watchdog observation: {selected[-1].decode('ascii')}", flush=True)
        finally:
            if guest.poll() is None:
                guest.kill()
            reader.join(timeout=5)
            while not chunks.empty():
                chunk = chunks.get_nowait()
                if chunk is not None:
                    data.extend(chunk[1])
            if options.log:
                options.log.write_bytes(data)
            print(data.decode("ascii", errors="backslashreplace")[-3800:])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("fixture", type=pathlib.Path)
    parser.add_argument("--qemu", default="qemu-system-i386")
    parser.add_argument("--qemu-machine", default="pc,accel=tcg")
    parser.add_argument("--qemu-cpu", default="pentium2")
    parser.add_argument("--qemu-data")
    parser.add_argument("--bios")
    launcher = parser.add_mutually_exclusive_group()
    launcher.add_argument("--cli", type=pathlib.Path, help="Use the built sd-x86.dll instead of QEMU")
    launcher.add_argument("--app", type=pathlib.Path, help="Run the published standalone executable")
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--clock", choices=("deterministic", "realtime"), default="deterministic")
    parser.add_argument("--initrd", type=pathlib.Path, help="Boot with an alternate initrd archive")
    parser.add_argument("--check-userspace", action="store_true", help="Run the guest check supplied by the validation initrd")
    parser.add_argument("--measure-sleep", action="store_true", help="Run the nanosleep probe from the validation archive")
    parser.add_argument("--observe-watchdog", action="store_true", help="Observe clocksource selection after guest sleep")
    parser.add_argument("--command-line", default=DEFAULT_COMMAND_LINE)
    parser.add_argument("--timeout", type=float, default=300, help="Per-check host timeout in seconds")
    parser.add_argument("--log", type=pathlib.Path)
    options = parser.parse_args()
    if options.clock == "realtime" and not (options.cli or options.app):
        parser.error("--clock realtime applies only to the managed CLI")
    if options.check_userspace and options.initrd is None:
        parser.error("--check-userspace requires the validation archive via --initrd")
    if options.measure_sleep and options.initrd is None:
        parser.error("--measure-sleep requires a validation archive built with --with-sleep")
    check_fixture(options)


if __name__ == "__main__":
    main()
