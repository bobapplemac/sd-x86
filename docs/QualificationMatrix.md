# Stage 1 and 2 qualification matrix

The [specification](DevelopmentSpecification.md) governs acceptance. The [engineering log](EngineeringLog.md) records exact tool and fixture versions, test results and outstanding evidence. The [processor profile](ProcessorProfile.md) tracks instruction and system coverage. G0 and G1 are provisionally accepted. G2 remains open. The planned disk, BIOS and network interfaces are in the [Stage 2 platform contracts](Stage2Contracts.md).

## Stage 1

| Criterion | Status | Evidence or remaining demonstration |
|---|---|---|
| S1-01 | Demonstrated on Windows and Ubuntu WSL2 | The production CLI booted the pinned Linux 6.1.175 bzImage through the documented 32-bit entry. |
| S1-02 | Demonstrated on Windows and Ubuntu WSL2 | Both boots initialized memory management and reached userspace. The Windows early log captures memory-zone setup, supervisor write protection and SLUB. |
| S1-03 | Demonstrated on Windows and Ubuntu WSL2 | Linux counted over 7,300 IRQ0 deliveries and scheduled the validation program's parent and child. A verbose boot selects one-shot PIT timing while Linux's PIT clocksource still assumes periodic mode. The watchdog warning is documented under timing diagnostics. |
| S1-04 | Demonstrated on Windows and Ubuntu WSL2 | The unmodified Linux kernel started BusyBox 1.36.1. |
| S1-05 | Demonstrated on Windows and Ubuntu WSL2 | The production CLI took commands through COM1 and returned their output to the host. |
| S1-06 | Demonstrated on Windows and Ubuntu WSL2 | The guest check forks, runs the child and waits for its exit. Multiple shell commands also ran to completion. |
| S1-07 | Demonstrated on Windows and Ubuntu WSL2 | The shell wrote and read /tmp/ticks in the initramfs. |
| S1-08 | Demonstrated on Windows and Ubuntu WSL2 | The guest validated integer results and the raw x87 1/3 result. Scoped x87 qualification is tracked in S1-10. |
| S1-09 | Demonstrated on Windows and Ubuntu WSL2 | The guest verified its ring-3 selector, copy-on-write isolation and the Linux signal from ring-3 HLT. |
| S1-10 | Provisionally qualified | Independent evidence covers decoder and scalar operations, protected/VM86 transitions, classic/PSE/PAE paging, exceptions and restart, x87 numeric and architectural state, PIC/PIT/RTC/UART device behavior and deterministic scheduling. G1 records the exact suite totals and residual uncertainties. |
| S1-11 | Demonstrated on Windows and Ubuntu WSL2 | Two fresh Linux-host fixture builds agreed. The pinned kernel reached an interactive shell on both hosts with the base and validation archives. |
| S1-12 | Demonstrated for the fixture boot path | Upstream Linux and BusyBox build from verified sources with configuration changes. The supplemental archive adds an original guest check program. Owner source review remains pending. |

## Stage 2

| Criterion | Status | Evidence or remaining demonstration |
|---|---|---|
| S2-01 | Demonstrated on Windows and Ubuntu WSL2 | CPU reset enters the high ROM alias and transfers to the SD-BIOS POST in real mode. Directed checks cover the reset state and board fast reset. |
| S2-02–S2-05 | Demonstrated on Windows and Ubuntu WSL2 | SD-BIOS POST and BIOS service checks pass. The official Debian GRUB binary conventionally cold-boots the pinned Stage 1 kernel and initramfs from ext2 through SD-BIOS and ATA. |
| S2-06 | Demonstrated on Windows and Ubuntu WSL2 | The unmodified stock Debian 6.1.0-47-686-pae kernel starts through SD-BIOS, ATA and packaged GRUB. Later userspace milestones remain open. |
| S2-07 | Partial | The Ubuntu WSL2 diagnostic boots the installed ext4 filesystem and runs stock systemd. Production completion on both hosts is pending. |
| S2-08 | Open | Authenticated serial login on SD-X86. The QEMU reference passes. |
| S2-09 | Partial | Two raw sectors survive PIO write, flush, file reopen and a fresh ROM boot on Windows and Ubuntu WSL2. QEMU matches the full output image. Debian filesystem persistence remains open. |
| S2-10 | Partial | NE2000 register, remote DMA, receive ring, transmit and IRQ evidence. Binding the standard Debian `ne` driver during the installation test remains open. |
| S2-11–S2-14 | Open | Isolated bidirectional IP, ping and independent-peer SSH in both directions. |
| S2-15–S2-16 | Open | Debian package installation, guest native GCC compile and run. |
| S2-17 | Open | Normal shutdown and subsequent cold boot on SD-X86. The QEMU reference passes. |
| S2-18 | Demonstrated on Windows and Ubuntu WSL2 | All Stage 1 directed, independent reference and production direct-boot regressions passed after the Stage 2 implementation. |
| S2-19 | Partial | Managed firmware and GRUB boot on both hosts. Independent frame exchange passed through Linux TAP and through the isolated loopback backend on Windows and Ubuntu WSL2. Full IP and SSH tests remain open. TAP-Windows6 requires a dedicated test adapter for frame qualification. |
