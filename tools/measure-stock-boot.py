"""Compare two Release CLIs at a fixed point in a deterministic firmware boot."""

import argparse
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import time


def measure(args, label, cli, trial):
    record = args.output / f"{label}-{trial}"
    disk = record.with_suffix(".img")
    with args.disk.open("rb") as source, disk.open("xb") as copy:
        shutil.copyfileobj(source, copy)

    serial = record.with_suffix(".serial")
    command = [args.dotnet, cli, "--bios", args.bios, "--disk", disk,
               "--clock", "deterministic", "--steps", str(args.steps)]
    with serial.open("xb") as output:
        # Keep input open so an idle guest cannot end the run by reading host EOF.
        start = time.monotonic()
        with subprocess.Popen(command, stdin=subprocess.PIPE, stdout=output) as guest:
            try:
                if guest.wait(timeout=args.timeout):
                    raise RuntimeError(f"{label} exited with status {guest.returncode}")
            finally:
                if guest.poll() is None:
                    guest.kill()
        elapsed = time.monotonic() - start

    data = serial.read_bytes()
    if not data:
        raise RuntimeError(f"{label} produced no stock-boot serial output")
    print(json.dumps({"revision": label, "trial": trial, "host_seconds": elapsed,
                      "boundary_limit": args.steps, "serial_bytes": len(data),
                      "serial_sha256": hashlib.sha256(data).hexdigest()}), flush=True)
    return data


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--baseline", required=True, type=Path)
    parser.add_argument("--candidate", required=True, type=Path)
    parser.add_argument("--bios", required=True, type=Path)
    parser.add_argument("--disk", required=True, type=Path, help="Golden fixture image to copy")
    parser.add_argument("--output", required=True, type=Path, help="New directory for disposable copies and logs")
    parser.add_argument("--steps", type=int, default=6_000_000_000)
    parser.add_argument("--trials", type=int, default=1)
    parser.add_argument("--timeout", type=int, default=1800)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--candidate-first", action="store_true")
    args = parser.parse_args()
    if args.steps <= 0 or args.trials <= 0 or args.timeout <= 0:
        parser.error("steps, trials and timeout must be positive")
    if not args.disk.is_file():
        parser.error("disk must be a regular image file")

    args.output.mkdir(parents=True)
    variants = [("baseline", args.baseline), ("candidate", args.candidate)]
    if args.candidate_first:
        variants.reverse()
    for trial in range(1, args.trials + 1):
        first, second = (measure(args, label, cli, trial) for label, cli in variants)
        if first != second:
            raise RuntimeError(f"Serial output diverged in trial {trial}")
        variants.reverse()


if __name__ == "__main__":
    main()
