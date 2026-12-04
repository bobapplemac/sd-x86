# SD-x86

SD-x86 is a source-readable educational PC that boots Linux from the reset vector to a serial shell. Its processor, the **Turtel 686**, is an original managed implementation of the scoped scalar i686 and x87 architecture. The minimal AT-style motherboard supplies the RAM and legacy devices Linux needs. SDx86-BIOS is assembled independently with NASM and executes as guest instructions.

## Run a machine

Unpack the native Windows x64 or Linux x64 host archive, the BIOS archive and a guest image archive as described in the [quick start](docs/QuickStart.md). Create a named machine with an image recipe, then start it from its own files.

```sh
./sd-x86.sh create lab --recipe debian
./sd-x86.sh start lab
```

```powershell
.\sd-x86.ps1 create lab -Recipe debian
.\sd-x86.ps1 start lab
```

Log in over serial as `root` with the public lab password `turtel`. In Debian, run `systemctl halt` when finished. BusyBox uses `halt`. After the guest reports `System halted`, press **Ctrl+]** to exit the host console.

| Recipe | Guest image |
|---|---|
| `busybox` | Small Linux shell with a RAM filesystem. |
| `debian-stock` | Debian 12 i386 with the official kernel. |
| `debian` | Debian 12 i386 with a kernel tailored to SD-x86. |
| `debian-fast` | Debian 12 i386 with reduced kernel hardening for isolated, trusted labs. |

New machines start offline in real time with 256 MiB of RAM. Use `sd-x86 --config machines/lab/machine.conf` to launch directly, or `sd-x86 --config-help` for the commented reference. On Windows use `sd-x86.exe`. For repeatable interpreter and device traces, select the deterministic clock. The direct diagnostic CLI defaults to deterministic. TAP networking is optional and uses a separately prepared host link. Telnet is unencrypted. [Machine configuration](docs/MachineConfiguration.md) · [Guest image recipes](docs/GuestRecipes.md) · [Clocks](docs/ClockModes.md) · [Networking](docs/Networking.md)

## Read and build the source

The solution contains the standalone `Turtel.x86` processor library, `SDx86.Machine` motherboard and `SDx86.Host` executable. Use the [architecture guide](docs/Architecture.md) to follow reset, firmware, GRUB and Linux through those boundaries. The [processor profile](docs/ProcessorProfile.md) lists supported facilities and omitted hardware, including SIMD and multiprocessor support.

Run `make help` for build targets and `make test` for managed and configuration checks. `make config-reference` regenerates the shipped [`machine.example.conf`](docs/machine.example.conf). The [build guide](docs/Build.md) covers self-contained host publishing, reproducible guest images and packaging.

## Qualification and licensing

The standalone host packages have been provisionally qualified on native Windows x64 and Ubuntu x64 under WSL2. The records identify the tested offline, direct Linux, BIOS and TAP configurations. Bare-metal Linux, physical LAN bridging and native WinNAT traffic remain open. The [qualification matrix](docs/QualificationMatrix.md), [launcher evidence](docs/Phase6MachineQualification.md) and [roadmap](docs/Roadmap.md) track those limits and owner acceptance.

The interpreter runs guest instructions in managed code. Boot and interaction times vary with the host. The [performance records](docs/Performance.md) and [execution investigation](docs/ExecutionPerformance.md) preserve the measured behavior.

SD-x86 and its original firmware are [MIT licensed](LICENSE). The bundled .NET runtime, Linux, BusyBox, GRUB and Debian packages carry their own notices and distribution terms. [Distribution and source materials](docs/Distribution.md)
