#!/usr/bin/env bash
# Run on Linux x64 in a private mount and network namespace.
set -euo pipefail

profile=
if [[ ${1:-} == --profile ]]; then
    if [[ ${2:-} != debian-stock ]]; then
        echo "Expected --profile debian-stock" >&2
        exit 2
    fi
    profile=$2
    shift 2
fi
kernel_variant=official-pae
if [[ ${1:-} == --kernel-variant ]]; then
    if [[ ${2:-} != official-686 ]]; then
        echo "Expected --kernel-variant official-686" >&2
        exit 2
    fi
    kernel_variant=$2
    shift 2
fi
if (( $# != 6 )); then
    echo "Usage $0 [--profile debian-stock] [--kernel-variant official-686] DEBOOTSTRAP_SYSROOT PACKAGE_TARBALL KERNEL_DEB GRUB_MODULES GRUB_MKIMAGE OUTPUT_DIRECTORY" >&2
    exit 2
fi
bootstrap=$(realpath -e -- "$1")
packages=$(realpath -e -- "$2")
kernel=$(realpath -e -- "$3")
modules=$(realpath -e -- "$4")
mkimage=$(realpath -e -- "$5")
builder=$(realpath -e -- "$(dirname -- "$0")/build-grub-reference-disk.py")
if [[ $(id -u) != 0 || $(findmnt -no PROPAGATION /) != private ]]; then
    echo "Build inside an isolated root shell with private mount propagation" >&2
    exit 2
fi
if [[ $(ip -o link show | wc -l) != 1 ]] || ! ip link show dev lo >/dev/null; then
    echo "Use a network namespace containing only loopback" >&2
    exit 2
fi
version=6.1.0-47-686-pae
kernel_sha=2645dcbbab250ec2694044e5cb1c3979270f9f20c90494f298311a50986f9750
if [[ $kernel_variant == official-686 ]]; then
    version=6.1.0-47-686
    kernel_sha=625458620accbbce334c0ed8d093c5e2cb3a3fac705208d6150f9d793c3551aa
fi
if [[ $(sha256sum "$kernel" | cut -d ' ' -f 1) != "$kernel_sha" ]]; then
    echo "Expected the pinned Debian 6.1.170-3 i386 kernel archive" >&2
    exit 2
fi

umask 022
mkdir -- "$6"
output=$(realpath -e -- "$6")
target=$(mktemp -d /tmp/sdx86-bookworm.XXXXXX)
cleanup() {
    if mountpoint -q "$target/proc"; then
        umount -- "$target/proc" || return
    fi
    rm -rf -- "$target"
}
trap cleanup EXIT

export DEBOOTSTRAP_DIR="$bootstrap/usr/share/debootstrap"
export DEBIAN_FRONTEND=noninteractive
mirror=${DEBIAN_MIRROR:-https://deb.debian.org/debian}
bash "$bootstrap/usr/sbin/debootstrap" --arch=i386 --variant=minbase --force-check-gpg \
    --keyring="$bootstrap/usr/share/keyrings/debian-archive-keyring.gpg" \
    --unpack-tarball="$packages" bookworm "$target" "$mirror"

uuid=4f45d135-8b9c-480c-8c10-6ce0d490988d
printf 'sdx86-bookworm\n' > "$target/etc/hostname"
printf 'UUID=%s / ext4 defaults,errors=remount-ro 0 1\n' "$uuid" > "$target/etc/fstab"
printf 'pata_legacy\nata_piix\nsd_mod\next4\n' > "$target/etc/initramfs-tools/modules"
printf 'MODULES=list\nCOMPRESS=gzip\n' > "$target/etc/initramfs-tools/conf.d/sdx86"
mkdir -p "$target/etc/ssh/sshd_config.d"
printf 'PermitRootLogin no\nPasswordAuthentication no\n' > "$target/etc/ssh/sshd_config.d/90-sdx86-local.conf"
chroot "$target" useradd -m -s /bin/bash sdx86
(umask 077
 mkdir "$output/credentials"
 openssl rand -hex 16 > "$output/credentials/root.key"
 openssl rand -hex 16 > "$output/credentials/sdx86.key")
{
    printf 'root:%s\n' "$(<"$output/credentials/root.key")"
    printf 'sdx86:%s\n' "$(<"$output/credentials/sdx86.key")"
} | chroot "$target" chpasswd
systemctl --root="$target" enable serial-getty@ttyS0.service ssh.service
if [[ $profile == debian-stock ]]; then
    python3 "$(dirname -- "$builder")/debian_timeouts.py" "$target" "$profile"
fi

mount -t proc proc "$target/proc"
install -m 0644 "$kernel" "$target/tmp/sdx86-kernel.deb"
chroot "$target" dpkg -i /tmp/sdx86-kernel.deb
rm -- "$target/tmp/sdx86-kernel.deb"
chroot "$target" update-initramfs -u -k "$version"
chroot "$target" lsinitramfs "/boot/initrd.img-$version" > "$output/initramfs-files.txt"
for module in pata_legacy ata_piix sd_mod ext4; do
    grep -E "/${module}\.ko$" "$output/initramfs-files.txt"
done
chroot "$target" dpkg-query -W > "$output/installed-packages.txt"
chroot "$target" apt-get clean
sha256sum "$packages" "$kernel" "$target/boot/vmlinuz-$version" "$target/boot/initrd.img-$version" \
    > "$output/fixture-inputs.txt"
umount -- "$target/proc"

partition="$output/bookworm.ext4"
truncate -s 1536M "$partition"
mke2fs -q -t ext4 -F -b 4096 -m 0 -L SDX86_DEBIAN -U "$uuid" \
    -O '^metadata_csum_seed,^orphan_file' -d "$target" "$partition"
printf 'set root=(hd0,msdos1)\nlinux /boot/vmlinuz-%s root=UUID=%s ro console=ttyS0,115200 loglevel=7 panic=-1\ninitrd /boot/initrd.img-%s\nboot\n' \
    "$version" "$uuid" "$version" > "$output/grub.cfg"
python3 "$builder" "$modules" "$output/bookworm-i386.img" --grub-mkimage "$mkimage" \
    --partition "$partition" --boot-config "$output/grub.cfg"
