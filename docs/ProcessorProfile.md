# Turtel 686 architectural profile and encoding inventory

D01 and D02 define the managed, uniprocessor scalar and x87 scope. This inventory tracks the implementation against the original Intel instruction summary and the architectural manuals. A listed implementation still needs evidence for its supported modes, widths, operands, flags and fault paths. [Intel Pentium Pro Developer's Manual 242691-001, chapter 6](https://kib.kiev.ua/x86docs/Intel/PentiumPro/242691-001.pdf#page=96), [Intel SDM opcode maps](https://cdrdv2-public.intel.com/874240/325462-090-sdm-vol-1-2abcd-3abcd-4.pdf).

## Identification and system state

| State or facility | Selected interface | Evidence or remaining case |
|---|---|---|
| CPUID | Leaf 0 returns TurtelInside and highest basic leaf 2. Leaf 1 returns signature 00000610h and EDX 0000817Dh. Leaf 2 reports one invocation and zero descriptors. Other input leaves return the leaf 2 response. | Directed reset and CPUID checks. Both Stage 1 hosts boot the generic Linux vendor path with this identity. |
| CPUID leaf 1 EDX | Bits 0, 2, 3, 4, 5, 6, 8 and 15 expose FPU, DE, PSE, TSC, MSR, PAE, CX8 and CMOV. | Unlisted bits are clear. The CPUID limit and feature policy remain subject to the Stage 2 stock kernel run. |
| Control registers | CR0, CR2, CR3 and CR4. CR4 bits 2–5 select TSD, DE, PSE and PAE. CR0 includes PE, MP, EM, TS, ET, NE, WP, AM, NW, CD and PG. | Reset, 36-bit PAE walks, large pages, split writes, registered PDPTE reload and reserved bits have directed evidence. Additional combinations of mode and reserved-bit faults need qualification. |
| Physical addresses and paging | 32-bit linear addresses. Classic 4 KiB and 4 MiB pages use 32-bit physical addresses. PAE 4 KiB and 2 MiB pages reach 36 bits. | PAE test reaches frames above 4 GiB. PSE-36, PAT, NX and persistent translation caching are outside this profile. |
| MSRs and time | The IA32_TSC index 10h is readable and writable at ring 0. RDTSC uses the board's synthetic clock and obeys CR4.TSD. Other MSR indices produce #GP(0). | Directed MSR round trip, privilege ROM and guest calibration. The earlier boot watchdog skew is tracked in the engineering log. |
| Interrupt model | PIC maskable interrupt, NMI, real-mode IVT, protected 16- and 32-bit interrupt and trap gates, task gates, IRET, nested fault handling and shutdown. VM86 has the baseline IOPL and TSS bitmap behavior. | QEMU slice for privilege transitions and faults. Directed NMI and shutdown. Complete the hardware-event priorities when REP, SS inhibition and debug conditions overlap. |
| Debug registers | DR0–DR3 instruction, memory and I/O conditions, DR6 status, DR7 enables and general detect, DR4/DR5 aliases according to CR4.DE. Task switching clears local enables. | Directed and independent ROM evidence. Task-switch debug and rare combined conditions need broader coverage. |
| Omitted facilities | No APIC, hardware caches, SMM, machine-check architecture, counter hardware, MMX/SSE, SEP, VME or PVI. INVD and WBINVD retain privilege checks and complete with no cache work. | The reserved-fault paths for missing facilities need more negative coverage, including RDPMC and the later encodings in the 0F map. |

## Primary opcode coverage

The ranges below are hexadecimal. Group entries require the indicated ModR/M extension, operand and prefix rules.

| Opcode range | Implemented families | Representative evidence and remaining work |
|---|---|---|
| 00–3F | ADD, OR, ADC, SBB, AND, SUB, XOR and CMP register, memory and accumulator immediates. Segment pushes/pops, segment prefixes and decimal adjust. 0F opens the extended map. | Exhaustive byte arithmetic, real-mode arithmetic and decimal ROMs, and 7,296 native 16- and 32-bit cases across register, memory and immediate forms. |
| 40–6F | INC/DEC, register and immediate stack forms, PUSHA/POPA, BOUND, ARPL, IMUL immediate, INS/OUTS, segment and size overrides. | Real-mode frame, multiply and segment ROMs. Compare I/O string permission and partial completion combinations. |
| 70–8F | Jcc short, group 1 immediate arithmetic, TEST, XCHG, MOV, segment MOV, LEA and POP r/m. | Arithmetic and memory-addressing ROMs, including the 82h byte alias and its LOCK memory form. Continue invalid ModR/M coverage. |
| 90–AF | NOP/XCHG accumulator, CBW/CWDE, CWD/CDQ, far CALL, FWAIT, PUSHF/POPF, LAHF/SAHF, moffs MOV, TEST and scalar strings. | Real/protected control transfers, flag and REP checks. More coverage for overridden REP addresses and asynchronous debug or IRQ arrival. |
| B0–DF | Immediate MOV, rotates and shifts, RET/RETF, LES/LDS, ENTER/LEAVE, software interrupts, IRET, AAM/AAD, SALC, XLAT and x87 escape groups D8–DF. | Call gate, stack-frame, decimal and x87 ROMs. QEMU comparison includes D6h SALC and shift group /6. Check mixed stack widths, failed call-gate pushes and x87 memory forms. |
| E0–FF | LOOPcc/JCXZ, scalar IN/OUT, relative and far transfers, LOCK and repeat prefixes, INT1, HLT, flags, group 3 and INC/DEC/CALL/JMP/PUSH via ModR/M. | Loop, TSS I/O, serial and PIT wake tests. Directed and physical-host evidence covers group 3 /1 and F1h INT1. Prefix combinations need review. |

## Extended opcode coverage

| Opcodes | Implemented families | Representative evidence and remaining work |
|---|---|---|
| 00–03, 06, 08–09, 0B, 20–23 | Task and descriptor registers, access/limit queries, CLTS, cache controls, UD2, control/debug moves. | Descriptor, paging, debug and privilege fixtures. Additional trap priorities and invalid cases remain. |
| 1E–1F, 30–32, 40–4F | ENDBR32 legacy NOP, multi-byte NOP, RDMSR/WRMSR, RDTSC, CMOVcc. | BusyBox startup, descriptor ROM and timer checks. RDPMC at 33h remains a scoped omitted-facility encoding review item. |
| 80–9F, A0–A5, A8–AD, AF | Near Jcc, SETcc, FS/GS stack forms, CPUID, BT/BTS/BTR, SHLD/SHRD and signed IMUL. | Bit, control, segments and multiply ROMs. Additional width and count combinations remain. |
| B0–B7, BA–BF, C0–C1, C7–CF | CMPXCHG, far pointer loads, BT group, scans, BTC, extending MOV, XADD, CMPXCHG8B and BSWAP. B9h is reserved and faults. | Atomic, bit-string and load tests. Equal-width extending encodings, invalid group members and prefix interactions need review. |
| Other extended encodings | The profile rejects the explicit undefined forms and known omitted SEP, RSM and EMMS forms. | Complete the classification of the remaining extended opcode holes and later facilities. |

## x87 groups

| Encodings | Implemented behavior and evidence |
|---|---|
| D8, DC, DA and DE arithmetic/compare groups | Scalar real and integer operands, register destinations, popping forms, ordered/unordered compare and integer flags. Existing finite arithmetic and square-root corpus compares 3,840 samples with SoftFloat 3e. QEMU checks selected stack and status fields. |
| D9 real-memory and register groups | Environment and control, load/store, constants, stack adjustment, sign/classify/test, remainder, exponent and transcendental operations. MPFR 4.2.1 covers 2,560 numerical samples. Native constant cases cover rounding controls. The legacy FSTP alias has separate evidence for an empty source. |
| DB, DD and DF data/control groups | Extended and IEEE transfers, signed integers, packed BCD, free/store/compare, save/restore, native and legacy floating-point exceptions. Directed and independent ROM evidence covers both environment formats and selected exceptions. The ROM matrix includes the legacy FCOM, FCOMP, FXCH, FSTP and FFREEP register encodings across D9, DC, DD, DE and DF. |

Continue exception-priority tests across memory protection, pending x87 errors and reserved encodings. Qualify special and unsupported numeric representations, masked and unmasked exceptions, precision and rounding boundaries, stack effects and the documented approximation domains. The engineering log records oracle-specific exceptions by case.
