# Turtel 686 architectural profile and encoding inventory

D01 and D02 define the managed, uniprocessor scalar and x87 scope. This inventory tracks the implementation against the original Intel instruction summary and the architectural manuals. A listed implementation still needs evidence for its supported modes, widths, operands, flags and fault paths. [Intel Pentium Pro Developer's Manual 242691-001, chapter 6](https://kib.kiev.ua/x86docs/Intel/PentiumPro/242691-001.pdf#page=96), [Intel SDM opcode maps](https://cdrdv2-public.intel.com/874240/325462-090-sdm-vol-1-2abcd-3abcd-4.pdf).

## Identification and system state

| State or facility | Selected interface | Evidence or remaining case |
|---|---|---|
| CPUID | Leaf 0 returns TurtelInside and highest basic leaf 2. Leaf 1 returns signature 00000610h and EDX 0000817Dh. Leaf 2 reports one invocation and zero descriptors. Other input leaves return the leaf 2 response. | Directed reset and CPUID checks. Both Stage 1 hosts boot the generic Linux vendor path with this identity. |
| CPUID leaf 1 EDX | Bits 0, 2, 3, 4, 5, 6, 8 and 15 expose FPU, DE, PSE, TSC, MSR, PAE, CX8 and CMOV. | Unlisted bits are clear. The CPUID limit and feature policy remain subject to the Stage 2 stock kernel run. |
| Control registers | CR0, CR2, CR3 and CR4. CR4 bits 2–5 select TSD, DE, PSE and PAE. CR0 includes PE, MP, EM, TS, ET, NE, WP, AM, NW, CD and PG. | Reset, 36-bit PAE walks, large pages, split writes, registered PDPTE reload and reserved bits have directed evidence. Additional combinations of mode and reserved-bit faults need qualification. |
| Physical addresses and paging | 32-bit linear addresses. Classic 4 KiB and 4 MiB pages use 32-bit physical addresses. PAE 4 KiB and 2 MiB pages reach 36 bits. | PAE tests reach frames above 4 GiB on a test bus. The motherboard allocates only its configured RAM. Opt-in buses support read and write translation caches. PSE-36, PAT, NX, PGE and PCIDs are outside this profile. |
| MSRs and time | The IA32_TSC index 10h is readable and writable at ring 0. RDTSC obeys CR4.TSD. The board drives the counter from either interpreter boundaries or elapsed host time. Other MSR indices produce #GP(0). | Directed MSR round trip, privilege ROM and guest calibration. Clock units and host deadline behavior are described in [Machine clocks](ClockModes.md). |
| Interrupt model | PIC maskable interrupt, NMI, real-mode IVT, protected 16- and 32-bit interrupt and trap gates, task gates, IRET, nested fault handling and shutdown. VM86 has the baseline IOPL and TSS bitmap behavior. | QEMU checks privilege transitions and faults, including VM86 page permissions, PIT interrupt entry and complete frame restoration. Directed NMI and shutdown. Complete the hardware-event priorities when REP, SS inhibition and debug conditions overlap. |
| Debug registers | DR0–DR3 instruction, memory and I/O conditions, DR6 status, DR7 enables and general detect, DR4/DR5 aliases according to CR4.DE. Task switching clears local enables. | Directed and independent ROM evidence. A paged task-switch variant checks DR6.BT and local enable clearing before the incoming task's first instruction. Combined task and asynchronous debug conditions remain open. |
| Omitted facilities | APIC, hardware caches, SMM, machine-check architecture, counter hardware, MMX/SSE, SEP, VME and PVI are unavailable. INVD and WBINVD retain privilege checks and complete with no cache work. RDPMC raises #GP(0) for all indices, and CR4.PCE is reserved. | Directed feature faults and a ring-3 RDPMC comparison. Reserved or unavailable 0F opcodes deliver #UD. |

## Reading the instruction path

1. The [machine scheduler](../src/SDx86.Machine/AtMachine.cs) services eligible events and calls `Processor.Step`. The [fault dispatcher](../src/Turtel.x86/Processor.Faults.cs) handles faults and nested delivery using the architectural EIP and the operation's error code.
2. The [decoder](../src/Turtel.x86/Processor.Execution.cs) starts a local cursor at EIP. `Fetch` enforces the length and code-segment limits. The prefix loop selects operand width, address width and segment override before an explicit opcode switch invokes the instruction family.
3. [Operand decoding](../src/Turtel.x86/Processor.Operands.cs) reads ModR/M and SIB and produces a register encoding or an *effective offset* in a selected segment. Access validation checks the full segment range and adds the cached segment base to form a *linear address*. Paging translates the linear address to a *physical address*, where the motherboard applies its A20 and memory-map rules. LEA stops at the effective offset.
4. The [classic walker](../src/Turtel.x86/Processor.Paging.cs) splits a linear address into directory, table and byte-offset fields. [PAE](../src/Turtel.x86/Processor.PaePaging.cs) first selects one of four cached PDPTEs and uses nine-bit directory and table indices. The final entry supplies the frame and permissions. Large pages terminate the walk at the directory.
5. Successful read and write translations occupy separate caches on the ordinary RAM bus. Their tags distinguish effective user and supervisor access and cover 4 KiB slices even for large pages. Reloading CR3, changing paging or write-protect controls, INVLPG, a page fault and A20 remapping clear both caches and the instruction-fetch shortcut. Fetch-frame reuse also requires the same page, privilege and bus mapping. A write-intent read checks write permission. A split store checks both translations before committing either dirty bit or any data. The [physical bus contract](../src/Turtel.x86/IPhysicalMemory.cs) controls which reuse is legal.
6. Retirement advances EIP to the local cursor. A [REP instruction](../src/Turtel.x86/Processor.Strings.cs) can instead retain EIP and the decoded continuation after one element, giving the scheduler a boundary to consider interrupts. An interrupt or fault discards the continuation. Restart fetches the instruction again using the guest's partially advanced count and indices. A faulting repeated compare or scan restores its starting EFLAGS.

### x87 representation and rounding

An [extended finite value](../src/Turtel.x86/Extended80.cs) is a sign, a 64-bit integer significand with an explicit integer bit, and a binary exponent. The exponent accounts for the format bias and the 63 bits below the explicit integer bit. [Arithmetic](../src/Turtel.x86/Extended80Math.cs) computes an exact integer or ratio, chooses a binary grid from the exponent and the precision-control field, and rounds the quotient using the exact remainder. Nearest-even compares twice the remainder with the denominator. A carry can renormalize the significand. A masked tiny result is quantized directly on the subnormal grid to avoid double rounding. Unmasked overflows and underflows use the architectural exponent adjustment when applicable.

The [instruction handlers](../src/Turtel.x86/Processor.X87.cs) classify operands and decide when to commit the result and pop the stack based on the exception masks. This keeps integer arithmetic and guest-visible state changes in separate places. Transcendental checks cover the documented ranges and error bounds described in the [engineering log](EngineeringLog.md#x87-periodic-transcendental-functions).

## Primary opcode coverage

The ranges below are hexadecimal. Group entries require the indicated ModR/M extension, operand and prefix rules.

| Opcode range | Implemented families | Representative evidence and remaining work |
|---|---|---|
| 00–3F | ADD, OR, ADC, SBB, AND, SUB, XOR and CMP register, memory and accumulator immediates. Segment pushes/pops, segment prefixes and decimal adjust. 0F opens the extended map. | Exhaustive byte arithmetic, real-mode arithmetic and decimal ROMs, and 7,296 native 16- and 32-bit cases across register, memory and immediate forms. |
| 40–6F | INC/DEC, register and immediate stack forms, PUSHA/POPA, BOUND, ARPL, IMUL immediate, INS/OUTS, segment and size overrides. | Real-mode frame, multiply and segment ROMs. Compare I/O string permission and partial completion combinations. |
| 70–8F | Jcc short, group 1 immediate arithmetic, TEST, XCHG, MOV, segment MOV, LEA and POP r/m. | Arithmetic and memory-addressing ROMs, including the 82h byte alias and its LOCK memory form. Continue invalid ModR/M coverage. |
| 90–AF | NOP/XCHG accumulator, CBW/CWDE, CWD/CDQ, far CALL, FWAIT, PUSHF/POPF, LAHF/SAHF, moffs MOV, TEST and scalar strings. | Real/protected control transfers, flag and REP checks. More coverage for overridden REP addresses and asynchronous debug or IRQ arrival. |
| B0–DF | Immediate MOV, rotates and shifts, RET/RETF, LES/LDS, ENTER/LEAVE, software interrupts, IRET, AAM/AAD, SALC, XLAT and x87 escape groups D8–DF. | Call gate, stack-frame, decimal and x87 ROMs. QEMU comparison includes D6h SALC and shift group /6. Check mixed stack widths, failed call-gate pushes and x87 memory forms. |
| E0–FF | LOOPcc/JCXZ, scalar IN/OUT, relative and far transfers, LOCK and repeat prefixes, INT1, HLT, flags, group 3 and INC/DEC/CALL/JMP/PUSH via ModR/M. | Loop, TSS I/O, serial and PIT wake tests. Directed and physical-host evidence covers group 3 /1 and F1h INT1. QEMU compares F3 RET and F2 MOVS. |

## Extended opcode coverage

| Opcodes | Implemented families | Representative evidence and remaining work |
|---|---|---|
| 00–03, 06, 08–09, 0B, 20–23 | Task and descriptor registers, access/limit queries, CLTS, cache controls, UD2, control/debug moves. | Descriptor, paging, debug and privilege fixtures. Additional trap priorities and invalid cases remain. |
| 0D, 18–1F, 30–33, 40–4F | Reserved and multi-byte NOP space, ENDBR32 legacy NOP, RDMSR/WRMSR, RDTSC, RDPMC fault, CMOVcc. | BusyBox startup, descriptor ROM, NOP address decoding and timer checks. |
| 80–9F, A0–A5, A8–AD, AF | Near Jcc, SETcc, FS/GS stack forms, CPUID, BT/BTS/BTR, SHLD/SHRD and signed IMUL. | Bit, control, segments and multiply ROMs. Additional width and count combinations remain. |
| B0–B7, BA–BF, C0–C1, C7–CF | CMPXCHG, far pointer loads, BT group, scans, BTC, extending MOV, XADD, CMPXCHG8B and BSWAP. B9h is reserved and faults. | Atomic, bit-string and load tests. QEMU compares the equal-width MOVSX/MOVZX variants. Additional invalid group members and prefix interactions need review. |
| Other extended encodings | Invalid instructions and opcodes for omitted facilities raise #UD. | Directed cases include SYSCALL, SIMD and POPCNT. |

The compatibility convention ignores F2/F3 on implemented non-string forms and repeats non-comparison strings for either prefix. Compare and scan use the prefix's stated ZF condition. LOCK requires a supported memory destination and faults if combined with either repeat prefix. These conventions include forms that Intel leaves undefined, such as a repeat prefix on an ordinary arithmetic instruction. [Intel repeat-prefix definitions](https://intel.github.io/SDM/instruction/REP-REPE-REPZ-REPNE-REPNZ.html), [Intel reserved NOP space](https://cdrdv2-public.intel.com/850979/253669-087-sdm-vol-3b.pdf#page=426).

## x87 groups

| Encodings | Implemented behavior and evidence |
|---|---|
| D8, DC, DA and DE arithmetic/compare groups | Scalar real and integer operands, register destinations, popping forms, ordered/unordered compare and integer flags. Existing finite arithmetic and square-root corpus compares 3,840 samples with SoftFloat 3e. QEMU checks selected stack and status fields. |
| D9 real-memory and register groups | Environment and control, load/store, constants, stack adjustment, sign/classify/test, remainder, exponent and transcendental operations. MPFR 4.2.1 covers 2,560 numerical samples. Native constant cases cover rounding controls. The legacy FSTP alias has separate evidence for an empty source. |
| DB, DD and DF data/control groups | Extended and IEEE transfers, signed integers, packed BCD, free/store/compare, save/restore, native and legacy floating-point exceptions. Directed and independent ROM evidence covers both environment formats and selected exceptions. The ROM matrix includes the legacy FCOM, FCOMP, FXCH, FSTP and FFREEP register encodings across D9, DC, DD, DE and DF. |

Continue exception-priority tests across memory protection, pending x87 errors and reserved encodings. Qualify special and unsupported numeric representations, masked and unmasked exceptions, precision and rounding boundaries, stack effects and the documented approximation domains. The engineering log records oracle-specific exceptions by case.
