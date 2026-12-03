#!/usr/bin/env bash
set -euo pipefail

profile=debian
if [[ ${1:-} == --fast ]]; then
    profile=debian-fast
    shift
fi
if [[ $# != 2 ]]; then
    echo "Usage: $0 [--fast] OFFICIAL_KERNEL_DEB OUTPUT_DIRECTORY" >&2
    exit 2
fi

export LC_ALL=C TZ=UTC SOURCE_DATE_EPOCH=1700000000
export KBUILD_BUILD_USER=sd-x86 KBUILD_BUILD_HOST=builder KBUILD_BUILD_VERSION=1
export KBUILD_BUILD_TIMESTAMP
KBUILD_BUILD_TIMESTAMP=$(date -u -d "@$SOURCE_DATE_EPOCH" '+%a %b %d %T UTC %Y')
cross=${CROSS_COMPILE:-i686-linux-gnu-}
version=6.1.175
archive=linux-$version.tar.xz
fragment=$(realpath "$(dirname -- "$0")/guest-config/debian-kernel.config")
baseline=$(realpath -e -- "$1")
baseline_config=./boot/config-6.1.0-47-686-pae
printf '%s  %s\n' 2645dcbbab250ec2694044e5cb1c3979270f9f20c90494f298311a50986f9750 "$baseline" | sha256sum --check
cache=${DOWNLOAD_CACHE:-$2/downloads}
mkdir -p "$2" "$cache"
cache=$(realpath "$cache")
(
    cd "$cache"
    if [[ ! -f $archive ]]; then
        curl --fail --location --silent --show-error --retry 2 --remove-on-error \
            -O "https://cdn.kernel.org/pub/linux/kernel/v6.x/$archive"
    fi
    sha256sum --check <<'SUMS'
37e984a9e449eb15023b3063c3fd6f64fdd1d83af5bb6a944cd7244f40beca85  linux-6.1.175.tar.xz
SUMS
)

cd "$2"
output=$PWD
mkdir source kernel
tar -xf "$cache/$archive" -C source
source=$output/source/linux-$version
kernel_make=(make -C "$source" O="$output/kernel" ARCH=x86 CROSS_COMPILE="$cross")

if [[ $profile == debian-fast ]]; then
    "${kernel_make[@]}" i386_defconfig
    cp kernel/.config kernel/i386-defconfig.config
    reference=kernel/i386-defconfig.config
    base=$reference
    fragment=${fragment%/*}/debian-fast-kernel.config
else
    # Retain Debian's userspace-facing features and hardening as the starting point.
    dpkg-deb --fsys-tarfile "$baseline" | tar -xOf - "$baseline_config" > kernel/debian-stock.config
    reference=kernel/debian-stock.config
    base=kernel/debian-base.config
    # Kconfig promotes m to y when modules are disabled. Select built-ins explicitly.
    sed -E 's/^(CONFIG_[[:alnum:]_]+)=m$/# \1 is not set/' "$reference" > "$base"
fi
ARCH=x86 "$source/scripts/kconfig/merge_config.sh" -m -O kernel "$base" "$fragment"
"${kernel_make[@]}" olddefconfig

while IFS= read -r setting; do
    case $setting in
        CONFIG_*=*|'# CONFIG_'*' is not set')
            # Kconfig omits disabled options when their dependencies are absent.
            if [[ $setting == '# '* ]]; then
                symbol=${setting#\# }
                symbol=${symbol% is not set}
                if ! grep -q "^$symbol=" kernel/.config; then
                    continue
                fi
            fi
            if ! grep -Fxq "$setting" kernel/.config; then
                printf 'Kernel configuration did not retain %s\n' "$setting" >&2
                exit 1
            fi
            ;;
    esac
done < "$fragment"

"${kernel_make[@]}" -j"${JOBS:-4}" KCFLAGS="-ffile-prefix-map=$output=/sd-x86-debian-kernel" bzImage
"${kernel_make[@]}" -s kernelrelease > kernel.release
cp kernel/arch/x86/boot/bzImage bzImage
cp kernel/.config linux.config
"$source/scripts/diffconfig" "$reference" linux.config > linux-config.delta
cp "$source/COPYING" linux-COPYING.txt
cp "$source/LICENSES/preferred/GPL-2.0" linux-GPL-2.0.txt
cp "$source/LICENSES/exceptions/Linux-syscall-note" linux-syscall-note.txt
{
    "${cross}gcc" --version
    "${cross}ld" --version
    (cd "$cache"; sha256sum "$archive")
    if [[ $profile == debian-fast ]]; then
        sha256sum "$reference" "$fragment"
    else
        sha256sum "$baseline" "$reference"
    fi
    sha256sum bzImage linux.config linux-config.delta kernel.release
} > kernel-provenance.txt
