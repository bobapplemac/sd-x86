"""Run a host stdin/stdout round-trip through a guest ROM and the production COM1 path."""
import argparse
import os
import pathlib
import subprocess
import sys
import tempfile


def check_input_failure(options, cli, work):
    # On Linux, reading an open directory fails with EISDIR instead of returning EOF.
    # Keep the CPU running with its UART unprogrammed so the read cannot fail via a UART wake.
    rom = bytearray(65536)
    rom[0xFFF0:0xFFF2] = b"\xeb\xfe"  # JMP $
    path = work / "unprogrammed-uart.bin"
    path.write_bytes(rom)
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


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--nasm", default="nasm")
    parser.add_argument("--rom", type=pathlib.Path, help="Use an already assembled serial echo ROM")
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--cli", type=pathlib.Path)
    parser.add_argument("--clock", choices=("deterministic", "realtime"), default="deterministic")
    parser.add_argument("--check-input-failure", action="store_true", help="Also inject a Linux stdin read error")
    options = parser.parse_args()
    if options.check_input_failure and sys.platform != "linux":
        parser.error("--check-input-failure requires Linux")

    root = pathlib.Path(__file__).resolve().parents[1]
    cli = options.cli or root / "src/SDX86.Cli/bin/Release/net10.0/SDX86.Cli.dll"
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


if __name__ == "__main__":
    main()
