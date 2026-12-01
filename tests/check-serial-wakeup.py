"""Verify that input wakes a halted guest after a UART deadline."""

import argparse
from pathlib import Path
import queue
import subprocess
import threading


def collect(stream, output):
    while value := stream.read(1):
        output.put(value)
    output.put(None)


def run(dotnet, cli, rom, clock):
    launch = [dotnet, cli, "--bios", rom, "--memory", "2M", "--clock", clock]
    with subprocess.Popen(launch, stdin=subprocess.PIPE, stdout=subprocess.PIPE) as guest:
        output = queue.Queue()
        reader = threading.Thread(target=collect, args=(guest.stdout, output), daemon=True)
        reader.start()
        try:
            if output.get(timeout=15) != b"R":
                raise RuntimeError("Expected the UART ready marker")
            guest.stdin.write(b"Z")
            guest.stdin.close()
            data = [output.get(timeout=15) for _ in range(9)]
            if data[0] != b"Z" or None in data:
                raise RuntimeError(f"IRQ4 did not return the input and timestamp: {data!r}")
            if guest.wait(timeout=15) != 0:
                raise RuntimeError("The halted guest failed to exit after redirected EOF")
            return int.from_bytes(b"".join(data[1:]), "little")
        finally:
            if guest.poll() is None:
                guest.kill()
            reader.join(5)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--rom", type=Path, required=True, help="Assemble real-mode-uart-interrupt.asm with -DHOST_INPUT")
    parser.add_argument("--cli", type=Path, required=True)
    parser.add_argument("--baseline-cli", type=Path, required=True)
    parser.add_argument("--dotnet", default="dotnet")
    args = parser.parse_args()
    baseline = run(args.dotnet, args.baseline_cli, args.rom, "deterministic")
    actual = run(args.dotnet, args.cli, args.rom, "deterministic")
    if actual == 0 or actual != baseline:
        raise RuntimeError(f"Deterministic IRQ4 timestamp changed: baseline {baseline}, current {actual}")
    realtime = run(args.dotnet, args.cli, args.rom, "realtime")
    if realtime == 0:
        raise RuntimeError("Expected elapsed real time after IRQ4")
    print(f"PASS serial deadline, input wake and redirected EOF in both modes, deterministic TSC {actual}")


if __name__ == "__main__":
    main()
