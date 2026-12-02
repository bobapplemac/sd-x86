"""Prepare a Debian timeout profile from the qualified stock disk."""

import argparse
import hashlib
from pathlib import Path
import re
import shutil
import struct
import subprocess
import tempfile

from debian_timeouts import DROP_IN, LOGIN_DEFS, PROFILE_TIMEOUTS, UNIT_DIR, device_drop_in, login_defs_with_timeout


STOCK_SHA256 = "706406e76cc9ac5dac2b5c027a78a2320258ed75e005c470368c450ac6a608de"


def digest(path):
    with path.open("rb") as stream:
        checksum = hashlib.sha256()
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            checksum.update(chunk)
        return checksum.hexdigest()


def debugfs(partition, command, write=False):
    options = ["-w"] if write else []
    return subprocess.check_output(["debugfs", *options, "-R", command, partition],
                                   stderr=subprocess.DEVNULL)


def install(partition, source, destination):
    # debugfs parses its command string separately from the shell.
    debugfs(partition, f'write "{source}" {destination}', write=True)
    for field, value in (("uid", "0"), ("gid", "0"), ("mode", "0100644")):
        debugfs(partition, f"set_inode_field {destination} {field} {value}", write=True)
    if debugfs(partition, f"cat {destination}") != source.read_bytes():
        raise RuntimeError(f"Readback failed for {destination}")
    metadata = debugfs(partition, f"stat {destination}")
    if (b"Type: regular" not in metadata or b"Mode:  0644" not in metadata
            or not re.search(rb"User:\s+0\s+Group:\s+0\b", metadata)):
        raise RuntimeError(f"Unexpected ownership or mode for {destination}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("stock", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--profile", choices=PROFILE_TIMEOUTS, default="turtel-realtime",
                        help="Guest timeout profile (default: historical turtel-realtime)")
    parser.add_argument("--login-timeout", type=int, help="Override the chosen profile's guest login deadline")
    args = parser.parse_args()
    device_timeout, login_timeout = PROFILE_TIMEOUTS[args.profile]
    if args.login_timeout is not None:
        login_timeout = args.login_timeout
    if login_timeout <= 60:
        parser.error("--login-timeout must exceed the stock 60-second deadline")
    if args.output.exists() or digest(args.stock) != STOCK_SHA256:
        parser.error("use the qualified stock image and a fresh output path")

    protected = ("/etc/shadow", "/etc/pam.d/login", "/etc/pam.d/common-auth",
                 "/usr/bin/login", "/usr/lib/systemd/system/serial-getty@.service",
                 "/boot/vmlinuz-6.1.0-47-686-pae", "/boot/initrd.img-6.1.0-47-686-pae")
    with tempfile.TemporaryDirectory(dir=args.output.parent, prefix="turtel-fixture-") as folder:
        scratch = Path(folder).resolve()
        partition = scratch / "root.ext4"
        with args.stock.open("rb") as stock, partition.open("wb") as root:
            mbr = stock.read(512)
            layout = struct.unpack_from("<B3xII", mbr, 450)
            if mbr[510:512] != b"\x55\xaa" or layout != (0x83, 2048, 3145728):
                raise RuntimeError("Unexpected stock disk partition layout")
            stock.seek(0)
            boot = stock.read(2048 * 512)
            shutil.copyfileobj(stock, root, 4 * 1024 * 1024)

        subprocess.run(["e2fsck", "-fn", partition], check=True)
        originals = {path: debugfs(partition, f"cat {path}") for path in protected}
        if not all(originals.values()):
            raise RuntimeError("A protected fixture file could not be read")
        login = debugfs(partition, f"cat {LOGIN_DEFS}")
        edited = login_defs_with_timeout(login, login_timeout)
        if debugfs(partition, f"cat {DROP_IN}"):
            raise RuntimeError("Expected no device timeout drop-in in the stock disk")
        drop_in = scratch / "device.conf"
        login_file = scratch / "login.defs"
        drop_in.write_bytes(device_drop_in(device_timeout))
        login_file.write_bytes(edited)
        debugfs(partition, f"mkdir {UNIT_DIR}", write=True)
        debugfs(partition, f"rm {LOGIN_DEFS}", write=True)
        install(partition, login_file, LOGIN_DEFS)
        install(partition, drop_in, DROP_IN)
        for path, contents in originals.items():
            if debugfs(partition, f"cat {path}") != contents:
                raise RuntimeError(f"Protected file changed: {path}")
        subprocess.run(["e2fsck", "-fn", partition], check=True)

        with args.output.open("xb") as image, partition.open("rb") as root:
            image.write(boot)
            shutil.copyfileobj(root, image, 4 * 1024 * 1024)
        if digest(args.stock) != STOCK_SHA256:
            raise RuntimeError("Stock reference digest changed")
        print(f"LOGIN_TIMEOUT=60 -> {login_timeout}")
        print(f"dev-ttyS0.device JobRunningTimeoutSec={device_timeout}s")
        print(f"{args.profile} image SHA-256 {digest(args.output)}")


if __name__ == "__main__":
    main()
