# SD-x86

Software-Defined x86 Computer: a human-readable, architecturally faithful implementation of a minimalist PC-compatible computer in C# and .NET 10, powered initially by the Turtel 686, an independent scalar i686-compatible processor from Turtle Integration Labs.

**Correctness is a requirement. Simplicity is a virtue. Performance is a discovery.**

This is an educational reference implementation, not a physical Pentium Pro simulation or a performance-oriented virtual machine. The source is a primary deliverable. No guest execution through hardware virtualization or dynamic recompilation.

## Initial milestones

1. Linux 6.1 and BusyBox boot directly from RAM, with an interactive serial console.
2. Debian 12 i386 boots from a persistent ATA disk using original SDx86-BIOS firmware and conventional BIOS GRUB, with serial console and Ethernet networking. Stock packages are preferred; enabling unmodified legacy drivers through kernel configuration is permitted.

Future work may introduce earlier Turtel x86 processor profiles and additional PC peripherals. These are not part of the initial assignment.

CPUID vendor: `TurtelInside`. License: MIT. Initial hosts: Windows x64 and Linux x64.

## Status

See the [build and packaging guide](docs/Build.md) for Make targets, standalone host executables and reproducible guest builds.

Stages 1 and 2 are provisionally qualified on Windows x64 and Ubuntu x64 under WSL2. The direct loader boots Linux 6.1.175 and BusyBox 1.36.1 to an interactive serial shell. SDx86-BIOS cold-boots stock Debian 12 i386 through packaged GRUB and persistent ATA PIO on both hosts. Stock Debian passed IPv4, ICMP and authenticated SSH in both directions over private Linux TAP and native Windows TAP-Windows6. Windows also passed independent Ethernet frame exchange and TAP handle reuse. Final owner source acceptance remains pending.

Build and run the directed checks with `dotnet run -c Release --project tests/SDx86.Checks`. See the [engineering log](docs/EngineeringLog.md) for fixture and reference checks and the [qualification matrix](docs/QualificationMatrix.md) for gate status.

`SDx86.slnx` contains three production projects. `Turtel.x86` is the standalone processor library, `SDx86.Machine` models the motherboard, and `SDx86.Host` provides the CLI and direct kernel loader. NASM separately assembles `src/SDx86-BIOS/` into `sd-x86-bios.bin`. The host app names are `sd-x86.exe` on Windows and `sd-x86` on Linux. [BIOS build and boot](docs/Stage2Contracts.md#sdx86-bios-and-boot) · [Source audit register](docs/reviews/Consolidated-Source-Audit.md)

The [performance records](docs/Performance.md) include the initial and timing baselines. The [execution performance record](docs/ExecutionPerformance.md) covers the subsequent paging, memory and interrupt work and its cumulative qualification.

The CLI defaults to `--clock deterministic`. Use `--clock realtime` to advance the board from host monotonic time and initialize its RTC from host UTC. Both options work with direct Linux and firmware boot. The `debian-stock` profile gives the serial-device job 900 guest seconds and console login 600 guest seconds to accommodate slower or busy hosts. Earlier qualification used the original Debian fixture in deterministic mode and a separate 300/180-second Turtel fixture in real time on Windows and WSL2. Networking is opt-in. [Clock usage](docs/ClockModes.md) · [Stock profile build](docs/DebianFixture.md#debian-stock-profile) · [Historical qualification](docs/QualificationMatrix.md#turtel-real-time-debian-configuration)

See the [guest image recipes](docs/GuestRecipes.md) for the BIOS boot procedure and serial, Telnet and SSH configuration. Run `sd-x86 --config-help` or `sd-x86.exe --config-help` for the commented [machine configuration reference](docs/machine.example.conf).

See [charter](docs/ProjectCharter.md), [specification](docs/DevelopmentSpecification.md), [decisions](docs/DecisionRegister.md), [validation](docs/ValidationStrategy.md), [references](docs/ReferenceInventory.md), and [roadmap](docs/DevelopmentRoadmap.md). Development instructions are in AGENTS.md and GOAL.md.
