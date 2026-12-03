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

The packaged launcher booted every profile to an authenticated root shell with no Ethernet interface. Each guest shut down normally, and the test removed its disposable machine and extracted files. The matrix used default real time for BusyBox and deterministic overrides for the three Debian profiles. On the `debian-fast` first boot, a second launcher was refused access to the writable disk. A new launch of the same name recovered the marker from that disk. The template hash and saved settings remained unchanged.

| Profile | Serial transcript SHA-256 |
|---|---|
| `busybox` | `b54c017b848d6f50bca02ed590231bfc9c87e9c183f7714ca8f6b957d1fb65b0` |
| `debian-stock` | `44bf832e2b473777319c63077501c0a9632dc7d29046427b8723dcdcb507c9cd` |
| `debian` | `971a691f9efa02f1f9192bb338be584ce919047be11b093f58a8a39a3d4818fc` |
| `debian-fast`, first and reopened | `a0d8a5f631feb87189283b99042a4d7d6386415026a70e19e49c2b71bd6db0`, `4d8cea2aeca78ff5042ac4795fbc6a48f794fec786808bb1b56dfa339be0094e` |

A separate concurrent-creation check caught a Windows race in preliminary tooling. Windows creation now stages a complete directory and moves it to the requested name without overwriting a competing result. The source-level regression passed on Windows and Linux. Both launchers also rejected linked machine directories while preserving the protected targets. The final host packages include the corrected Windows launcher.

## Linux offline and terminal controls

The packaged BusyBox guest booted with the default real-time clock and authenticated offline. A separate run with the disconnected NIC read the same station address as the newly assigned MAC file. The interactive Linux terminal replay stayed open after the guest reported `System halted`, then exited with code zero after Ctrl+]. Each test kept the original archive disk and removed its disposable writable machine. The serial SHA-256 values are `56593f9ec219ecf3d0e7bee4457092e1b2768ea0db6a5afdfb9082217a920cc9` for default offline, `ea599778451267b7be7e4661805c7ff6014f7f41786c07b45b486299ea6e7bfd` for disconnected, and `6b1dc56a64aaa741470a3575c65ddfb5b8734fd15d10cf0d1269e349d13ab7b3` for the interactive exit.

The packaged `debian` guest also passed offline login and shutdown in deterministic mode. Its serial transcript SHA-256 is `4b88c430945759cfdab298db341e259a425d9627becbd89bbf3570108e9385aa`.
