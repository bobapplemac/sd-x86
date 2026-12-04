# Validation strategy

Establish a requirements matrix mapping architectural guarantees and device contracts to implementation and independent tests. Record coverage for encodings, operands, prefixes, modes, privileges, flags, faults, state changes and invalid instructions; a mnemonic alone is not coverage. Track implemented and qualified separately. Pin all reference versions, fixture checksums and seeds. Record commands, host OS/runtime, pass/fail/skip counts and evidence. Optional fixtures may be skipped only with explicit reason; required qualification cannot pass with missing evidence.

| Layer | Evidence |
|---|---|
| Decoder | Valid/invalid encodings, widths, prefixes, addressing, boundary fetches |
| Scalar instructions | Directed edge cases, exhaustive small domains, seeded randomized differential cases |
| System CPU | Reset, descriptors, segmentation, paging/PSE/PAE, privilege transitions, task switches, interrupts and exceptions, restart and partial completion, atomicity |
| x87 | Exact arithmetic where required, allowed numerical intervals otherwise, stack/tags, rounding/precision, exceptions, formats, environment |
| Devices | Independent register/command tests, interrupt assertion/deassertion, timing and error conditions |
| Scheduler | Deterministic replay, halted wakeup, interrupt boundaries, virtual clock consistency |
| Firmware | Reset-vector execution, BIOS service fixtures, memory map, disk boot and serial |
| Integration | Reproducible direct Linux boot and Debian cold boot, process isolation, persistence and networking |
| Host | Windows and Linux build/run/test matrix; isolated Ethernet then explicit external connectivity |
| Source | Human readability, simplicity and architectural fidelity review |

Compare against primary manuals and independent emulators (Bochs/QEMU) and physical CPUs where behavior is applicable. Do not rely on a single implementation or assume modern x86 equals P6. Mask undefined outputs only where documented; preserve exception semantics for invalid encodings. For FPU use independent arithmetic references and tests of full architectural state, not numeric results alone. Explore existing single-step corpora, bare-metal tests and SAT/SMT where practical; formal proof is not an initial requirement. Distinguish differential agreement from proof. Investigate first divergence and record unresolved uncertainties, never weaken expected results merely to pass.

Maintain fixture provenance and license records. Do not track guest images, third-party binaries or large generated vectors. Provide scripts to reproduce them. Test actual production execution path. Validate negative cases and host isolation. Network qualification uses independent clients/servers with explicitly configured networking; protect credentials and host systems. Test cold boot and persistence with disposable disk copies. Keep regression suites runnable locally and reproducible. Human owner source acceptance cannot be delegated.

## Scheduling qualification runs

Run each real-time acceptance test with a single emulated guest on its physical host. Start after other emulated guests on that host have exited, and keep the host free of competing guests until the acceptance run finishes. Treat native Windows and WSL2 on the same workstation as one host. Real-time guest deadlines advance with elapsed host time, while the interpreter executes at the host capacity available to it.

Deterministic correctness checks can run concurrently when their fixtures and resources support it. Schedule them outside real-time acceptance runs on the same host. Record the run conditions with the qualification evidence. If another guest overlaps a real-time run, preserve the observation and repeat the acceptance run in isolation.

## Qualification storage

The Debian console harness copies its input disk into the host's temporary directory by default. Allow space there for one full disk image per run. Both cold boots in a persistence check use the same writable copy. The harness removes that copy when it exits normally or unwinds after a failure or an interrupt. The serial log and optional startup timeline remain at their requested paths.

Pass `--copy PATH` to keep the writable disk for inspection. Choose a new path in a dedicated diagnostics directory under `local/`. Remove that copy once its evidence has been recorded and all processes using it have exited. After a forced termination, check for a leftover `sdx86-debian-check-*` directory in the host's temporary directory and confirm it belongs to the finished run before removing it.

Keep packaged outputs under `artifacts/`, reusable build inputs under `.build/cache/`, and user-owned writable guests under `machines/`. Keep canonical historical fixtures and unresolved diagnostic evidence identifiable by checksum or provenance. A blanket cleanup of `local/` can remove those inputs and records.

## Phase 5 networking

Cover `busybox`, `debian-stock`, `debian` and `debian-fast` in the [Phase 5 host and network checks](Roadmap.md#phase-5--networking). For `debian-fast`, exercise offline and isolated trusted-lab operation. Verify that a request for external connectivity without explicit acknowledgement is rejected before exposing the guest or changing host networking. Exercise the acknowledged path in a controlled test network. Apply the scheduling and storage policies above.

## Phase 6 launcher and lifecycle checks

Run `tests/check-machine-launch.py --archives ARCHIVE_DIRECTORY --logs NEW_LOG_DIRECTORY --profile PROFILE` with native Windows Python or Linux Python. The harness extracts the host, BIOS and guest archives into a disposable directory outside the repository, launches the installed script from a different working directory, and removes its writable storage afterward. It restricts the child PATH to system directories and checks that `dotnet` is absent. Python is only needed by the test harness.

Use `--realtime` for a default-clock boot, `--direct-linux` for a standalone direct BusyBox boot, and `--reopen` on Debian to migrate the machine and verify a marker on the same writable disk. The first boot also tries to open that disk from a second launcher and checks for refusal. Linux BusyBox supports `--terminal-exit` for a terminal replay that verifies the guest halt leaves the console open and Ctrl+] exits it cleanly. The ordinary pipe-based check waits for the guest halt and then closes the host, with a bounded process cleanup when needed.

The harness waits up to 1,800 host seconds for a Linux login prompt and 900 host seconds for serial authentication or SSH. `--host-timeout SECONDS` sets a per-wait allowance for guest responses on a slower host. Debian's own device and login timeouts still apply inside the guest.

Use `--host-only TAP --reopen --acknowledge-exposure` from an isolated, prepared Phase 5 link to verify the saved MAC and Debian SSH identity across migration. `TAP` is the Linux interface name or Windows GUID. BusyBox `--tap-check TAP --acknowledge-exposure` verifies independent Telnet. `--nat TAP --acknowledge-exposure` uses a private routed test with a controlled peer at `198.51.100.2`. Use the [network tooling](Networking.md) to prepare and remove the host link. Keep the baseline artifact checks and distinguish actual host traffic from launcher argument tests or simulations.
