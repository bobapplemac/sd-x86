# Phase 8 release-candidate qualification

The candidate was built from accepted production revision `1c3639fe31fb08123172a9fd5eff6341b3880c08`. Phase 8 freezes the CPU, motherboard, firmware, host interfaces, guest recipes and provisioning tools. Build and test records are under `.build/phase8/logs/`. The accepted Phase 7 artifacts and their [qualification record](Phase7Documentation.md) remain separate. Previous workspace outputs were retained under `.build/phase8/prior-workspace-artifacts/` before installing the local candidates.

## Clean builds and host bundles

Exported the accepted revision to a disposable checkout and ran `make container` and `make -j3 images` through a fresh Docker 29.1.3 engine in Ubuntu WSL2. The engine used a new data directory with bridge, firewall and forwarding changes disabled. The clean build used empty input caches. Debian input retrieval used the pinned archive and its signed metadata. The builders applied their existing kernel, BusyBox and build-input checksum checks. Finished manifests and logs identify the exact toolchain image.

- SDx86-BIOS and all BusyBox production payloads reproduced Phase 7 byte for byte. The rebuilt BIOS SHA-256 is `0024377e978b6b7b2ac4a7114db3628e4937bb6307b14e71a35d62320198572a`.
- The Debian disk hashes changed. All three installed-package manifests and the embedded GRUB boot regions matched Phase 7. The stock initramfs file list matched. Both tailored kernels and their configurations matched byte for byte. Independent read-only ext4 checks passed, and `/var/lib/dpkg/status` matched the packaged manifests: 183 packages for stock and 182 each for Debian and Debian Fast. The rebuilt disks retained the 900-second serial device allowance and 600-second login timeout.
- Published the self-contained Windows and Linux x64 applications. Inspected all three first-party managed assemblies in each actual bundle and found embedded portable PDBs. Each bundle contained 177 entries. The three first-party DLL payloads differed from Phase 7, so the Phase 8 package tests use the new executables. Other embedded payloads matched.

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

The `artifacts/release/sd-x86-corresponding-source.tar` SHA-256 is `c29fd67571dfc00e484a39898c057ce6023c84fbfbda204efd7b0b0341d1459e`, also recorded in `SOURCE-SHA256SUMS`. An independent archive read verified all 412 recorded internal hashes, and all seven binary archives matched their outer checksums and packaged product manifests.

The source archive includes 110 exact Debian source versions mapped to 551 installed binary and embedded-GRUB entries across the recipes. The package and source indexes were verified with their signed Release metadata and the authenticated Debian keyring from the clean build container. The archive contains the actual source files identified by the indexes, Debian packaging and patches, the pinned Linux and BusyBox source archives, the SD-x86 build checkout, generated kernel and BusyBox configurations, and the binary manifests. Debian copyright files were copied from the rebuilt disk filesystems and the GRUB notices from the exact build container. The host archives contain the runtime pack notices.

The proposed delivery method is to make the full source and notice archive available alongside the matching binary archives, with its checksum and the same access as the binaries. The release owner still reviews the terms of the exact distributed components and approves the delivery. Nothing was posted as a public release. [Distribution guide](Distribution.md)

## Owner-dependent platforms

The owner will provision and run the clean Windows and bare-metal Linux replays manually. [Clean-host instructions](Phase8OwnerReplay.md) use the candidate archives on an ordinary user account. Windows tests on this workstation are native, and Linux tests use WSL2. Those are separate from the two clean-host checks.
