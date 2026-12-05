#!/usr/bin/env bash
set -euo pipefail
export LC_ALL=C TZ=UTC

kernel=linux-image-6.1.0-47-686-pae-unsigned_6.1.170-3_i386.deb
kernel_sha=2645dcbbab250ec2694044e5cb1c3979270f9f20c90494f298311a50986f9750
lz4_package=lz4_1.9.4-1_amd64.deb
lz4_sha=e80f95e36453ced14839f6c5f128e43ac3471cadf3cf2fd0fa48cc21680f445d
keyring=/usr/share/keyrings/debian-archive-keyring.gpg
package_set=systemd-sysv,udev,kmod,initramfs-tools,cpio,openssh-server,inetutils-telnetd,iproute2,iputils-ping,ca-certificates,gcc,libc6-dev,binutils
packages=bookworm-i386-profiles.tar.gz

verify_input() {
    printf '%s  %s\n' "$1" "$2" | sha256sum --check
}

case $1 in
    bios)
        nasm -f bin -Wall -Werror -I src/SDx86-BIOS/ src/SDx86-BIOS/sd-x86-bios.asm -o /out/sd-x86-bios.bin
        test "$(stat -c %s /out/sd-x86-bios.bin)" = 65536
        nasm -v > /out/provenance.txt
        sha256sum src/SDx86-BIOS/* >> /out/provenance.txt
        ;;
    busybox)
        DOWNLOAD_CACHE=/cache bash tools/build-stage1-fixtures.sh --recipe busybox /tmp/busybox-build
        cp /tmp/busybox-build/{bzImage,linux.config,busybox.config,linux-config.delta} /out/
        cp /tmp/busybox-build/rootfs.cpio.gz /out/initramfs.cpio.gz
        cp /tmp/busybox-build/fixture-provenance.txt /out/provenance.txt
        linux=/tmp/busybox-build/source/linux-6.1.175
        cp "$linux/COPYING" /out/linux-COPYING.txt
        cp "$linux/LICENSES/preferred/GPL-2.0" /out/linux-GPL-2.0.txt
        cp "$linux/LICENSES/exceptions/Linux-syscall-note" /out/linux-syscall-note.txt
        cp /tmp/busybox-build/source/busybox-1.36.1/LICENSE /out/busybox-LICENSE.txt
        python3 tools/build-grub-reference-disk.py /usr/lib/grub/i386-pc /out/disk.img \
            --kernel /out/bzImage --initrd /out/initramfs.cpio.gz --boot-config tools/guest-config/busybox/grub.cfg
        ;;
    debian-inputs|debian-fast-inputs)
        cd /cache
        if [[ ! -e $kernel ]]; then
            pending=$(mktemp)
            curl --fail --location --silent --show-error --retry 2 -o "$pending" \
                https://snapshot.debian.org/file/c1fd18d4ddcec245b848e144068447823378dcb1
            verify_input "$kernel_sha" "$pending"
            install -m 0644 "$pending" "$kernel"
        fi
        verify_input "$kernel_sha" "$kernel"
        if [[ ! -e $packages ]]; then
            debootstrap --arch=i386 --variant=minbase --force-check-gpg --keyring="$keyring" \
                --include="$package_set" --make-tarball="/tmp/$packages" \
                bookworm /tmp/debian-download "$DEBIAN_SNAPSHOT"
            install -m 0644 "/tmp/$packages" "$packages"
            sha256sum "$packages" > "$packages.sha256"
        fi
        sha256sum --check "$packages.sha256"
        if [[ $1 == debian-fast-inputs ]]; then
            if [[ ! -e $lz4_package ]]; then
                pending=$(mktemp)
                curl --fail --location --silent --show-error --retry 2 -o "$pending" \
                    "${DEBIAN_SNAPSHOT}pool/main/l/lz4/$lz4_package"
                verify_input "$lz4_sha" "$pending"
                install -m 0644 "$pending" "$lz4_package"
            fi
            verify_input "$lz4_sha" "$lz4_package"
        fi
        exit 0
        ;;
    debian-kernel|debian-fast-kernel)
        kernel_options=()
        lz4_build=false
        if [[ $1 == debian-fast-kernel ]]; then
            kernel_options+=(--fast)
            if grep -Fxq CONFIG_KERNEL_LZ4=y tools/guest-config/debian-fast-kernel.config; then
                lz4_build=true
                verify_input "$lz4_sha" "/cache/$lz4_package"
                dpkg-deb -x "/cache/$lz4_package" /tmp/sdx86-lz4
                export PATH="/tmp/sdx86-lz4/usr/bin:$PATH"
            fi
        fi
        DOWNLOAD_CACHE=/cache bash tools/build-debian-kernel.sh "${kernel_options[@]}" "/cache/$kernel" /tmp/debian-kernel
        cp /tmp/debian-kernel/{bzImage,linux.config,linux-config.delta,kernel.release,kernel-provenance.txt,linux-*.txt} /out/
        if $lz4_build; then
            (cd /cache; sha256sum "$lz4_package") >> /out/kernel-provenance.txt
            lz4 --version >> /out/kernel-provenance.txt 2>&1
        fi
        exit 0
        ;;
    debian-stock|debian|debian-fast)
        (cd /cache; sha256sum --check "$packages.sha256")
        input="/cache/$kernel"
        if [[ $1 != debian-stock ]]; then
            input=/out
        fi
        DEBIAN_MIRROR=$DEBIAN_SNAPSHOT bash tools/build-debian-disk.sh --recipe "$1" --distribution \
            / "/cache/$packages" "$input" /usr/lib/grub/i386-pc \
            /usr/bin/grub-mkimage /tmp/debian-build
        cp /tmp/debian-build/bookworm-i386.img /out/disk.img
        cp /tmp/debian-build/{fixture-inputs,installed-packages}.txt /out/
        if [[ $1 == debian-stock ]]; then
            cp /tmp/debian-build/initramfs-files.txt /out/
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

# Root-run assembly hands the files back to the owner of the staging directory.
if [[ $(id -u) == 0 && $(stat -c '%u:%g' /out) != "0:$(id -g)" ]]; then
    chown --no-dereference --reference=/out /out/*
fi
