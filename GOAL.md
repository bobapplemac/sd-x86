# Current assignment — SD-x86 Phase 8 final acceptance

Verify the accepted Phase 7 revision `1c3639fe31fb08123172a9fd5eff6341b3880c08` through clean builds, exact-package acceptance and preparation of release and corresponding-source materials. Freeze production behavior and established interfaces. Preserve historical evidence and record owner-dependent platform checks. The owner retains final source acceptance and publication. [Phase 8 roadmap](docs/Roadmap.md#phase-8--final-acceptance)

## Completed Phase 7 public documentation

Complete the public guides against the packaged launchers and the Phase 6 evidence. Use guest image recipe terminology, document `--config-help` and publish the generated example with the host packages. Record source and notice requirements for later release review. Preserve qualification evidence, and leave the Phase 8 acceptance and formal release decisions to the owner. [Phase 7 roadmap](docs/Roadmap.md#phase-7--public-documentation)

## Completed Phase 6 end-user tooling

Refine the native launchers and persistent machines from Phase 6 baseline `c28e5d0` before beginning Phase 7. Image recipes supply creation media. A saved machine uses the host's single `machine.conf` parser and its own boot files. Support BIOS and direct Linux boot, independent NE2000 presence and TAP attachment, and legacy migration with disk and identity preservation. New machines default offline. Launch respects the configured attachment. Preserve acknowledgement for host bridge and NAT setup, serialized real-time qualification, scratch-disk cleanup and earlier artifacts and evidence. Final acceptance and release publication remain with the owner. [Phase 6 roadmap](docs/Roadmap.md#phase-6--end-user-tooling)

## Completed Phase 5 assignment

Implement and qualify the [approved Phase 5 networking requirements](docs/Roadmap.md#phase-5--networking) from `e3bfaec`. Provide offline, disconnected, host-only and bridged operation, plus NAT where practical. Reuse the existing TAP backends and support all four profiles. Preserve the accepted guest configurations, timeout allowances, default-offline workflow and historical evidence. Require acknowledgement for host bridge and NAT provisioning. Qualify Windows and Linux, serialize real-time runs and preserve disposable-disk cleanup. Record host and physical-network limits. Final acceptance remains with the owner.

## Accepted assignment — SD-x86 Phase 4 supplement

The owner accepted the supplemental `debian-fast` assignment at `37cc5d64cdb7abdee1472f601d653b2005e6f6be` on 3 December 2026. The approved [Phase 5 networking requirements](docs/Roadmap.md#phase-5--networking) carry forward all four guest profiles.

Research, build and qualify `debian-fast` as the fourth guest profile for trusted educational labs. Preserve the Phase 4 baseline `4767a64151ea7abcf725f07968cd07fd18b9b65a`, the other profiles, production source and prior evidence. Start from the earlier `i386_defconfig` experiment. Compare boot and application workloads on native Windows under equivalent conditions. Evaluate guest configuration only and document security and functionality trade-offs. Qualify on the published Windows x64 and Ubuntu WSL2 executables in both clock modes, including authenticated serial, Telnet and SSH, signed Debian packages, persistent storage and clean restart. Keep offline defaults, the 900/600 guest deadlines and ordinary process isolation. The owner retains final acceptance and release publication. [Roadmap](docs/Roadmap.md#phase-4-supplement--debian-fast)

## Completed Phase 4 assignment

Build and qualify the official `busybox`, `debian-stock` and optimized `debian` guest profiles under the [approved Phase 4 roadmap](docs/Roadmap.md#phase-4--guest-profiles). Start with a controlled comparison of the matching official PAE and non-PAE Debian kernels, then measure tailored kernel and guest configuration changes. Preserve the production machine and the Phase 3 build and qualification baseline `0cbe7af`. Validate the profiles using the published Windows and Linux executables. Compare emulated guests serially for performance and run real-time acceptance with one guest per physical host.

## Completed Phase 3 assignment

Implement the repository organization and reproducible build workflow in the [approved roadmap](docs/Roadmap.md#phase-3--repositorybuild). Provide GNU Make entry points, portable self-contained host publishing, containerized BIOS and guest builds, clean artifacts, and verification on Windows and Linux. Preserve production behavior and the accepted Phase 2 baseline `2e88adc330e52346a424cfec893fb5e20edb2bad` and qualification handoff `cf4f9db7a902dd4a572deb633d3addbf5ea93c28`. Final release publication remains with the owner.

## Accepted Phase 2 assignment

Refine the qualified source under Phase 2 of the [approved roadmap](docs/Roadmap.md#phase-2--source-refinement). The [consolidated source audit](docs/reviews/Consolidated-Source-Audit.md) records approved dispositions, corrections, validation and remaining work. This assignment preserves the qualified Stage 1 and Stage 2 behavior and historical evidence. The owner retains final source acceptance.

## Historical autonomous development assignment — SD-X86 Stages 1 and 2

Establish, implement and qualify the initial SD-X86 computer powered by Turtel 686, according to the approved charter, decision register, development specification, validation strategy and roadmap. Both stages are authorized. Read AGENTS.md. No implementation exists in this seed.

## Planning gate (provisional, autonomous)

Research primary historical and current architectural references. Establish exact scoped P6 scalar capabilities, CPUID leaves/feature bits, physical address semantics, MSRs, debug facilities, x87 accuracy contracts, exception and reset semantics, and instruction encoding inventory. Reconcile omitted optional facilities with architectural behavior and Debian requirements. Define the virtual clock, interrupt boundaries, memory and port map, device compatibility contracts, firmware ABI and validation matrix. Investigate actual Debian 12 kernel configurations (ISA NE2000, legacy ATA, serial and interrupt/timer support), unknown CPUID vendor handling, and stock GRUB boot on a serial-only PC. Investigate virtio-net MMIO versus NE2000, preserving the legacy preference unless evidence justifies an alternative. Select independent test sources, license-compatible tools and reproducible fixture preparation. Record exact versions, references and unresolved items. Establish an explicit provisional planning gate; proceed autonomously when requirements are adequately defined. Do not wait for ordinary approval.

## Stage 1

Implement Turtel 686 and essential devices, deterministic scheduling, direct documented Linux 32-bit boot and serial CLI. Qualify the scoped CPU including real/protected/v8086 modes, system behavior and x87, not merely the instructions observed in boot. Build unpatched Linux 6.1 and BusyBox fixtures reproducibly. Reach interactive serial shell and pass all applicable Stage 1 criteria in the specification and validation strategy. Qualify Windows and Linux hosts. Record evidence and continue into Stage 2 once Stage 1 is provisionally qualified.

## Stage 2

Implement persistent ATA PIO, SD-BIOS ROM and conventional reset-to-GRUB boot, plus Ethernet controller and host backend. Prefer NE2000; investigate virtio-net MMIO as authorized in D04/D10. Boot Debian 12 i386 with stock userspace and official GRUB; stock kernel preferred, configuration-only driver enablement permitted under D07. Verify serial login, persistence, guest networking and SSH in both directions, package installation and native guest compilation. Qualify Linux TAP first and investigate/qualify Windows networking subsequently. Preserve Stage 1 direct boot and regressions. A preinstalled image is acceptable; installer boot is optional. Do not substitute direct boot for cold-boot acceptance.

## Workflow and completion

For each coherent package establish the contract, implement the smallest readable solution, run directed and independent tests, investigate failures, record evidence and commit/push validated progress. Do not stop merely because planning, a test suite, BusyBox, Stage 1, firmware or Debian login is complete. Continue through both stages until all required qualification is demonstrated or genuine blockers/resource limits prevent further meaningful progress. Do not weaken requirements to report completion. If an isolated owner decision is needed, continue independent eligible work. Stages 3/4 and research offshoots remain unauthorized.

Final handoff: exact Git revision and remote push status, component/feature inventory, build and boot reproduction commands, kernel configuration delta, test results and skips with reasons, independent reference versions, Windows/Linux host matrix, network and persistence evidence, performance observations if measured, known uncertainties, blocked criteria, review queue and recommended next steps. Final human source acceptance and formal release are reserved to owner. Report provisional qualification separately from owner acceptance.

## Historical assignment for real-time Debian

Production is frozen at `f6fd9c5d2060d22527d23e9d60794b1ef32ef63b`. The performance investigation is concluded. Preserve the existing performance and architecture evidence. Investigate production behavior only when concrete evidence shows a processor, board, device or clock defect.

Keep the default Debian image as the permanent compatibility reference. On a separate derivative, diagnose the serial-device and login deadlines and make supported guest configuration adjustments tied to observed failures. Keep the official Debian kernel, drivers, binaries, PAM, authentication, password hashing and isolation. Preserve the real-time clock contract. Record every fixture change and its reproduction procedure.

Develop and diagnose first on native Windows. Once the guest configuration works, demonstrate real-time Stage 2 on Windows and WSL2, including SD-BIOS and GRUB, authenticated serial, native C, a Debian package, native TAP, ICMP and authenticated SSH in both directions, normal shutdown, cold restart and persistent ext4 readback. Characterize interactive shell responsiveness and guest elapsed-time accuracy. Reuse qualification already established for the frozen production implementation. Final source acceptance and releases remain owner decisions.
