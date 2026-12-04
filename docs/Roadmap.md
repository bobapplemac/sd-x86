# SD-x86 — Approved v1.0 roadmap

Turtle Integration Labs | 2 December 2026 | Revision 2

Owner approved the roadmap in conversation. The approved source organization places all production source under `src/`, including the independently assembled BIOS. Other directory layouts, target spellings and implementation choices remain proposed conventions to reconcile with the repository. No release authorization is implied.

Baseline: production `f6fd9c5d2060d22527d23e9d60794b1ef32ef63b`; reported handoff `7419ae7418e6cb45051304f34a5676664ba413b4`. Real-time Debian provisionally qualified on Windows x64 and Ubuntu WSL2 with two supported timeout adjustments. Preserve original fixture and qualification evidence.

## Standing requirements

- MIT original C#/.NET 10 functional i686 educational implementation; actual guest-executed NASM SDx86-BIOS.
- Correctness, exceptional human readability, simplicity and educational value. No further optimization unless separately authorized; correct demonstrated defects.
- Windows and Linux x64 first-class. Offline runtime needs no SDK/runtime installation, Docker, WSL, Make, TAP setup or elevation; normal OS libraries may be required.
- Four guest image recipes. `busybox` is minimal Linux/BusyBox. `debian-stock` uses the official Debian 12 i386 kernel with the supported timeout settings. `debian` is the recommended everyday Debian recipe with a tailored kernel. `debian-fast` trades optional kernel hardening and facilities for performance in trusted educational labs. Keep the original unmodified-timeout fixture internally.
- Fixed educational credentials `root` / `turtel`; no mandatory SSH keys. Serial and Telnet on all profiles; SSH on Debian, BusyBox SSH optional. Unique SSH host keys per installed machine. New machines default offline. Document public credentials, unencrypted Telnet and reduced kernel hardening. Require acknowledgement before tools provision a bridge or NAT. Launch uses the saved attachment or the operator's explicit override.
- GNU Make build frontend, default help. Docker canonical guest/BIOS build environment, no native Windows image-builder requirement. Native Bash and PowerShell launch/network scripts. No large binary blobs in Git; binary release artifacts permitted with upstream licensing and corresponding-source compliance.
- Self-contained single-file host Release builds, embedded first-party managed PDBs. Preserve JIT, disable trimming/AOT/R2R initially. Native runtime extraction may occur.
- No CI priority. Final human source acceptance and release publication reserved to owner.

## Approved names and source organization

| Component | Name |
|---|---|
| Product / repository | SD-x86 / `sd-x86` |
| Manufacturer | Turtle Integration Labs |
| Processor / ISA / CPUID vendor | Turtel 686 / i686 / `TurtelInside` |
| Solution | `SDx86.slnx` |
| CPU library | `Turtel.x86` |
| Machine library | `SDx86.Machine` |
| Host executable project | `SDx86.Host` |
| Regression executable | `SDx86.Checks` |
| Firmware / ROM | SDx86-BIOS / `sd-x86-bios.bin` |
| Distributed executables | `sd-x86.exe` / `sd-x86` |

```
src/
  Turtel.x86/
  SDx86.Machine/
  SDx86.Host/
    Boot/LinuxBoot.cs
  SDx86-BIOS/
tests/SDx86.Checks/
```

Consolidate the existing direct Linux loader into the host project; keep it as an optional engineering/diagnostic capability, accessible to regression tests. Retain CPU, machine and host boundaries. Prefer conventional reset-vector firmware boot for all public profiles, including BusyBox (recommendation to confirm during profile work; retain existing direct-boot qualification). Update namespaces, project references, scripts, firmware banner, current documentation and expected outputs; preserve historical records. Handle Windows case-only renames and verify Linux case sensitivity. No new architecture or framework is required.

## Phase 1 — Independent audit
- [ ] Review CPU, MMU/TLB, x87, peripheral timing, BIOS, host integration, test evidence, readability.
- [ ] Obtain second independent Codex review and reconcile findings.
- [ ] Approve prioritized correction and readability scope.
Gate: agreed review findings. See separate source audit.

## Phase 2 — Source refinement
- [ ] Correct confirmed defects with focused regression tests.
- [ ] Implement approved project consolidation and naming (A09), preserving test access and both boot paths.
- [ ] Improve architectural names, comments and straightforward structure; avoid gratuitous abstraction.
- [ ] Document performance invariants and limitations; preserve historical qualification.
- [ ] Cumulative affected regression and independent comparisons on both platforms.
Gate: owner-approved source baseline suitable for reference manual.

The owner accepted Phase 2 at production baseline `2e88adc330e52346a424cfec893fb5e20edb2bad` with qualification handoff `cf4f9db7a902dd4a572deb633d3addbf5ea93c28`. [Phase 2 audit and qualification](reviews/Consolidated-Source-Audit.md)

## Phase 3 — Repository/build
- [x] Consolidate current build instructions in [Build.md](Build.md), link the historical records, and update AGENTS and GOAL scope.
- [x] Root Makefile with default `help`, `all`, `build`, `test`, `publish`, `publish-win`, `publish-linux`, `container`, `bios`, `busybox`, `debian-stock`, `images`, `package` and `clean`. The optimized `debian` target belongs to Phase 4.
- [x] Thin Make orchestration with portable host, guest and packaging scripts.
- [x] Windows and Linux x64 single-file publish profiles with embedded first-party PDBs.
- [x] Containerized NASM and guest builds with pinned toolchain inputs, authenticated downloads, checksums, manifests and bind-mounted caches. Offline Debian assembly uses the capability needed for its private `/proc` mount.
- [x] Separate ignored storage for final artifacts, cached and intermediate build files, and writable machines. The clean target preserves writable disks.
Gate: documented clean build reproduces existing binaries and profiles.

Phase 3 build and standalone boot results are recorded in the [build qualification record](Build.md#qualification-records).

Current artifact layout:
```
artifacts/
  win-x64/sd-x86.exe
  linux-x64/sd-x86
  bios/sd-x86-bios.bin
  busybox/bzImage
  busybox/initramfs.cpio.gz
  debian-stock/disk.img
  release/
```

## Phase 4 — Guest profiles
- [x] Consolidate existing BusyBox and official-kernel Debian image builders, preserving provenance. [Profile builds](GuestRecipes.md#build-and-boot)
- [x] Carry the stock profile's 900-second serial-device and 600-second console login allowances into the optimized `debian` profile. Revisit them only if subsequent operating evidence justifies a change. [Timeout settings](GuestRecipes.md#guest-timeouts-and-host-deadlines)
- [x] Measure official non-PAE kernel independently. [Matched comparison](GuestRecipes.md#official-debian-kernel-comparison)
- [x] Tailor optimized kernel to single CPU, minimal hardware, built-in required drivers; investigate no initramfs, compression, timer, memory, service startup, and expensive crypto initialization without weakening security. [Kernel configuration](GuestRecipes.md#tailored-debian-kernel) · [Initialization traces](GuestRecipes.md#kernel-initialization-diagnostics)
- [x] Preserve Debian userspace/package manager, authentication and general-purpose operation. No source patches without owner authorization. [Package manifests and configuration](GuestRecipes.md#build-and-boot) · [Windows acceptance comparison](GuestRecipes.md#windows-real-time-comparison)
- [x] Configure fixed credentials and remote access; verify boot offline in both clock modes. [Profile acceptance](GuestRecipes.md#recipe-acceptance)
- [x] Measure boot, login, shell, compile and memory against stock. No arbitrary speed threshold. [Windows results](GuestRecipes.md#windows-real-time-comparison) · [WSL2 results](GuestRecipes.md#wsl2-real-time-acceptance)
Gate met on Windows x64 and Ubuntu WSL2 with three reproducible profiles on the Phase 3 machine. [Build and qualification evidence](GuestRecipes.md)

## Phase 4 supplement — debian-fast

- [x] Reconstruct the 173.516-second `i386_defconfig` starting point and measure isolated kernel and startup changes on native Windows.
- [x] Compare boot, authentication, interactive response, package installation, memory and application work with the other Debian profiles under matched conditions.
- [x] Build and package `debian-fast` with its full configuration, delta, pinned inputs, provenance and lab security trade-offs. [Build and package evidence](DebianFastResearch.md#local-release-candidate)
- [x] Qualify both clocks on published Windows x64 and Ubuntu WSL2, including offline use, authenticated serial, signed Debian packages, isolated Telnet and SSH, persistent unique host keys and clean restart. [Acceptance evidence](DebianFastResearch.md#selected-image-qualification)

The owner accepted the supplement at `37cc5d64cdb7abdee1472f601d653b2005e6f6be` on 3 December 2026. Preserve the accepted Phase 4 baseline at `4767a64` and the accepted supplemental profile. Release publication remains an owner decision.

## Phase 5 — Networking
- [x] Support and qualify all four official guest profiles: `busybox`, `debian-stock`, `debian` and `debian-fast`. [Host-only qualification on both hosts](Networking.md#qualification-record)
- [x] `none` default (NIC absent); disconnected NIC.
- [x] Native Windows TAP-Windows6 and Linux TUN/TAP host-only setup. [Elevated Windows replay and Linux setup evidence](Networking.md#qualification-record)
- [x] Bridged mode tooling with explicit physical adapter selection and documentation of Wi-Fi limitations and possible host connectivity interruption. Linux forwarding was exercised in a private lab. Physical LAN bridging remains untested.
- [x] NAT desired where practical; investigate Windows supported facilities and Linux routing/NAT without mandatory WSL/Hyper-V runtime. [NAT results and platform limits](Networking.md#qualification-record)
- [x] Safe idempotent setup/teardown, track only owned resources; unique per-machine MAC and SSH host keys. [Lifecycle and identity checks](Networking.md#qualification-record)
- [x] Verify serial, ICMP, Telnet and password SSH as applicable; explicit network exposure warnings.
- [x] Preserve the documented reduced-hardening configuration of `debian-fast`. Keep new machines offline by default and document its intended use in isolated, trusted labs. Require deliberate acknowledgement before changing host topology through bridge or NAT setup.

Continue to use [temporary-disk cleanup](ValidationStrategy.md#qualification-storage) and [one emulated guest per physical host for real-time acceptance](ValidationStrategy.md#scheduling-qualification-runs).

See [network setup and operating instructions](Networking.md) for native host tooling and guest configuration and the [qualification record](Networking.md#qualification-record) for passes and untested configurations.

Gate: offline usage and supported network modes independently usable, no accidental exposure or unrelated host changes.

Qualification is complete for the tested Phase 5 configurations. Physical LAN bridging, native Windows WinNAT traffic and bare-metal Linux remain outside the qualified matrix. Final acceptance remains with the owner.

## Phase 6 — End-user tooling
- [x] Bash/PowerShell launch scripts for the guest image recipes. clear CLI help/diagnostics. [Packaged launch commands](QuickStart.md)
- [x] Safe writable disk creation from pristine artifacts; graceful shutdown and host exit documentation. [Lifecycle qualification](Phase6Qualification.md)
- [x] Test actual standalone executables outside the source tree with no SDK or optional network tools in the launch environment. [Platform coverage and limitations](Phase6Qualification.md)
- [x] Qualify recipe-independent `machine.conf`, both boot paths, legacy migration and independent NE2000 presence, identity and attachment. [Refinement evidence](Phase6MachineQualification.md)
Gate: new user extracts release and logs in using instructions alone.

## Phase 7 — Public documentation
- [x] README covers the current quick start, image recipes, architecture, clocks, networking, build commands, limits and licensing.
- [x] Link current build, networking, troubleshooting, architecture and qualification guides. Ship the generated `machine.example.conf`.
- [x] Preserve historical evidence and use current architecture and recipe terminology in the public guides.
- [x] Review upstream licensing, corresponding-source and distribution requirements. [Release handoff](Distribution.md)
Gate: verified documentation for actual commands and current scope.

[Phase 7 validation and archive replay](Phase7Documentation.md)

## Phase 8 — Final acceptance
- [x] Clean container rebuild of BIOS and all recipe images. [Build comparison](Phase8Qualification.md#clean-builds-and-host-bundles)
- [x] Stage and check all seven local release-candidate archives and the matching source and notices. [Candidate evidence](Phase8Qualification.md)
- [ ] Native Windows without WSL, Docker or TAP for offline operation. [Owner replay](Phase8OwnerReplay.md)
- [ ] Native bare-metal Linux outside WSL2. [Owner replay](Phase8OwnerReplay.md)
- [x] Run all four recipes with the exact packaged single-file hosts in deterministic and real-time modes. Exercise both boot methods, all Ethernet hardware states and authenticated serial and Telnet. [Package replay evidence](Phase8Qualification.md)
- [x] Verify attached TAP on Windows and WSL2, isolated Linux NAT, SSH in the passing combinations, disk locking, migration, persistence and guest halt. [Package replay evidence](Phase8Qualification.md#real-time-exact-archive-tests)
- [x] Verify native Windows interactive login, guest halt and Ctrl+] after direct Linux boot. [Windows console evidence](Phase8Qualification.md#deterministic-exact-archive-tests)
- [x] Correct the BusyBox BIOS console stall and verify Windows interactive login, halt and Ctrl+] in both clock modes. [Corrected package replay](Phase8Qualification.md#corrected-busybox-package-replay)
- [x] Verify real-time password SSH on native Windows `debian-fast` with the exact candidate. [OpenSSH replay](Phase8Qualification.md#real-time-exact-archive-tests)
- [x] Review frozen source against the accepted audit and record the remaining platform gaps and uncertainties. [Source review](Phase8Qualification.md#frozen-source-review)
Gate: owner accepts exact revision/artifacts.

## Phase 9 — v1.0
- [ ] Prepare win-x64 and linux-x64 host archives, separate BIOS and four compressed guest artifacts.
- [ ] SHA256SUMS, manifests, provenance, applicable source/licensing materials; verify archives.
- [ ] Owner explicitly approves tag and GitHub release; no large binaries in Git history.

## Phase 10 — Companion reference manual (after v1.0)
Working title: *How an x86 PC Boots: From the reset vector to the first Linux shell*.
- [ ] Pin released source revision and audience.
- [ ] Explain minimal PC, CPU state/decoding, segmentation, protection, paging/PAE/TLB, exceptions, x87, motherboard buses/devices, reset, BIOS, MBR, GRUB, kernel, userspace and login.
- [ ] Each chapter: architectural problem, actual source implementation, diagrams, reference documentation, runnable experiment and expected observations.
- [ ] Distinguish functional model from physical timing/electrical/microarchitectural reproduction.
- [ ] Technical review and publication.

Deferred: older CPU profiles, Turtel 64, MIPS/RISC-V, NativeAOT, C port, FPGA, recursive Turtels, CI infrastructure.

**Correctness is a requirement. Simplicity is a virtue. Readability is a deliverable. Performance is a discovery.**
