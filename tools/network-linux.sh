#!/usr/bin/env bash
# Provision a dedicated SD-x86 TAP with native Linux networking tools.
set -euo pipefail

usage() {
    cat <<'EOF'
Usage: network-linux.sh setup NAME host-only [--owner UID]
       network-linux.sh setup NAME bridged --uplink INTERFACE --acknowledge-exposure [--owner UID]
       network-linux.sh setup NAME nat --uplink INTERFACE --acknowledge-exposure [--owner UID]
       network-linux.sh status|teardown NAME

NAME is 1–10 lowercase letters or digits, starting with a letter.
Host-only creates a private network namespace. Run the emulator and host clients in it.
Bridged requires a dedicated, active wired interface prepared for the guest LAN.
NAT requires nftables and IPv4 forwarding already enabled by the host operator.
EOF
}

fail() { printf 'SD-x86 network: %s\n' "$*" >&2; exit 1; }
[[ ${1:-} != --help && $# != 0 ]] || { usage; exit 0; }
[[ $# -ge 2 ]] || fail 'Give an action and network name.'
action=$1 name=$2
shift 2
[[ $name =~ ^[a-z][a-z0-9]{0,9}$ ]] || fail 'Invalid network name.'

mode=- uplink=- owner=${SUDO_UID:-0} acknowledge=no
case $action in
    setup)
        [[ $# -ge 1 ]] || fail 'Specify host-only, bridged or nat.'
        mode=$1
        shift
        while (($#)); do
            case $1 in
                --uplink|--owner)
                    [[ $# -ge 2 ]] || fail "$1 requires a value."
                    if [[ $1 == --uplink ]]; then uplink=$2; else owner=$2; fi
                    shift 2 ;;
                --acknowledge-exposure) acknowledge=yes; shift ;;
                *) fail "Unknown option $1." ;;
            esac
        done
        [[ $owner =~ ^(0|[1-9][0-9]{0,9})$ ]] || fail 'Use a numeric TAP owner UID.'
        case $mode in
            host-only) [[ $uplink == - && $acknowledge == no ]] || fail 'Host-only takes no uplink or exposure acknowledgement.' ;;
            bridged)
                [[ $acknowledge == yes ]] || fail 'External exposure requires --acknowledge-exposure.'
                [[ $uplink =~ ^[a-zA-Z0-9][a-zA-Z0-9_.-]{0,14}$ ]] || fail 'Select an explicit wired uplink interface.' ;;
            nat)
                [[ $acknowledge == yes ]] || fail 'External exposure requires --acknowledge-exposure.'
                [[ $uplink =~ ^[a-zA-Z0-9][a-zA-Z0-9_.-]{0,14}$ && $uplink != lo ]] || fail 'Select an explicit NAT uplink interface.' ;;
            *) fail 'Specify host-only, bridged or nat.' ;;
        esac ;;
    status|teardown) [[ $# == 0 ]] || fail "$action takes only a network name." ;;
    *) fail "Unknown action $action." ;;
esac

(( EUID == 0 )) || fail 'Run this command with root privileges.'
command -v ip >/dev/null && command -v flock >/dev/null || fail 'Install iproute2 and flock.'
getent passwd "$owner" >/dev/null || fail 'The TAP owner UID does not exist.'
tap=sx$name
bridge=sb$name
firewall=sn$name
namespace=sdx86-$name
namespace_path=/run/netns/$namespace
state_directory=/run/sdx86-network
state=$state_directory/$name
tag="SD-x86 network $name"

ip_address=192.0.2.1/30
nat_address=192.168.247.1/24
nat_prefix=192.168.247.0/24
link_index() { cat "/sys/class/net/$1/ifindex"; }
namespace_identity() { stat -Lc '%d:%i' "$namespace_path"; }
current_namespace() { stat -Lc '%d:%i' /proc/self/ns/net; }
link_exists() { ip link show dev "$1" >/dev/null 2>&1; }
disable_host_ipv6() {
    local setting="/proc/sys/net/ipv6/conf/$1/disable_ipv6"
    if [[ -e $setting ]]; then printf '1\n' > "$setting"; fi
}

# Refuse to manage a dedicated port already configured for host traffic or another bridge.
check_uplink() {
    [[ -e /sys/class/net/$uplink/device && $(<"/sys/class/net/$uplink/type") == 1 ]] || fail 'The uplink must be a physical Ethernet interface.'
    [[ ! -e /sys/class/net/$uplink/phy80211 && ! -d /sys/class/net/$uplink/wireless ]] || fail 'Use a dedicated wired interface for bridging.'
    [[ ! -e /sys/class/net/$uplink/master ]] || fail 'The uplink already belongs to another link.'
    [[ $(<"/sys/class/net/$uplink/carrier") == 1 ]] || fail 'Connect the dedicated uplink before setup.'
    [[ -z $(ip -o -4 addr show dev "$uplink") && -z $(ip -o -6 addr show dev "$uplink" scope global) ]] || fail 'The dedicated uplink already has a host address.'
    [[ -z $(ip -4 route show table all dev "$uplink") && -z $(ip -6 route show table all dev "$uplink" default) ]] || fail 'The dedicated uplink has host routes.'
}

if [[ $action == setup && ! -e $state && $mode == bridged ]]; then
    check_uplink
fi
check_nat_uplink() {
    command -v nft >/dev/null || fail 'Install nftables for NAT.'
    [[ $uplink != "$tap" ]] && link_exists "$uplink" || fail 'The selected NAT uplink does not exist.'
    [[ $(</proc/sys/net/ipv4/ip_forward) == 1 ]] || fail 'IPv4 forwarding must already be enabled on the routing host.'
    local covering contained
    covering=$(ip -4 route show table all match "$nat_prefix")
    contained=$(ip -4 route show table all root "$nat_prefix")
    [[ -z $(sed '/^default\([[:space:]]\|$\)/d' <<<"$covering") && -z $contained ]] || fail 'The NAT subnet overlaps existing routes.'
    if nft -t list table inet "$firewall" >/dev/null 2>&1; then fail 'A firewall table with that name already exists.'; fi
}
if [[ $action == setup && ! -e $state && $mode == nat ]]; then
    check_nat_uplink
fi
if [[ $action != setup && ! -d $state_directory ]]; then
    printf 'No SD-x86 network named %s.\n' "$name"
    exit 0
fi
umask 077
mkdir -p -m 700 -- "$state_directory"
[[ ! -L $state_directory && $(stat -c '%u:%a' "$state_directory") == 0:700 ]] || fail 'The runtime state directory must be owned by root and private.'
exec {lock}>"$state_directory/lock"
flock -x "$lock"

require_owned_bridge() {
    [[ $(link_index "$tap") == "$saved_identity" && $(link_index "$bridge") == "$saved_bridge" && $(link_index "$uplink") == "$saved_uplink" ]] || fail 'A bridge link no longer matches the recorded identity.'
    [[ $(<"/sys/class/net/$tap/ifalias") == "$tag" && $(<"/sys/class/net/$bridge/ifalias") == "$tag" ]] || fail 'Bridge ownership labels do not match.'
    [[ $(readlink -f "/sys/class/net/$tap/master") == "$(readlink -f "/sys/class/net/$bridge")" && $(readlink -f "/sys/class/net/$uplink/master") == "$(readlink -f "/sys/class/net/$bridge")" ]] || fail 'Bridge membership changed.'
    members=("/sys/class/net/$bridge/brif/"*)
    [[ ${#members[@]} == 2 ]] || fail 'The bridge contains additional interfaces.'
}

show_network() {
    if [[ $mode == host-only ]]; then
        printf 'Namespace: %s\nHost address: %s\nGuest address: 192.0.2.2/30 (no gateway)\n' "$namespace" "$ip_address"
    elif [[ $mode == bridged ]]; then
        printf 'Bridge: %s\nUplink: %s\nGuest addressing: LAN DHCP or approved static address\n' "$bridge" "$uplink"
    else
        printf 'NAT uplink: %s\nHost address: %s\nGuest address: 192.168.247.2/24 (gateway 192.168.247.1)\n' "$uplink" "$nat_address"
    fi
    printf 'Emulator options: --network tap:%s --acknowledge-exposure\n' "$tap"
}

if [[ -e $state ]]; then
    read -r saved_mode saved_uplink_name saved_owner saved_identity saved_bridge saved_uplink saved_namespace < "$state"
    if [[ $action == setup ]]; then
        [[ $mode == "$saved_mode" && $uplink == "$saved_uplink_name" && $owner == "$saved_owner" ]] || fail 'This name has different settings. Tear it down before changing settings.'
    fi
    mode=$saved_mode uplink=$saved_uplink_name
    if [[ $mode == host-only ]]; then
        [[ $(namespace_identity) == "$saved_identity" ]] || fail 'The namespace no longer matches the recorded identity.'
        [[ $(ip netns exec "$namespace" cat "/sys/class/net/$tap/ifalias") == "$tag" ]] || fail 'The TAP ownership label does not match.'
        [[ $(ip -n "$namespace" -o link show | wc -l) == 2 ]] || fail 'The namespace contains additional interfaces.'
        if [[ $action != teardown ]]; then
            [[ $(ip -n "$namespace" -o -4 addr show dev "$tap" | awk '{print $4}') == "$ip_address" ]] || fail 'The TAP address has changed.'
            [[ -z $(ip -n "$namespace" -4 route show table all default) && -z $(ip -n "$namespace" -6 route show table all default) ]] || fail 'The host-only namespace has a default route.'
        fi
    elif [[ $mode == bridged ]]; then
        [[ $(current_namespace) == "$saved_namespace" ]] || fail 'Run in the namespace where the bridge was created.'
        require_owned_bridge
    elif [[ $mode == nat ]]; then
        [[ $(current_namespace) == "$saved_namespace" ]] || fail 'Run in the namespace where NAT was created.'
        [[ $(link_index "$tap") == "$saved_identity" && $(<"/sys/class/net/$tap/ifalias") == "$tag" ]] || fail 'The NAT TAP no longer matches the recorded identity.'
        firewall_metadata=$(nft -t list table inet "$firewall")
        [[ $firewall_metadata == *"comment \"$tag\""* ]] || fail 'The NAT firewall table is not owned by this network.'
        if [[ $action != teardown ]]; then
            [[ $(link_index "$uplink") == "$saved_uplink" ]] || fail 'The NAT uplink no longer matches the recorded identity.'
            [[ $(ip -o -4 addr show dev "$tap" | awk '{print $4}') == "$nat_address" ]] || fail 'The NAT gateway address has changed.'
        fi
    else
        fail 'Unknown mode in network state.'
    fi

    if [[ $action != teardown ]]; then
        show_network
        exit 0
    fi

    if [[ $mode == host-only ]]; then
        [[ -z $(ip netns pids "$namespace") ]] || fail 'Stop all guests and clients in the namespace before teardown.'
        ip netns delete "$namespace"
    elif [[ $mode == bridged ]]; then
        [[ $(<"/sys/class/net/$tap/carrier") == 0 ]] || fail 'Stop the guest before tearing down the bridge.'
        ip link set dev "$uplink" nomaster
        ip link delete dev "$bridge"
        ip tuntap delete dev "$tap" mode tap
    else
        [[ $(<"/sys/class/net/$tap/carrier") == 0 ]] || fail 'Stop the guest before tearing down NAT.'
        ip tuntap delete dev "$tap" mode tap
        nft delete table inet "$firewall"
    fi
    rm -- "$state"
    printf 'Removed SD-x86 network %s.\n' "$name"
    exit 0
fi

if [[ $action != setup ]]; then
    printf 'No SD-x86 network named %s.\n' "$name"
    exit 0
fi

if [[ $mode == host-only ]]; then
    [[ ! -e $namespace_path ]] || fail 'A namespace with that name already exists.'
elif [[ $mode == bridged ]]; then
    check_uplink
    if link_exists "$tap" || link_exists "$bridge"; then fail 'A link with the selected name already exists.'; fi
else
    check_nat_uplink
    if link_exists "$tap"; then fail 'A link with the selected name already exists.'; fi
fi

created_namespace=no created_tap=no created_bridge=no created_firewall=no joined_uplink=no
rollback() {
    local result=$?
    if ((result == 0)); then return; fi
    set +e
    if [[ $joined_uplink == yes ]]; then ip link set dev "$uplink" nomaster; fi
    if [[ $created_bridge == yes ]]; then ip link delete dev "$bridge"; fi
    if [[ $created_tap == yes ]]; then ip tuntap delete dev "$tap" mode tap; fi
    if [[ $created_firewall == yes ]]; then nft delete table inet "$firewall"; fi
    if [[ $created_namespace == yes ]]; then ip netns delete "$namespace"; fi
    rm -f -- "$state.new"
}
trap rollback EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

if [[ $mode == host-only ]]; then
    ip netns add "$namespace"
    created_namespace=yes
    ip netns exec "$namespace" ip tuntap add dev "$tap" mode tap user "$owner"
    ip -n "$namespace" link set dev "$tap" alias "$tag"
    ip -n "$namespace" address add "$ip_address" dev "$tap"
    ip -n "$namespace" link set dev lo up
    ip -n "$namespace" link set dev "$tap" up
    printf '%s %s %s %s - - -\n' "$mode" "$uplink" "$owner" "$(namespace_identity)" > "$state.new"
elif [[ $mode == bridged ]]; then
    ip tuntap add dev "$tap" mode tap user "$owner"
    created_tap=yes
    ip link set dev "$tap" alias "$tag"
    ip link add name "$bridge" type bridge
    created_bridge=yes
    ip link set dev "$bridge" alias "$tag"
    disable_host_ipv6 "$bridge"
    disable_host_ipv6 "$tap"
    ip link set dev "$tap" master "$bridge"
    ip link set dev "$bridge" up
    ip link set dev "$tap" up
    ip link set dev "$uplink" master "$bridge"
    joined_uplink=yes
    printf '%s %s %s %s %s %s %s\n' "$mode" "$uplink" "$owner" "$(link_index "$tap")" "$(link_index "$bridge")" "$(link_index "$uplink")" "$(current_namespace)" > "$state.new"
else
    ip tuntap add dev "$tap" mode tap user "$owner"
    created_tap=yes
    ip link set dev "$tap" alias "$tag"
    disable_host_ipv6 "$tap"
    nft -f - <<EOF
create table inet $firewall { comment "$tag"; }
add chain inet $firewall forward { type filter hook forward priority filter; policy accept; }
add rule inet $firewall forward iifname "$tap" oifname "$uplink" ip saddr $nat_prefix ct state { new, established, related } accept
add rule inet $firewall forward iifname "$uplink" oifname "$tap" ip daddr $nat_prefix ct state { established, related } accept
add rule inet $firewall forward iifname "$tap" drop
add rule inet $firewall forward oifname "$tap" drop
add chain inet $firewall outbound { type nat hook postrouting priority srcnat; policy accept; }
add rule inet $firewall outbound iifname "$tap" oifname "$uplink" ip saddr $nat_prefix masquerade
EOF
    created_firewall=yes
    ip address add "$nat_address" dev "$tap"
    ip link set dev "$tap" up
    printf '%s %s %s %s - %s %s\n' "$mode" "$uplink" "$owner" "$(link_index "$tap")" "$(link_index "$uplink")" "$(current_namespace)" > "$state.new"
fi
mv -T -- "$state.new" "$state"
trap - EXIT INT TERM
show_network
