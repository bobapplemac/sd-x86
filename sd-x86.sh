#!/usr/bin/env bash
set -euo pipefail

usage() {
    cat <<'EOF'
Usage:
  ./sd-x86.sh create NAME --profile PROFILE [--memory MIB] [--clock MODE]
  ./sd-x86.sh inspect NAME
  ./sd-x86.sh migrate NAME
  ./sd-x86.sh start NAME [--memory MIB] [--clock MODE] [--steps N]
      [--network none|disconnected|tap:INTERFACE] [--acknowledge-exposure]

Image recipes: busybox, debian-stock, debian, debian-fast.
New machines are offline with 256 MiB and a real-time clock.
Start uses machine.conf. Prepare TAP links separately with tools/network-linux.sh.
EOF
}

fail() { printf 'SD-x86: %s\n' "$*" >&2; exit 1; }

if (($# == 0)) || [[ $1 == --help ]]; then usage; exit 0; fi
(($# >= 2)) || fail 'Give a command and machine name. See --help.'
action=$1 name=$2
shift 2
case $action in create|inspect|migrate|start) ;; *) fail 'Use create, inspect, migrate, or start.' ;; esac
[[ $name =~ ^[a-z][a-z0-9-]{0,31}$ ]] || fail 'Use a machine name of 1–32 lowercase letters, digits or hyphens, starting with a letter.'
case $name in con|prn|aux|nul|com[1-9]|lpt[1-9]) fail 'Choose a name that is usable on both Windows and Linux.' ;; esac

profile=''
options=()
while (($#)); do
    option=$1
    shift
    case $action:$option in
        start:--acknowledge-exposure) options+=("$option"); continue ;;
        create:--profile|create:--memory|create:--clock|start:--memory|start:--clock|start:--network|start:--steps) ;;
        *) fail "$option is not an option for $action." ;;
    esac
    (($#)) && [[ -n $1 && $1 != --* ]] || fail "$option requires a value."
    if [[ $option == --profile ]]; then profile=$1; else options+=("$option" "$1"); fi
    shift
done

root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)
machines=$root/machines
machine=$machines/$name
config=$machine/machine.conf
bios=$root/artifacts/bios/sd-x86-bios.bin
[[ ! -L $machines && ! -L $machine && ! -L $config ]] || fail 'Use a regular machine path without a symbolic link.'
emulator=$root/sd-x86
[[ -x $emulator ]] || emulator=$root/artifacts/linux-x64/sd-x86
[[ -f $emulator && -x $emulator ]] || fail 'Missing executable. Extract the Linux host archive or publish the Linux executable.'

case $action in
    create)
        case $profile in busybox|debian-stock|debian|debian-fast) ;; *) fail 'Choose an image recipe with --profile.' ;; esac
        exec "$emulator" --create-machine "$machine" --bios "$bios" --disk "$root/artifacts/$profile/disk.img" "${options[@]}" ;;
    inspect) exec "$emulator" --inspect-config "$config" ;;
    migrate) exec "$emulator" --migrate-config "$config" --bios "$bios" ;;
    start) exec "$emulator" --config "$config" "${options[@]}" ;;
esac
