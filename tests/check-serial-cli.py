"""Run a host stdin/stdout round-trip through a guest ROM and the production COM1 path."""
import argparse
import os
import pathlib
import subprocess
import sys
import tempfile
import time


def write_rom(path, program):
    rom = bytearray(65536)
    rom[:len(program)] = program
    rom[0xFFF0:0xFFF5] = bytes.fromhex("ea000000f0")
    path.write_bytes(rom)


def check_input_failure(options, cli, work):
    # On Linux, reading an open directory fails with EISDIR instead of returning EOF.
    # Keep the CPU running with its UART unprogrammed so the read cannot fail via a UART wake.
    path = work / "unprogrammed-uart.bin"
    write_rom(path, b"\xeb\xfe")  # JMP $
    fd = os.open(work, os.O_RDONLY | os.O_DIRECTORY)
    try:
        result = subprocess.run(
            [options.dotnet, str(cli), "--memory", "2M", "--bios", str(path), "--clock", options.clock],
            stdin=fd, capture_output=True, timeout=10, check=False,
        )
    finally:
        os.close(fd)
    if result.returncode != 1 or b"Could not read serial input." not in result.stderr:
        raise SystemExit(f"Expected a serial input error, got status {result.returncode}, stderr {result.stderr!r}")
    print("PASS production CLI reports a host input failure with the UART unprogrammed")


def check_interactive_exit(options, cli, work):
    import pty
    import select
    import signal

    path = work / "halted-uart.bin"
    # Program COM1, send 'L', and execute HLT. The board still completes the pending transmission.
    write_rom(path, bytes.fromhex("bafb03 b083 ee baf803 b001 ee bafb03 b003 ee baf803 b04c ee f4"))
    child, terminal = pty.fork()
    if not child:
        os.environ["TERM"] = "xterm"
        os.execvp(options.dotnet, [options.dotnet, str(cli), "--memory", "2M", "--bios", str(path),
                                  "--clock", options.clock])
    try:
        output = bytearray()
        deadline = time.monotonic() + 10
        while b"L" not in output:
            if not select.select([terminal], [], [], max(0, deadline - time.monotonic()))[0]:
                raise RuntimeError("The halted guest did not send its serial marker")
            output.extend(os.read(terminal, 1024))
        os.write(terminal, b"\x1d")  # Ctrl+] in a terminal byte stream.
        deadline = time.monotonic() + 10
        while time.monotonic() < deadline:
            completed, status = os.waitpid(child, os.WNOHANG)
            if completed:
                child = 0
                if os.waitstatus_to_exitcode(status) != 0:
                    raise RuntimeError("Ctrl+] did not exit the running CLI cleanly")
                print("PASS Ctrl+] exits the production CLI with a halted guest")
                return
            time.sleep(0.05)
        raise RuntimeError("The halted guest kept waiting after Ctrl+]")
    finally:
        if child:
            os.kill(child, signal.SIGKILL)
            os.waitpid(child, 0)
        os.close(terminal)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--nasm", default="nasm")
    parser.add_argument("--rom", type=pathlib.Path, help="Use an already assembled serial echo ROM")
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--cli", type=pathlib.Path)
    parser.add_argument("--clock", choices=("deterministic", "realtime"), default="deterministic")
    parser.add_argument("--check-input-failure", action="store_true", help="Also inject a Linux stdin read error")
    parser.add_argument("--check-interactive-exit", action="store_true", help="Also test Ctrl+] on a Linux terminal")
    options = parser.parse_args()
    if (options.check_input_failure or options.check_interactive_exit) and sys.platform != "linux":
        parser.error("--check-input-failure and --check-interactive-exit require Linux")

    root = pathlib.Path(__file__).resolve().parents[1]
    cli = options.cli or root / "src/SDx86.Host/bin/Release/net10.0/sd-x86.dll"
    source = root / "tests/fixtures/serial-echo.asm"
    with tempfile.TemporaryDirectory() as directory:
        rom = options.rom or pathlib.Path(directory) / "echo.bin"
        if options.rom is None:
            subprocess.run([options.nasm, "-f", "bin", str(source), "-o", str(rom)], check=True)
        result = subprocess.run(
            [options.dotnet, str(cli), "--memory", "2M", "--bios", str(rom), "--steps", "20000000",
             "--clock", options.clock],
            input=b"Z\n", capture_output=True, timeout=15, check=False,
        )
        if result.returncode != 0 or result.stdout != b"Z" or result.stderr:
            raise SystemExit(f"Serial CLI mismatch: status {result.returncode}, "
                             f"stdout {result.stdout!r}, stderr {result.stderr!r}")
        print("PASS production CLI COM1 echo and redirected shutdown")
        if options.check_input_failure:
            check_input_failure(options, cli, pathlib.Path(directory))
        if options.check_interactive_exit:
            check_interactive_exit(options, cli, pathlib.Path(directory))


if __name__ == "__main__":
    main()
