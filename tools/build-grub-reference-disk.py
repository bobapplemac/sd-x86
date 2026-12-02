"""Place a packaged GRUB BIOS boot sector and core on a disposable raw disk."""
import argparse
import hashlib
import os
import pathlib
import shutil
import struct
import subprocess
import tempfile


SECTOR_BYTES = 512
DISK_BYTES = 4 * 1024 * 1024
# The installation metadata is specified in GRUB's i386/pc/boot.h and util/setup.c.
CORE_START = 1
CORE_REST_SEGMENT = 0x820
PARTITION_START = 2048
PARTITION_BYTES = 32 * 1024 * 1024
FIXTURE_EPOCH = 946684800
CONFIGURATION = b"""serial --unit=0 --speed=115200
terminal_input serial
terminal_output serial
echo SDX86_GRUB_SERIAL_READY
"""
LINUX_CONFIGURATION = b"""set root=(hd0,msdos1)
linux /bzImage console=ttyS0,115200 loglevel=4 panic=-1
initrd /rootfs.cpio.gz
boot
"""


def build_partition(work, kernel, initrd):
    tree = work / "files"
    tree.mkdir()
    for source, name in ((kernel, "bzImage"), (initrd, "rootfs.cpio.gz")):
        destination = tree / name
        shutil.copyfile(source, destination)
        destination.chmod(0o644)
    partition = work / "partition.img"
    with partition.open("xb") as image:
        image.truncate(PARTITION_BYTES)
    environment = dict(os.environ, E2FSPROGS_FAKE_TIME=str(FIXTURE_EPOCH))
    subprocess.run(
        ["mke2fs", "-q", "-t", "ext2", "-b", "1024", "-F", "-m", "0", "-E",
         "root_owner=0:0,hash_seed=2101cf81-b955-4b2a-8cac-f364d7f34d29",
         "-U", "84492f60-e33e-474c-b11f-a158f8d083eb", "-d", str(tree), str(partition)],
        env=environment, check=True,
    )

    # The population step assigns metadata from each host file.
    commands = work / "normalize-inodes"
    fields = {"uid": "0", "gid": "0", "atime": f"@{FIXTURE_EPOCH}", "ctime": f"@{FIXTURE_EPOCH}",
              "mtime": f"@{FIXTURE_EPOCH}"}
    commands.write_text("".join(f"set_inode_field {name} {field} {value}\n"
                                for name in ("/", "/bzImage", "/rootfs.cpio.gz")
                                for field, value in fields.items()), encoding="ascii")
    subprocess.run(["debugfs", "-w", "-f", str(commands), str(partition)], env=environment, check=True,
                   stdout=subprocess.DEVNULL)
    return partition


def write_disk(boot, core, output, partition):
    sectors = (len(core) + SECTOR_BYTES - 1) // SECTOR_BYTES
    available_sectors = DISK_BYTES // SECTOR_BYTES if partition is None else PARTITION_START
    if sectors <= 1 or CORE_START + sectors > available_sectors:
        raise ValueError("GRUB core image does not fit before the end of the embedding area")

    print("boot.img SHA-256", hashlib.sha256(boot).hexdigest())
    print("core.img SHA-256", hashlib.sha256(core).hexdigest())
    struct.pack_into("<Q", boot, 0x5C, CORE_START)
    boot[0x64] = 0xFF  # Keep the boot drive passed by the BIOS.
    blocklist = struct.Struct("<QHH")
    blocklist.pack_into(core, SECTOR_BYTES - blocklist.size, CORE_START + 1, sectors - 1, CORE_REST_SEGMENT)
    blocklist.pack_into(core, SECTOR_BYTES - 2 * blocklist.size, 0, 0, 0)
    if partition is not None:
        partition_bytes = partition.stat().st_size
        partition_sectors, partial_sector = divmod(partition_bytes, SECTOR_BYTES)
        if partial_sector or not 0 < partition_sectors <= (1 << 28) - PARTITION_START:
            raise ValueError("The partition must contain whole sectors within the LBA28 disk limit")
        # The packaged boot image contains placeholder bytes in the partition table.
        boot[446:510] = bytes(64)
        struct.pack_into("<B3sB3sII", boot, 446, 0x80, bytes(3), 0x83, bytes(3), PARTITION_START,
                         partition_sectors)

    with output.open("xb") as disk:
        disk.write(boot)
        disk.write(core)
        if partition is None:
            disk.truncate(DISK_BYTES)
        else:
            disk.seek(PARTITION_START * SECTOR_BYTES)
            with partition.open("rb") as image:
                shutil.copyfileobj(image, disk)
    digest = hashlib.sha256()
    with output.open("rb") as disk:
        for block in iter(lambda: disk.read(1024 * 1024), b""):
            digest.update(block)
    print("Disk SHA-256", digest.hexdigest())


def build_disk(mkimage, modules, output, configuration, kernel, initrd, partition):
    boot = bytearray((modules / "boot.img").read_bytes())
    if len(boot) != SECTOR_BYTES or boot[-2:] != b"\x55\xaa":
        raise ValueError("GRUB boot.img must be one signed BIOS boot sector")

    with tempfile.TemporaryDirectory() as directory:
        work = pathlib.Path(directory)
        config = work / "embedded.cfg"
        config.write_bytes(configuration)
        core_image = work / "core.img"
        subprocess.run(
            [mkimage, "-O", "i386-pc", "-d", str(modules), "-o", str(core_image),
             "-p", "/boot/grub", "-c", str(config),
             "biosdisk", "part_msdos", "ext2", "normal", "serial", "echo", "linux"],
            check=True,
        )
        if kernel is not None:
            partition = build_partition(work, kernel, initrd)
        write_disk(boot, bytearray(core_image.read_bytes()), output, partition)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("modules", type=pathlib.Path, help="Packaged i386-pc GRUB module directory")
    parser.add_argument("output", type=pathlib.Path, help="Path for a new raw disk file")
    parser.add_argument("--grub-mkimage", default="grub-mkimage")
    parser.add_argument("--kernel", type=pathlib.Path, help="Kernel image to load from an ext2 partition")
    parser.add_argument("--initrd", type=pathlib.Path, help="Initramfs paired with --kernel")
    parser.add_argument("--partition", type=pathlib.Path, help="Prepared filesystem image for the first partition")
    parser.add_argument("--boot-config", type=pathlib.Path, help="GRUB commands for the prepared partition")
    options = parser.parse_args()
    if (options.kernel is None) != (options.initrd is None):
        parser.error("--kernel and --initrd must be supplied together")
    if options.partition is not None and options.boot_config is None:
        parser.error("--partition requires --boot-config")
    if options.boot_config is not None and options.partition is None and options.kernel is None:
        parser.error("--boot-config requires either --partition or --kernel")
    if options.partition is not None and options.kernel is not None:
        parser.error("--partition and --kernel cannot be combined")
    configuration = CONFIGURATION
    if options.boot_config is not None:
        configuration += options.boot_config.read_bytes()
    elif options.kernel is not None:
        configuration += LINUX_CONFIGURATION
    build_disk(options.grub_mkimage, options.modules, options.output, configuration, options.kernel, options.initrd,
               options.partition)


if __name__ == "__main__":
    main()
