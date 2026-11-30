# Stage 1 and 2 engineering log

## Provisional planning decisions

| ID | Selection and rationale | Alternatives and impact | Review status |
|---|---|---|---|
| P01 | D01. Use the model 1, stepping 0 reset signature `00000610h`. Use the Intel P6 reset state, including hidden CS base `FFFF0000h`. | Initial code executes at physical `FFFFFFF0h`. The first far transfer reloads the real-mode base. CPUID feature inventory and advertisement remain open. | Provisional for WP01 |
| P02 | D04/D05. Use RAM at `00000000h..0009FFFFh` and from `00100000h` up to the configured exclusive RAM end. Map an optional 64 KiB ROM at `000F0000h..000FFFFFh` and `FFFF0000h..FFFFFFFFh`. | The area between conventional RAM and ROM is reserved. Absent memory reads return FFh, writes to it or ROM are discarded. A20 starts enabled and, when disabled, clears address bit 20 before decoding. This makes the high reset alias reachable with the chosen reset convention. Board reset wiring, firmware and E820 still require implementation. The current RAM uses a single managed array and defaults to 256 MiB. | Provisional for WP01 |
| P03 | D04/D07/D10. Retain NE2000 as the Stage 2 candidate. Debian's bookworm package list for `linux-image-6.1.0-47-686-pae-unsigned` includes both `ne.ko` and `pata_legacy.ko`. Linux v6.1 `ne.c` accepts explicit I/O and IRQ module parameters. | Virtio MMIO also has a module in this package, but a board without ACPI or Device Tree would have to qualify Linux command-line instantiation and implement guest-memory queues. No stock-driver availability advantage has been shown. No kernel configuration delta is established. | Provisional pending exact package config and guest probes |
| P04 | D01/D06. Retain the vendor string `TurtelInside`. Linux v6.1 `get_cpu_vendor` logs a warning and chooses `default_cpu` for unknown vendor strings. | Source inspection demonstrates fallback. Kernel startup and vendor-dependent features require guest evidence. | Provisional pending boot |

## Reference evidence

- Intel Pentium Pro manuals, January 1996, orders [242691-001 and 242692-001](https://www.rcollins.org/intel.doc/686Manuals.html). Intel SDM vol. 3B [253669-087, table 24-10](https://cdrdv2-public.intel.com/850979/253669-087-sdm-vol-3b.pdf#page=458) provides the specific WP01 reset expectations. Undefined EFLAGS bits are chosen zero in this implementation. The x87 hardware-reset values differ from FINIT and are deferred with x87 state.
- Linux v6.1 [direct 32-bit boot protocol](https://www.kernel.org/doc/html/v6.1/x86/boot.html#bit-boot-protocol) and [generic vendor initialization](https://github.com/torvalds/linux/blob/v6.1/arch/x86/kernel/cpu/common.c).
- Debian bookworm [i386 package file list for kernel ABI 6.1.0-47-686-pae](https://packages.debian.org/bookworm/i386/linux-image-6.1.0-47-686-pae-unsigned/filelist), Linux v6.1 [NE2000 driver](https://github.com/torvalds/linux/blob/v6.1/drivers/net/ethernet/8390/ne.c) and [Virtio Kconfig](https://github.com/torvalds/linux/blob/v6.1/drivers/virtio/Kconfig).
- GNU GRUB 2.12 [manual, serial console](https://www.gnu.org/software/grub/manual/grub/grub.pdf#page=59). Configure explicit COM1 and both serial input and serial output. A boot fixture must demonstrate which BIOS services the packaged GRUB actually calls. Keep INT 10h/16h and other early firmware behavior under test even with a serial terminal.
- Berkeley [SoftFloat Release 3e](https://www.jhauser.us/arithmetic/SoftFloat.html) is a candidate test-only arithmetic reference with a BSD-style license. Its extended precision and reduced-precision rounding modes cover basic arithmetic. x87 stack, faults, formats, environment and transcendental bounds still need separate evidence. No reference code or binaries are bundled.

## Qualification evidence

| Scope | Evidence | Result |
|---|---|---|
| WP01 reset registers and ROM map | Windows x64 10.0.26200, .NET SDK 10.0.401, runtime 10.0.12. `dotnet build SDX86.slnx -c Release --no-restore`, then `dotnet run -c Release --no-build --project tests/SDX86.Checks`. | Six directed checks passed. The ROM fixture executes a far jump through both ROM aliases, a register-immediate MOV, and a NOP through the production interpreter. A truncated instruction preserves state and reports the current execution limit. |
| S2-01 | The same reset check and synthetic ROM. | Partial. Debug, task, timestamp and x87 reset state and independent execution comparison remain open. |
| G0/G1/G2 | No stage gate has been passed. | G0 requires a full scoped encoding and system contract, x87 numerical bounds, device and firmware contracts, and pinned fixture and oracle procedures. All OS and full stage demonstrations remain open. |

The checks are standalone and have no external package dependencies. Run `dotnet run -c Release --project tests/SDX86.Checks` in a regular developer environment. In the restricted Windows environment, implicit restore could not read the profile NuGet directory. The successful run first restored with `dotnet restore SDX86.slnx --configfile local/offline-nuget.config -p:NuGetAudit=false` using an ignored local configuration containing `<configuration><packageSources><clear /></packageSources></configuration>` and permission to read the standard .NET settings folders. This has no effect on guest behavior.

## Owner review queue

No owner decision is required for the current increments. Review the reset and A20 convention, provisional NIC selection and source readability during source review. Final acceptance remains pending. Open engineering items include exact binary kernel configurations, GRUB service traces, the Windows Ethernet backend, and independent reference runs. Directed checks alone do not close an architectural or platform acceptance criterion.
