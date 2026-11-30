# Autonomous development assignment — SD-X86 Stages 1 and 2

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
