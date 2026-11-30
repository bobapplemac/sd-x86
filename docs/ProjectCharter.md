# Project charter — approved initial scope

SD-X86 is an original minimalist PC-compatible virtual computer, initially powered by Turtel 686. Turtle Integration Labs is the project brand. C#/.NET 10, MIT, Windows x64 and Linux x64, cross-platform CLI. The processor is independent of the motherboard and firmware. We model software-visible architectural behavior and functionally compatible peripheral timing, not physical silicon or a particular commercial motherboard.

Priorities: architectural correctness; exceptional human readability; simplicity; rigorous reproducible qualification; education; practical interoperability. Performance is not an initial objective. Correctness is a requirement. Simplicity is a virtue. Performance is a discovery.

Stage 1: unmodified Linux 6.1 source with appropriate configuration, BusyBox initramfs, documented direct 32-bit boot, interactive UART shell. Stage 2: full headless PC firmware for the defined board, reset-vector cold boot through BIOS and stock GRUB to Debian 12 i386, persistent ATA storage, serial and Ethernet. Stock kernel preferred, driver enablement permitted. Both stages require independent architectural evidence beyond OS boot.

Non-goals: SIMD (MMX/SSE+), x86-64, SMP, physical cycle timing, pipelines/speculation/out-of-order execution, binary translation, virtualization acceleration, VGA, graphical frontend, PCI/PCIe, USB, ACPI/UEFI, sound, historical processor profiles, universal firmware compatibility, per-device dedicated threads, C/HDL/PLC ports and learned hardware discovery. No performance acceptance threshold. Scope changes require owner approval except explicitly delegated choices and ordinary glue logic.

Future Stage 3: earlier x86 processor profiles with independent qualification. Future Stage 4: broader ISA/chipset hardware and historical firmware/OS compatibility. Neither is authorized now. Option B autonomy applies to both initial stages; human source acceptance and formal release reserved to owner.
