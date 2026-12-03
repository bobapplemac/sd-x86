# SD-x86 networking and remote access

The emulator defaults to `--network none`. The guest has no NIC and the host needs no TAP driver, network setup, elevation, WSL or Docker. `--network disconnected` installs the ISA NE2000 at port `0x300`, IRQ 5, without connecting it to a host backend. Both modes work with all four [official guest profiles](GuestProfiles.md).

## Choose a network mode

| Mode | Linux host | Windows host | Guest addressing |
|---|---|---|---|
| `none` | No TAP | No TAP | None |
| `disconnected` | No TAP | No TAP | None required |
| Host-only | TAP in a private Linux network namespace | Dedicated TAP-Windows6 with a static host address | `192.0.2.2/30` with no default gateway |
| Bridged | TAP and a selected wired physical interface on a dedicated Linux bridge | TAP-Windows6 and a selected wired physical interface on Windows Network Bridge | Address assigned by the lab LAN, or its DHCP server for Debian |
| NAT | IPv4 forwarding and a TAP with an SD-x86-owned nftables table | TAP-Windows6 and a native WinNAT instance where available | `192.168.247.2/24` with gateway `192.168.247.1` |

The host scripts provision and inspect the links. The emulator attaches to the prepared link with `--network tap:INTERFACE` or `--network tap-windows:GUID`. These low-level options also accept manually prepared adapters. The operator is responsible for the isolation and exposure of manually configured links. This table lists available configuration paths. Check the [Phase 5 validation requirements](ValidationStrategy.md#phase-5-networking) before interpreting it as platform qualification.

Bridging and NAT setup require `--acknowledge-exposure` on Linux or `-AcknowledgeExposure` on Windows before any host configuration change. The public `root` / `turtel` login is for education. Telnet sends the password and session contents in cleartext. Change the password with `passwd` at the serial console before exposing a writable machine to a wider lab network. BusyBox saves changes in RAM, so a password change lasts for that boot. Keep `debian-fast` offline or on an isolated, trusted lab network. Its reduced kernel hardening lowers protection against guest compromise. [Debian-fast configuration and trade-offs](GuestProfiles.md#performance-first-debian-lab-profile)

## Machine MAC addresses and SSH host keys

Use `--mac 02:00:00:00:00:01` for an explicit locally administered unicast address. Assign a distinct MAC to each machine sharing an Ethernet segment. For a persistent generated address, choose a separate `--mac-file` path beside each writable disk, such as `machines/lab1.mac`. The first real-time launch creates the file if it is missing. Later launches in both clock modes read the same file. Keep the file with the machine when moving it. Start independent machines from pristine disks and separate MAC files.

Without either option the NIC retains the historical address `02:53:44:58:38:36` used by deterministic fixtures. An explicit address or saved MAC file also works in deterministic mode. Use real time for a Debian disk's first network-enabled boot to generate its unique Ed25519 host key. The guest stores the key on the disk and reuses it after restart. [Guest login and network services](GuestProfiles.md#login-and-networking)

## Linux host-only

The Bash tool uses native `iproute2`, `flock`, and `/dev/net/tun`. Setup and teardown require root. Run the guest and network clients inside the named namespace, which contains only loopback and the dedicated TAP. Choose a short name that starts with a lowercase letter and has at most ten letters or digits.

```sh
sudo bash tools/network-linux.sh setup lab1 host-only
sudo bash tools/network-linux.sh status lab1
sudo ip netns exec sdx86-lab1 runuser -u "$(id -un)" -- \
  artifacts/linux-x64/sd-x86 --bios artifacts/bios/sd-x86-bios.bin \
  --disk machines/lab1.img --network tap:sxlab1 --mac-file machines/lab1.mac --clock realtime
```

In the guest serial console, bring up Ethernet and assign its address. Run the clients in a second host terminal.

```sh
# Guest
ip link set eth0 up
ip addr add 192.0.2.2/30 dev eth0

# Linux host
sudo ip netns exec sdx86-lab1 ping -c 3 192.0.2.2
sudo ip netns exec sdx86-lab1 telnet 192.0.2.2
sudo ip netns exec sdx86-lab1 runuser -u "$(id -un)" -- ssh root@192.0.2.2
```

Serial and Telnet work on all profiles. The SSH command applies to Debian. Halt the guest and close the clients before `sudo bash tools/network-linux.sh teardown lab1`. [Linux TUN/TAP documentation](https://docs.kernel.org/networking/tuntap.html)

## Windows host-only

Install TAP-Windows6 separately and reserve a TAP for SD-x86. Select its GUID after inspecting `Get-NetAdapter`. On that dedicated adapter, disable IPv4 DHCP and IP forwarding before setup. If it already has exactly `192.0.2.1/30`, the tool uses that address and leaves it in place at teardown. Otherwise it adds the address to the active configuration and records ownership. The tool checks Windows Bridge membership and Internet Connection Sharing before setup. The membership check expects the English `netsh` output. Keep the dedicated TAP out of third-party bridges, sharing tools and VPNs.

```powershell
Get-NetAdapter | Format-Table Name, InterfaceDescription, InterfaceGuid
$tap = [guid]'<dedicated TAP GUID>'
# Elevated PowerShell for setup and inspection
./tools/network-windows.ps1 setup lab1 -Mode host-only -TapGuid $tap
./tools/network-windows.ps1 status lab1
# Ordinary PowerShell for the guest
./artifacts/win-x64/sd-x86.exe --bios artifacts/bios/sd-x86-bios.bin `
  --disk machines/lab1.img --network "tap-windows:$tap" --mac-file machines/lab1.mac --clock realtime
```

Use the same guest-side `ip` commands as on Linux. Run `ping -S 192.0.2.1 192.0.2.2`, a Telnet client, or `ssh root@192.0.2.2` from the Windows host. After shutting down the guest, run `./tools/network-windows.ps1 teardown lab1` in elevated PowerShell. Review existing firewall policy if host-to-guest traffic works and traffic initiated by the guest does not. [Windows TAP qualification notes](DebianFixture.md#native-windows-tap)

## Bridging to a wired lab LAN

Use a spare wired adapter dedicated to the guest LAN. Keep its host addresses, default route and sharing disabled. Keep the dedicated ports and bridge outside any automatic host network configuration. Bridging can interrupt connectivity on an adapter used for host traffic. Wi-Fi adapters can reject frames with guest source MAC addresses, so the setup tools require wired Ethernet. Choose the physical interface or GUID explicitly and leave existing bridges under their current owner.

```sh
# Linux. Prepare the dedicated experiment interface with carrier before setup.
sudo bash tools/network-linux.sh setup lan1 bridged --uplink LAB_ETHERNET --acknowledge-exposure
sudo bash tools/network-linux.sh status lan1
```

```powershell
# Windows. Unplug the spare lab cable before setup, then connect it after setup succeeds.
./tools/network-windows.ps1 setup lan1 -Mode bridged -TapGuid $tap -UplinkGuid $wired -AcknowledgeExposure
./tools/network-windows.ps1 status lan1
```

Use the TAP argument printed by the script. The Windows tool requires a single managed bridge and checks that its virtual adapter has IPv4 and IPv6 host bindings disabled. Leave the cable unplugged if those checks fail. On teardown, halt the guest first and unplug the Windows lab cable again. Run the corresponding `teardown lan1` command. [Windows Network Bridge commands](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/netsh-bridge)

## NAT and guest addressing

Linux NAT requires `nftables` and IPv4 forwarding already enabled in the routing environment. The script leaves the forwarding setting and existing firewall policy in place. Its separate ruleset translates IPv4 from the TAP through the selected uplink and permits return traffic for those flows. Windows uses WinNAT if the native provider is available and WinNAT and Host Networking Service have no existing NAT or ICS network. The tool leaves existing instances, ICS, other adapters and host firewall policy alone. The provisioned NAT modes use static guest addressing and add no port forwards.

```sh
sudo bash tools/network-linux.sh setup nat1 nat --uplink LAB_UPLINK --acknowledge-exposure
```

```powershell
./tools/network-windows.ps1 setup nat1 -Mode nat -TapGuid $natTap -AcknowledgeExposure
```

Use the TAP argument and addressing printed at setup. In a default NAT setup, run `ip link set eth0 up`, `ip addr add 192.168.247.2/24 dev eth0`, then `ip route add default via 192.168.247.1`. Windows NAT can reuse a dedicated TAP already configured at `192.0.2.1/30`. In that case use `192.0.2.2/30` and gateway `192.0.2.1`. Test a permitted IPv4 address first, then configure an approved DNS server if name resolution is needed. To use a static address on a bridged LAN, substitute the LAN's approved address, prefix and gateway. [nftables NAT](https://wiki.nftables.org/wiki-nftables/index.php/Performing_Network_Address_Translation_%28NAT%29) · [WinNAT documentation](https://learn.microsoft.com/en-us/windows-server/virtualization/hyper-v/setup-nat-network)

The accepted BusyBox image has no DHCP client. Use static addressing. Debian includes `systemd-networkd`. For an opt-in DHCP trial on a bridged lab LAN with a DHCP server, make a session-only configuration in the guest and start the service explicitly from serial. Offline boot retains the accepted configuration without a DHCP wait.

```sh
mkdir -p /run/systemd/network
cat >/run/systemd/network/10-sdx86-lab.network <<'EOF'
[Match]
Name=eth0
[Network]
DHCP=ipv4
LinkLocalAddressing=no
[DHCPv4]
UseDNS=no
EOF
systemctl start systemd-networkd
networkctl status eth0
```

Review the lease and routes before testing network services. This setting is in `/run` and disappears on cold restart. Default NAT setup has no DHCP server. [Debian systemd network configuration](https://manpages.debian.org/bookworm/systemd/systemd.network.5.en.html)

## Troubleshooting

- If the native app cannot open the TAP, check the namespace on Linux or the TAP GUID and exclusive adapter ownership on Windows. Confirm the TAP driver is installed and the selected user can open the interface.
- If serial login works and Ethernet does not, check `ip link` and `ip addr` in the guest. An intentionally disconnected NIC can be visible without exchanging frames. For host-only, check that the host and guest use the same `/30`, without a gateway.
- If SSH flags a changed host identity, compare the guest's Ed25519 public key over serial. A fresh disk generates its own key. Preserve a previously used disk's key and verify it before updating client trust.
- If setup or teardown reports ownership drift, stop the guest and inspect the exact interface, namespace, bridge or NAT object it names. Repair that dedicated resource before retrying. The Bash tool records state under `/run/sdx86-network`, and the PowerShell tool uses `HKLM:\SOFTWARE\SD-x86\Networks`.

## Qualification record

The Phase 5 checks use the accepted BIOS and guest artifacts from `e3bfaec`, with staged native single-file executables built from the Phase 5 host and machine source at `b5f68be`. The Linux executable SHA-256 is `893e755d70a710c3d9b20f264dd8742a77d453eb5c7ec6c4bdcc58b6f6ba87af`. The Windows executable SHA-256 is `006e96e4a294cd614b360585600e1b3efed30a610ed9a012476579a2ed945e48`. Raw qualification logs and identity files are under `.build/phase5-host/`. The harnesses remove their temporary writable disks.

The Windows managed suite passed all 85 checks, including the historical fixed PROM and the configured address restored on NIC reset. CLI smoke tests covered default offline mode, explicit `none`, `disconnected`, valid unicast and rejected global or multicast MACs, and reuse of two independently assigned MAC files in deterministic mode. A missing deterministic identity file and an invalid existing MAC file were rejected.

On Ubuntu 24.04 WSL2, the Linux tool created a host-only namespace with two interfaces and no default route. Repeat setup and inspection produced the same configuration. Teardown refused a running client and preserved an unrelated link deliberately added to that namespace. After the test client and link were removed, teardown succeeded and the repeat reported the namespace absent. Bridged and NAT requests without acknowledgement were rejected. A separate NAT setup check in a disposable namespace verified creation and cleanup of the TAP and its nftables rules while preserving the uplink. The equivalent Windows preflight rejected unacknowledged bridged and NAT requests before privilege checks.

On the isolated WSL2 TAP, BusyBox authenticated on serial and Telnet, reported its generated station address, and shut down normally. The serial transcript SHA-256 is `1295231b236e42197133e679de1a08fce8891c4e0e5c730cec25b27456217f44`. The `debian-fast` run verified 900/600, the configured station address, C compilation, bidirectional ICMP, Telnet and password SSH. Its offline restart preserved the ext4 marker and Ed25519 host key. The serial and timeline SHA-256 values are `ce2e31b56178c435b1d9b41f21faa94a22dde6d97c935a3591cde412ba1b0e4b` and `0041f9eb05466222b53363d56c9b92dad7ac6a281574d792d685b9b3bfaabca3`.

This workstation had no spare wired LAN connection available for a physical bridge trial. An elevated inventory confirmed that Windows Host Networking Service already uses ICS for WSL2. The native WinNAT preflight treats an existing HNS NAT or ICS network as a conflict. Physical bridging, Windows WinNAT traffic and bare-metal Linux remain untested. The Linux runtime checks here use Ubuntu WSL2.
