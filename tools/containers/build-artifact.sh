#!/usr/bin/env bash
set -euo pipefail
export LC_ALL=C TZ=UTC

kernel=linux-image-6.1.0-47-686-pae-unsigned_6.1.170-3_i386.deb
kernel_sha=2645dcbbab250ec2694044e5cb1c3979270f9f20c90494f298311a50986f9750
keyring=/usr/share/keyrings/debian-archive-keyring.gpg
package_set=systemd-sysv,udev,kmod,initramfs-tools,cpio,openssh-server,iproute2,iputils-ping,ca-certificates,gcc,libc6-dev,binutils

verify_kernel() {
    printf '%s  %s\n' "$kernel_sha" "$1" | sha256sum --check
}

case $1 in
    bios)
        nasm -f bin -Wall -Werror -I src/SDx86-BIOS/ src/SDx86-BIOS/sd-x86-bios.asm -o /out/sd-x86-bios.bin
        test "$(stat -c %s /out/sd-x86-bios.bin)" = 65536
        nasm -v > /out/provenance.txt
        sha256sum src/SDx86-BIOS/* >> /out/provenance.txt
        ;;
    busybox)
        DOWNLOAD_CACHE=/cache bash tools/build-stage1-fixtures.sh /tmp/busybox-build
        cp /tmp/busybox-build/{bzImage,linux.config,busybox.config,linux-config.delta} /out/
        cp /tmp/busybox-build/rootfs.cpio.gz /out/initramfs.cpio.gz
        cp /tmp/busybox-build/fixture-provenance.txt /out/provenance.txt
        linux=/tmp/busybox-build/source/linux-6.1.175
        cp "$linux/COPYING" /out/linux-COPYING.txt
        cp "$linux/LICENSES/preferred/GPL-2.0" /out/linux-GPL-2.0.txt
        cp "$linux/LICENSES/exceptions/Linux-syscall-note" /out/linux-syscall-note.txt
        cp /tmp/busybox-build/source/busybox-1.36.1/LICENSE /out/busybox-LICENSE.txt
        ;;
    debian-inputs)
        cd /cache
        if [[ ! -e $kernel ]]; then
            pending=$(mktemp)
            curl --fail --location --silent --show-error --retry 2 -o "$pending" \
                https://snapshot.debian.org/file/c1fd18d4ddcec245b848e144068447823378dcb1
            verify_kernel "$pending"
            install -m 0644 "$pending" "$kernel"
        fi
        verify_kernel "$kernel"
        if [[ ! -e bookworm-i386.tar.gz ]]; then
            debootstrap --arch=i386 --variant=minbase --force-check-gpg --keyring="$keyring" \
                --include="$package_set" --make-tarball=/tmp/bookworm-i386.tar.gz \
                bookworm /tmp/debian-download "$DEBIAN_SNAPSHOT"
            install -m 0644 /tmp/bookworm-i386.tar.gz bookworm-i386.tar.gz
            sha256sum bookworm-i386.tar.gz > bookworm-i386.tar.gz.sha256
        fi
        sha256sum --check bookworm-i386.tar.gz.sha256
        exit 0
        ;;
    debian-stock)
        (cd /cache; verify_kernel "$kernel"; sha256sum --check bookworm-i386.tar.gz.sha256)
        DEBIAN_MIRROR=$DEBIAN_SNAPSHOT bash tools/build-debian-disk.sh --profile debian-stock \
            / /cache/bookworm-i386.tar.gz "/cache/$kernel" /usr/lib/grub/i386-pc \
            /usr/bin/grub-mkimage /tmp/debian-build
        cp /tmp/debian-build/bookworm-i386.img /out/disk.img
        cp /tmp/debian-build/{fixture-inputs,installed-packages,initramfs-files}.txt /out/
        install -d -m 0700 /out/credentials
        install -m 0600 /tmp/debian-build/credentials/*.key /out/credentials/
        if [[ -n ${HOST_UID:-} ]]; then
            chown -R "$HOST_UID:$HOST_GID" /out/credentials
        fi
        printf 'Debian archive snapshot %s\n' "$DEBIAN_SNAPSHOT" > /out/provenance.txt
        grub-mkimage --version >> /out/provenance.txt
        ;;
    *)
        echo "Unknown build artifact: $1" >&2
        exit 2
        ;;
esac

dpkg-query -W >> /out/provenance.txt
