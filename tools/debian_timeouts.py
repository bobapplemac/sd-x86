"""Apply the Debian guest timeout settings to an unpacked root filesystem."""

import argparse
from pathlib import Path
import re


UNIT_DIR = "/etc/systemd/system/dev-ttyS0.device.d"
DROP_IN = UNIT_DIR + "/90-serial-job-timeout.conf"
LOGIN_DEFS = "/etc/login.defs"
DISTRIBUTION_TIMEOUTS = (900, 600)
PROFILE_TIMEOUTS = {"turtel-realtime": (300, 180), "debian-stock": DISTRIBUTION_TIMEOUTS,
                    "debian": DISTRIBUTION_TIMEOUTS, "debian-fast": DISTRIBUTION_TIMEOUTS}


def login_defs_with_timeout(contents, seconds):
    edited, count = re.subn(rb"(?m)^([ \t]*LOGIN_TIMEOUT[ \t]+)60(?=[ \t]*(?:#|$))",
                            lambda match: match[1] + str(seconds).encode("ascii"), contents)
    if count != 1:
        raise ValueError("Expected exactly one stock 60-second LOGIN_TIMEOUT in login.defs")
    return edited


def device_drop_in(seconds):
    return f"[Unit]\nJobRunningTimeoutSec={seconds}s\n".encode("ascii")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path)
    parser.add_argument("profile", choices=PROFILE_TIMEOUTS)
    args = parser.parse_args()
    device_seconds, login_seconds = PROFILE_TIMEOUTS[args.profile]
    login_defs = args.root / LOGIN_DEFS.lstrip("/")
    drop_in = args.root / DROP_IN.lstrip("/")
    edited = login_defs_with_timeout(login_defs.read_bytes(), login_seconds)
    drop_in.parent.mkdir(exist_ok=True)
    with drop_in.open("xb") as output:
        output.write(device_drop_in(device_seconds))
    login_defs.write_bytes(edited)


if __name__ == "__main__":
    main()
