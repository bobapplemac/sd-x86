# Approved decisions — initial baseline

All D01–D14 approved by owner. Detailed engineering selections within these boundaries are delegated, not pre-qualified. Record subsequent decisions with ID, evidence, alternatives, rationale, impact and review status.

| ID | Approved policy |
|---|---|
| D01 | Turtel 686 original P6-class scalar profile; real/protected/v8086, x87, PSE/PAE, debug, task switching, TSC, CPUID and applicable MSRs. Vendor TurtelInside, family 6, proposed model 1/stepping 0, 32-bit linear and 36-bit physical address profile subject to reconciliation. |
| D02 | Omit local APIC, SMM, machine checks, performance counter hardware and caches initially; correct applicable instructions and faults, advertise only supported capabilities. No SIMD/SMP. Investigate optional facilities explicitly. |
| D03 | Deterministic synthetic time, single-threaded guest scheduler, asynchronous host I/O allowed; specify time advancement and interrupt rules. |
| D04 | Minimal AT-style motherboard, architectural/functional compatibility and compatible timing, no silicon or pin replication. Ordinary glue logic authorized. NE2000 preferred; investigate virtio-net MMIO and provisionally select it for Stage 2 only if compelling evidence justifies it. Both selectable controllers are a future opportunity, not an initial dual-controller requirement. No PCI expansion without approval. |
| D05 | 256 MiB default configurable RAM. |
| D06 | Linux 6.1 LTS for Stage 1; BusyBox, unmodified source, custom configuration allowed. |
| D07 | Debian 12 i386 stock userspace and official GRUB; stock kernel preferred. Unmodified upstream driver module or official Debian kernel rebuild with configuration-only changes permitted to enable supported legacy hardware. No guest defect workarounds or source patches. Record delta. |
| D08 | Readable managed x87; BigInteger permitted and preferred for investigation; independent arithmetic libraries as test references. |
| D09 | Independent SD-BIOS ROM, NASM primarily, freestanding C permitted where justified. |
| D10 | Linux TAP first, Windows Ethernet backend subsequently; isolated deterministic backend permitted. Shared raw-frame interface, opt-in external networking. |
| D11 | Independent, reproducible architectural and device qualification, human source acceptance mandatory. |
| D12 | Windows x64 and Linux x64 first-class hosts. |
| D13 | One repository; independent processor library, motherboard, host and firmware boundaries. |
| D14 | Option B: autonomous planning, provisional gates, both stages, incremental validated commits and pushes to verified GitHub origin; owner reserves final source acceptance, releases and material scope changes. |

## Delegated initial investigations

The initial investigations cover the architectural feature inventory and CPUID vendor handling, optional facilities, virtual timing, the memory map and reset alias, kernel package and configuration verification, NIC and host backend selection, x87 contracts, the firmware ABI and toolchain, and independent validation. Subsequent delegated choices and their evidence are recorded in the [engineering log](EngineeringLog.md) and [qualification matrix](QualificationMatrix.md).

## First post-qualification revision

The owner authorized selectable real-time operation and use of the dedicated TAP-Windows6 adapter. The initial decisions above describe the historical baseline. The following implementation choices are provisional pending owner source review.

| ID | Choice and rationale | Evidence and impact |
|---|---|---|
| R01 | Retain deterministic time as the default and add an opt-in real-time clock using .NET Stopwatch. Keep elapsed motherboard time separate from guest-writable IA32_TSC. Sample at the normal processor boundary and use deadline or input waits during halt. | Existing deterministic execution and fixture bytes retain their contract. A shared board and CPU keep the hardware rules in one place. [Clock usage](ClockModes.md) |
| R02 | Preserve full elapsed time after a host stall. Skip complete, unchanged PIT periods with a due edge retained for the PIC and preserve the scheduled phase and any pending reload. | A stalled host can miss timer deliveries, as the PIC retains one pending request per IRQ. The directed comparisons and the suspended-host workload exercise phase and delivery. [Engineering log](EngineeringLog.md) |
| R03 | Use the owner-provided TAP-Windows6 adapter only, with an isolated /30 and no gateway. Scope temporary ICMP and reverse SSH firewall access to the named interface and test addresses. | Exercises the existing raw TAP backend through the normal CLI. The default remains without host networking. [Debian fixture](DebianFixture.md) |
| R04 | Use original, counted fixed-workloads for baseline measurements, with separate host monotonic timing. Use a matched masked and unmasked PIT workload to characterize IRQ delivery. | Counts, source and measurement method are reproducible. Historical processor comparisons need equivalent workloads and toolchains. [Engineering log](EngineeringLog.md) |
| R05 | Use cancellable high-resolution timers only in the host idle wait. Compare absolute board deadlines with Stopwatch again before waiting. | A halted guest with a 1 kHz timer exposed heavy IRQ loss with millisecond waits. Native deadline waits leave the board clock and instruction paths unchanged. [Clock usage](ClockModes.md) |
| R06 | Retain the deterministic qualification configuration for stock Debian on the reference workstation. Keep real-time opt-in and carry forward the measured stock Debian startup limit. | Stage 1 and the independent peripheral tests pass in both clock modes. Stock Debian enters userspace in real time but the serial device dependency times out before login on both hosts. Constrained QEMU runs reproduce the failure. [Qualification matrix](QualificationMatrix.md) |

## Supplemental performance investigation

The owner authorized measured implementation improvements after completion of the timing revision. Architectural correctness, readable source and reproducible behavior govern each retained change.

| ID | Choice and rationale | Evidence and impact |
|---|---|---|
| P01 | Preserve the completed timing revision as the executable reference. Compare one candidate at a time using fixed guest work, alternating trials and exact deterministic observations. | Earlier qualification remains available by commit ID. Independent architectural and device references still govern disagreements. [Performance records](Performance.md) |
| P02 | Reuse the serial queue readiness task at CPU and idle boundaries. The processor can check for an arrival while the existing bounded channel owns buffering and backpressure. | Integer, memory and REP kernels improved on both hosts. Three-pair Stage 1 boot medians improved and the fixed UART IRQ timestamp matched the pinned executable. [Performance records](Performance.md) |
| P03 | Test x87 carry and subnormal boundaries by the rounded significand's bit length. Keep the existing exact quantizer and construct overflow saturation only when needed. | The isolated change improves both x87 workloads and cuts allocations per fixed FADD by 25%. Both hosts passed independent numerical reference checks. The combined ratio shortcut showed a WSL2 regression and was dropped. [Performance records](Performance.md) |
| P04 | Allow the existing physical bus to perform an aligned read when the backing store is ordinary RAM. Keep the byte path for other addresses and implementations. | Paging and PAE checks match the reference. Both host Stage 1 boots improved in the measured pairs, with a small WSL2 microbenchmark trade-off recorded separately. [Performance records](Performance.md) |
| P05 | Reuse the Ethernet channel readiness task across guest boundaries and idle waits. Preserve the bounded ingress channel and frame delivery order. | Integer, memory and REP workloads improved with an idle backend. Stage 1 boot pairs improved on both hosts and isolated frame and wake checks passed in both clock modes. [Performance records](Performance.md) |
| P06 | Keep the original RTC advancement after the experiment to reuse oscillator time. | Active and halted real-time workload results did not show a meaningful improvement on both hosts. [Performance records](Performance.md) |
| P07 | Reduce the exact host-to-TSC ratio once and use a single-word product when it fits. Use the wide product beyond that limit. | Real-time fixed workloads improved on both hosts. The independent wide-integer calculation agrees across the fast-path limit and the sampling and wait contracts are preserved. [Performance records](Performance.md) |
| P08 | Retain the common linear read path after measuring a separate one-byte shortcut. | The isolated REP test improved. Two Stage 1 pairs per host showed no clear effect on complete boot. [Performance records](Performance.md) |
| P09 | Keep deterministic mode as the qualified stock Debian configuration after performance regression. | Both hosts passed deterministic cold persistence and authenticated networking. Both real-time stock Debian attempts repeated the serial device timeout. Stage 1 and independent device checks passed in both modes. [Qualification matrix](QualificationMatrix.md) |

## Stock Debian execution-performance revision

| ID | Choice and rationale | Evidence and impact |
|---|---|---|
| E01 | Translate the first byte of each instruction page, then reuse its physical frame for subsequent bytes of that instruction on stable memory buses. Keep unpaged fetch on the direct path and compute the first-byte check inside the paging case. | The initial six-billion-boundary Debian pair took 12–13% less time on each host with identical serial bytes. The follow-up improved unpaged memory and idle-network measurements on both hosts and kept deterministic state and PAE behavior. [Execution performance](ExecutionPerformance.md) |
| E02 | Retain a fixed 256-entry cache for successful paged reads, with a separate opt-in for buses that support reuse across instructions. Keep existing walks for write intent and stores. | Alternating stock trials of the original cache improved on both hosts with identical serial output. The opt-in implementation passed the directed, deterministic and independent QEMU invalidation checks and the cumulative stock deterministic regression. [Execution performance](ExecutionPerformance.md) |
| E03 | Keep the existing MOV operand path after testing a register-only branch and a smaller direct register access. | The extra branch slowed both initial stock pairs. The smaller change showed inconsistent cold-process results and a 2.0% rise in median warmed native PAE elapsed time with identical architectural state. [Execution performance](ExecutionPerformance.md) |
| E04 | Let the physical bus perform aligned four- and eight-byte stores when the address maps to ordinary RAM. Keep existing translation and split-store validation before writing. | Native warmed PAE and unpaged memory workloads improved. Directed checks covered little-endian writes, RAM endpoints, ROM, holes and A20 aliasing. The pinned deterministic state matched. [Execution performance](ExecutionPerformance.md) |
| E05 | Return immediately when the PIC has no bits to prioritize. | The warmed interrupt-enabled PAE workload improved in all four native pairs. The fixed IRQ workload matched the original delivery count, timestamp and work. [Execution performance](ExecutionPerformance.md) |
| E06 | Cache successful write translations in a separate fixed array on buses that explicitly support dirty-state reuse. Keep the existing walker for misses and validate split stores before either dirty or data update. | Read-modify-write improved on both hosts. Two controlled follow-ups found no repeatable WSL2 mixed regression. Directed, pinned and QEMU paging evidence agreed. [Write translation caching](ExecutionPerformance.md#write-translation-caching) |
| E07 | Keep the existing segment permission checks and byte-ordered immediate fetch. | Three directed and differential Windows experiments gave no clear mixed-workload improvement for the added paths or bus contract. [Instruction-path counts](ExecutionPerformance.md#instruction-path-counts) |
| E08 | Keep the existing real-time conversion and synchronization path after testing equal-sample shortcuts in the board and CLI. | Both shortcuts preserved focused timing behavior. The board version slowed native integer execution, and the CLI version improved that loop without an established mixed-workload gain. [Equal real-time samples](ExecutionPerformance.md#equal-real-time-samples) |
| E09 | Use the existing segment and data checks directly for the memory operands of string instructions. | REP STOSB and mixed Stage 1 improved on both hosts. Pinned state, directed faults and interrupt recovery, and focused QEMU comparisons passed. [Direct string memory access](ExecutionPerformance.md#direct-memory-access-for-string-operands) |
| E10 | Keep the explicit board A20 enable state after testing a precomputed address mask. | The mask preserved A20 aliases and invalidation, with mixed Stage 1 flat and small opposing effects in paged workloads. [A20 address mask experiment](ExecutionPerformance.md#a20-address-mask-experiment) |
