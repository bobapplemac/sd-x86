# Phase 6 launcher qualification

The implementation preserves the emulator, guest builders, BIOS and Phase 5 network tools at `86e3b6e`. The packaged launchers default to offline real time, create one writable disk per name, and keep each machine's profile, memory, clock and MAC beside that disk. The emulator's direct CLI retains its deterministic default. The [quick start](QuickStart.md) explains host exit after guest shutdown and describes the disk and identity files that belong to the user.

## Local packages

The existing host publication tools built self-contained executables into Phase 6 staging. The BIOS and guest artifacts were copied from the accepted workspace outputs. Existing archives stayed in place. The local candidate archives are in `.build/phase6/final-artifacts/release/`, with the raw test logs under `.build/phase6/qualification/`.

| Product | SHA-256 |
|---|---|
| Windows executable | `bf103971bbd546bfd5b9b17253dfd5cf932037280621e4a437fdb110d17d66e6` |
| Linux executable | `62706d21d18270908e87fde9169c0a748d42e94abf9c4c2adcd8109e2a890ee9` |
| Windows host archive | `06a75675dc794520dfa9e91876ae87121fe013ce34c5ef9584d5b448307feed6` |
| Linux host archive | `c7c91e867f96f1cfcee7bd5e6a36ba849c2f0b19d399f120d63e0895d94368d7` |

Independent readback verified the seven archive hashes and the host archive contents. Both host packages contain the native-format executable, platform launcher, optional Phase 5 network script and the matching guides. The Linux archive preserves the executable modes of its binary and scripts. No host archive contains writable machine data.

## Native Windows offline

On Windows 25H2 build `26200.8037`, the packaged launcher booted every profile to an authenticated root shell with no Ethernet interface. Each guest shut down normally, and the test removed its disposable machine and extracted files. The matrix used default real time for BusyBox and deterministic overrides for the three Debian profiles. On the `debian-fast` first boot, a second launcher was refused access to the writable disk. A new launch of the same name recovered the marker from that disk. The template hash and saved settings remained unchanged.

| Profile | Serial transcript SHA-256 |
|---|---|
| `busybox` | `b54c017b848d6f50bca02ed590231bfc9c87e9c183f7714ca8f6b957d1fb65b0` |
| `debian-stock` | `44bf832e2b473777319c63077501c0a9632dc7d29046427b8723dcdcb507c9cd` |
| `debian` | `971a691f9efa02f1f9192bb338be584ce919047be11b093f58a8a39a3d4818fc` |
| `debian-fast`, first and reopened | `a0d8a5f631feb87189283b99042a4d7d6386415026a70e19e49c2b71bd6db0`, `4d8cea2aeca78ff5042ac4795fbc6a48f794fec786808bb1b56dfa339be0094e` |

A separate concurrent-creation check caught a Windows race in preliminary tooling. Windows creation now stages a complete directory and moves it to the requested name without overwriting a competing result. The regression passed on Windows and Linux. Both launchers also rejected linked machine directories while preserving the protected targets. The final Windows archive passed the concurrent-creation regression again and booted BusyBox in real time, with serial transcript SHA-256 `5c5773dc48d5067f289d39901d5323252bc694f16a56d0d4d9155ed9b9364343`.

A separate deterministic boot from the final archive used a dedicated native Windows console. BusyBox authenticated and reported `System halted`. PowerShell remained open until the test sent Ctrl+] through the console input, then exited with code zero. The console capture SHA-256 is `c2bf45f07dacf5ef7fb7c5f2798939ffd24f08d17272f3f42f85867fc8fefb3b`.

## Linux offline and terminal controls

On Ubuntu 24.04.5 LTS under WSL2 kernel `6.18.54.1-microsoft-standard-WSL2`, the packaged BusyBox guest booted with the default real-time clock and authenticated offline. A separate run with the disconnected NIC read the same station address as the newly assigned MAC file. The interactive Linux terminal replay stayed open after the guest reported `System halted`, then exited with code zero after Ctrl+]. Each test kept the original archive disk and removed its disposable writable machine. The serial SHA-256 values are `56593f9ec219ecf3d0e7bee4457092e1b2768ea0db6a5afdfb9082217a920cc9` for default offline, `ea599778451267b7be7e4661805c7ff6014f7f41786c07b45b486299ea6e7bfd` for disconnected, and `6b1dc56a64aaa741470a3575c65ddfb5b8734fd15d10cf0d1269e349d13ab7b3` for the interactive exit.

The packaged `debian` and `debian-stock` guests passed offline login and shutdown in deterministic mode. Their serial transcript SHA-256 values are `4b88c430945759cfdab298db341e259a425d9627becbd89bbf3570108e9385aa` and `7e26282731b19b3ea2201020a47a0d4b437f7edfc41662e3c01a20c7cb410da4`, respectively.

## Linux host-only networking and persistence

The packaged `debian-fast` launcher started as an ordinary user inside a prepared host-only namespace. Its first boot used real time, read the persisted MAC from the guest NIC, and authenticated root by SSH password with the Ed25519 key independently read on serial. The launcher refused a simultaneous writable open. A deterministic reopen read the filesystem marker and used the same MAC and SSH public key. The harness verified the original disk hash and saved machine settings, then removed the scratch machine. The host-only tool removed its owned link after shutdown.

The serial transcript SHA-256 values are `bcec5adad191f1c327fee4b43f9c743daa89303195f5c7a92f8e40de8babcfb4` for the first boot and `e429c3e670246a69d3e2deabad69d7bd874738786c44a75ebe3346c2c2af4ed7` for the reopen. The SSH host key SHA-256 is `eb93bb39279d2671f83e0df233c7b6739c546ae3a23c9452382dcafa8a7e0ac1`.

## Linux NAT networking

The final Linux archive booted `debian-fast` in real time with NAT in a private routed namespace. Explicit acknowledgement was supplied during link preparation and launch. The guest authenticated on serial, matched its saved MAC, and reached an ICMP peer at `198.51.100.2` across the NAT gateway. The test used `--host-timeout 1800`. After guest halt, the harness removed its scratch disk and the host tools removed the test link and private namespaces. The serial transcript SHA-256 is `a6b8f21eaa13ac0d3d64cd5c04fe8c373e06345cda53cb4234f389e154e9607b`.

## Artifact preservation

Verified 51 protected historical files, six archived Phase 4 deliverables, and all current BIOS and guest profile manifests. Compared the production source, guest configuration, build scripts and Phase 5 network tools against `86e3b6e`. The updated packager stages launcher and documentation files alongside the existing host and guest deliverables.

## Platform limits

The offline Windows launches ran in ordinary PowerShell with system-only PATH. The Linux package ran with system-only PATH in Ubuntu on WSL2. The host-only namespace and NAT setup use the existing privileged Phase 5 tools separately from the unprivileged launcher. The Windows launcher checked prepared-link mode, acknowledgement and read-only state handling against disposable registry data. The live Windows TAP exercise used the direct CLI during Phase 5. A live attached launch from the Phase 6 Windows package, native WinNAT, physical bridging and bare-metal Linux remain owner-assisted final acceptance work. No Phase 6 test used a physical LAN or Internet uplink.
