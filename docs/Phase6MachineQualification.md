# Phase 6 machine configuration qualification

The refinement starts from `c28e5d0`. The [original Phase 6 qualification](Phase6Qualification.md) remains the reference for the four guest recipes, clocks, shutdown controls and prior host networking tests. The CPU, motherboard, firmware, guest images and both boot loaders use the accepted behavior. The implementation changes how the host obtains launch settings and prepares machine files.

## Checks

- Standalone host archives were extracted outside the source tree. The launch working directory differed from the machine directory. The harness used a system-only child PATH and checked for the absence of `dotnet` on that PATH.
- New BIOS machines carried their own writable disk and byte-matching BIOS ROM. Both source inputs were moved aside during guest boot. The direct Linux checks used a kernel and initramfs with spaces in their relative filenames.
- Configuration checks covered unknown or repeated keys and sections, invalid memory and clock values, an invalid TAP identifier, and incomplete or contradictory boot and Ethernet settings. A saved connection can be overridden offline without changing the file.
- The concurrent creation check required exactly one complete machine with its own MAC. The migration checks verified the legacy config backup, disk bytes and MAC handling. Both the original config and MAC records were kept available for inspection.
- Real-time guest runs used one guest per physical host. Scratch disks and extracted fixtures were removed after each run. The existing host tools prepared and removed the disposable Linux host-only link.

## First Windows pass

Windows 25H2 build `26200.8037` passed the BusyBox BIOS boot with no NIC, the standalone direct Linux boot with a disconnected NE2000, and the standalone BIOS boot with a TAP saved in `machine.conf`. The offline and TAP BIOS cases used real time. The direct Linux case used the deterministic override. The guest observed the configured MAC in both NIC cases. The dedicated TAP had a single `192.0.2.1/30` address, no default gateway or bridge membership, and IPv4 forwarding disabled. An independent Telnet client authenticated to the configured guest. The test used the existing adapter and required no network provision changes.

| Case | Serial transcript SHA-256 |
|---|---|
| BIOS, absent NE2000 | `b78d7edcf70ebcacba411877ba268c1f27a9bc33b95cace25aa617fbbea33b7f` |
| Direct Linux, disconnected NE2000 | `20a0343648853452623966c9d9b83566e8247f9c511d859b476360b2c7326d03` |
| BIOS, attached Windows TAP | `b58ad27d6c9bd004d9b9a6595985da01187bb833d866e0b81198e45dcbc87b1e` |

## First Ubuntu WSL2 pass

The Linux BusyBox package booted through BIOS with the NIC absent in real time. A separate standalone launch booted Linux directly with a disconnected NE2000, matched its configured MAC inside BusyBox, and halted. The BIOS and direct-boot transcript SHA-256 values are `4f560979768bbc6b6bfd6d0fcf7786644ce0177eae95055f94e36487c790f468` and `9507973504fe05506b55cfe614be3a2e35c2e620a5c4b4b3c7ed80b362a3768f`.

The first attached Debian run matched the saved MAC and reached SSH session setup. The peer reset that connection before the identity command completed. The guest journal captured service startup without explaining the reset. The serial transcript SHA-256 is `bd6bfb761029189955ca9b5ac2084ba5cfb56cfff25045674f9e36ee73ba0b32`. The harness retained the transcript, removed the scratch disk, and tore down the TAP.

These first passes used the implementation before the owner clarified launch policy. The clarification changed host and launcher argument handling. BIOS boot media, direct Linux boot media and machine migration stayed the same.

## Final confirmation-free launches

The Windows package at `e8ed22a` launched a saved TAP through the PowerShell launcher for a bounded run, then started the same attached configuration directly and authenticated to BusyBox over Telnet. Both commands used the configured attachment without a launch flag or confirmation prompt. The offline override also ran without changing the saved attachment. The Windows serial transcript SHA-256 is `109313318d2bf17eb639f576288db21b81a29d632deaa71eeb63fb7c15d83244`.

On Ubuntu 24.04.5 under WSL2 kernel `6.18.54.1-microsoft-standard-WSL2`, `debian-fast` booted directly through `--config` in real time with a saved host-only TAP. It authenticated over SSH with the matching Ed25519 key, and a competing emulator was denied writable disk access. The harness converted the same machine's files to the old layout to exercise the migration. Migration left every disk byte intact and transferred the MAC into `machine.conf`. The Bash launcher then reopened the migrated disk deterministically, read the ext4 marker, and verified the same MAC and SSH key. Both launches used the saved attachment without a confirmation flag. The disposable machine and host-only link were removed after halt.

| Linux attached evidence | SHA-256 |
|---|---|
| Real-time serial transcript | `d1da5b582d9b0ce4254fd0dcb85d8fde5ff40b70f651722a9e2ba605c0bf181e` |
| Migrated disk reopen transcript | `10d4800ff9b3c3fcc6d366dd4cd317b3c77adccb3515f20c8970c350af6c7e50` |
| SSH transport log | `37476e39ee6fa879c50e17ca50e0204900098f96c028675d177541bf4f9222fe` |
| Verified guest SSH host key | `17c9acd7b836a50f1aa5bfb81e6741abc7ba8f92fcca7332147628e26ee0b95a` |

Both provisioning tools rejected bridge and NAT setup requests without their required acknowledgement before making host changes. The provisioners are unchanged from `c28e5d0`.

## Packages and preservation

The host publications bundle .NET `10.0.12`. Both hosts passed all 85 managed checks with the pinned SDK. The seven candidate archives in `.build/phase6-config-final/artifacts/release/` matched their checksum manifest. Readback checked the exact executable, launcher, provisioning tool and guides in each host archive, including Linux executable permissions. Archive tests ran outside the source tree. Logs are under `.build/phase6-config-final/qualification/` and the first-pass records are under `.build/phase6-config/qualification/`.

| Product | SHA-256 |
|---|---|
| Windows host archive | `5fcfd0c8b3f86783e8e8efa37c8c32daa2b19acc9727367db96f852324e808a9` |
| Linux host archive | `cd0765d923f03df5f8d835f874c1f9e4f51d80765efb9f694b97cb7aae1458f3` |
| Windows executable | `6369b07e78b4cca726e5afd462ff86979aa3c2f781b0b8f539d09d221e9323ce` |
| Linux executable | `2a3a9455cf06c9b2e922aa24d086e0a2f7399a840a76092735fda9bc9686dfa6` |

The preservation audit matched 51 protected historical files, six original Phase 4 archives, all seven original Phase 6 archives and every entry in the current BIOS and guest profile manifests. The source comparison matched the accepted processor, motherboard, firmware, guest build and host provisioning code. Machine creation used all four recipes, with the live boot matrix focused on BusyBox and `debian-fast`. This refinement reused the earlier guest profile and routing evidence. Physical LAN bridging, native WinNAT traffic and bare-metal Linux remain outside the tested matrix.
