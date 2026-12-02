# SD-x86 — Independent source audit

**2 December 2026 | Phase 1 | Revision 2 | Review draft for owner disposition**

## Scope and conclusion

Reviewed the supplied GitHub source snapshot `sd-x86-main(2).zip`, SHA-256 `c0cee67bff4694ad7fbebfa19d2d49d3b2075516573d758deb4599e5fbf00716`. Reported production revision: `f6fd9c5d2060d22527d23e9d60794b1ef32ef63b`; reported handoff: `7419ae7418e6cb45051304f34a5676664ba413b4`. Archive lacks Git metadata; revision ancestry is not independently verified. Source references below refer to the uploaded snapshot, not future line numbers.

The 9,310 lines of production C#, 1,001 lines of firmware assembly and 3,161 lines of managed checks form a remarkably compact functional computer. Retain the processor/machine/host responsibility boundaries (consolidate the four projects into three as approved in A09), partial processor organization, explicit opcode dispatch, managed exact x87 arithmetic, single motherboard scheduler, and independently executing SD-BIOS. No new performance project or rewrite is warranted.

This is a broad static first-pass audit, not exhaustive verification of every encoding, mathematical input, device timing combination or test oracle. No source was modified. The review environment lacks .NET SDK, NASM and QEMU; no independent build or executable tests were performed. Prior qualification evidence is reported, not reproduced here. The findings below distinguish observable code behavior from architectural conclusions requiring focused confirmation. Final acceptance remains with the owner.

## Findings and disposition

| ID | Priority | Evidence classification | Disposition |
|---|---|---|---|
| A01 | Major | Static fault-order mismatch | Confirm selected P6 semantics, add regression, correct |
| A02 | Major | Static host calendar overflow path | Add boundary test and defined behavior |
| A03 | Moderate | Static input-fault handling gap | Correct and test CLI lifecycle |
| A04 | Release requirement | Fixed station address confirmed | Resolve with networking work |
| A05 | Moderate | Shutdown lifecycle distinction confirmed | Document and qualify host exit |
| A06 | Moderate | Raw image safety review | Harden proportionately and test |
| A07 | Major | Static stack exception-code mismatch candidate | Confirm and correct with focused ROM |
| A08 | Review | x87 exception and environment coverage | Targeted independent review |
| A09 | Approved refinement | Project naming and responsibility clarity | Consolidate and rename during Phase 2 |
| E01–E07 | Educational | Source-quality observations | Selective readability improvements |
| D01 | Moderate | Current documentation stale | Consolidate without deleting history |
| V01 | Review | Qualification independence | Preserve and expand focused tests |

### A01 — Code descriptor fault ordering

`src/Turtel.X86/Processor.Interrupts.cs:240–250`, callers at 132–138; `Processor.CallGate.cs:20–25,86–95`.

`ReadTransferCode` verifies descriptor type and then presence, raising #NP for a non-present code descriptor. Its callers subsequently check target privilege. For an otherwise valid code descriptor that is both non-present and privilege-invalid, the protected interrupt/call-gate pseudocode checks target privilege before presence. The helper can therefore choose the wrong fault vector. Return paths deserve separate examination rather than assuming one order fits all transfers.

Reference: Intel instruction operation descriptions for CALL and INT, accessible at https://www.felixcloutier.com/x86/call and https://www.felixcloutier.com/x86/intn:into:int3:int1 . Confirm applicability against the selected historical P6 profile. These are accessible mirrors, not physical P6 test results.

Recommended test: arrange a present gate pointing to a non-present, privilege-invalid code descriptor, make both #GP and #NP handlers distinguishable, assert vector, selector/error-code EXT semantics and restart state. Then test each condition in isolation. Separate descriptor retrieval/type validation from operation-specific presence checks if confirmed. Do not reorder unrelated exception paths blindly.

### A02 — Guest-programmed RTC can exceed host DateTime range

`src/SDX86.Core/Rtc146818.cs:138–155,182–198`.

The RTC accepts calendar years through 9999. A guest can write a valid terminal date/time and resume updates. Both alarm candidate enumeration and calendar advancement use `DateTime.AddSeconds`; advancing beyond 9999-12-31 23:59:59 throws a host exception. A legal modeled register state must not terminate the host merely because a host library has a finite calendar domain. Determine and document the board century-register convention at rollover. Test both one-second and larger time advances, with alarm enabled and disabled, including leap dates. No need to invent physical silicon behavior for unspecified register values.

### A03 — Serial input task faults may be lost

`src/SDX86.Cli/Program.cs:114–131,154–175,249–270`.

The detached input producer completes its channel with an exception on input failure. The active execution loop only consumes a readiness task when `IsCompletedSuccessfully` is true; the halted path may exclude a completed channel from its wake sources. Thus an input fault need not surface while the machine continues executing or waiting for timed events. EOF, cancellation and actual input failure should have explicit distinct policies. Preserve ordinary redirected EOF behavior, report actionable I/O failures, and examine cancellation of interactive `Console.ReadKey` without building a large async framework. Compare `HostEthernet` fault propagation for a useful existing pattern. Test error injection, redirected EOF, Ctrl+] and cancellation while halted. Static finding; not a reproduced console failure.

### A04 — Fixed MAC address is unsuitable for multiple bridged guests

`src/SDX86.Core/Ne2000.cs:58–65` constructs the same `02:53:44:58:38:36` station PROM for every instance. This is acceptable for the qualified isolated single-machine tests; it becomes a collision risk on shared networks. Keep the deterministic fixture address; permit a validated configurable locally administered unicast MAC and persist a unique identity per ordinary writable machine. Ensure reset and PROM reads retain it. Resolve in the networking milestone rather than redesigning the CPU.

### A05 — Halt is not process power-off

`src/SDX86.Cli/Program.cs:123–178`; `src/SDX86.Core/AtMachine.cs` halted execution; `tests/check-debian-console.py` shutdown handling.

The guest may halt normally while the host process remains alive. The harness observes Linux's halt message and closes the process; that is legitimate guest-shutdown evidence, not proof of automatic host exit. Document normal guest shutdown followed by Ctrl+] and qualify disk flush/disposal, cancellation and reopen. Do not interpret arbitrary HLT as power-off: idle Linux uses HLT too. No guest-output string heuristic in production. A real modeled power-off interface would be a separate scope decision.

### A06 — Raw disk image safety

`src/SDX86.Cli/RawDiskImage.cs:15–45,60–67` already rejects device/reparse/directory attributes, invalid sector sizes, nonseekable files and changed lengths; opens exclusively. These are good protections. Pre-open path checks do not alone prove the opened object is an ordinary file on all host filesystems, nor eliminate path races. Review Unix special files, links and parent paths, exclusive-access semantics and failure diagnostics with safe disposable tests. Do not test against real host disks. Avoid complex platform-specific code unless justified. Highest practical release priority is ensuring launch/build/clean tools never overwrite or delete the pristine template or writable user data.

### A07 — New-stack limit fault error code

`src/Turtel.X86/Processor.CallGate.cs:29–41`, `Processor.Interrupts.cs:270–295`, `Processor.Operands.cs:43–68`.

The privilege-changing call-gate path uses `PushInterruptFrame`, which uses the ordinary segment-address resolver. Its stack limit failures produce #SS(0). Intel's CALL pseudocode for insufficient space on the new privilege stack specifies #SS(new SS selector). Confirm the distinction for the selected P6 profile with a focused call-gate ROM: valid new stack descriptor, insufficient space, assert #SS error code and uncommitted architectural state. Separately inspect interrupt entry and same-level stack operations; do not change every #SS(0). Reference: https://www.felixcloutier.com/x86/call . Static mismatch candidate, not a reproduced regression.

### A08 — Numerical and architectural x87 boundary review

`src/Turtel.X86/Processor.X87.cs`, `Processor.X87Environment.cs`, `X87State.cs`, `Extended80Math*.cs`.

The exact BigInteger approach is a strength. Preserve it. The existing reported oracle sweeps are valuable but do not certify full-domain transcendental accuracy, all unsupported encodings, all unmasked exceptions or cross-mode environment pointer conversions. Review exception priority (#NM/#MF/#UD/#PF), destination and TOP commitment on masked versus unmasked faults, environment formats and real/protected pointer restore. Use focused native/SoftFloat/MPFR/ROM evidence; distinguish specified results from historically unspecified behavior. No new numerical defect is asserted here. Document residual limits.

### A09 — Approved project naming and responsibility clarity

Owner-approved refinement, subsequent to the static audit. This is not a discovered correctness defect. Preserve the architectural boundaries and consolidate the direct Linux loader into the host executable, retaining it as an optional diagnostic path and retaining straightforward test access. No duplicate loader or additional abstraction framework.

| Existing | Approved target |
|---|---|
| SD-X86 (product) | SD-x86 |
| SDX86.slnx | SDx86.slnx |
| Turtel.X86 | Turtel.x86 |
| SDX86.Core | SDx86.Machine |
| SDX86.Cli | SDx86.Host |
| SDX86.Boot | SDx86.Host/Boot/LinuxBoot.cs |
| SDX86.Checks | SDx86.Checks |
| SD-BIOS | SDx86-BIOS |
| sd-bios.bin | sd-x86-bios.bin |

The repository remains `sd-x86`; distributed executable names are `sd-x86.exe` and `sd-x86`. Manufacturer: Turtle Integration Labs; processor: Turtel 686; ISA designation: i686; CPUID vendor: `TurtelInside` (unchanged). Use matching project, namespace and directory names. Update solution references, tests, scripts, build paths, firmware identification and current documentation. Handle case-only Git renames explicitly on Windows and verify case-sensitive Linux builds. Preserve historical engineering records and snapshot source paths as written.

Regression requirements: build both hosts, preserve direct Linux boot and conventional firmware boot, verify loader tests can reference the host without executing its entry point, and run affected firmware/CLI and cumulative qualification. Naming changes must not alter architectural behavior; expected banner and binary-name changes should be explicitly accounted for in comparisons.

## Educational source refinement

### E01 — Name architectural state, not implementation trivia

`Processor.cs`, `Processor.Operands.cs:43–68,153–202`, `Processor.ControlTransfer.cs`.

Retain the opcode-indexed register array; use named register indices for places that refer specifically to ESP, EAX etc. Introduce descriptive masks or small properties for descriptor P, S, type, DPL, D/B, expand-down, conforming and readable/writable semantics. Preserve raw masks where an instruction encoding table is the natural presentation. Avoid a generic bit-field framework. Use names such as `operandBytes`, `linearAddress`, `physicalAddress`, `descriptorPrivilege` and distinguish selector RPL, CPL and DPL. Comments should explain the architectural rule, not merely repeat a comparison.

### E02 — Decode, execute, retire, fault and restart

`Processor.Execution.cs:10–57,307–326,369–404`.

Keep the explicit opcode switch and partial class. Add a concise source-level overview of instruction decode cursor versus architectural EIP, prefix/operand/address width, the fifteen-byte limit, retirement, faulting EIP, interrupts and REP continuation. Explain opcode group/direction/width conventions where they appear. Explain why REP may yield between elements, when it re-decodes, and how debug/shadow state affects the next boundary. Preserve existing behavior and performance; avoid a wholesale instruction-object abstraction.

### E03 — Make paging and the cache teachable

`Processor.Paging.cs`, `Processor.PaePaging.cs`, physical memory interface and `BoardMemory.cs`.

The implementation already has named paging bits, separate 256-entry direct-mapped read/write caches, effective-user/supervisor tags, A20 address-mapping version, and instruction-page reuse. This is appropriately compact. Explain the two ordinary page-walk indices, PAE cached PDPTEs, 4 KiB slices of large mappings, conservative whole-cache invalidation, write-intent checks versus dirty-bit commitment, and split-access validation. A short `Processor.TranslationCache.cs` partial file may improve the reading order if it avoids churn; not a mandatory split. Preserve the measured `NoInlining` paged-store boundary and explain its cross-host rationale rather than deleting it as cosmetic clutter. Explain that uncached memory-bus support and the board's cache opt-in are intentional contracts, not distinct processor implementations.

### E04 — Illuminate exact floating-point mathematics

`Extended80Math*.cs`, `Extended80.cs`, `X87State.cs`, `Processor.X87*.cs`.

Add a short explanation of the extended format as sign × integer significand × a power of two, then exact rational arithmetic, one rounding step and exception flags. Document precision control, rounding control, signed zero, denormals, unsupported formats, stack tags and exception commitment. The integer square-root midpoint comparison is a particularly good teaching example. Explain range reduction and approximation bounds for transcendental routines and cite the mathematical/reference method. Prefer a few concise invariants to comments on every line. Consider clearer names for exception helpers whose boolean results indicate whether exceptions are masked. Do not change the numerical contract for style.

### E05 — Board timing and peripheral registers

`src/SDX86.Core/AtMachine.cs`, `AtPortBus.cs`, `Pic8259Pair.cs`, `Pit8254.cs`, `Rtc146818.cs`, `Uart16550A.cs`, `AtaPioController` implementation and `Ne2000.cs`.

The shared scheduler and explicit I/O routing are strong. Explain the common PIT-rate board clock, synthetic boundary accounting, host-driven real-time mode, guest-writable TSC offset, deadline ordering, HLT and coalesced IRQs. The board clock is currently named via a UART constant; consider a single conceptually board-owned constant. Selectively name opaque register bit masks and state transitions, especially PIC commands, PIT modes, UART interrupt IDs and modem controls. Keep the existing ATA task-file/command terminology. Document the deliberately functional PIC pulse convention and observed PIT/Linux watchdog behavior; do not disguise them as electrical or cycle fidelity.

### E06 — Firmware as the boot chapter

`firmware/SD-BIOS/sd-bios.asm`, `disk.inc`, `system.inc`, `console.inc`; `src/SDX86.Boot/LinuxBoot.cs`.

The actual BIOS code is an excellent reference. Preserve the assembly. Explain the reset aliases, IVT/BDA/EBDA, initial stack, POST assumptions, boot drive DL, MBR signature and transfer, E820, INT 13h CHS/EDD parameters, saved-frame offsets and carry-flag changes. Explain which headless INT 10h/16h services are compatibility surrogates, not simulated VGA/keyboard hardware. Give the direct Linux loader named setup-header fields and a source-reading guide; clarify it bypasses BIOS/GRUB and is a separate educational boot path. Avoid rewriting firmware for cosmetic consistency.

### E07 — Host integration readability

`src/SDX86.Cli/Program.cs`, `HostDeadline.cs`, `HostEthernet.cs`, `WindowsTap.cs`, `LinuxTap.cs`, `RawDiskImage.cs`.

The host interface must remain outside the CPU/board. Separate argument parsing, terminal key encoding and runner/wait responsibilities into small files only if it improves the reading path; preserve one machine runner. Keep P/Invoke and cancellation details isolated and commented with the corresponding platform contracts. Make help cover all supported combinations; reject ignored options rather than silently accepting them (review `--append` with BIOS and direct-boot network help). Distinguish host input readiness from UART state.

## Documentation and validation

### D01 — Current state versus historical record

`GOAL.md` still starts with the seed-era no-implementation statement and contains completed historical authorizations; `README.md` is closer to engineering status than quick start. `docs/ProcessorProfile.md:12–13` still describes read-only translation caching and synthetic TSC only. Update authoritative current project scope, clock modes, read/write cache, qualified adjusted Debian, known exclusions and unresolved cases. Archive superseded decisions rather than rewriting history. Keep 36-bit physical address bus distinct from the board's managed-array RAM capacity. Explain exact SDK pin (`global.json`) and deliberate patch-update policy. Add source-reading map for the companion manual. Adopt the agreed roadmap as a tracked document after owner approval.

### V01 — Independent verification

Reported baseline: 73 directed groups per host, 45 ROMs, 7,296 native scalar vectors / 47,050 managed decoder executions, 3,840 SoftFloat and 2,560 MPFR cases, 20 native constants, deterministic Linux checkpoints through 900 million boundaries. Preserve these and their known reference differences. Audit harness masking/reconciliation and assert why each discrepancy is legitimate; never weaken comparisons to hide a regression. Confirm focused coverage for cache read/write invalidation, user/supervisor/WP changes, same-CR3 reload, large page slices, A20, dirty-bit clearing/invalidation and split faults. Existing PagingChecks contains several of these cases; extend only actual gaps. Add A01/A02/A03/A07 regressions and host safety checks as appropriate. Run focused checks per change and cumulative regression/OS qualification at milestone, not full Debian boots for every rename. Review documentation-only changes separately.

## Owner gate and suggested sequencing

1. Obtain a second independent Codex audit in a fresh chat, ideally without showing this findings list first. Ask it to inspect code, test high-risk hypotheses and provide exact references, not modify production.
2. Compare findings, resolve disagreements against architectural references and directed tests. Approve a consolidated correction/refinement assignment.
3. Fix confirmed architectural and host robustness defects, with separate regression commits. Apply selective educational refactoring in distinct commits. Avoid performance-driven rewrite and speculative future architecture abstractions.
4. Requalify affected behavior and perform cumulative acceptance on both hosts; retain the historical frozen production baseline. Only then begin user-facing tooling and profile work.
5. Complete roadmap release gates. Final source acceptance and publication remain owner decisions.

**Verdict:** Retain the architecture. Conditional readiness for source refinement; not final source acceptance. The next work should be focused, not a redesign.

Correctness is a requirement. Simplicity is a virtue. Readability is a deliverable. Performance is a discovery.
