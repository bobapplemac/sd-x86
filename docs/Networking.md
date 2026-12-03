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

On a disconnected lab TAP already configured with `192.0.2.1/30`, run `./tests/check-windows-host-only.ps1 -TapGuid $tap` in elevated PowerShell to replay adoption, inspection and teardown. The check verifies the actual machine registry record, repeat setup and teardown, and preservation of the static TAP address.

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

Use the TAP argument and addressing printed at setup. In a default NAT setup, run `ip link set eth0 up`, `ip addr add 192.168.247.2/24 dev eth0`, then `ip route add default via 192.168.247.1` in Debian. Windows NAT can reuse a dedicated TAP already configured at `192.0.2.1/30`. In that case use `192.0.2.2/30` and gateway `192.0.2.1`. Test a permitted IPv4 address first, then configure an approved DNS server if name resolution is needed. To use a static address on a bridged LAN, substitute the LAN's approved address, prefix and gateway. [nftables NAT](https://wiki.nftables.org/wiki-nftables/index.php/Performing_Network_Address_Translation_%28NAT%29) · [WinNAT documentation](https://learn.microsoft.com/en-us/windows-server/virtualization/hyper-v/setup-nat-network)

The accepted BusyBox image supports static addresses on the local subnet. Its guest tools lack a DHCP client and a route command. Use a Debian profile for the routed configuration above. Debian includes `systemd-networkd`. For an opt-in DHCP trial on a bridged lab LAN with a DHCP server, make a session-only configuration in the guest and start the service explicitly from serial. Offline boot retains the accepted configuration without a DHCP wait.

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

The managed suite passed all 85 checks on native Windows x64 build 26200 and Ubuntu 24.04.5 WSL2 with kernel 6.18.54.1, using SDK 10.0.401 on both. The NE2000 checks verified the historical fixed PROM, restoration of configured addresses on reset, and rejection of each other's unicast traffic by two differently addressed NICs. CLI smoke tests covered default offline mode, explicit `none`, `disconnected`, valid unicast and rejected global or multicast MACs, and reuse of two independently assigned MAC files in deterministic mode. A missing deterministic identity file and an invalid existing MAC file were rejected.

On Ubuntu 24.04 WSL2, the Linux tool created a host-only namespace with two interfaces and no default route. Repeat setup and inspection produced the same configuration. Teardown refused a running client and preserved an unrelated link deliberately added to that namespace. After the test client and link were removed, teardown succeeded and the repeat reported the namespace absent. Bridged and NAT requests without acknowledgement were rejected. A separate NAT setup check in a disposable namespace verified creation and cleanup of the TAP and its nftables rules while preserving the uplink. The equivalent Windows preflight rejected unacknowledged bridged and NAT requests before privilege checks.

An elevated Windows adoption attempt exposed a PowerShell adapter lookup error before any state or address was written. After correcting the lookup, the script logic passed setup, repeated setup, inspection, teardown and repeated teardown against the real dedicated adapter and a disposable user registry key. The test prohibited network writes and confirmed that the preconfigured `192.0.2.1/30` address stayed in place. A separate run simulated IPv4 address changes and injected a registry write failure after provisioning. Setup removed its simulated address and incomplete state, then succeeded on retry. Repeat setup and teardown made one simulated address change per operation, and the live adapter configuration remained intact.

On 3 December 2026 the owner ran `tests/check-windows-host-only.ps1` for the dedicated TAP in elevated PowerShell and supplied the passing output. The production script adopted the preconfigured `192.0.2.1/30` address, saved its machine-registry record and returned consistent results on repeat setup and inspection. Teardown removed the record, and repeat teardown reported that the test network was already absent. Independent readback confirmed that `p51f8a73ac` was absent from the machine registry, the TAP still had `192.0.2.1/30`, and Ethernet remained the default IPv4 route. This replay covers adoption of the existing address. The fresh-address rollback evidence is from the simulation above.

On the isolated WSL2 TAP, BusyBox authenticated on serial and Telnet, reported its generated station address, and shut down normally. The serial transcript SHA-256 is `1295231b236e42197133e679de1a08fce8891c4e0e5c730cec25b27456217f44`. The `debian-fast` run verified 900/600, the configured station address, C compilation, bidirectional ICMP, Telnet and password SSH. Its offline restart preserved the ext4 marker and Ed25519 host key. The serial and timeline SHA-256 values are `ce2e31b56178c435b1d9b41f21faa94a22dde6d97c935a3591cde412ba1b0e4b` and `0041f9eb05466222b53363d56c9b92dad7ac6a281574d792d685b9b3bfaabca3`.

The same WSL2 host-only checks passed on `debian` and `debian-stock`, including both guest deadlines, distinct station addresses and Ed25519 identities, bidirectional ICMP, authenticated Telnet and password SSH, and clean shutdown. Across the four runs, the addresses observed by the guests matched four distinct host MAC files. The `debian` serial and timeline hashes are `8ba941003d1bac0d3c3916156f63637cb174a033b0a6f01ab652fe440562d0ea` and `1ad662b6c9988eacf27a55f0a8ae401d9177293e4053e0fe6f7b3d495d4a0095`. The `debian-stock` serial and timeline hashes are `64283b9b6ca1b980c2b337da878237a6a7ead6a718b90af103ce4b7e37b19b55` and `145fac68f53b163207206beb9a1b0e778bf3519aec7e6fe9205a524186715190`.

The standard `debian` guest used the Linux NAT mode in a private WSL2 routing namespace. `slirp4netns` 1.2.1 gave that test namespace outbound access to the Internet without attaching any Windows adapter to the guest. The test enabled IPv4 forwarding only inside that namespace, used the printed static NAT settings, and resolved `deb.debian.org` from the guest. OpenSSL verified the peer certificate and hostname, and the guest received `HTTP/1.1 200 OK` for a HEAD request to `/debian/dists/bookworm/InRelease`. The guest shut down, and independent readback confirmed that the setup state and upstream helper had been removed. The serial transcript SHA-256 is `19f2d5c35d16faa2deee8b8189082ab7c99630de54dcae6d02fc6fae92781978`. The local launcher returned a syntax failure after successful guest shutdown and cleanup because its script changed during the run. The retained launcher log SHA-256 is `9f9deff0f44a779d0e3271682095accd6e09706aaeff548e27dd90d57f2e3a33`.

A second Linux NAT run used a disposable private network with a veth uplink and a peer in a separate namespace. `debian-fast` reached the independent peer over ICMP and TCP. Its HTTP request reached the peer from the translated uplink address `198.51.100.1`. A new ICMP flow from the peer toward the guest timed out. After the static address was removed, dnsmasq 2.91 assigned an IPv4 lease and the guest installed the DHCP default route through `192.168.247.1`. Routed ICMP still worked. The guest shut down cleanly, and readback found no test namespaces or NAT state. The serial transcript SHA-256 is `7c7c10bc15cb866f3da8791989f8f7207a64ec8ceccf0904754dd3586178bfb0`, and the peer HTTP log SHA-256 is `ee386470890ae5ee94de12359bb3cbd5515048a707d1cf4d0e449744bc58fb1c`.

Native Windows BusyBox authenticated on serial and Telnet, read back its assigned MAC, and halted. Its serial transcript SHA-256 is `de8fb62cca9999065c474edd537079d887e9fca9352325599be2553332f1ac66`. The first Windows `debian-fast` run passed serial, both timeouts, ICMP, Telnet, shutdown and offline filesystem persistence. The SSH client reported EOF during password authentication. The guest journal showed the service starting without an entry explaining the disconnect. The original serial and timeline hashes are `61d5f154f1966a19b422e2fb65fcb01028903f7c58d310d7906aee974878bbc7` and `3a0bd68577e32442c9014191a9fb9d1fe631b7a4a03ab2f7ddd744274c4036d7`.

Native Windows deterministic `debian` and `debian-stock` both passed serial login, 900/600, MAC readback, C compilation, host-initiated ICMP, authenticated Telnet, password SSH with host-key verification, and shutdown. The `debian` serial and timeline hashes are `a65434b44c402dbf2ba8b056935bf8d8692603a92455df614488616831311145` and `25373c7712b9dcc5ba36b31a98de2b028de0bb2c5a90c9801366ec0cf826e065`. The `debian-stock` serial and timeline hashes are `7e10aae9a5fdc959b856fe60d0557b8df0e953a77f7a7a15da8cc6d325c1b04a` and `88a5df767ffd327223b5a04dd498f78983b433fcddbb3b7114c2e65125c8499b`.

With native Windows BusyBox in deterministic mode, the default launch showed no NIC and `--network disconnected` showed an NE2000 without an attached host backend. Each run authenticated on serial and halted. The evidence is `e71921fcfc6c235d36833a2442fd0f737d81a1fc97be7a781d128c76d482aee4` for the default serial log and `2e3d7d725e8187f8c102caf59b2f6067853beede91c787dbef6c9ddef2aade1d` for the disconnected serial log.

Both BusyBox modes also passed on Linux as an ordinary user in a private mount namespace with an unusable `/dev/net/tun`. The actual host TAP device remained available after the namespace exited. The default and disconnected serial log hashes are `cfed0aa10a802c4182869757aaa701bdff48b1a3da8876428471640bc0309039` and `b13b035f182eac74cab3a95611457041f3da385b49f9de9b6f23da9d0379bf45`.

The Windows `debian-fast` real-time retry used the saved MAC and a fresh disk copy. Password SSH succeeded after 67.678 host seconds of authentication, and the client matched the Ed25519 key read over serial and ran an independent root identity command. The offline restart verified the ext4 marker, both guest deadlines and the unchanged SSH host key. Both boots shut down normally. The retry serial, timeline and SSH transport log hashes are `1729948ec050911c4ab215b6dfb360635500561cff9fdd5cf7a256f43d9ac8be`, `28555fcc15f15d03206c8d416872a04cc5bcb77c0b40dfb9b6a4f3e5e74a5829` and `16167a82b39d43d29672aa7069584034522121eca34b39549bb52ed2de2b04b5`. The original failure remains unexplained. The successful host-only matrix observed eight distinct guest MAC addresses and six distinct Debian SSH host keys across the two hosts.

The preservation audit matched 51 Phase 4 artifact and fixture checksums, all six original Phase 4 archives, and every checksum in the current BIOS and four profile manifests. The CPU, BIOS, guest configuration files and earlier qualification records matched `e3bfaec` in Git.

This workstation had no spare wired LAN connection available for a physical bridge trial. An elevated inventory confirmed that Windows Host Networking Service already uses ICS for WSL2. The native WinNAT preflight treats an existing HNS NAT or ICS network as a conflict. Physical bridging, Windows WinNAT traffic and bare-metal Linux remain untested. The Linux runtime checks here use Ubuntu WSL2.

An isolated Linux bridge check used a veth pair between two private namespaces and a published BusyBox guest. The production tool refused the virtual uplink before creating any state. A scratch copy relaxed only the physical-device check to exercise the real Linux bridge and TAP. Setup was repeatable, the peer resolved the guest's historical MAC by ARP and authenticated over Telnet, and teardown removed the bridge and TAP while leaving the veth uplink up. Both namespaces were removed after the check. The runner and serial log SHA-256 values are `c58ec846ada5ad42292e2477043f5cc2398ce7b21db7be36c7c9140723c277c2` and `d8d1e74fd5035db1a8a14e44a3f6b11f09442838878a312df582a0c7ea13afc8`. The initial scratch runner put the disk copy under a different account from the emulator, which prevented it from opening the disk. The retry used one account in the private test namespaces. The original runner log SHA-256 is `6262bd1e4fcd989f6bc104381bf4d315ad576ed68304a282d772cda09d16966a`.
