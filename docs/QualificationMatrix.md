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
| S2-07–S2-08 | Demonstrated on Windows and Ubuntu WSL2 | The production cold boot mounted ext4 through the stock ATA driver, reached the normal multi-user systemd target and authenticated the real serial login on both hosts. |
| S2-09 | Demonstrated on Windows and Ubuntu WSL2 | Two raw sectors survived PIO write, flush, file reopen and a fresh ROM boot on both hosts. The installed Debian guest also wrote and synced an ext4 marker, shut down and read it back in a fresh VM using the same raw disk on each host. |
| S2-10 | Demonstrated on Ubuntu WSL2 | The stock Debian `ne` driver bound the emulated NE2000 at 300h and IRQ5. Directed groups and independent ROMs cover registers, remote DMA, receive ring, transmit and IRQ. |
| S2-11–S2-13 | Demonstrated on Ubuntu WSL2 | The private TAP subnet passed three pings in each direction. Independent Ubuntu OpenSSH authenticated and ran a command under the guest's normal OpenSSH server. |
| S2-14 | Open | The original receive ring stopped when its boundary register encoded the first page's predecessor. The corrected register state passes the directed and QEMU checks. The full stock Debian SSH replay is pending. |
| S2-15–S2-16 | Demonstrated on Windows and Ubuntu WSL2 | Installed and executed verified Debian `hello` 2.10-3 i386. Guest GCC compiled and ran a native C program. |
| S2-17 | Demonstrated on Windows and Ubuntu WSL2 | Both production guests completed normal systemd shutdown and subsequently cold-booted through SD-BIOS and official GRUB to an authenticated serial shell from the same image. |
| S2-18 | Demonstrated on Windows and Ubuntu WSL2 | All Stage 1 directed, independent reference and production direct-boot regressions passed after the Stage 2 implementation. |
| S2-19 | Partial | Both hosts reached Debian through SD-BIOS and official GRUB with authenticated serial login and cold persistence. Linux TAP passed frame exchange, IP, ICMP and inbound SSH. Independent frame exchange passed through isolated loopback on both hosts. The full Linux outbound SSH replay is pending. TAP-Windows6 requires a dedicated test adapter for frame qualification. |
