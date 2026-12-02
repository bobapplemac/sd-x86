# SD-x86 Phase 2 source audit register

The Phase 2 assignment governs the dispositions below. The two original audits remain intact. Production started from `f6fd9c5d2060d22527d23e9d60794b1ef32ef63b`. The Windows and Ubuntu WSL2 qualification for that revision remains historical evidence. [ChatGPT audit](ChatGPT-Source-Audit.md) · [Codex audit](Codex-Source-Audit.md) · [Roadmap](../Roadmap.md#phase-2--source-refinement) · [Qualification matrix](../QualificationMatrix.md#final-paged-store-production-revision)

## Correctness and scope

| ID | Finding | Disposition and status | Validation and commit |
|---|---|---|---|
| A01 | Code descriptor privilege versus presence fault order | Corrected for protected interrupt and call gates and for RETF/IRETD. Preserve the later position of VM86-specific target restrictions. | Windows Release checks passed, including external EXT and saved EIP. See A01 evidence below. |
| A02 | RTC advancement can exceed the host calendar range | Corrected. The board's century extension cycles from the end of year 9999 to the beginning of year 0001. The alarm and calendar share the same rollover. | Windows Release calendar, leap day and alarm tests passed. See A02 evidence below. |
| A03 | Serial producer faults can disappear in the runner | Corrected. The runner observes the producer independently of UART readiness and includes it as an idle wake source. | Linux injected I/O failure and redirected EOF passed in both clock modes. See A03 evidence below. |
| A04 | Fixed NE2000 station address | Deferred to Phase 5 networking. Retain the isolated fixture address in Phase 2. | Networking milestone owns multi-machine identity and reset persistence. |
| A05 | Guest halt and host exit are distinct | Deferred to Phase 6 end-user tooling. Preserve existing halt semantics. | Tooling milestone owns ordinary shutdown, exit and disposal checks. |
| A06 | Raw disk file safety | Reviewed. The CLI's existing checks cover the tested ordinary-file use and cooperating instances. Path checks still depend on a stable, trusted directory during open. | Disposable path and exclusive-open checks passed on Windows and Ubuntu WSL2. See A06 evidence below. |
| A07 | Call-gate new-stack limit fault reported a zero error code | Corrected for privilege-changing calls and interrupts. The limit fault names the new stack selector. | Directed protected-mode CALL and INT checks passed. See A07 evidence below. |
| A08 | x87 exception priority, environment and numerical boundary coverage | Corrected the ordered memory comparison case discovered while extending C01 coverage. Existing environment checks retain their scope. | Masked and unmasked FCOMP state checks and the SoftFloat replay passed. Exhaustive mixed x87 and processor fault ordering remains outside the targeted corpus. |
| C01 | Quiet NaN loses precedence to a denormal operand in x87 arithmetic | Corrected. Classify NaNs before signaling arithmetic operand denormals, including IEEE memory sources normalized during decoding. | Windows Release checks and existing independent vectors passed. See C01 evidence below. |
| C02 | Linux loader uses the payload entry as the initialization address | Corrected. Compute the aligned initialization address independently and use its extent when validating RAM and initrd placement. | Windows Release checks and pinned deterministic BusyBox boot passed. See C02 evidence below. |
| C03 | INT 13h advertises the EDD fixed-disk subset but omits services | Corrected with extended write, verify and seek through the existing ATA interface and a size-sensitive AH=48h response. | Expanded BIOS fixture and official GRUB serial startup passed on Windows and Ubuntu WSL2. See C03 evidence below. |
| C04 | UART FIFO transmit-empty interrupt arrives early | Corrected. Schedule the delayed IRQ separately from the LSR empty status and last stop bit. | Windows and Linux WSL2 managed, serial and halted-wake checks passed. See C04 evidence below. |

## Readability, organization and qualification

| ID | Phase 2 disposition | Status and evidence |
|---|---|---|
| E01 | Name fixed register indices, architectural descriptor fields and address stages selectively. Keep opcode fields visible. | Fixed general-register encodings, CS.D, effective offsets and linear address helpers are named. |
| E02 | Trace decode through execute, retirement and restart. Explain EIP, the decode cursor, REP continuation and event boundaries. | Added source map and local decode and REP comments. |
| E03 | Explain classic/PAE walks, the two translation caches, invalidation, dirty state, fetch reuse and split faults. Preserve measured implementation invariants. | Added source map and paging/RMW comments. |
| E04 | Explain extended representation, exact arithmetic and rounding, special values and the approximation domains. | Described exact ratios, normalization, quantization and x87 exception commitment. Linked the measured approximation bounds. |
| E05 | Clarify board, guest TSC and host clock units, deadline dispatch and guest-visible device state. | Moved the clock rate constant to the machine and documented all three units. |
| E06 | Name saved BIOS frame fields and describe the real-mode boot path and distinct direct kernel entry path. | Named FLAGS and saved return registers. NASM reproduced the EDD ROM byte for byte. |
| E07 | Make host execution and input readiness easier to follow. Keep one machine runner and defer broader launch usability. | Shared host event-wait logic across the real-time and Ethernet idle paths. |
| D01 | Update current architecture and reproduction references that change in Phase 2. Preserve prior findings, names and results in historical records. Broader documentation consolidation belongs to later phases. | Current source guide, README, clock/boot contracts, fixture commands and regression defaults updated. The historical profiling script retains the paths required by its pinned source revision. |
| A09 | After semantic fixes, consolidate into Turtel.x86, SDx86.Machine and SDx86.Host. Move the loader into Host/Boot and retain checks access. Apply the approved solution, firmware, assembly and executable names. | Implemented and clean-built on Windows and the Linux case-sensitive filesystem. See A09 evidence below. |
| V01 | Preserve independent baselines and add focused scalar counts and flags, x87 state, cached and uncached paging, REP/interrupt interactions, and ATA, NE2000, PIT and RTC boundary checks where existing evidence falls short. | Cumulative managed, ROM, BusyBox, ATA and host-device checks passed. Debian compatibility and final qualification review are still in progress. |

Record the production commit and the exact check evidence when closing each finding. Final source acceptance remains with the owner.

## C02 evidence

- The historical loader accepted the out-of-RAM runtime area. The directed check reproduced it before the fix. The corrected check also covers an unaligned preferred address, exact RAM fit, overlapping initrd, an overflowing preferred address and rejection before boot parameters or A20 change. The invalid-command-line fixture now uses a kernel layout that fits its board so it still reaches command-line validation. [Linux boot protocol](https://docs.kernel.org/arch/x86/boot.html#details-of-header-fields)
- Windows x64, .NET SDK 10.0.401. `dotnet run --project tests/SDX86.Checks -c Release --no-restore` passed 74 groups. `python tests/check-stage1-fixture.py local/stage1/first-build --cli src/SDX86.Cli/bin/Release/net10.0/SDX86.Cli.dll --timeout 120` reached the BusyBox shell and passed the i686 and RAM file checks. The cumulative Linux and both-clock-mode runs remain pending.
- Production correction commit `cc95272`.

## C01 evidence

- `QuietNaNTakesPrecedenceOverDenormal` reproduced the defect on the original arithmetic path. After correction it passed with either operand order, masked and unmasked denormal exceptions, and register and m32fp source forms. It checks quiet-NaN payload, the other register, TOP, tags, status and a subsequent FWAIT. [Pentium Pro Developer’s Manual, volume 2, §7.8.7](https://kib.kiev.ua/x86docs/Intel/PentiumPro/242691-001.pdf#page=171)
- Windows x64, .NET SDK 10.0.401. `dotnet run --project tests/SDX86.Checks -c Release --no-restore` passed 75 groups. The same executable replayed 3,840 SoftFloat 3e cases, 2,560 MPFR cases and 20 host constants through `--x87-softfloat`, `--x87-transcendentals` and `--x87-constants`. Inputs came from the existing `local/performance/execperf-final-paged-reference` corpus and `local/x87-host-constants.txt`. Cumulative Linux evidence remains pending.
- Production correction commit `28ad6db`.

## A02 evidence

- `RtcCalendarWrapPreservesAlarm` programs the terminal date through CMOS registers. Before the fix the alarm scan threw `ArgumentOutOfRangeException`. After the fix the directed check passed over a one-second advance with alarm IRQ disabled and a four-second advance with it enabled. Reading status C confirms the midnight alarm and update latches in both cases. The existing leap-day, UIP and SET-mode test also passed.
- Windows x64, .NET SDK 10.0.401. `dotnet run --project tests/SDX86.Checks -c Release --no-restore` passed 76 groups. The year-0001 rollover is a board convention for the modeled Gregorian range. The Motorola calendar year field itself has two digits, and the PC assigns a separate CMOS century byte. [Motorola MC146818A data sheet](https://www.scs.stanford.edu/23wi-cs212/pintos/specs/mc146818a.pdf#page=12) · [IBM 5170 RTC/CMOS map](https://www.manualslib.com/manual/945823/Ibm-5170.html?page=67)
- Production correction commit `3166bb6`.

## A01 evidence

- The Pentium Pro operation sequences specify the target privilege check before presence for CALL and JMP through a gate, protected interrupt and trap gates, RETF and IRETD. The additional VM86 handler restrictions follow presence. [Pentium Pro manual, CALL](https://kib.kiev.ua/x86docs/Intel/PentiumPro/242691-001.pdf#page=249) · [INT](https://kib.kiev.ua/x86docs/Intel/PentiumPro/242691-001.pdf#page=421) · [IRET](https://kib.kiev.ua/x86docs/Intel/PentiumPro/242691-001.pdf#page=436) · [JMP](https://kib.kiev.ua/x86docs/Intel/PentiumPro/242691-001.pdf#page=447) · [RET](https://kib.kiev.ua/x86docs/Intel/PentiumPro/242691-001.pdf#page=540)
- `CodeTransferChecksPrivilegeBeforePresence` reproduced #NP instead of #GP for the combined CALL fault. After the fix it covered both invalid conditions and each in isolation for all five instruction forms. An external NMI case verified #GP with EXT set and the interrupted EIP in the frame. `dotnet run --project tests/SDX86.Checks -c Release --no-restore` passed 77 groups on Windows x64 with SDK 10.0.401. Independent ROM comparisons and Linux qualification remain pending.
- Production correction commit `6910857`.

## A07 evidence

- The Pentium Pro CALL and INT descriptions specify the new stack selector for a limit failure on a privilege-stack switch. Interrupt entry includes EXT for an external event. Current-stack limit failures retain error code zero. [Pentium Pro manual, CALL](https://kib.kiev.ua/x86docs/Intel/PentiumPro/242691-001.pdf#page=249) · [INT](https://kib.kiev.ua/x86docs/Intel/PentiumPro/242691-001.pdf#page=423)
- `PrivilegeStackLimitFaultUsesNewSelector` reproduced #SS(0) from a ring-3 CALL gate before the fix. After it, both CALL and software INT to ring 0 reported #SS(38h), preserved the caller's EIP, CS, SS and ESP, and left the destination frame unwritten. `dotnet run --project tests/SDX86.Checks -c Release --no-restore` passed 78 groups on Windows x64 with SDK 10.0.401. Combined stack/code-limit and paging priority cases remain open under V01.
- Production correction commit `13fe5a3`.

## A03 evidence

- `tests/check-serial-cli.py --check-input-failure` uses a disposable Linux directory as stdin. With the UART unprogrammed and a running guest, the retained baseline timed out after 10 seconds. The updated CLI reports a serial-input diagnostic and exits with status 1 in both clock modes. The ordinary redirected echo and shutdown case passed on Windows and Ubuntu WSL2 in both modes.
- `tests/check-serial-wakeup.py` passed on Ubuntu WSL2 in both modes against the retained CLI. The deterministic IRQ4 timestamp remained 10,412. The later Linux controlling-PTY regression caught a separate Ctrl+] decoding issue during an already halted wait and now checks clean exit in both modes. Injecting an I/O failure during an already halted wait remains untested.
- The Ubuntu 24.04 WSL2 Release solution build with SDK 10.0.401 passed, as did all 78 directed groups and the `compare-real-mode.py --all` ROM matrix with NASM 2.16.01 and QEMU 8.2.2. This run also covers the A01 and A07 processor changes and the C01, C02 and A02 managed regressions.
- Production correction commit `74d0bce`.

## C04 evidence

- `FifoTransmitInterruptTiming` reproduced the early IIR/IRQ4 notification before the fix. At 115200 baud and 8N1, the corrected model presents LSR.THRE as the FIFO empties, raises the delayed interrupt at board tick 94, and completes the frame at tick 104. Two simultaneously queued bytes bypass the delay. The check covers IRQ4 routing, IER changes, FIFO mode changes, refill and TEMT. The existing character-mode check also passed. The device uses whole board ticks and treats the configured stop interval as the excluded part of the character time. [TI PC16550D, §§8.4.1 and 8.6.3](https://www.mouser.com/datasheet/2/405/pc16550d-443503.pdf#page=16)
- Release builds and 79 managed groups passed on Windows x64 and Ubuntu 24.04 WSL2 with SDK 10.0.401. Windows also ran the final additional pending-deadline cancellation assertions and COM1 echo in both clock modes with `tests/check-serial-cli.py --rom local/serial-echo.bin`. The halted `check-serial-wakeup.py` comparison passed in both modes on both hosts with deterministic TSC 10,412.
- Production correction commit `108255b`.

## C03 evidence

- EDD fixed-disk access requires extended write, verify and seek. Existing ATA PIO writes can back ordinary extended writes. The EDD specification explicitly permits rejecting the optional write-with-verify form when the drive-parameter flags clear that capability. A verify can read a sector and discard its data without changing guest memory. An in-range seek can complete without simulated head movement on a raw-image disk.
- AH=48h now returns a 30-byte result with an unavailable DPTE pointer for sufficiently large buffers and a 26-byte result for 26–29-byte buffers. The service fixture tests both lengths, a two-sector write and read-back to the end of the disk, the optional write-mode rejection, bufferless verify and seek, and an out-of-range seek. The original ROM reaches the first new drive-parameter assertion and reports failure. [EDD 3.0 draft, §§4.3.1 and 5.3–5.8](https://mbldr.sourceforge.net/specsedd30.pdf#page=7)
- NASM 2.16.01 with `-f bin -Wall -Werror` produced ROM SHA-256 `cd0bf0852e31e62f2a5f3ce6b073ce810a0d5914578d4ece8ea0068b9478ecc1` and the expanded `tests/fixtures/sd-bios-services.asm` disk SHA-256 `c00f9d3c919a3e08a6d5bc481040479c99717084c2d07c4a9801dd209cddab7f`. `tests/check-bios-boot.py` passed no-disk, bad-signature, BIOS services and official GRUB serial startup on Windows and Ubuntu WSL2, using disposable copies. The existing GRUB reference image hash was `2c00807a86b57a5b6aa397fb21e19160e3797798f9f7564c8911e5072e62ff69`.
- Production correction commit `ee77ba6`.
- `nasm -D EDD_PARTIAL_READ -f bin -Wall -Werror tests/fixtures/sd-bios-services.asm -o local/phase2-edd-partial.img` produced SHA-256 `4b6aceacb6d0d71b5cca6fae997903b9fa42c88be110bc49fbe0d639ddd87cae`. `SDx86.Checks --bios-edd-partial local/sd-x86-bios.bin local/phase2-edd-partial.img` passed on Windows x64 and Ubuntu 24.04 WSL2. The managed harness injects an I/O error on the second sector of the final extended read. The guest fixture checks carry, AH=20h, DAP completed count of one, the first sector's data and the untouched second sector destination. The default fixture still produces the digest above.

## A06 evidence

- `python tests/check-ata-cli.py --rom local/stage2/ata-persistence.bin` and its Ubuntu WSL2 counterpart passed two-sector persistence, incomplete sector and directory rejection, and exclusive open against a second CLI instance. Each safety case left its disposable target unchanged. Linux also rejected a FIFO without blocking and rejected a final-component symlink. The Windows symlink check explicitly skipped because the account lacked link creation privilege.
- A path check followed by open does not guarantee identity against concurrent replacement within a writable directory. Parent directory links are resolved by the host filesystem. On Unix, the observed exclusive open protects cooperating instances. The Phase 2 contract is an owner-supplied image in a trusted directory. Broader machine/image lifecycle policy remains deferred. No production change was justified by these cases.
- Safety test and disposition commit `2cd7e03`.

## E01–E07 evidence

- Follow the [instruction path and x87 walkthrough](../ProcessorProfile.md#reading-the-instruction-path), [clock-unit table](../ClockModes.md) and [firmware entry guide](../Stage2Contracts.md#sd-bios-and-boot). These describe the current interpreter, both boot paths and the existing hardware boundaries.
- Windows Release solution build and 79 directed checks passed. Held-input and deadline wake through the production CLI passed in both clock modes with deterministic TSC 10,412. Assembling the renamed BIOS frame fields with NASM 2.16.01 reproduced the C03 ROM SHA-256 byte for byte.
- Source refinement commit `4da5582`.

## A08 and focused V01 evidence

- Ordered `FCOMP m32fp` had signaled the IEEE denormal flag before examining ST(0). The updated handler checks the invalid quiet-NaN comparison first. The directed check asserts that the masked case reports unordered and pops, and the unmasked case preserves TOP and ST(0). Existing save/restore, fault and format coverage remains available in the managed and ROM suites. [Pentium Pro manual, §7.8.7](https://kib.kiev.ua/x86docs/Intel/PentiumPro/242691-001.pdf#page=171)
- Added defined-flag checks for shift and rotate count boundaries, a split RMW after a CR0.WP transition with cached and uncached memory buses, and a second-sector ATA read fault with IRQ14 and task-file checks. Windows Release passed 83 groups and all 3,840 SoftFloat cases. Linux replay and cumulative boot qualification remain open under V01.
- Production and directed checks commit `31622e8`.

## A09 evidence

- The loader is now compiled into `SDx86.Host`. The checks reference the host and still call the same loader. The processor library has no machine dependency. An independent Linux consumer compiled against only `Turtel.x86.csproj`, supplied its own memory bus and verified the reset EIP.
- SDK 10.0.401 clean offline Release builds passed with zero warnings on Windows and Ubuntu 24.04 WSL2. The Linux build extracted a staged Git archive onto the native case-sensitive filesystem and verified the old spellings were absent. Both `sd-x86.exe --help` and Linux `sd-x86 --help` ran against .NET 10.0.12. These are framework-dependent build outputs. Self-contained publishing is a later roadmap task.
- Both builds passed 83 directed checks. The new SDx86-BIOS assembled with NASM 2.16.01 and produced SHA-256 `0024377e978b6b7b2ac4a7114db3628e4937bb6307b14e71a35d62320198572a`. BIOS-service and official GRUB serial-startup regressions passed on both hosts with the new banner. Windows also passed a direct-boot BusyBox shell and RAM file round-trip. Cumulative both-clock and Debian results are tracked under V01.
- Organization commit `ac044831863815fb77edbcf26022ae2c908c1897`.

## Linux terminal follow-up

- The standalone .NET 10.0.12 probe reported byte `1Dh` as Ctrl+D5 with a null key character on the Linux controlling terminal. The existing raw-character check alone left a halted guest waiting. The host now accepts the observed Linux representation for the existing Ctrl+] exit binding. Redirected stdin continues through the byte stream path.
- Ubuntu 24.04 WSL2 passed `tests/check-serial-cli.py --check-interactive-exit --check-input-failure` with both clock settings. The harness first waits for a UART marker from the halted guest, then checks that the terminal control byte exits the host with status zero.
- Host fix commit `2e88adc330e52346a424cfec893fb5e20edb2bad`.

## V01 cumulative evidence

- Windows x64 and Ubuntu 24.04 WSL2 built and ran 84 directed checks using SDK 10.0.401. The last case exercises a faulting second element of `REP INSB`, verifies the unchanged EIP/EDI/ECX, and observes that the port read already occurred. Retry stores a newly read byte. That read side effect is a documented allowed ordering. [Intel instruction set reference, INS](https://www.intel.com/content/www/us/en/developer/articles/technical/intel-sdm.html)
- The renamed projects replayed 7,296 native scalar vectors in 47,050 instruction executions, 3,840 SoftFloat vectors, 2,560 MPFR vectors and 20 constants on both hosts. Ubuntu WSL2 passed the 45 `compare-real-mode.py --all` snapshots and the existing directed variants with NASM 2.16.01 and QEMU 8.2.2. The QEMU PIC snapshot matched. The ROM transcript SHA-256 is `1fe970c649051035ff9696abdaa6b7c3ea10eddaffdf91331be40e87fa5e009b`.
- `check-stage1-fixture.py --check-userspace` passed on both hosts in both clock modes with the pinned stage1 kernel and existing validation initrds. The guest passed shell, RAM file, timer IRQ, integer and x87, fork/wait, isolation and CPL3 checks. With `--measure-sleep`, the two-second real-time guest intervals were 2.000883 s on Windows and 2.000722 s on WSL2.
- SDx86-BIOS services and official GRUB serial readiness passed on both hosts. The ATA persistence and serial echo scripts passed in both clock modes on both hosts. QEMU independently produced the expected ATA image SHA-256 `18aabdc22ee62f77845301563a86f3d9f955c23fb9924bdfc065a4fcc2976f03`. The wrapped NE2000 receive regression passed with the isolated host backend on both platforms in both clock modes and independently under QEMU.
- On Windows x64 and Ubuntu 24.04 WSL2, the Phase 2 deterministic Stage 1 replay matched the frozen baseline at 40, 100, 450 and 900 million steps.

### Debian cumulative evidence

- The Ubuntu 24.04 WSL2 deterministic replay used `ac04483`, the default Debian fixture (SHA-256 `706406e76cc9ac5dac2b5c027a78a2320258ed75e005c470368c450ac6a608de`), and the renamed ROM above. `tests/check-debian-console.py --clock deterministic --package local/stage2/debian-tools/hello.deb --tap sdx86-tap --ssh --reboot --timeout 2700` passed in a private network namespace with the documented fixture arguments. Both boots reached official GRUB and authenticated serial. The first compiled and ran C, installed and ran Debian `hello`, and passed ICMP and authenticated SSH in both directions. Both shut down normally. The second read the first boot's marker. e2fsprogs 1.47.0 read the same marker from the closed disk and reported a clean ext4 check. Getty appeared at 552.278 and 545.989 host seconds. Timeline SHA-256 `0feaf04e1f91cea45c2e8f601e0d7a7bfb5f6167540df65470007002724190e3`, serial SHA-256 `c57fd446b83efa16d6396d019a56db1fc5610918f38c1daed49f2ead6afd77d4`, harness SHA-256 `234e0eadbb98fa7f4984d6a808cb54a9b21194b9efde9af58c6e39d6db2e8293`.
- The native Windows deterministic replay used production `2e88adc` with the same default fixture, ROM and harness. `--clock deterministic --package local/stage2/debian-tools/hello.deb --reboot --timeout 2700` passed without TAP. Both boots reached official GRUB and authenticated serial, and shut down normally. The first compiled and ran C and installed and ran Debian `hello`. The second read the saved marker. e2fsprogs 1.47.0 independently read the marker from the closed disk and reported a clean ext4 check. Getty appeared at 665.516 and 506.234 host seconds. Timeline SHA-256 `1aaf90d3934975270af7518f17f56d4bd8528d21efa2ebb966ee9a86e4b190cf`, serial SHA-256 `9dab01f776fb53621393432782b7f845899ae7df5aa888c11e484e43a9243852`.
- The Ubuntu 24.04 WSL2 real-time replay used production `2e88adc` and the existing Turtel fixture. It passed the deterministic replay's package, isolated native TAP, SSH and restart options with `--clock realtime --expect-serial-device-timeout 300 --expect-login-timeout 180 --measure-interactive`. Getty appeared at 955.267 and 889.636 host seconds. Both authenticated sessions verified the live deadline settings and shut down normally. The first passed C compilation, package execution, ICMP and authenticated SSH in both directions. The second verified disk persistence, and e2fsprogs 1.47.0 independently read the marker and reported a clean ext4 check. Five serial shell round trips had a 0.137-second median and a 0.128 to 0.149-second range. Across the three nominal five-second sleeps, observed guest and host elapsed times differed by at most 0.012 seconds. Timeline SHA-256 `b0df7f81089abba3b5597b5e6af6673a8e4021de2733162b5aed32a0df9049a1`, serial SHA-256 `3acc8f5eba341ff93635dbe80686dce224998b667650b79de4a52ffd638710c2`.
- The first native Windows real-time replay used `ac04483`, the renamed ROM, and the existing Turtel fixture (SHA-256 `a0569d90a3738d3aea80892f8761fb2e18d39a9d310f8cfb6b5697e25b7bc9b9`). It passed firmware and official GRUB startup and reached systemd. The `dev-ttyS0.device` job appeared at 760.391 host seconds, udev reported ready at 931.110 seconds, and the device job expired at 1,061.579 seconds. The closed disposable disk's persistent journal records Linux identifying `ttyS0` as a 16550A at 64.178 guest seconds, the device job timing out at 884.423 guest seconds and the serial-getty dependency failing. The harness exited 1 at its 2,700-second login deadline. Other qualification runs overlapped this replay. The deadline miss is confirmed and its cause remains open. Timeline SHA-256 `3b291d3ed842010bd920232880514c5f982e676ccc02aee3f806704552ccb5ab`, serial SHA-256 `ac450ca25ad61a20919e422ada864a88393ac8678663d57c8bb89cddd57e5d42`.
