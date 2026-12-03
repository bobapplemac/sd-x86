"""Stage the signed Bookworm index and hello package on a disposable disk."""

import argparse
import hashlib
import os
from pathlib import Path
import shutil
import struct
import subprocess
import tarfile
import tempfile


MIRROR = "/var/tmp/sdx86-mirror"
INDEX_PREFIX = "var/lib/apt/lists/snapshot.debian.org_archive_debian_20261123T000000Z_dists_bookworm_"
INDEX_PATH = "dists/bookworm/main/binary-i386/Packages.xz"
INDEX_SHA256 = "900739f3ad35b689d23f4a97ee2dc7943bebb3763c7c41f9a03072d639444e4d"
PACKAGE_PATH = "pool/main/h/hello/hello_2.10-3_i386.deb"
PACKAGE_SHA256 = "1c85790d934517fc7ca4ca3207db85c3cd4aab4b795809d77c38a6fbf2e529b1"
PARTITION_START = 2048
PARTITION_SECTORS = 3145728
SECTOR_BYTES = 512
BOOT_BYTES = PARTITION_START * SECTOR_BYTES
DISK_BYTES = BOOT_BYTES + PARTITION_SECTORS * SECTOR_BYTES


def copy_checked(source, destination, expected_hash):
    data = source.read_bytes()
    if hashlib.sha256(data).hexdigest() != expected_hash:
        raise ValueError(f"Unexpected checksum for {source}")
    destination.write_bytes(data)


def populate_mirror(directory, archive_path, index, package):
    copy_checked(index, directory / "Packages.xz", INDEX_SHA256)
    copy_checked(package, directory / "hello.deb", PACKAGE_SHA256)
    with tarfile.open(archive_path, "r:gz") as archive:
        with archive.extractfile(INDEX_PREFIX + "InRelease") as source, (directory / "InRelease").open("xb") as output:
            shutil.copyfileobj(source, output)
    return {"InRelease": "dists/bookworm/InRelease", "Packages.xz": INDEX_PATH, "hello.deb": PACKAGE_PATH}


def install_mirror(directory, files):
    commands = []
    for path in (".", "dists", "dists/bookworm", "dists/bookworm/main", "dists/bookworm/main/binary-i386",
                 "pool", "pool/main", "pool/main/h", "pool/main/h/hello"):
        commands.append(f"mkdir {Path(MIRROR, path).as_posix()}")
    for name, path in files.items():
        (directory / name).chmod(0o644)
        commands.append(f"write {name} {MIRROR}/{path}")
    (directory / "mirror.cmd").write_text("\n".join(commands) + "\n", encoding="ascii")
    subprocess.run(["debugfs", "-w", "-f", "mirror.cmd", "root.ext4"], cwd=directory, check=True)
    for name, path in files.items():
        extracted = subprocess.check_output(["debugfs", "-R", f"cat {MIRROR}/{path}", "root.ext4"],
                                            cwd=directory)
        if extracted != (directory / name).read_bytes():
            raise RuntimeError(f"Fixture readback did not match {path}")
    subprocess.run(["e2fsck", "-fn", "root.ext4"], cwd=directory, check=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("disk", type=Path, help="Pristine SD-x86 Debian disk")
    parser.add_argument("output", type=Path, help="New writable test disk")
    parser.add_argument("archive", type=Path, help="Verified bookworm-i386-profiles.tar.gz build cache")
    parser.add_argument("index", type=Path, help="Original Packages.xz from the pinned Bookworm snapshot")
    parser.add_argument("hello", type=Path, help="Official hello_2.10-3_i386.deb")
    args = parser.parse_args()
    if args.output.exists():
        parser.error("Choose a new output path")

    with tempfile.TemporaryDirectory(prefix="sdx86-apt-mirror-") as temporary:
        directory = Path(temporary)
        files = populate_mirror(directory, args.archive, args.index, args.hello)
        with args.disk.open("rb") as disk, (directory / "root.ext4").open("xb") as partition:
            boot = disk.read(BOOT_BYTES)
            if (len(boot) != BOOT_BYTES or boot[510:512] != b"\x55\xaa"
                    or struct.unpack_from("<B3xII", boot, 450) != (0x83, PARTITION_START, PARTITION_SECTORS)
                    or os.fstat(disk.fileno()).st_size != DISK_BYTES):
                raise ValueError("Expected the SD-x86 Debian MBR and ext4 partition")
            shutil.copyfileobj(disk, partition)
        install_mirror(directory, files)
        with args.output.open("xb") as output, (directory / "root.ext4").open("rb") as partition:
            output.write(boot)
            shutil.copyfileobj(partition, output)
    print(f"Signed Bookworm mirror staged at {MIRROR} in {args.output}")


if __name__ == "__main__":
    main()
