# SD-X86

Software-Defined x86 Computer: a human-readable, architecturally faithful implementation of a minimalist PC-compatible computer in C# and .NET 10, powered initially by the Turtel 686, an independent scalar i686-compatible processor from Turtle Integration Labs.

**Correctness is a requirement. Simplicity is a virtue. Performance is a discovery.**

This is an educational reference implementation, not a physical Pentium Pro simulation or a performance-oriented virtual machine. The source is a primary deliverable. No guest execution through hardware virtualization or dynamic recompilation.

## Initial milestones

1. Linux 6.1 and BusyBox boot directly from RAM, with an interactive serial console.
2. Debian 12 i386 boots from a persistent ATA disk using original SD-BIOS firmware and conventional BIOS GRUB, with serial console and Ethernet networking. Stock packages are preferred; enabling unmodified legacy drivers through kernel configuration is permitted.

Future work may introduce earlier Turtel x86 processor profiles and additional PC peripherals. These are not part of the initial assignment.

CPUID vendor: `TurtelInside`. License: MIT. Initial hosts: Windows x64 and Linux x64.

## Status

Repository seed: design approved at the charter level; detailed architecture, implementation and qualification are not yet complete. No compatibility or performance claims are made.

See [charter](docs/ProjectCharter.md), [specification](docs/DevelopmentSpecification.md), [decisions](docs/DecisionRegister.md), [validation](docs/ValidationStrategy.md), [references](docs/ReferenceInventory.md), and [roadmap](docs/DevelopmentRoadmap.md). Development instructions are in AGENTS.md and GOAL.md.
