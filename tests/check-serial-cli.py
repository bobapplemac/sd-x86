"""Run a host stdin/stdout round-trip through a guest ROM and the production COM1 path."""
import argparse
import pathlib
import subprocess
import tempfile


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--nasm", default="nasm")
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--cli", type=pathlib.Path)
    options = parser.parse_args()

    root = pathlib.Path(__file__).resolve().parents[1]
    cli = options.cli or root / "src/SDX86.Cli/bin/Release/net10.0/SDX86.Cli.dll"
    source = root / "tests/fixtures/serial-echo.asm"
    with tempfile.TemporaryDirectory() as directory:
        rom = pathlib.Path(directory) / "echo.bin"
        subprocess.run([options.nasm, "-f", "bin", str(source), "-o", str(rom)], check=True)
        result = subprocess.run(
            [options.dotnet, str(cli), "--memory", "2M", "--bios", str(rom), "--steps", "20000000"],
            input=b"Z\n", capture_output=True, timeout=15, check=False,
        )
        if result.returncode != 0 or result.stdout != b"Z" or result.stderr:
            raise SystemExit(f"Serial CLI mismatch: status {result.returncode}, "
                             f"stdout {result.stdout!r}, stderr {result.stderr!r}")
    print("PASS production CLI COM1 echo and redirected shutdown")


if __name__ == "__main__":
    main()
