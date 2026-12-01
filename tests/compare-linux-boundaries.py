"""Compare deterministic Linux boot state and serial output at fixed boundaries."""

import argparse
from pathlib import Path
import subprocess


def probe(dotnet, checks, kernel, initrd, boundary, command_line):
    command = [dotnet, checks, "--probe-linux", kernel, initrd, str(boundary), command_line]
    result = subprocess.run(command, capture_output=True, check=True)
    lines = result.stdout.splitlines()
    expected = f"Probe reached its {boundary}-step limit".encode("ascii")
    if result.stderr or not lines or not lines[-1].startswith(expected):
        raise RuntimeError(f"Expected {checks} to reach boundary {boundary}: {result.stderr!r}, {lines[-2:]!r}")
    return result.stdout, lines[-1]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--baseline-checks", required=True, type=Path)
    parser.add_argument("--checks", required=True, type=Path)
    parser.add_argument("--kernel", required=True, type=Path)
    parser.add_argument("--initrd", required=True, type=Path)
    parser.add_argument("--boundary", required=True, nargs="+", type=int)
    parser.add_argument("--command-line", default="console=ttyS0,115200 loglevel=4 panic=-1")
    options = parser.parse_args()
    if any(not 0 < boundary <= 2_147_483_647 for boundary in options.boundary):
        parser.error("Each boundary must be a positive 32-bit integer")

    for boundary in sorted(set(options.boundary)):
        inputs = (options.kernel, options.initrd, boundary, options.command_line)
        baseline, baseline_state = probe(options.dotnet, options.baseline_checks, *inputs)
        actual, actual_state = probe(options.dotnet, options.checks, *inputs)
        if actual != baseline:
            difference = next((index for index, (left, right) in enumerate(zip(baseline, actual)) if left != right),
                              min(len(baseline), len(actual)))
            raise SystemExit(f"First differing output byte {difference} at boundary {boundary}\n"
                             f"Baseline: {baseline_state.decode('ascii')}\nCurrent:  {actual_state.decode('ascii')}")
        print(actual_state.decode("ascii"))


if __name__ == "__main__":
    main()
