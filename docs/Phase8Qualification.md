# Phase 8 release-candidate qualification

The candidate was built from accepted production revision `1c3639fe31fb08123172a9fd5eff6341b3880c08`. Phase 8 freezes the CPU, motherboard, firmware, host interfaces, guest recipes and provisioning tools. Build and test records are under `.build/phase8/logs/`. The accepted Phase 7 artifacts and their [qualification record](Phase7Documentation.md) remain separate. Previous workspace outputs were retained under `.build/phase8/prior-workspace-artifacts/` before installing the local candidates.

## Clean builds and host bundles

Exported the accepted revision to a disposable checkout and ran `make container` and `make -j3 images` through a fresh Docker 29.1.3 engine in Ubuntu WSL2. The engine used a new data directory with bridge, firewall and forwarding changes disabled. The clean build used empty input caches. Debian input retrieval used the pinned archive and its signed metadata. The builders applied their existing kernel, BusyBox and build-input checksum checks. The toolchain image was `sha256:6370b9d9b8bbfc0f62fcedcbe4fac79ac1af2773ca69a176df0a48443134e480`.

The replay set `DOCKER_BUILDKIT=0`, `SDX86_DOCKER_FETCH_NETWORK=host` and `JOBS=8`. `DOCKER` selected the isolated engine. Build output is preserved in `container.log` and `images.log`. [Documented build workflow](Build.md)

- SDx86-BIOS and all BusyBox production payloads reproduced Phase 7 byte for byte. The rebuilt BIOS SHA-256 is `0024377e978b6b7b2ac4a7114db3628e4937bb6307b14e71a35d62320198572a`.
- The Debian disk hashes changed. All three installed-package manifests and the embedded GRUB boot regions matched Phase 7. The stock initramfs file list matched. Both tailored kernels and their configurations matched byte for byte. Independent read-only ext4 checks passed, and `/var/lib/dpkg/status` matched the packaged manifests: 183 packages for stock and 182 each for Debian and Debian Fast. The rebuilt disks retained the 900-second serial device allowance and 600-second login timeout.
- Published the self-contained Windows and Linux x64 applications. Inspected all three first-party managed assemblies in each actual bundle and found embedded portable PDBs. Each bundle contained 177 entries. The three first-party DLL payloads differed from Phase 7, so the Phase 8 package tests use the new executables. Other embedded payloads matched.
- All 85 managed checks passed under SDK 10.0.401 on native Windows and Ubuntu WSL2. Both runs also passed the configuration reference comparison and verified all five examples.

## Candidate binary checksums

| Product | SHA-256 |
|---|---|
| Windows host archive | `96def830884ae2ada52478e8dc429e08bfe826e2af26a3567a6e59ebe0090bd7` |
| Linux host archive | `b6081482f2d98b76d8536c30b1f2e43d9a8521fc33b8064f98ca1e8d447a70d6` |
| SDx86-BIOS archive | `ca2e1c98572708964e643777a77a469cf3bd8e871c4f353634d9116baba918a7` |
| BusyBox archive | `0f02d9e9c5d357592123afbeaa516d1314bc6e7b600f35d2f9c1f03e31606cf8` |
| Debian stock archive | `032fdb1c6da25ceddb0d7ccc71587976cfd698c9fe90b7a47bfc55c49082455c` |
| Debian archive | `33589fae1935b9184d14f53f849da74204e7789b91b9eae79c27dc6aa8f12742` |
| Debian Fast archive | `7695486fbfd35a93ac4b02382742a160d5fec28bc2ed74e0687448a59133e0` |

## Corresponding source and notices

The `artifacts/release/sd-x86-corresponding-source.tar` SHA-256 is `8f7792db6b68b4da13187efed528cc277cdca335f1975086156ec82fe9256fa4`, also recorded in `SOURCE-SHA256SUMS`. An independent archive read verified all 418 recorded internal hashes, including copies of the seven packaged product manifests. All seven binary archives matched their outer checksums and packaged product manifests.

The source archive includes 110 exact Debian source versions mapped to 551 installed binary and embedded-GRUB entries across the recipes. The package and source indexes were verified with their signed Release metadata and the authenticated Debian keyring from the clean build container. The archive contains the actual source files identified by the indexes, Debian packaging and patches, the pinned Linux and BusyBox source archives, the SD-x86 build checkout, generated kernel and BusyBox configurations, and the binary manifests. Debian copyright files were copied from the rebuilt disk filesystems. Verified that the rights notices resolve through the Debian documentation links for all 547 installed package entries. The embedded GRUB notices came from the exact build container. The host archives contain the .NET 10.0.12 runtime pack notices.

The proposed delivery method is to make the full source and notice archive available alongside the matching binary archives, with its checksum and the same access as the binaries. The release owner still reviews the terms of the exact distributed components and approves the delivery. Nothing was posted as a public release. [Distribution guide](Distribution.md)

## Deterministic exact-archive tests

The Windows 25H2 build `26200.8037` and Ubuntu 24.04.5 under WSL2 ran the packaged executables from extracted copies outside the source tree. `--config-help` matched the generated reference with an empty `PATH` and no guest inputs. Both hosts authenticated and halted all four recipes using deterministic time. The Debian cases used BIOS boot with the NIC absent. The BusyBox cases used standalone direct Linux boot and a disconnected NE2000, with guest MAC readback. The Linux terminal replay confirmed that guest halt leaves the host console available and Ctrl+] exits it cleanly.

| Recipe | Windows serial SHA-256 | Ubuntu WSL2 serial SHA-256 |
|---|---|---|
| `busybox` | `544858c0af31ed8c762531b5496c5fa8e291b30d337f813770918cf24aebee65` | `01d4b7433b83cf8198989bc943053ebccd20f20f603c8dad9bb11874e17fea52` |
| `debian-stock` | `e681bd884f205e2fcb2fb5fffb4f41a818194248868c99791acfc5525c13face` | `6d841a1cb17b3ff3bc3d0dd4ca227ee1376422f14a24b183450701ec568fca6c` |
| `debian` | `a8fd06f73703d5e91e08046ac8253a2d0de7122cd806feec47da6f0fb0d1f495` | `63fdcff6ae924c3762445088112e94b8fd9043393509057e05d7c62602fa77fa` |
| `debian-fast` | `df4e4b55627e7e1ade51b04ea2d4c180ec4b053befd691bbdcb6fecca60ad54a` | `d4c18f6dd9b82519b2f8d0ccd16d350c847591aed4c0e0c9968c9647ca8d2ac1` |

The Linux terminal transcript SHA-256 is `e423a4d5c5a8d5effb66979160dc6a6db50cfe42889ccca16c424e3dce162f70`. The test harness removed the temporary extracted packages and writable disks.

The first native Windows terminal trial reached the BusyBox login prompt. The automated input did not advance it to `Password:` before the harness deadline. Its console snapshot SHA-256 is `b20c9a95808ff4953ee60d18129a751c6197db224ccf9bc0aa4ae8a7fbb214ea`. It ended before testing Ctrl+]. The pipe-based Windows replays authenticated and halted.

A Windows `--config` retry using BIOS boot reproduced the stalled deterministic login with the same console snapshot. A Ctrl+] event ended that exact executable with status 0 at the login prompt. BIOS boot in the default real-time mode also stalled at login, with snapshot SHA-256 `39b02a3c3fc55dfd30723086b6d8f9d159ac7e9c2d057d24903ff11facd34f6a`. A separate Windows `Console.ReadKey` probe received each expected character from the synthetic input tool. Its log SHA-256 is `67f6cd38087fde42fc22bccfa79c3c43c85e75210119c7984b936b6e7cc7ba97`. The Windows Phase 7 and candidate bundles agree on the method signatures, IL bodies and exception regions for all 929 first-party methods. The method comparison SHA-256 is `7c3001896c3afc3eb7b486309e2d1b2b3d00c53e778c3dee886de87e0ddc0ca4`.

The same packaged Windows executable passed the full native console procedure using direct Linux boot in real time. It authenticated over serial, kept the host console open after `System halted`, and exited with status 0 on Ctrl+]. The console SHA-256 is `66e302ad1f27e05570395967eb49db7c5dd0d62078d7141b972b266fcd2ef39c`. The BIOS-boot console sequence remains open.

Direct Linux trials loaded the same packaged kernel and initramfs and added the BIOS recipe's `netdev=5,0x300,0,0,eth0` argument. Both trials reached the login prompt and stalled before `Password:`. The console SHA-256 was `32e54a9550b629535e0341991aecec15b4fd360e620249115b1ef065380840fa` with the NE2000 absent and `e00ddbff3033d8caaf8931c0ecdacae748ae73e7d0527026fa81b58e130c6f97` with it present and disconnected. A repeat with the NE2000 absent and the original `console=ttyS0,115200 loglevel=4 panic=-1` arguments passed login, halt and Ctrl+]. The repeat console SHA-256 is `6361d59cd0e0dae57954b9b198aa01ccb50d86524b717166351de5c103c55f39`. The comparison identifies a condition that reproduced the stall. It leaves the underlying cause open.

A same-length direct Linux control replaced `netdev=` with the unrecognized `zzzzzz=` option and passed the full native console sequence with the packaged Windows executable. Its console SHA-256 is `f59415c3486a0ec20d7cd8bcea24c0ce6e1bef19f606a6dd0860cf422a81362c`. Instrumented direct boots with the recognized option acknowledged IRQ4, drained the FIFO and displayed `Password:`. The file-based and buffered trace SHA-256 values are `b25e0c62a8cc6e91df221668ea02aa1592a0f4c794273c2ccb368dd8f41377c1` and `6fd283710937539f4fc1cacebc9dcc9943a2a2b13cc72247b4c1b6e981134af9`. The result supports a timing-sensitive issue. The instrumented trials captured successful interrupt delivery, so the first interrupt divergence remains open.

The tracked GRUB disk builder and cached Debian GRUB 2.06-13+deb12u2 reproduced the released BusyBox disk byte for byte using its extracted partition. A disposable BIOS control removed only the `netdev` argument and preserved that partition byte for byte. Its disk SHA-256 is `97951ca1ffdf41925bfb5aa7aeb2cd32b36d6f41eb1f9875f35fb2fee00af2c5`. The exact packaged Windows host passed native BIOS console login, halt and Ctrl+] with this disk and the NE2000 absent. Its console SHA-256 is `7a63362443d35538f82c7cfab43efe4bf292493ff7363d4b37c805a5711ee210`. With the NE2000 attached to the dedicated Windows TAP, the control detected Ethernet, verified the saved MAC, authenticated over Telnet and halted. Its serial transcript SHA-256 is `7dc5f63803befdc1a4ed60afd737d28e908ad322f7845177499040c408feeb52`. Both control runs used real-time mode. The released disk retains its original GRUB command line.

The packaged Linux host under WSL2 passed the same real-time BIOS control with an isolated Linux TAP. It detected the NE2000, matched the configured MAC, authenticated over Telnet and halted. The disposable namespace was removed. The serial transcript SHA-256 is `e392ca1ee0655e59560106c899f0fce36d299a58deb2bc87e8567f2afea63846`.

The same no-`netdev` BIOS control stalled at the Windows login prompt in deterministic mode. The console SHA-256, `b20c9a95808ff4953ee60d18129a751c6197db224ccf9bc0aa4ae8a7fbb214ea`, matches the initial BIOS trial with the released disk. Removing the argument can improve the real-time replay and still leaves a reproduced failure under deterministic time. The control remains a diagnostic artifact.

A disposable diagnostic build traced `root` plus carriage return from the Windows console into the virtual UART receive FIFO. The guest did not read those bytes during that trial. With redirected input on the same diagnostic build, the guest read all five bytes and printed `Password:`. The console and redirected UART trace SHA-256 values are `caed94df743bb209b60350d8a2d597a935a36b9e48be70052e07c95fbe0b3e32` and `c771871f4fc92b32ab0b75729743ee4f0d8854370334819e10b63f7580280256`. This diagnostic build is separate from the candidate executables.

The follow-up interrupt trace recorded the guest acknowledging IRQ4, reading the receive FIFO and emitting `Password:` with redirected input. Its console trial stopped at an earlier boot stage and reached the diagnostic deadline before a login prompt appeared. This left the failing interrupt sequence unobserved. The redirected IRQ4 trace SHA-256 is `26046bf14e7c171d41fe7778096d3bfa0a53d64388489e9314d7d5808099d70c`. The console snapshot SHA-256 is `45d8d0a776ee6db10e89cdb2a62ad3d144850aa0f4c06373ce2901bfb7e45820`.

A board-level regression programs a 14-byte receive threshold, queues the five login bytes, and checks that the real-time board exposes the four-character wake deadline. It verifies IRQ4 delivery, the IIR timeout reason and FIFO draining through the guest registers. All 86 managed checks passed on Windows and Ubuntu WSL2. The suite log SHA-256 values are `bb2ba771c91bb1f56eace13dcd158feca03cc7a4797d039266abc2080c100916` and `9698c7d9b4eac71d8802b0829a58a6476c54f612cb692fa508cf5947d3c531df`. [TI UART data sheet](https://www.ti.com/lit/ds/symlink/tl16c550d.pdf)

Run `python tests/check-machine-launch.py --archives artifacts/release --logs .build/phase8/replay --recipe debian` from the checkout to repeat a deterministic case. Use a fresh log directory for each run. Select `--recipe busybox --direct-linux --disconnected` for the direct-boot case and add `--terminal-exit` on Linux to check the host console. The Python dependency belongs to the harness. The packaged executable and its boot files run from temporary storage outside the checkout with no `dotnet` on the qualification `PATH`.

## Real-time exact-archive tests

Real-time guests ran one at a time across Windows and WSL2. Native Windows booted BusyBox from the candidate BIOS and disk with a dedicated TAP on the host-only link. The guest reported the configured MAC, authenticated an independent root Telnet session, and halted normally. The harness removed the extracted package and its writable copy. The serial transcript SHA-256 is `970a90dffc4018b2b0e874865be4c36259f13323b984b8ecae9a411d35c08080`.

The host-only replays use `--realtime --tap-check <TAP>` for BusyBox and `--realtime --host-only <TAP> --reopen` for Debian, on a prepared private link. The Debian checks use Paramiko and match the SSH host key from the guest serial console. The harness uses separate host-side deadlines of 1,800 seconds for getty, 900 for shell authentication and 600 for shutdown. These are test deadlines. The guest's 900-second `dev-ttyS0.device` allowance and 600-second `LOGIN_TIMEOUT` remain part of the image. [Linux host-only setup](Networking.md#linux-host-only) · [Windows host-only setup](Networking.md#windows-host-only)

The first WSL2 `debian` trial authenticated over serial and Telnet and read back the saved MAC. The SSH peer matched the guest host key. Its transport went inactive while waiting for the password response, which this Paramiko version reported as `Authentication failed.` The serial transcript SHA-256 is `22b3306c5717a94a5bae7ba11b60505a553502cd8df0627588a1c1a30ae7c079`. The captured journal showed service startup without an entry explaining the disconnect. A read-only comparison of all three rebuilt Debian disks found the same `sshd` binary, root password access settings, main SSH configuration and checked PAM files as Phase 7. The comparison SHA-256 is `2ab8f31f3bd0a0de6a5cb895ed75ee2446f7f7edd2a5969d575a87378a652cd8`. The first run ended before the planned disk reopen, and the host-only namespace was removed.

A traced WSL2 retry ran SSH before Telnet on a new disposable copy of the same archive. Serial, SSH password and Telnet authentication passed. The SSH client verified the serially read Ed25519 key and confirmed root identity. The second process was denied writable access, and the guest saved its marker and halted. The first boot transcript SHA-256 is `ba88c6fdf0a3a5640326bbae7bc733914e1f1e45920c31308947dd90ca7417ed`. The SSH trace SHA-256 is `32fcd530f2d91ced9a37e562d5943fbc088b422aa955ade1e4eb71d8e9a4c169`. The two trials leave the cause of the original disconnect unresolved.

The Bash launcher reopened the migrated `debian` machine in deterministic mode. The guest verified its ext4 marker, MAC and SSH host key and halted. Both the disposable package and the host-only namespace were removed. The reopen transcript SHA-256 is `43b04a99ac3d012c704e00f3f3a911d4f1f690d0f4c04268bb415830e1757895`.

Native Windows `debian-fast` also passed serial and Telnet authentication and saved MAC readback on the dedicated TAP. The SSH transport closed at the same stage, before completion of the password exchange, and the harness ended that trial before disk reopen. Its serial transcript SHA-256 is `99cf8b649a14976aef40d6b90452668bf743e3b3fd5f39eec6e11556948c9163`. The Phase 4 records contain the same inactive-transport symptom on stock Debian and a subsequent passing trial. The candidate transcripts do not establish the cause. [Earlier real-time Debian evidence](GuestRecipes.md#wsl2-real-time-acceptance)

The traced Windows `debian-fast` retry ran SSH first and reproduced the EOF. The transport trace places EOF 119.849 host seconds after the start of key exchange. The guest reported an effective OpenSSH `LoginGraceTime` of 120 seconds and enabled root password authentication. That timing is consistent with the guest's SSH login grace period expiring. The captured daemon journal had no entry confirming the cause. The serial transcript SHA-256 is `37fb86823038f637400ea79a9f6084d368f7a0488ce6dc8d60dd25d8b02fa91a`. The SSH trace SHA-256 is `5cd1b1ddea963a8e3e2e2af1af286e588cb04ea5796b6820eb0bbe58c41bf1e0`.

The exact Windows `debian-fast` archive passed serial, Telnet and SSH password authentication with deterministic time and the same TAP. The client matched the host key and checked root identity. The same test verified writable disk locking, normal halt and migration without changing any disk bytes. The first boot transcript SHA-256 is `5cacfbafac3bd1d8cbbac8164bb7a44b75dbd4c42a0c23dea66af5dc3276b4bf`. The SSH trace SHA-256 is `674274d1bddc55d3d3f846f4ab1ee993330f8ad2c68269cb68cc0b799a971df7`.

The Windows launcher reopened that migrated `debian-fast` machine with its ext4 marker, MAC and SSH host key intact, then halted. The harness removed the disposable package. The reopen transcript SHA-256 is `a30d6bf26104b20480326ea6e422642c7d7e2bee89e73889e5bc8acd9c8c0e12`.

Native Windows `debian-stock` passed serial and Telnet authentication and SSH password authentication with independent host-key verification. It reported the 15-minute serial-device allowance during boot. With the guest running, a second cooperating process was denied writable access to the same disk. The guest wrote a marker, shut down normally, and the launcher migrated the machine without changing any disk bytes. The first serial transcript SHA-256 is `aaed7cceac7c2895937f7960415370218692ecc86f068da3a30dd21b5ec056c5`. The SSH host key SHA-256 is `6715245f0e7ceec6a1ceb87fd065dc1d009eff4f5704a179f7a3b9053d9746c2`.

The Windows launcher reopened the migrated `debian-stock` machine in deterministic mode with the pristine recipe media still set aside. The guest read the ext4 marker and reported the same MAC and SSH host key, then halted. The harness verified that the pristine inputs were unchanged and removed its temporary files. The reopen transcript SHA-256 is `9904d18d9a51b0c162c9c831f6b70f7c428e6fdb287e5592fea2fd66592a513d`.

All four recipes reached a real-time shell on serial and Telnet across these hosts. The three Phase 7 Debian disk images and the rebuilt candidates used the same root hash format and cost fields, `y` and `j9T`. The read-only comparison recorded those fields without retaining the hashes. Its SHA-256 is `86345beaa5d9c06bacd085e74f71dcb1ac5dcaec37b1a71097a46388ab1a5b1d`.

Ubuntu WSL2 booted `debian-fast` in real time with Linux TAP and NAT provisioned inside an isolated router namespace. The guest used `192.168.247.2/24` and reached the controlled peer at `198.51.100.2` over a virtual uplink. The peer had only its local subnet route, so replies depended on masquerading. The guest halted and the harness removed its disk copy, NAT rules and namespaces. The serial transcript SHA-256 is `c809bfd207e086dabcd001105d7308b34c0eeeb761470409e43224d055b9affb`.

## Owner-dependent platforms

The owner will provision and run the clean Windows and bare-metal Linux replays manually. [Clean-host instructions](Phase8OwnerReplay.md) use the candidate archives on an ordinary user account. Windows tests on this workstation are native, and Linux tests use WSL2. Those are separate from the two clean-host checks.

The Windows default route remained on the active `Ethernet` adapter. The spare wired adapter was disconnected, and the existing dedicated TAP at `192.0.2.1/30` had forwarding and DHCP disabled and no bridge membership. Physical bridging was left untested. The native WinNAT query was denied in the ordinary session. An earlier elevated preflight identified a WSL2 ICS network that the provisioner treats as a conflict. Native WinNAT remains outside this candidate's test results. [Earlier Windows preflight and qualification](Networking.md#qualification-record)

The final check found no running qualification guests and no remaining WSL2 test namespaces or Windows test-machine directories. It confirmed the dedicated Windows TAP address and the default Ethernet route.

## Frozen source review

Compared the release tree with the accepted revision and reviewed the boundaries exercised by this phase. `SDx86.Host` reads the saved configuration and manages files and host I/O. `SDx86.Machine` supplies the device bus and event timing. `Turtel.x86` remains an independent processor library. NASM builds the separately executed BIOS. The deterministic and real-time paths share the same processor and board implementations. The build, launcher, guest configuration and network provisioning code match the accepted source.

The [source audit register](reviews/Consolidated-Source-Audit.md) remains the reference for targeted architectural coverage, including mixed x87 and processor fault ordering outside its corpus. The raw disk interface continues to assume a stable, trusted directory, and guest halt and host console exit are distinct operations. Phase 8 does not broaden the declared processor or platform scope.
