# Inside SD-x86

## Source boundaries

| Component | Role | Start reading |
|---|---|---|
| `Turtel.x86` | Executes scalar i686 and x87 instructions, translates addresses and delivers faults and interrupts. | [Instruction path](ProcessorProfile.md#reading-the-instruction-path) |
| `SDx86.Machine` | Connects the processor to physical RAM, ROM, port I/O and scheduled device events. | [Board scheduler](../src/SDx86.Machine/AtMachine.cs) · [Physical memory map](../src/SDx86.Machine/BoardMemory.cs) · [Port bus](../src/SDx86.Machine/AtPortBus.cs) |
| `SDx86-BIOS` | Supplies the 64 KiB firmware image and the real-mode services used during bootstrap. | [NASM entry and POST](../src/SDx86-BIOS/sd-x86-bios.asm) · [Firmware contract](Stage2Contracts.md#sdx86-bios-and-boot) |
| `SDx86.Host` | Loads machine configuration and boot files, opens the raw disk, and exchanges serial bytes and optional Ethernet frames with the host. | [Host entry point](../src/SDx86.Host/Program.cs) · [Machine configuration](MachineConfiguration.md) |

The board combines an A20 gate, dual PICs, a PIT, a CMOS RTC, a COM1 UART, legacy ATA PIO and an optional ISA NE2000. Guest code reads and writes the device registers through the normal machine interfaces. [Board specification](DevelopmentSpecification.md#motherboard-and-host) · [ATA and Ethernet contracts](Stage2Contracts.md)

## Follow a BIOS boot

1. The Turtel processor starts at the reset vector, physical `0xFFFFFFF0`. The board maps the end of the BIOS ROM there and also exposes the conventional ROM at `0xF0000`.
2. The BIOS initializes real-mode state and the device interfaces used during bootstrap. It initializes COM1, so the first firmware output appears on the serial console. The disk bootstrap reads sector zero through ATA PIO, checks its boot signature and transfers control to `0000:7C00`.
3. GRUB in the prepared disk image finds Linux and its initramfs when supplied. It hands control to the kernel. Linux discovers the board through the available firmware information and device interfaces, mounts the root filesystem and starts userspace.
4. The guest starts a serial login service. A Debian shell writes to its disk filesystem. The BusyBox recipe starts a RAM filesystem and loses its in-session changes when it halts. [Boot and login evidence](GuestRecipes.md#recipe-acceptance)

With `method=linux`, the [direct loader](../src/SDx86.Host/Boot/LinuxBoot.cs) prepares the Linux boot parameters and enters the kernel in protected mode. This is useful for studying the kernel entry path and for a diskless BusyBox example. The BIOS path exercises firmware and the disk bootstrap. [Boot configuration examples](MachineConfiguration.md)

## Clocks and the host boundary

The deterministic scheduler advances virtual time at interpreter boundaries and wakes a halted guest for scheduled events. In real time the host samples elapsed monotonic time and advances the same board devices accordingly. The guest's serial and Ethernet input enter through the UART and NE2000. Host TAP bridges, routing and NAT belong to the host network tools. IP addresses and login services belong to the guest. [Clock model](ClockModes.md) · [Network setup](Networking.md)
