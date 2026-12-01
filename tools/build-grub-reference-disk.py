"""Place a packaged GRUB BIOS boot sector and core on a disposable raw disk."""
import argparse
import hashlib
import pathlib
import struct
import subprocess
import tempfile


SECTOR_BYTES = 512
DISK_BYTES = 4 * 1024 * 1024
# The installation metadata is specified in GRUB's i386/pc/boot.h and util/setup.c.
CORE_START = 1
CORE_REST_SEGMENT = 0x820
CONFIGURATION = b"""serial --unit=0 --speed=115200
terminal_input serial
terminal_output serial
echo SDX86_GRUB_SERIAL_READY
"""


def build_disk(mkimage, modules, output):
    boot = bytearray((modules / "boot.img").read_bytes())
    if len(boot) != SECTOR_BYTES or boot[-2:] != b"\x55\xaa":
        raise ValueError("GRUB boot.img must be one signed BIOS boot sector")

    with tempfile.TemporaryDirectory() as directory:
        work = pathlib.Path(directory)
        config = work / "embedded.cfg"
        config.write_bytes(CONFIGURATION)
        core_image = work / "core.img"
        subprocess.run(
            [mkimage, "-O", "i386-pc", "-d", str(modules), "-o", str(core_image),
             "-p", "/boot/grub", "-c", str(config),
             "biosdisk", "part_msdos", "ext2", "normal", "serial", "echo", "linux"],
            check=True,
        )
        core = bytearray(core_image.read_bytes())

    sectors = (len(core) + SECTOR_BYTES - 1) // SECTOR_BYTES
    if sectors <= 1 or (CORE_START + sectors) * SECTOR_BYTES > DISK_BYTES:
        raise ValueError("GRUB core image does not fit on the reference disk")

    print("boot.img SHA-256", hashlib.sha256(boot).hexdigest())
    print("core.img SHA-256", hashlib.sha256(core).hexdigest())
    struct.pack_into("<Q", boot, 0x5C, CORE_START)
    boot[0x64] = 0xFF  # Keep the boot drive passed by the BIOS.
    blocklist = struct.Struct("<QHH")
    blocklist.pack_into(core, SECTOR_BYTES - blocklist.size, CORE_START + 1, sectors - 1, CORE_REST_SEGMENT)
    blocklist.pack_into(core, SECTOR_BYTES - 2 * blocklist.size, 0, 0, 0)

    with output.open("xb") as disk:
        disk.write(boot)
        disk.write(core)
        disk.truncate(DISK_BYTES)

    print("Disk SHA-256", hashlib.sha256(output.read_bytes()).hexdigest())


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("modules", type=pathlib.Path, help="Packaged i386-pc GRUB module directory")
    parser.add_argument("output", type=pathlib.Path, help="Path for a new raw disk file")
    parser.add_argument("--grub-mkimage", default="grub-mkimage")
    options = parser.parse_args()
    build_disk(options.grub_mkimage, options.modules, options.output)


if __name__ == "__main__":
    main()
