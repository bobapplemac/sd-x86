"""Checksums for the finished build products."""

import hashlib


HOST_EXECUTABLES = {"win-x64": "sd-x86.exe", "linux-x64": "sd-x86"}
DOTNET_NOTICES = ("dotnet-LICENSE.txt", "dotnet-THIRD-PARTY-NOTICES.txt")
TAILORED_DEBIAN_FILES = ("disk.img", "fixture-inputs.txt", "installed-packages.txt", "bzImage", "linux.config",
                        "linux-config.delta", "kernel.release", "kernel-provenance.txt", "linux-COPYING.txt",
                        "linux-GPL-2.0.txt", "linux-syscall-note.txt")
GUEST_FILES = {
    "bios": ("sd-x86-bios.bin",),
    "busybox": ("disk.img", "bzImage", "initramfs.cpio.gz", "linux.config", "busybox.config", "linux-config.delta",
                "linux-COPYING.txt", "linux-GPL-2.0.txt", "linux-syscall-note.txt", "busybox-LICENSE.txt"),
    "debian-stock": ("disk.img", "fixture-inputs.txt", "installed-packages.txt", "initramfs-files.txt"),
    "debian": TAILORED_DEBIAN_FILES,
    "debian-fast": TAILORED_DEBIAN_FILES,
}


def sha256(path):
    with path.open("rb") as stream:
        checksum = hashlib.sha256()
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            checksum.update(chunk)
    return checksum.hexdigest()


def write_checksums(directory, filenames):
    digests = {name: sha256(directory / name) for name in filenames}
    with (directory / "SHA256SUMS").open("w", encoding="ascii", newline="\n") as output:
        for name, digest in digests.items():
            print(f"{digest}  {name}", file=output)
    return digests
