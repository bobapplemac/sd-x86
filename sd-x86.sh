#!/usr/bin/env bash
set -euo pipefail

usage() {
    cat <<'EOF'
Usage:
  ./sd-x86.sh create NAME --profile PROFILE [--memory MIB] [--clock realtime|deterministic]
  ./sd-x86.sh inspect NAME
  ./sd-x86.sh start NAME [--memory MIB] [--clock realtime|deterministic]
      [--network none|disconnected|host-only|bridged|nat] [--link NAME] [--acknowledge-exposure]

Profiles: busybox, debian-stock, debian, debian-fast.
New machines default to 256 MiB and real time. Starts default to offline.
Network links are prepared separately with tools/network-linux.sh.
EOF
}

fail() { printf 'SD-x86: %s\n' "$*" >&2; exit 1; }

if (($# == 0)) || [[ $1 == --help ]]; then usage; exit 0; fi
(($# >= 2)) || fail 'Give a command and machine name. See --help.'
action=$1 name=$2
shift 2
case $action in create|inspect|start) ;; *) fail 'Use create, inspect, or start.' ;; esac
[[ $name =~ ^[a-z][a-z0-9-]{0,31}$ ]] || fail 'Use a machine name of 1–32 lowercase letters, digits or hyphens, starting with a letter.'
case $name in con|prn|aux|nul|com[1-9]|lpt[1-9]) fail 'Choose a name that is usable on both Windows and Linux.' ;; esac

profile='' memory='' clock='' link='' network=none acknowledge=no
while (($#)); do
    option=$1
    shift
    case $action:$option in
        create:--profile|create:--memory|create:--clock|start:--memory|start:--clock|start:--network|start:--link)
            (($#)) && [[ -n $1 && $1 != --* ]] || fail "$option requires a value."
            case $option in
                --profile) profile=$1 ;; --memory) memory=$1 ;; --clock) clock=$1 ;;
                --network) network=$1 ;; --link) link=$1 ;;
            esac
            shift ;;
        start:--acknowledge-exposure) acknowledge=yes ;;
        *) fail "$option is not an option for $action." ;;
    esac
done

check_profile() {
    case $1 in busybox|debian-stock|debian|debian-fast) ;; *) fail 'Choose busybox, debian-stock, debian, or debian-fast.' ;; esac
}
check_memory() {
    [[ $1 =~ ^[1-9][0-9]{0,3}$ ]] && ((10#$1 <= 2047)) || fail 'Memory must be a whole number from 1 to 2047 MiB.'
}
check_clock() {
    case $1 in realtime|deterministic) ;; *) fail 'Choose realtime or deterministic.' ;; esac
}

if [[ -n $memory ]]; then check_memory "$memory"; fi
if [[ -n $clock ]]; then check_clock "$clock"; fi
case $network in
    none|disconnected) [[ -z $link && $acknowledge == no ]] || fail 'A link and exposure acknowledgement apply only to attached networking.' ;;
    host-only|bridged|nat)
        [[ $link =~ ^[a-z][a-z0-9]{0,9}$ ]] || fail 'Give the prepared Phase 5 network name with --link.'
        if [[ $network == bridged || $network == nat ]]; then
            [[ $acknowledge == yes ]] || fail 'External exposure requires --acknowledge-exposure.'
        fi ;;
    *) fail 'Choose none, disconnected, host-only, bridged, or nat.' ;;
esac

root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)
machines=$root/machines
machine=$machines/$name
config=$machine/machine.conf
disk=$machine/disk.img
mac=$machine/machine.mac
[[ ! -L $machines && ! -L $machine ]] || fail 'Use a regular machine directory, without a symbolic link.'

if [[ $action == create ]]; then
    check_profile "$profile"
    template=$root/artifacts/$profile/disk.img
    [[ -f $template ]] || fail "Missing profile disk: $template. Extract the profile archive into artifacts/$profile/."
    umask 077
    mkdir -p -- "$machines"
    mkdir -- "$machine" 2>/dev/null || fail "Cannot create $machine. Choose a new name or check directory permissions."
    # The directory is reserved. Publish the configuration only after the disk copy succeeds.
    trap 'rm -f -- "$disk" "$config.new"; rmdir -- "$machine" 2>/dev/null || true' EXIT
    trap 'exit 130' INT
    trap 'exit 143' TERM
    cp -- "$template" "$disk"
    chmod u+rw -- "$disk"
    printf 'profile=%s\nmemory=%s\nclock=%s\n' "$profile" "${memory:-256}" "${clock:-realtime}" > "$config.new"
    mv -- "$config.new" "$config"
    trap - EXIT INT TERM
    printf 'Created %s\n' "$machine"
    exit 0
fi

[[ -f $config && ! -L $config && -f $disk && ! -L $disk ]] || fail "Incomplete or missing machine: $machine. Use create with a new name."
[[ ! -L $mac ]] || fail 'The machine MAC file must be an ordinary file.'
mapfile -t settings < "$config"
if ((${#settings[@]} != 3)) || [[ ${settings[0]} != profile=* || ${settings[1]} != memory=* || ${settings[2]} != clock=* ]]; then
    fail "Expected profile, memory and clock lines in $config."
fi
saved_profile=${settings[0]#profile=}; saved_profile=${saved_profile%$'\r'}
saved_memory=${settings[1]#memory=}; saved_memory=${saved_memory%$'\r'}
saved_clock=${settings[2]#clock=}; saved_clock=${saved_clock%$'\r'}
check_profile "$saved_profile"; check_memory "$saved_memory"; check_clock "$saved_clock"

if [[ $action == inspect ]]; then
    printf 'Machine: %s\nProfile: %s\nMemory: %s MiB\nClock: %s\nDisk: %s\n' "$name" "$saved_profile" "$saved_memory" "$saved_clock" "$disk"
    if [[ -f $mac ]]; then printf 'MAC: %s\n' "$(<"$mac")"; else printf 'MAC: assigned on the first real-time start with a NIC\n'; fi
    exit 0
fi

memory=${memory:-$saved_memory} clock=${clock:-$saved_clock}
if [[ $saved_profile == debian-fast && ( $network == bridged || $network == nat ) ]]; then
    printf 'SD-x86: debian-fast has reduced hardening and is intended for offline or isolated trusted-lab use.\n' >&2
fi
backend=$network
if [[ -n $link ]]; then
    tap=sx$link
    alias_file=/sys/class/net/$tap/ifalias
    [[ -r $alias_file && $(<"$alias_file") == "SD-x86 network $link" ]] || fail 'The prepared TAP is unavailable here. See Networking.md for setup and namespace commands.'
    command -v ip >/dev/null || fail 'Install iproute2 for an attached network.'
    if [[ $network == host-only ]]; then
        # An ordinary user inside the namespace may be unable to read /run/netns.
        [[ $(ip -o link show | wc -l) == 2 ]] && ip link show dev lo >/dev/null || fail 'Use the isolated host-only namespace for this link.'
        [[ $(ip -o -4 addr show dev "$tap" | awk '{print $4}') == 192.0.2.1/30 ]] || fail 'The TAP does not have the expected host-only address.'
        [[ -z $(ip -4 route show table all default) && -z $(ip -6 route show table all default) ]] || fail 'The host-only namespace has a default route.'
    elif [[ $network == bridged ]]; then
        [[ $(basename -- "$(readlink -f "/sys/class/net/$tap/master")") == "sb$link" ]] || fail 'The TAP is not attached to the selected bridge.'
    else
        [[ ! -e /sys/class/net/$tap/master && $(ip -o -4 addr show dev "$tap" | awk '{print $4}') == 192.168.247.1/24 ]] || fail 'The TAP does not have the expected NAT gateway.'
    fi
    backend=tap:$tap
fi

emulator=$root/sd-x86
[[ -x $emulator ]] || emulator=$root/artifacts/linux-x64/sd-x86
[[ -f $emulator && -x $emulator ]] || fail 'Missing executable. Extract the Linux host archive or publish the Linux executable.'
bios=$root/artifacts/bios/sd-x86-bios.bin
[[ -f $bios ]] || fail 'Missing BIOS. Extract the BIOS archive into artifacts/bios/.'
args=(--bios "$bios" --disk "$disk" --memory "${memory}M" --clock "$clock" --network "$backend")
if [[ $network != none ]]; then
    [[ $clock != deterministic || -f $mac ]] || fail 'Start with a NIC in real time once to assign this machine its MAC.'
    args+=(--mac-file "$mac")
fi
printf 'Starting %s (%s, %s). After guest shutdown, use Ctrl+] to leave the host console.\n' "$name" "$clock" "$network"
exec "$emulator" "${args[@]}"
