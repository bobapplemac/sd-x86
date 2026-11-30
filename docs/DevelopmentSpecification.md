# Development specification — approved baseline, detailed contracts pending

## Processor

Turtel 686 implements an independent classical IA-32 scalar P6-compatible architectural profile, not physical Pentium Pro microarchitecture. One CPU, little endian, 32-bit linear addresses, proposed 36-bit physical addressing with PAE. CPUID vendor `TurtelInside` (12 bytes), family 6, proposed model 1 and stepping 0. Do not misrepresent optional capabilities. Reconcile exact identity and feature leaves against Intel documentation and guest behavior before freezing. A qualified profile shall be explicit about all omissions and permitted implementation choices.

Implement real, protected and virtual 8086 modes; 8/16/32-bit operands; 16/32-bit effective addressing; prefixes, ModR/M and SIB; all scoped scalar instructions and encoding variants; general, segment (including hidden state), control and debug registers; EFLAGS; descriptor tables, limits, access checks, privilege levels 0–3, gates, task state and hardware task switching; conventional paging, PSE and PAE including access/dirty bits and page fault semantics; reset, software/hardware interrupts, NMI, faults/traps/aborts, precise restart and partial completion; CPUID, TSC and applicable MSRs. Specify atomic operations, LOCK semantics, repeated strings, interrupt inhibition, halted wakeup and architectural memory/I/O ordering. Handle invalid encodings and unsupported facilities according to the chosen profile, including #UD/#GP where required. Omitted cache hardware does not excuse incorrect cache-control instruction privilege/exception semantics. Optional APIC/SMM/MCE/performance counter facilities are initially omitted; investigate required architectural implications, do not silently omit required behavior.

x87: eight 80-bit registers and stack semantics, control/status/tag words, precision and rounding, exceptions and masking, environment save/restore, conversions, arithmetic and transcendental operations. Do not rely on double for extended precision. BigInteger and standard managed arithmetic allowed. Specify numerical bounds and permitted variations for approximate/transcendental instructions, exceptional formats and architectural state. Independent references such as SoftFloat supplement, not replace, the full x87 contract.

Use straightforward sequential interpretation. No host virtualization, guest syscall interception, native guest execution, dynamic code generation, pipelines or speculative/out-of-order machinery. Instruction boundaries are not necessarily atomic: preserve interruptible strings and fault-visible effects. Document defined behavior, permitted alternatives, undefined results, invalid encodings, unsupported extensions and uncertainty separately.

## Motherboard and host

Architectural device compatibility only. Direct RAM/ROM data structures, no DRAM chip simulation. Configurable RAM, default 256 MiB; conventional AT low-memory layout, reserved regions, reset ROM aliasing, defined unmapped memory/I/O behavior. Do not allocate entire physical address space. Define exact memory and port map during planning. Stage 1 requires CPU/FPU, RAM, dual PIC, PIT, RTC and UART. Stage 2 adds firmware ROM, reset/A20 glue, ATA and Ethernet. Proposed resources:

| Component | Ports | IRQ |
|---|---|---|
| 8259A primary | 20–21h | CPU INTR |
| 8259A secondary | A0–A1h | cascade IRQ2 |
| 8254 PIT | 40–43h | 0 |
| MC146818 RTC/CMOS | 70–71h | 8 |
| 16550A COM1 | 3F8–3FFh | 4 |
| ATA primary | 1F0–1F7h, 3F6h | 14 |
| NE2000 | 300–31Fh | 5 (configurable) |

These are proposed conventional addresses, not frozen board details. Device contracts include register behavior, side effects, interrupts, access widths and functionally compatible timing. Specify deterministic synthetic CPU time and relationship of TSC, PIT and RTC; scheduled events, halt fast-forward and optional wall-clock pacing. Host I/O may be asynchronous but admit events deterministically under controlled inputs; no dedicated thread per device requirement. Define reset and shutdown behavior. No dependence on actual host scheduling for deterministic guest time.

## Stage 1 — direct RAM boot

Implement official Linux x86 32-bit boot protocol in separate loader: parse image, load kernel/initramfs, construct boot_params/E820, initialize GDT and required protected-mode state, supply command line and transfer control. Follow exact documented constraints. Linux 6.1 LTS, 32-bit i686 configuration, unpatched sources; BusyBox initramfs with reproducible build provenance. UART COM1 serial 115200 8N1, host terminal I/O only through device; normal interactive terminal behavior, no host guest-shell interception. Example CLI (illustrative): `sd-x86 --memory 256M --kernel bzImage --initrd rootfs.cpio.gz --append 'console=ttyS0,115200 rdinit=/bin/sh'`.

## Stage 2 — full headless PC

SD-BIOS is a standalone MIT raw ROM built primarily using NASM, optional freestanding C where justified. Execute guest code from reset vector. Provide POST, board initialization, IVT/BDA, memory reporting/E820, equipment/time/system services, serial console and BIOS console redirection as needed, ATA detection, CHS and extended disk services, conventional bootstrap/boot selection. Establish full service inventory needed for defined board and official GRUB; full BIOS means complete for this headless platform, not universal PC firmware. No host interrupt interception. No VGA/keyboard hardware dependency. Support external firmware image mapping; arbitrary third-party BIOS compatibility deferred. Retain direct boot for diagnostics, not cold-boot acceptance.

ATA: primary legacy PIO channel, initially one raw disk image, 512-byte logical sectors, CHS and LBA28, IRQ14; documented IDENTIFY, commands, status/error and data transfer semantics, persistence and flush behavior as advertised. No DMA/UDMA, ATAPI or secondary channel initially. Guest manages filesystem and partitions. Safely handle bounds and host errors. Select image size within advertised geometry/addressing limits.

Ethernet: NE2000/DP8390 preferred; register pages, command processing, packet RAM, receive ring, local/remote DMA semantics (not system DMA controller), MAC/filter, transmit/receive, errors and IRQ. Investigate virtio-net MMIO with descriptor queues, negotiation, guest-memory access and discovery requirements if justified; no mandatory second controller or PCI. If selected instead, qualify that controller fully and explicitly record NE2000 deferral; do not claim NE2000 compatibility. Raw Ethernet backend separate from controller. Guest owns protocol stack. Linux TAP first, established Windows layer-2 backend subsequently, isolated in-memory backend useful for deterministic tests. Opt-in external connectivity. No new Windows kernel driver by default.

Debian 12 i386, official BIOS GRUB, stock userspace/systemd/OpenSSH; official kernel preferred. Verify exact binary kernel configs for ATA, ISA NIC, serial, timer and interrupts. D07 permits documented configuration-only rebuild or compatible unmodified driver if needed. No kernel/driver logic patches. A preinstalled disk prepared independently is acceptable. Normal config (serial GRUB/getty, initramfs modules, network) allowed. Installer boot optional. Example CLI: `sd-x86 --memory 512M --bios sd-bios.bin --disk debian12.img --network tap:tap0`.

## Acceptance criteria

| ID | Demonstration |
|---|---|
| S1-01 | Documented direct kernel load and entry |
| S1-02 | Kernel memory management initializes |
| S1-03 | Timer interrupts and scheduling |
| S1-04 | BusyBox userspace starts |
| S1-05 | Interactive bidirectional serial console |
| S1-06 | Multiple processes execute and terminate |
| S1-07 | RAM filesystem works |
| S1-08 | Integer and x87 guest programs pass |
| S1-09 | User/kernel privilege separation |
| S1-10 | Independent scoped architectural and peripheral qualification |
| S1-11 | Reproducible fixture build and boot on Windows/Linux |
| S1-12 | No guest patches or compatibility hacks |
| S2-01 | Architectural reset |
| S2-02 | SD-BIOS ROM executes |
| S2-03 | POST and memory reporting |
| S2-04 | BIOS ATA detection and reads |
| S2-05 | Official GRUB conventional disk boot |
| S2-06 | Debian kernel starts under D07 policy |
| S2-07 | systemd initializes normally |
| S2-08 | Serial login |
| S2-09 | Disk reads/writes and persistence |
| S2-10 | Selected qualified Ethernet device recognized by standard driver |
| S2-11 | Bidirectional IP connectivity |
| S2-12 | Guest pings independent system |
| S2-13 | Independent system SSH into guest |
| S2-14 | Guest SSH into independent system |
| S2-15 | Debian package installation |
| S2-16 | Guest GCC compiles and executes native program |
| S2-17 | Shutdown and subsequent cold boot |
| S2-18 | All Stage 1 regressions remain passing |
| S2-19 | Windows/Linux host qualification, networking backend status explicitly recorded |

Source review remains mandatory for final owner acceptance. Qualification requires evidence beyond OS boot. Do not claim results not demonstrated.

## Future scope (not authorized)

Earlier Turtel 586/486/386/286/186/86/88 and optional 87/287/387 FPU profiles. Derive from 686 while accounting for historical semantics, not just disabling instructions. Runtime selection preferred when needed. Later 8042, VGA, 8237 DMA, floppy, speaker, mouse, additional UART/ATA, ISA PnP and chipset support as justified. FreeDOS, NetBSD, Windows 3.1/95/NT and independent BIOS images are potential subsequent targets. No premature abstractions for these.
