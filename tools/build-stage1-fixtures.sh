#!/usr/bin/env bash
# Build unmodified Linux and BusyBox sources for the SD-X86 Stage 1 serial fixture.
set -euo pipefail

if [[ $# != 1 ]]; then
    echo "Usage: $0 OUTPUT_DIRECTORY" >&2
    exit 2
fi

export LC_ALL=C TZ=UTC
export SOURCE_DATE_EPOCH=1700000000
export KBUILD_BUILD_TIMESTAMP
KBUILD_BUILD_TIMESTAMP=$(date -u -d "@$SOURCE_DATE_EPOCH" '+%a %b %d %T UTC %Y')
export KBUILD_BUILD_USER=sd-x86 KBUILD_BUILD_HOST=fixture KBUILD_BUILD_VERSION=1 KCONFIG_NOTIMESTAMP=1
cross=${CROSS_COMPILE:-i686-linux-gnu-}
jobs=${JOBS:-4}
kernel_version=6.1.175
busybox_version=1.36.1
kernel_archive=linux-$kernel_version.tar.xz
busybox_archive=busybox-$busybox_version.tar.bz2

download_cache=${DOWNLOAD_CACHE:-$1/downloads}
mkdir -p "$1" "$download_cache"
download_cache=$(realpath "$download_cache")
mkdir "$1"/{source,kernel,busybox}
cd "$1"
output=$PWD
(
    cd "$download_cache"
    if [[ ! -f $kernel_archive ]]; then
        curl --fail --location --silent --show-error --retry 2 --remove-on-error \
            -O "https://cdn.kernel.org/pub/linux/kernel/v6.x/$kernel_archive"
    fi
    if [[ ! -f $busybox_archive ]]; then
        curl --fail --location --silent --show-error --retry 2 --remove-on-error \
            -O "https://busybox.net/downloads/$busybox_archive"
    fi
    sha256sum --check <<'SUMS'
37e984a9e449eb15023b3063c3fd6f64fdd1d83af5bb6a944cd7244f40beca85  linux-6.1.175.tar.xz
b8cc24c9574d809e7279c3be349795c5d5ceb6fdf19ca709f80cde50e47de314  busybox-1.36.1.tar.bz2
SUMS
)

# Always extract verified files so an earlier edited tree cannot enter a fixture build.
tar -xf "$download_cache/$kernel_archive" -C source
tar -xf "$download_cache/$busybox_archive" -C source
kernel=$output/source/linux-$kernel_version
busybox=$output/source/busybox-$busybox_version
config=$kernel/scripts/config
kernel_make=(make -C "$kernel" O="$output/kernel" ARCH=x86 CROSS_COMPILE="$cross")
busybox_make=(make -C "$busybox" O="$output/busybox" ARCH=i386 CROSS_COMPILE="$cross")

"${kernel_make[@]}" i386_defconfig
cp kernel/.config kernel/i386_defconfig.expanded
"$config" --file kernel/.config \
    -e M686 -e BLK_DEV_INITRD -e RD_GZIP -e DEVTMPFS -e TMPFS \
    -e SERIAL_8250 -e SERIAL_8250_CONSOLE -e PROC_FS -e SYSFS \
    -d LOCALVERSION_AUTO -d PCI -d PCI_MSI -d SMP -d X86_UP_APIC -d X86_UP_IOAPIC \
    -d X86_MCE -d ACPI -d RANDOMIZE_BASE -d DEBUG_INFO \
    -d STACK_VALIDATION -d UNWINDER_ORC -e UNWINDER_FRAME_POINTER
"${kernel_make[@]}" olddefconfig
for symbol in X86_32 M686 BLK_DEV_INITRD RD_GZIP DEVTMPFS TMPFS SERIAL_8250 SERIAL_8250_CONSOLE PROC_FS SYSFS; do
    grep -qx "CONFIG_$symbol=y" kernel/.config
done
for symbol in PCI PCI_MSI SMP X86_LOCAL_APIC X86_IO_APIC X86_MCE ACPI RANDOMIZE_BASE; do
    if grep -qx "CONFIG_$symbol=y" kernel/.config; then
        echo "Unexpected enabled kernel option CONFIG_$symbol" >&2
        exit 1
    fi
done

"${busybox_make[@]}" allnoconfig </dev/null
"$config" --file busybox/.config -e STATIC -e ASH -e SH_IS_ASH -e ASH_JOB_CONTROL \
    -e MOUNT -e CAT -e LS -e MKDIR -e SLEEP -e UNAME -e ID -e PS -e SETSID -e CTTYHACK
"${busybox_make[@]}" oldconfig </dev/null
for symbol in STATIC ASH SH_IS_ASH MOUNT CAT LS MKDIR SLEEP UNAME ID PS SETSID CTTYHACK; do
    grep -qx "CONFIG_$symbol=y" busybox/.config
done

prefix_map="-ffile-prefix-map=$output=/sd-x86-fixture"
"${kernel_make[@]}" -j"$jobs" KCFLAGS="$prefix_map" bzImage
"${busybox_make[@]}" -j"$jobs" EXTRA_CFLAGS="$prefix_map -march=i686 -mno-mmx -mno-sse -mno-sse2"
"${cross}readelf" -h busybox/busybox | grep -q 'ELF32'
if "${cross}readelf" -l busybox/busybox | grep -q 'INTERP'; then
    echo "BusyBox is dynamically linked." >&2
    exit 1
fi

cat > init <<'INIT'
#!/bin/sh
mount -t proc proc /proc
mount -t sysfs sysfs /sys
mount -t devtmpfs devtmpfs /dev
exec setsid cttyhack /bin/sh
INIT

cat > initramfs.list <<'MANIFEST'
dir /bin 0755 0 0
dir /dev 0755 0 0
dir /proc 0755 0 0
dir /sys 0755 0 0
dir /tmp 01777 0 0
nod /dev/console 0600 0 0 c 5 1
nod /dev/null 0666 0 0 c 1 3
file /bin/busybox busybox/busybox 0755 0 0
file /init init 0755 0 0
MANIFEST
for applet in sh mount cat ls mkdir sleep uname id ps setsid cttyhack; do
    printf 'slink /bin/%s busybox 0777 0 0\n' "$applet" >> initramfs.list
done

touch -d "@$SOURCE_DATE_EPOCH" init busybox/busybox
kernel/usr/gen_init_cpio -t "$SOURCE_DATE_EPOCH" initramfs.list | gzip -n -9 > rootfs.cpio.gz
cp kernel/arch/x86/boot/bzImage bzImage
cp kernel/.config linux.config
cp busybox/.config busybox.config
"$kernel/scripts/diffconfig" kernel/i386_defconfig.expanded linux.config > linux-config.delta
{
    uname -smr
    "${cross}gcc" --version
    "${cross}ld" --version
    make --version
    flex --version
    bison --version
    (cd "$download_cache"; sha256sum "$kernel_archive" "$busybox_archive")
    sha256sum bzImage rootfs.cpio.gz linux.config busybox.config
} > fixture-provenance.txt
cat fixture-provenance.txt
