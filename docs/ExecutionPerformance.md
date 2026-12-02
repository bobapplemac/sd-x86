# Execution performance and real-time Debian

This revision follows the bounded execution-performance assignment. It uses the unchanged Debian 12 i386 disk, stock 6.1.0-47-686-pae kernel, packaged GRUB and SD-BIOS. The target is complete Stage 2 in real time on Windows x64 and Ubuntu WSL2. Both existing clock contracts and all previous architectural and device qualifications apply.

| Reference | Revision |
|---|---|
| Initial qualification | `0e7f881491119327597437fbdb1398a6bccde809` |
| Completed timing revision | `fd448618847a48855dc4ff9e80a0bd717b4b9383` |
| Previous qualified optimized source | `53c5632200051368bf69aaf73f7d18bff627a8fe` |
| Starting repository baseline | `8c430fe3202f6a9bd6157a031bf3fb353ce79e05` |

The baseline remains independently buildable from `git archive`. The Debian golden disk SHA-256 is `706406e76cc9ac5dac2b5c027a78a2320258ed75e005c470368c450ac6a608de`. Baseline observations and fixed-workload definitions are in the [previous performance record](Performance.md). Use fresh writable copies, a full Release CLI and the [existing Debian acceptance harness](DebianFixture.md) for cold boots and guest compilation. Use deterministic `--steps` for comparisons that end at the same scheduler boundary. Real-time TSC measures nominal elapsed host time. Count retired instructions and interpreter boundaries separately.

## Stock Debian boot profile

A separate counting build sampled the current guest PC every 65,536 advance boundaries, exported totals every 67,108,864 boundaries and ran the normal firmware and disk boot. Between boundaries 4,227,858,432 and 6,710,886,400, the guest retired 2,482,677,508 instructions with 345,258 REP continuation boundaries. All processor steps in this interval used PAE. The interval averaged 3.050 page walks and 2.710 instruction bytes per boundary. Of the fetches, 1.710 per boundary followed another byte of the same instruction in the same page. The interpreter decoded 0.952 ModR/M operands, read 0.256 explicit linear data ranges, wrote 0.084 and advanced devices 0.010 times per boundary. This interval used approximately one host core and ended at 121 MiB RSS. The counting process allocated about 1 MB including its diagnostics and reported zero collections in the interval.

The predominant guest routines were `mpihelp_submul_1` (23,861 PC samples), `mpihelp_addmul_1` (8,627) and `mpihelp_mul_1` (1,196) out of 37,888 samples. The same Debian kernel under QEMU reported their addresses from `/proc/kallsyms` on the authenticated console. The measured run used a different kernel relocation. Relative symbol offsets and the exact extracted kernel disassembly identify the hot loop. The loop uses register and memory MOV, shifts, two-operand IMUL, add and carry arithmetic, comparisons, CMOV, SETcc and short branches. The most frequent primary opcode bytes were `8b` and `89`, followed by the `0f` extended-map escape. The memory-heavy instructions in the loop include dword reads and writes of stack slots and limb arrays. [Linux MPI source](https://kernel.googlesource.com/pub/scm/linux/kernel/git/mricon/linux/%2B/refs/heads/b4/docs-pgp-guide/lib/mpi/generic_mpih-mul3.c).

A 25-second managed EventPipe sample on native Windows during the stock boot attributed 32.2% of sample intervals to stacks containing `WalkPages`, 18.2% to `MoveRegisterOrMemory` and 7.5% to `Fetch`. These inclusive sample shares overlap and depend on runtime sampling points. They corroborate the high walk and move counts and guide the order of the experiments.

The diagnostic archive generator changes an extracted copy of the pinned source. Build its CLI in Release and set `SDX86_LOCAL_PROFILE` to a fresh local JSONL path before running the existing acceptance harness. The JSONL contains the sample PC histogram, named counters, opcode counts, host CPU time, RSS, allocations and collection counts. Counter measurements include diagnostic overhead. Use ordinary Release binaries for timing.

```sh
python3 tools/prepare-execution-profile.py local/profile-src
dotnet build local/profile-src/src/SDX86.Cli -c Release -o local/profile-cli
SDX86_LOCAL_PROFILE=local/stock-profile.jsonl python3 tests/check-debian-console.py \
  --cli local/profile-cli/SDX86.Cli.dll --bios ROM --disk GOLDEN_DISK \
  --copy NEW_LOCAL_IMAGE --key LOCAL_FIXTURE_KEY --log NEW_SERIAL_LOG

python3 tools/measure-stock-boot.py --baseline BASELINE_CLI --candidate CANDIDATE_CLI \
  --bios ROM --disk GOLDEN_DISK --output NEW_LOCAL_DIRECTORY --steps 6000000000
```

The fixed boot tool alternates build order between trials and compares the complete serial bytes at the same boundary. The Windows EventPipe Speedscope file SHA-256 is `a6f3d45fd371ca0f87a0b1528fe8b99c7f2ab1516c7b19eec1b945770a3dd8b7`.

## Work-package order

1. Reuse a translation within one instruction on a stable memory bus. Keep byte reads, segment limits and cross-page fault order.
2. Measure the remaining walk cost and qualify a small TLB if it remains material. Test classic, PAE, large-page, permission, accessed/dirty and invalidation behavior against architectural and independent references.
3. Measure ordinary operand and register movement after the translation changes. Prioritize the common MOV paths observed in the stock kernel and check the effect on other instruction classes.

After these three packages, re-profile the complete machine. Up to two coherent additional packages can follow if the evidence supports them. The stock fixture and systemd deadlines are fixed. Earlier constrained QEMU results support an execution-capacity hypothesis for the serial startup failure. Each repeated attempt needs its own diagnosis.

Native Windows x64 is the primary environment for the remaining development. Use focused directed and deterministic differential checks and short representative Release measurements for each experiment. Run benchmarks serially with controlled host load. Run broader Windows qualification at coherent work-package boundaries and retain justified changes in individually reversible commits. Use WSL2 and independent references during development for architectural or platform-specific questions. The cumulative revision must meet the same Windows and WSL2 performance and final qualification requirements.

## Instruction-local fetch translation

On a bus that explicitly guarantees stable reads during instruction fetch, each byte on the same linear page can use the first byte's physical frame. The decoder still reads each byte in order, checks each byte against the code-segment and 15-byte limits, and translates any byte on a new page. The first byte of every instruction starts a fresh translation. Buses that do not opt in keep the original series of walks.

One fixed stock firmware-boot pair per host ran six billion boundaries on the same golden input. Windows ran the baseline first and WSL2 ran the candidate first. The host series overlapped with other qualification. All four runs produced identical 14,860-byte serial streams with SHA-256 `70c9be56734125c1e8da01440064b83b9a6c36e238146e3748442979a0d2a487`.

| Host | Baseline seconds | Instruction-local fetch seconds |
|---|---:|---:|
| Windows | 323.625 | 283.687 |
| Ubuntu WSL2 | 367.565 | 319.536 |

Both hosts passed 67 directed checks. The added cross-page case checked exact CR2 and error code, unchanged EIP on the fault, read access bits and a correct restart from noncontiguous physical frames. It also verified the current instruction-local policy after changing a mapping between two instructions. WSL2 matched the pinned build and QEMU on all 44 ROMs. Direct Linux state, serial and timing matched the original at 40 million, 100 million, 450 million and 900 million boundaries.

The unpaged fixed integer median fell from 32.638 to 31.416 M retired instructions/s on Windows and from 29.802 to 29.292 on WSL2. Memory throughput fell from 11.231 to 11.051 and 10.486 to 10.044 M accesses/s respectively. REP medians were essentially unchanged on Windows and fell by under 1% on WSL2. Each unpaged comparison used six retained alternating pairs and agreed on deterministic boundary counts. The stock paged boot benefit supports keeping the change while further iterations measure the unpaged trade-off. Windows and WSL2 JSONL SHA-256 `59ee3816421389b2e4e3bf1ce1821368573a3b865b9b190b8ec6ac836979d3ae` and `935a4b5844361100f2deccb864ded89e0be3a51dea745b6350221d2219eaf609`.

The fresh full deterministic baseline reached the getty on Windows in 735.093 seconds and under WSL2 in 820.168 seconds. Guest C compile and execution took 21.953 and 25.545 host seconds. Both authenticated and completed the package and isolated networking exercise. The instrumented WSL2 boot reached the getty in 866.812 seconds, passed the guest C workload in 27.748 seconds and halted. Those timing figures include the overhead of profiling. Its raw counter and PC sample SHA-256 is `53d25c0129314daec7461268eda555a71521245ae81dc7983cfbbc4846cb42d7`.

## Read-translation cache contract

Even after eliminating 1.710 same-instruction walks per boundary, the measured arithmetic interval has about 1.34 walks remaining per boundary. The cache uses 256 direct-mapped entries for successful paged reads. An entry contains the 4 KiB linear page, its physical frame and whether the successful read was supervisor or user mode. The access category must match on reuse. This conservatively misses if privilege changes. Larger pages occupy ordinary slices, and classic and PAE misses still use their existing walkers and address widths. The CPU allocates the array only for a bus that explicitly supports reuse across instructions. Instruction-local fetch support alone continues to use page walks at the start of each instruction page.

Current Turtel 686 omits PGE and PCIDs. The cache therefore belongs to the current address space. Each successful CR3 load clears it, including same-value loads and 32-bit hardware task loads. Paging, cache-control, write-protection and relevant CR4 mode transitions clear it. INVLPG conservatively clears every entry after validating its operand, covering every slice of a large page. Page faults clear the cache before delivery. Reset, host bootstrap and changes to the board's physical decoding also clear it. A guest edit to a page-table entry is an ordinary memory write, so an earlier translation may remain usable until invalidation or replacement. The historical Intel manual explicitly allows INVLPG to invalidate more than the addressed page. [Intel Pentium Pro manual, sections 3.7 and 11.9](https://datasheets.chipdb.org/Intel/x86/Pentium%20Pro/242692_1.PDF#page=76), [Intel SDM, section 4.10.4](https://www.intel.com/content/dam/www/public/us/en/documents/manuals/64-ia-32-architectures-software-developer-vol-3a-part-1-manual.pdf#page=141).

Only successful read translations enter this cache. The first walk validates permissions and reserved bits and updates the accessed state. Write-permission probes, read-modify-write intent and stores use the existing walkers, including live supervisor write protection, dirty-bit updates and all-page validation before split stores. Misses use the existing fault address, error code and delivery behavior. Neither decoded instructions nor memory values are cached.

In the same instrumented arithmetic interval, the fetch-plus-TLB build retired the exact same 2,482,677,508 instructions, sampled the same guest PCs and issued the same byte and operand operations. It made 210,184,820 PAE walks instead of 7,574,244,773. The cache reported 3,118,232,796 hits and 155,783 misses, a 99.995% hit rate in this interval. Most remaining walks served writes or write-intent accesses. The diagnostic interval took 190.110 → 142.885 seconds. Release comparisons are measured separately.

The first Release cache build completed the fixed stock boot on WSL2 in 290.491 s against 322.164 s for instruction-local fetch alone. Windows measured 374.109 s against 282.141 s. All four serial streams matched. The opposite host results prompted a reverse-order repeat and a separate implementation that keeps the same contract while moving cache fills and physical-decode invalidation out of the hit path. Attaching EventPipe to a pre-existing candidate process from a different permission context failed. An instrumented Windows candidate built from the same diagnostic source provides per-phase counts independently.

The WSL2 diagnostic cache build reached the stock getty in 707.203 host seconds and compiled and ran C in 21.136 seconds. Within the guest C command, consecutive complete diagnostic snapshots span 268,435,456 boundaries over 18.685 host seconds and count 237,979,791 retired instructions, 30,406,511 REP continuations, 2,927 faults, 46,186 IRQ deliveries, 80,109,805 walks, 308,211,924 TLB hits and 2,480,035 misses. The interval used 17.960 host CPU seconds, ended at 195 MiB RSS and reported 2.83 MB of process-wide allocations with zero collections. It includes assembler, compiler, linker and test program execution under stock Debian, plus guest kernel work. The 250,278,277 bytes of guest store data and 25,814,654 stack pushes make writes a larger cost in this phase than in the boot arithmetic loop.

The instruction-local build's first WSL2 real-time retry reached systemd. It timed out on `dev-ttyS0.device` at guest monotonic 792.226554 s and failed the serial getty dependency at 792.290554 s. The harness continued observing the disposable guest for over two host minutes before the run was closed. Serial SHA-256 `07a0db0861cad17af933fc12926881e2a5a874aa6c1a59ad8550bff6e55fac64`.

### Windows timing and generated code

The reverse-order Windows pair took 424.547 s with the first cache build and 439.141 s with instruction-local fetch. Its baseline executable had taken 282.141 s in the earlier pair. Several qualification processes and fixed-work comparisons shared the workstation. The first two pairs disagree on the direction of the change and do not isolate host load or JIT effects. Windows and Linux have the same retention requirement, so candidates need sequential comparisons with consistent process affinity and a quiet host.

A short PAE ROM warmed the managed fetch, arithmetic, data movement and paging methods. Release JIT listings were collected on each host with default settings, `DOTNET_TieredPGO=0` and `DOTNET_TieredCompilation=0`. Use `DOTNET_JitDisasm`, `DOTNET_JitDisasmDiffable=1` and `DOTNET_JitStdOutFile` to reproduce the listings. The retail builds provide emitted code and inline counts. Detailed optimizer dumps require a checked or debug runtime for some diagnostics. [CoreCLR JIT diagnostics](https://github.com/dotnet/runtime/blob/main/docs/design/coreclr/jit/viewing-jit-dumps.md), [runtime compilation settings](https://learn.microsoft.com/en-us/dotnet/core/runtime-config/compilation).

In the default Tier 1 listings, both hosts guarded and inlined the normal board mapping-version getter. Both emitted one array index check in the standalone cache lookup. A hit reads the entry tag and frame directly, with no whole-struct copy. A miss calls the existing page walker, which returns its 24-byte result through a caller-provided buffer on both ABIs. The Windows lookup reserved a 64-byte stack frame and saved five registers. WSL2 reserved 24 bytes and saved six. These figures include calling-convention and cold-path requirements. From the type guard through the matching-tag return, the hit block uses registers and direct heap loads on both hosts. The stack operations on that path are confined to the prologue and epilogue.

The cache reduced emitted Tier 1 `Fetch` code from 1,336 to 934 bytes on Windows and from 1,307 to 948 on WSL2. `ReadLinearValue` similarly went from 2,580 to 938 and from 2,701 to 1,047 bytes. With PGO disabled, both variants emitted the same size for `Fetch` on each host and relied more heavily on calls. The shape and inlining changed with the JIT configuration on both platforms. The listings examined so far do not show a Windows-only bounds check or struct copy that accounts for the initial 33% timing difference.

The Windows and WSL2 Stage 1 matrices ran sequentially after earlier jobs drained, on SDK 10.0.401 and runtime 10.0.12 with process affinity restricted to logical CPU 8 on each OS. WSL2 affinity addresses a virtual CPU. Before each run a 250 ms host CPU sample measured 0–6.6% utilization on Windows and 0–0.1% inside WSL2. These samples characterize the initial load in each environment. Each fresh Release process ran `SDX86.Checks.dll --probe-linux BZIMAGE INITRAMFS 450000000 "console=ttyS0,115200 loglevel=4 panic=-1"`. The first trial captured JIT listings, the second reversed the build order with listings off, and the starting host order also differed. All 18 runs on each host matched the pinned build's complete serial and final state output. Each cell lists both host-monotonic durations in seconds.

| Host | Runtime settings | Instruction-local fetch | Original read cache | Cache with separate fill path |
|---|---|---:|---:|---:|
| Windows | Default | 18.750, 18.532 | 17.797, 18.438 | 18.359, 18.469 |
| Windows | Dynamic PGO disabled | 32.953, 32.672 | 31.578, 32.110 | 32.390, 31.500 |
| Windows | Tiering disabled | 29.656, 30.953 | 29.969, 29.875 | 28.610, 28.719 |
| Ubuntu WSL2 | Default | 19.558, 21.631 | 19.186, 19.156 | 19.423, 19.311 |
| Ubuntu WSL2 | Dynamic PGO disabled | 32.482, 32.596 | 31.932, 32.030 | 31.736, 31.545 |
| Ubuntu WSL2 | Tiering disabled | 29.557, 29.361 | 28.502, 28.542 | 28.667, 28.615 |

Both cache shapes lowered the Stage 1 pair mean on both hosts under all three runtime settings. Windows default mean improved 2.8% with the original cache. WSL2's default mean improved 6.9%, with a 2.073-second spread in its baseline trials. Tiering and dynamic PGO substantially changed absolute time for all builds. These short Linux-boot runs provide no evidence that either setting selectively penalized the Windows cache. The separate-fill variant saved two callee-saved registers in the lookup on each host and still emitted one bounds check. It was slightly slower than the original cache with default settings on both hosts. The default Stage 1 listings include Dynamic PGO on the instruction translation helper and synthesized profiles on some enclosing callers. Absolute code size depended on the warmup and workload.

Timestamps on the early stock run artifacts confirm competing Windows and WSL2 jobs. In the first Windows pair, the candidate overlapped a new Windows MOV build and boot and additional WSL2 stock boots and reference work. The reversed Windows pair also overlapped native and WSL2 boots. The Windows baseline increased by 157 seconds between those pairs. The recorded interval contains no scheduled Defender scan or firmware processor-limiting event in the corresponding Windows event logs. Those logs do not measure ordinary real-time scanning, effective CPU frequency, SMT occupancy or contention. No per-thread scheduling trace was captured during the original pairs, so the exact contribution of each factor remains unknown.

The Stage 1 matrix output SHA-256 is `fcab697f2b385677add6b56c3e8870c7ef809e1194756cf3d3e318c4340bf59a` on Windows and `6958d5f4a318ec69aaa63acfc15d40b844fb183414f6ce067b3c8febef7a975e` on WSL2.

### Controlled stock Debian comparison

Both hosts ran two pairs at the original six-billion-boundary limit with default tiering and PGO. Windows measured both pairs first, then WSL2 measured both. Child processes inherited affinity to logical CPU 8. Host CPU before the Windows pair sequence was 1.1% and inside WSL2 before its sequence it was 0.1%. The Windows series started with fetch alone and the WSL2 series started with the original cache. Both reversed the order for trial 2. Fresh image copying happened outside the monotonic timer in each trial.

| Host | Trial | Instruction-local fetch | Original read cache | Elapsed reduction |
|---|---:|---:|---:|---:|
| Windows | 1 | 272.797 s | 254.094 s | 6.9% |
| Windows | 2 | 275.469 s | 250.563 s | 9.0% |
| Ubuntu WSL2 | 1 | 282.465 s | 262.190 s | 7.2% |
| Ubuntu WSL2 | 2 | 280.787 s | 266.661 s | 5.0% |

All eight outputs were 14,860 bytes and matched the expected serial SHA-256 `70c9be56734125c1e8da01440064b83b9a6c36e238146e3748442979a0d2a487`. The mean time fell 8.0% on Windows and 6.1% under WSL2. The Windows baseline differed by 2.672 seconds between controlled trials. The earlier Windows result did not recur. The scheduling and JIT investigations account for the conditions under which the anomaly disappeared. The available recordings cannot reconstruct the original per-thread contention or explain the remaining difference in gain between the two hosts. Raw timing output SHA-256 `154e7df1ef3000ec507cb3be063f21da483c2c790e877213e7660738c7d19334` on Windows and `4d9651cb1b8dcc2e0dc7a9ec4bb848b10a123cf5b8115aceb97ea28b10e531db` on WSL2.

The retained candidate keeps the original lookup shape and adds an explicit opt-in to preserve custom buses that support instruction-local reads only. Its native Tier 1 lookup emitted 330 bytes, with one bounds check and the same stack frame and saved registers as the original candidate. The separate-fill experiment was dropped because it offered no consistent gain with default settings.

The native Windows quick benchmark uses [the PAE arithmetic ROM](../tools/benchmarks/pae-arithmetic.asm). Assemble it with NASM `-f bin -Wall -Werror`, then run each Release CLI with `--bios ROM --memory 8M --clock deterministic --steps 40000000`. A short form assembled with `-DITERATIONS=16` compares registers, flags and RAM using `SDX86.Checks.dll --rom ROM`. The Windows scheduler was pinned to logical CPU 8 for the timed runs. After one discarded pair, four alternating pairs had medians of 5.586 s for fetch alone and 3.485 s for the explicit-opt-in cache. Individual times ranged from 3.766–5.703 and 3.453–3.515 s respectively. The ROM emphasizes the measured paged arithmetic and data path. The controlled stock timings above measure the complete machine impact of the original cache separately.

Both hosts passed 69 directed groups with the opt-in cache. The new checks verify A20 changes on both the opting-in and the instruction-local-only bus, and that a cached supervisor read cannot satisfy a subsequent ring-3 read. The independent QEMU invalidation ROM checked an explicit `INVLPG`, a same-value `MOV CR3` and invalidation of two distinct 4 KiB slices of a 4 MiB mapping. The short arithmetic ROM matched the fetch-only baseline's final registers, flags and RAM.

Native deterministic Linux boot matched the fetch-only serial output and reported CPU state, board tick and TSC at 40, 100 and 450 million boundaries.

Native Windows counting builds also executed the exact same stock PC sequence. The unpaged interval from 67,108,864 to 2,550,136,832 boundaries took 157.196 s on the starting source and 168.035 s with instruction-local fetch and the TLB. The hot PAE interval from 4,227,858,432 to 6,710,886,400 boundaries took 274.416 → 211.822 s. Both processes consumed approximately one logical core and recorded the same guest work counts outside the expected walk reduction. These are separate instrumented boots. They show a Windows gain in the paged arithmetic window and make it important to measure the unpaged startup and the paged interval separately. Starting and TLB Windows JSONL SHA-256 `1038929f2e8b6f42a28045e35538eba24696d9364cfa8a6c50b234a57889c47d` and `9b700135b29088974b0f4270e66fe05450cf6d0d7574a1f327072272639dd0db`.

The fresh starting-source deterministic boots completed their second cold boots, both normal shutdowns and marker checks. Independent e2fsprogs `debugfs` read the persisted marker in each closed image. Serial SHA-256 on Windows and WSL2 respectively `b07366dca688bf03c7a42f837b4e27de774c00e2236d055645e2388e2e1c2071` and `76d84fe5222745f2115a616301a4b5e6f4138eddfc3981c305548e55a17b0ee5`.

The first TLB candidate's real-time runs reached systemd on both hosts. WSL2 displayed the same serial-device timer expiry and getty dependency failure. In the Windows trace, systemd queued `dev-ttyS0.device` at guest monotonic 806.342061 s and began the udev coldplug trigger at 842.920166 s. The device timed out at 896.437935 s and the getty dependency failed at 896.539373 s. The service manager started the root-system `systemd-udevd.service` job at 970.684850 s, after the serial-device job had expired. The starting-source deterministic trace began the corresponding coldplug at 58.847299 guest seconds and subsequently found the device. Neither candidate real-time run reached serial login during the extended observation. Their disposable processes were closed. Serial SHA-256 on Windows and WSL2 respectively `e9daea62286f9244de8c75545d2d69efb0d99b1ba826fb768be4d482aadd39ee` and `1f76fb8da5e47f99c173b3dbdcf565c88a5b0f4a35cb969aa6f2ae935ee50e6c`.

## MOV operand experiments

The first experiment added a register-only ModR/M branch and accessed the known register directly. The early fixed stock pairs took 410.234 → 429.656 s on Windows and 276.611 → 285.722 s on WSL2, each against the same original read cache. Serial bytes matched. Other jobs overlapped those pairs, so the slower result on both hosts guided the smaller experiment.

The smaller candidate reused the usual r/m decoder and passed the always-register ModR/M field directly to `ReadRegister` or `WriteRegister`. The native Release checks passed 70 groups, including high-byte aliases, both MOV directions, word writes that preserve the upper half and unchanged flags. In a 60-million-boundary PAE CLI run, the retained comparison build showed two distinct timing ranges, about 4.14–4.19 and 5.95–5.97 s. The candidate stayed near 4.2 s. Those timings include process startup and tiering. The native Tier 1 MOV listing shrank from 2,208 to 1,935 bytes and the stack reservation fell from 216 to 200 bytes, with eight callee-saved registers and one bounds check in both listings.

The check runner's `--benchmark-rom ROM 32000000 64000000` warms the same guest process before timing the next 64 million deterministic motherboard boundaries. It reports the final CPU registers, flags, control registers, EIP, TSC, board tick and eight RAM bytes. In four alternating native trials on logical CPU 8, the retained implementation took 2.062, 2.029, 2.120 and 2.068 s. The candidate took 2.056, 2.143, 2.083 and 2.127 s. Median elapsed time rose from 2.065 to 2.105 s. All eight trials produced identical final state. This isolates the steady-state path and separates it from the cold CLI results. The smaller candidate was dropped because the warm results show no measurable gain on the selected bottleneck. Raw paired benchmark SHA-256 `975f8f784862ccf9d0f46f379c95a808c54928b3cc616724ad3b7aaef2bafe30`.

## Native Windows reprofile

A diagnostic Release archive of `4d69cd89e12231fac5231c887dcce61b45cf0d85`, generated with `prepare-execution-profile.py --revision REVISION --read-cache`, cold-booted a fresh stock Debian image and authenticated over serial. It reached the getty in 620.625 host seconds, compiled and ran C in 17.359 seconds and completed normal shutdown. The process and harness inherited native affinity to logical CPU 8. These times include instrumentation. The earlier concurrent profiles and this quiet run are valuable for matching work counts and identifying costs.

| Diagnostic interval | Paged boot arithmetic | Native C workloads |
|---|---:|---:|
| Scheduler boundaries | 2,483,027,968 | 268,435,456 |
| Retired instructions | 2,482,677,508 | 237,829,113 |
| REP continuations | 345,258 | 30,556,845 |
| Host elapsed | 129.190 s | 15.442 s |
| Host CPU share of one core | 99.3% | 99.5% |
| Page walks | 210,184,820 | 80,020,430 |
| Read-cache hits and misses | 3,118,232,796 / 155,783 | 308,266,429 / 2,239,598 |
| Explicit guest store bytes | 836,615,145 | 250,674,391 |
| IRQ deliveries | 5,202 | 46,523 |
| RSS at interval end | 118.8 MiB | 196.0 MiB |
| Managed bytes allocated | 531,592 | 2,796,432 |
| Gen 0 / 1 / 2 collections | 0 / 0 / 0 | 1 / 0 / 0 |

The arithmetic interval uses the same boundary range as the starting source. Its sampled guest PCs and work counts agree. The C interval covers full snapshots within the measured compile command and includes its guest kernel activity. Bytes written per boundary rose from 0.337 in the arithmetic window to 0.934 in the C window. Arithmetic produced 209,217,047 store ranges and compilation produced 74,013,621. A 20-second EventPipe thread-time sample in paged arithmetic attributed 79.1% of sampled intervals to `AtMachine.Advance`, 12.5% to MOV, 4.34% to primary PIC interrupt-pending checks and 3.37% to the linear write path. Inclusive attribution overlaps and depends on sampling points. This supports focused experiments with ordinary RAM stores and the common no-request PIC path.

Reprofile JSONL SHA-256 `810dffb6237d91ac784886438fdd49c50da5994f773eb56af00d58c141945331`. Serial SHA-256 `ab703346e2944e5e05ce113344a6bbea6daf217443b0f6d533167be38dad0ace`. EventPipe Speedscope SHA-256 `7af088ab21f6042c439d6b8e4985465d194fa4712c0a39fdac57c2e5d7321e71`.

## Aligned RAM stores

The CPU asks the physical bus to handle aligned four- and eight-byte stores. The board applies A20 first and accepts ordinary RAM only. RAM endpoints and A20 decoding boundaries align to both widths. The default bus method declines the request, as do unaligned addresses, ROM, holes and addresses outside RAM. In those cases the ordered byte writes still apply. Page translation, write protection, accessed and dirty bit updates and validation of both pages of a split store run before this physical write.

All four warmed native PAE pairs produced the same final state and took less time with the fast store path. Median time fell from 2.099 to 2.035 s. The four alternating unpaged memory pairs improved median throughput from 4.949 to 5.031 million 32-bit accesses/s after one discarded pair, with identical guest TSC and work counts. The first benchmark used the paged arithmetic ROM. The second used `tools/measure-clock-workload.py memory` and the existing real-mode workload ROM. Native Windows passed 70 directed tests and the 40- and 100-million-boundary Linux state, clock and serial comparisons. Test and measurement scopes included A20 aliasing, RAM endpoints, ROM rejection, supervisor write protection and a restartable split store. Timing output SHA-256 `73328c348057c557b2df204435df896e73c71bffe08b40047149a90d267061de` for PAE and `093b63ae2921a7d8ad6c63540c57bdb5b770a98b615206ccf40077b299247c36` for unpaged memory.

## PIC priority check with no requests

The priority scan returns immediately for an empty set of bits. The previous loop visited all eight positions and returned the same result. The change applies to the existing shared scan for pending, active and in-service inputs. Requests, masks, rotation, acknowledging, and the ordering of clock and interrupt boundaries continue through the same code.

Assemble the PAE arithmetic ROM with NASM `-DENABLE_IRQS` to exercise interrupt eligibility with both PICs masked. Four alternating warmed native pairs on logical CPU 8 matched CPU and memory state, deterministic TSC and board ticks. Median time fell from 2.315 to 2.122 s, an 8.3% reduction. The active deterministic IRQ workload improved from 3.941 to 3.794 s over three retained pairs with the same 502 IRQ0 deliveries, 60,003,543 TSC ticks and 60 million retired loop instructions in every run. The real-time masked workload delivered zero IRQs in every run. Its 5.984 → 5.817 s medians show a smaller effect amid substantial trial variation. Native Windows passed all 70 directed groups and matched the deterministic Linux checkpoint observations at 40 and 100 million boundaries.

Raw SHA-256 for warmed PAE `7dd43e25d1ba5d3702e2fc65f4304ee8cad45acc0fb531112b3b6c8376197caf`, real-time masked `2d94d402593c9a14e1a6ac8204f5082ae88004a4346ed61f5824c73df667f2dd`, and deterministic IRQ `480bd9c379de5a2a0c425bc4741c6f883ba847780af1008bb7f03fc1800e79d8`.

## Cumulative qualification

The first cumulative production revision was `2e963937be24b91ddbbc97bcfc53f715a5815819`. The four retained production changes are instruction-local fetch reuse, successful read translation caching, aligned RAM stores and the PIC empty-input check. A separate commit records the MOV experiments and adds the warmed diagnostic harness. Production source counts below use tracked C# files under each project in `src/`.

| Revision | Turtel.X86 | SDX86.Core | SDX86.Boot | SDX86.Cli | Total |
|---|---:|---:|---:|---:|---:|
| Initial qualification `0e7f881` | 5,537 | 2,422 | 162 | 679 | 8,800 |
| Completed timing `fd44861` | 5,537 | 2,464 | 162 | 865 | 9,028 |
| Starting source `8c430fe` | 5,547 | 2,481 | 162 | 876 | 9,066 |
| Cumulative production `2e96393` | 5,647 | 2,513 | 162 | 876 | 9,198 |

### Native Windows regression

Native Windows x64 built the archived source in Release with SDK 10.0.401 and runtime 10.0.12. The CLI assembly SHA-256 is `5a085be45aed33d838e813b4be673b457bba72fbbda2a7674d121788b734bd52` and the checks assembly SHA-256 is `113e11f42208849aea2a515dce3898eebee5f6cc99dd62783cab2cf88be4030`.

All 70 directed groups passed. Independent reference vectors covered 7,296 scalar cases in 47,050 executions, 3,840 SoftFloat 3e cases, 2,560 MPFR 4.2.1 cases and 20 x87 constants. Executable SD-BIOS service checks passed. In both clock modes, ATA persisted two sectors after flush and reopen with image SHA-256 `18aabdc22ee62f77845301563a86f3d9f955c23fb9924bdfc065a4fcc2976f03`. Both modes passed production COM1, bidirectional UDP Ethernet and the isolated native TAP frame and handle checks. The shared UART wake test reproduced TSC 10,412 in deterministic mode.

Stage 1 reached the serial shell in both modes and passed the RAM, IRQ, native integer, x87, process and protection exercises. In the real-time replay, a two-second guest sleep took 2.020660 guest seconds and 2.031 host seconds between serial markers. Linux reported TSC after the watchdog observation. The independent 10 MHz host-counter calculation agreed with the runtime clock through the wide-product boundary. The 1 kHz halted probe delivered 1,000 IRQ0s in all three runs, with a median 1.008731 host seconds and 1.008362 nominal guest seconds. The 20 Hz case matched elapsed real time around the 250 ms suspension and resumed delivery without replaying the missed periods.

Native directed and reference transcript SHA-256 `76c35f616e8e2514ada7ccc858443b40093200e7db8357bf2f7f4d5a618bbea9`. Clock transcript SHA-256 `8531b9b195f478fc3dc14d67d2e08192e13a89caad6d7d2ed5e067a805cc2376`. Stage 1 deterministic and real-time serial SHA-256 `c823ca04e94b36c4b4f00cb67d038adf8bd48bd01ec58df67925be7b24fecfe4` and `fe0d069e91224dfb23b2924a62e4cb15564ea716bd6961c5c46c937d2cc39f0a`. Native networking transcript SHA-256 `a43e602dfdd99abfa324366279dbd95a5d8bdb5369050ea7cd879f6e0310e5f2`.

### Ubuntu WSL2 regression

Ubuntu 24.04 x64 on WSL2 built the same source in Release with SDK 10.0.401 and runtime 10.0.12. The CLI and checks assembly SHA-256 values are `fb56ca6663b0bdc56f2c7c7329da6fea845427363fcacee2cb0d40536851310d` and `6da376c399ca1984cd5ade5277b80c241ceff65c7e37b0b4bb178f6cf815ffa0`. All 70 directed groups and 20 x87 constants passed. Rebuilt native scalar, SoftFloat 3e and MPFR 4.2.1 oracles produced the pinned vector bytes and passed every comparison. QEMU 8.2.2 matched the 45 ROMs subject to the documented architectural reconciliations. The same ROMs and applicable variants matched the timing revision's executable snapshots exactly. Fixed Linux boot matched the starting source at 40, 100, 450 and 900 million boundaries. The independent PIC qtest, two-sector ATA persistence and QEMU wrapped NE2000 ring checks passed.

NASM 2.16.01 generated SD-BIOS SHA-256 `bbfb1b8448fe67f95b546156609becc62177b9dd20bffb44cba4e90783110a8f`, matching the qualified ROM. Executable BIOS services, serial, ATA, private Linux TAP, bidirectional UDP and the UART wake path passed. The real-time conversion agreed with the independent 1 GHz host-counter calculation. Stage 1 passed shell, RAM, IRQ, integer, x87, process and privilege checks in both modes. Its measured two-second sleep took 2.000695 guest seconds and 2.005 host seconds. The later watchdog observation reported PIT. The halted 1 kHz probe delivered 1,000 IRQ0s in all three runs, with a median 1.007526 host seconds and 1.007135 nominal guest seconds. The suspended 20 Hz case completed after 1.251913 host seconds and reported 1.251411 nominal guest seconds.

Regression transcript SHA-256 `1d5881a3813baaecdaf49d4857c5bccdee9e08b5b01835b06ef1c8a864d16303`, rebuilt reference transcript `0a1d4793f2b5950927f2e53ebab8d6c9420518456543f4e6e2369e4796cabe8e`, ROM transcript `f5e4c5082eadd066558cfdc92d47e92e852c69ececf1d5d8730bc3f296d3d485`, and Linux checkpoint transcript `9f399f7c9ef8116b4c9c461b4df79418ea51fdcd38928bcad2bcda355911f86d`. Stage 1 deterministic and real-time serial SHA-256 `96f1d54ccb6b56a06829d7c8c80de500dc3158d8f3fd49b407276611d96b09fc` and `66c7a8e575a956c0644ead723792d8642f623cdb4ca1b9de96e8adb76934b7e8`. Clock and networking transcript SHA-256 `0357402cef2868450e2f848eb2f542f76a95d3cddc36a9a2305e787d43b8a91e` and `957a736c5a819d093d7520c90fe68ac480dc9296bf05679ad7189b27a345555c`.

### Stock Debian real-time replay

The cumulative Windows run used a fresh golden disk copy, native TAP and the normal stock boot. Linux selected PIT after its TSC watchdog check. The serial-device dependency was queued at guest monotonic 508.401980 s and coldplug began at 530.118277 s. Systemd reported the `dev-ttyS0.device` timeout and failed the serial-getty dependency. The observer continued for 120 host seconds after detecting the timeout. No serial login appeared, and the owned disposable guest stopped. Serial SHA-256 `e2cb47c94164d584501521cf90ae986bc116f262b18c633084636f96b9f8cba3`.

The Ubuntu WSL2 run likewise used a fresh copy, private TAP and the stock firmware and kernel. Linux selected PIT. Systemd queued the serial device at guest monotonic 528.001849 s and began coldplug at 551.043162 s. The device and getty dependency failed. No login appeared during the additional 120 host seconds of observation and the disposable guest stopped. Serial SHA-256 `7f0f87458d1cc879c5b6a979a9bca0e0f6d77299f914c8142e8f3a820c4cd79a`. Both replay processes used logical CPU 8 with the benchmark and qualification workloads serialized.

The native Windows timing diagnostic used the existing Stage 1 validation kernel and initrd with `clocksource=pit tsc=unstable` appended to that invocation. Linux confirmed PIT as the clocksource. A two-second sleep measured 2.001143 guest seconds and 2.031 host seconds between the serial markers. The trace checks elapsed time through the selected fallback in the diagnostic fixture. The Debian boots used the unchanged stock command line. The exact cause of the stock dependency delay remains unproven. The earlier constrained QEMU boots show that a low instruction rate relative to guest time can reproduce it. Serial SHA-256 `8ebe21c01249b69ca13ff9561274de1c1cd3ee55185af05045f4631ce08a9aa5`.

### Stock Debian deterministic replay

Both hosts booted fresh copies through SD-BIOS and Debian GRUB, authenticated over serial, compiled and ran the C test, installed and ran verified Debian `hello` 2.10-3 i386, and passed ICMP and independent authenticated SSH in both directions. Windows used the dedicated TAP-Windows6 adapter and WSL2 used the private Linux TAP. Each guest shut down normally, re-opened the same image for a fresh firmware boot, reauthenticated and read back the ext4 marker. Each guest then shut down normally a second time. Independent e2fsprogs 1.47.0 `debugfs` read the marker from both closed images.

| Host | Cold boot to getty | Guest C compile and run | Second cold boot to getty |
|---|---:|---:|---:|
| Windows x64 | 544.516 s | 15.438 s | 550.672 s |
| Ubuntu WSL2 | 570.073 s | 17.093 s | 585.338 s |

Windows and WSL2 serial SHA-256 `bd9dfa052edf6ef5438f5379bf109a46344299454d4403e36af744f8b8c7efe1` and `805ffc2e86413d6774008678b248be303b568a87aae37a23687fcba0b9c46394`. The harness transcript SHA-256 values are `32315ae5366170abba7ffd232cfb311b9021baa7253670bc8d8f9af49aa81359` and `21bd3e3f8118dc5dc3f4643d405d4aa85db4b8800a9c350e510c32778fc0d5b4`. See the [Debian fixture](DebianFixture.md) for full reproduction.

Independent QEMU 8.2.2 and SeaBIOS 1.16.3 repeated the normal Debian qualification on a separate copy. The first and second gettys arrived in 28.787 and 29.104 seconds and the C workload took 1.241 seconds. Serial SHA-256 `17d75a1066b7815e15d59191f0c7ec9649d19f386f8c6f8f0493e7a159228d13`. The original golden disk retained SHA-256 `706406e76cc9ac5dac2b5c027a78a2320258ed75e005c470368c450ac6a608de` after all replays.

## Cumulative Windows short-workload timing investigation

The first cumulative microbenchmarks used one logical CPU. On Windows, the original memory run clustered near 3.2 seconds and the cumulative build produced both 3.2- and 4.9-second results with identical guest work. The pinned median memory rate fell 17%, with smaller but material losses for REP, the idle-network workload and the real-time interrupt workload. WSL2 showed about 1% or less change in those four workloads in the same series. The Windows releases at each retained commit were therefore compared separately, using the original unpaged ROMs and serialized measurements.

The slow Windows band also occurred on the starting source, instruction-local fetch alone and the opt-in cache, at about 5.0 or 6.0 seconds depending on the launch. It did not track a single commit. On the cumulative build, JIT diagnostics recorded 3.160 and 6.017 s memory runs. The emitted Tier 1 instructions matched between those launches for the fetch and read/write paths, the board advance method, the aligned write method and the serial loop's on-stack replacement. The aligned-store change did enlarge `WritePhysical` from 197 to 399 native bytes in these captures. That version of the method emitted the same instructions in the fast and slow cumulative traces. These listings establish emitted code and leave open which tiers and methods dominated execution at each point in a run.

Restricting the process to one logical CPU also reduces the processor count reported to .NET at startup. With affinity still fixed at CPU 8, setting `DOTNET_PROCESSOR_COUNT=32` in the diagnostic child kept both builds in a narrow memory band around 1.5 seconds and a REP band around 0.58 seconds. Disabling tiering separately also stabilized repeated measurements, with different absolute rates. This implicates runtime behavior under the one-processor startup condition. The exact timing of the runtime work and the smaller idle-network effect remain unexplained. The production configuration uses ordinary runtime defaults. [Microsoft documentation on processor count and affinity](https://github.com/dotnet/docs/blob/main/docs/core/compatibility/core-libraries/6.0/environment-processorcount-on-windows.md).

| Windows diagnostic | Memory baseline / cumulative | REP baseline / cumulative |
|---|---:|---:|
| One logical CPU, default runtime, initial four-pair series | 3.228 / 4.075 s | 2.433 / 2.810 s |
| One logical CPU, dynamic PGO disabled, three pairs | 5.702 / 5.550 s | 2.197 / 2.195 s |
| One logical CPU, tiering disabled, three pairs | 2.185 / 2.301 s | 0.485 / 0.476 s |
| One logical CPU, reported processor count 32, four pairs | 1.549 / 1.496 s | 0.579 / 0.577 s |
| Default host scheduling and runtime, four pairs | 1.355 / 1.386 s | 0.448 / 0.443 s |

All deterministic comparisons agreed on the guest result, timer observations and fixed work. Under normal Windows scheduling, the real-time interrupt workload took 3.271 → 3.245 s for the same 60 million retired loop instructions. Idle loopback took 1.806 → 1.883 s. A second normal-scheduling comparison reproduced a smaller idle-loopback difference of 1.829 → 1.896 s and changed the direction of the memory result, 1.422 → 1.374 s. This separates the reproducible small idle-network difference from the large one-CPU timing split.

Removing aligned stores did not recover the idle-loopback result or improve the memory workload in the same normal-scheduling trials. Moving the paging test into fetch itself keeps the unpaged path direct. The comparison with EIP now takes place only when paging is enabled and the fetch needs the instruction-local translation. Ordered byte reads, segment checks and new-page faults still run where applicable. This is a refinement of E01.

| Four alternating pairs | Windows before / after | Ubuntu WSL2 before / after |
|---|---:|---:|
| Unpaged memory, default scheduling | 1.374 / 1.290 s | 1.476 / 1.380 s |
| Idle UDP loopback workload, default scheduling | 1.896 / 1.819 s | 2.068 / 2.006 s |
| Warmed interrupt-enabled PAE, CPU 8 | 2.129 / 2.116 s | 2.118 / 2.053 s |

Each host passed 70 directed groups and matched the deterministic observations in all three measurements. The Windows idle-loopback median returned to the level of the starting implementation in the same series. WSL2's idle-loopback trials included one slower candidate run. Marginal PAE differences remain within the spread of individual samples.

Native deterministic Linux checkpoints matched the first cumulative build at 40, 100 and 450 million boundaries. QEMU and the pinned timing executable matched all 45 ROMs and applicable variants after the fetch refinement.

## Final production source and qualification

The final production source is `3aaa05891afe01a08a01e55a1908444ce7a68faa`. The fetch refinement leaves the tracked production count at 9,198 C# lines. Both Release builds used the archived final source and passed the 70 directed groups, scalar and x87 reference suites, both Stage 1 clock modes, executable firmware, serial, ATA, native TAP, UDP loopback and independent clock probes. WSL2 regenerated the pinned oracle vectors, replayed all 45 QEMU and timing-reference ROMs, and matched the starting executable at 40, 100, 450 and 900 million Linux boundaries. NASM reproduced the qualified SD-BIOS ROM byte for byte.

| Host | CLI assembly SHA-256 | Checks assembly SHA-256 |
|---|---|---|
| Windows x64 | `75f8cd59b05d182dbcd824ac4bfe27e64cf31cf2c563097657d8e8c43b1af257` | `ce38cebc80139630aa496a27ef625580bc8254743e1fb10164f1939eb5b4c376` |
| Ubuntu WSL2 | `dfac1234a3de9435c25e248f647b56deb09993462b0e47cc0dfde0091e6b56e5` | `ccabdb4cc3671d92902485b7993cb22f4aadf3305fc73956323802532160ad56` |

The Stage 1 two-second sleep measured 2.001348 guest seconds and 2.000 host seconds on Windows, and 2.001234 guest seconds and 2.005 host seconds on WSL2. The independent host- and guest-time checks passed in both environments. Windows reported TSC after the watchdog observation and WSL2 reported PIT.

The final Windows stock real-time replay ran with the normal unrestricted scheduler and approximately 1% host CPU utilization before launch. Linux selected PIT. Systemd queued `dev-ttyS0.device` at guest monotonic 529.060434 s and began coldplug at 550.189984 s. The serial device and getty dependency timed out. No login appeared in the additional 120 host seconds after detection. Serial SHA-256 `89d453e26ec46aa89e941335c88004dbcd830124231ba4d76007ecd4b032dbcb`.

The equivalent final WSL2 replay ran with unrestricted scheduling and 0.1% WSL2 CPU utilization before launch. Linux selected PIT. Systemd queued the serial device at guest monotonic 532.532819 s and began coldplug at 555.438121 s. The serial device and getty dependency timed out. The guest remained without a login for the additional 120 host seconds. Serial SHA-256 `ceac4dc4f8e7c1406eac83171f4f9ed8737c6a5f04e071dc9a4366f83c52191f`. The normal-scheduler results reproduce the dependency failure observed when controlling affinity.

Final platform regression transcript SHA-256 `86cb745f9274968681b9df90ffa0709a5959839b6ded54fe4879d3d49ad3fd5e` for Windows and `a29e5b0bc544f8a5cbff4eff3c9c8fda9d66f3902011129a82a80288620d5ab0` for WSL2.

Both final deterministic stock replays used normal scheduling. The guests authenticated over serial, compiled and ran C, installed and ran the verified Debian package, and exchanged ICMP and independently authenticated SSH in both directions on the approved isolated native TAPs. Each guest shut down normally, cold-booted the same image, authenticated again, read the persisted marker and shut down normally a second time.

| Host | First cold boot to getty | Guest C compile and run | Cold restart to getty |
|---|---:|---:|---:|
| Windows x64 | 540.828 s | 15.797 s | 541.719 s |
| Ubuntu WSL2 | 571.524 s | 17.223 s | 566.043 s |

The fresh starting-source runs measured 735.093 s and 820.168 s to the first getty and 21.953 s and 25.545 s to compile and run the same C test. Those full qualification times came from different host-load conditions. The fixed-boundary comparison uses matched conditions and the same guest work.

Independent `debugfs` 1.47.0 confirmed the final marker on both closed images. The golden disk retained its SHA-256 `706406e76cc9ac5dac2b5c027a78a2320258ed75e005c470368c450ac6a608de`. Final deterministic serial SHA-256 `6daf28316ef4e1fc51034629ca6084b74d6a2b7e981c1d9aaaa5bf222670ffbe` on Windows and `699effe66de0e142cb2763e01b9775fba44c72f80efa6b9e4fb2f523416b752b` on WSL2. Independent persistence and original fixture digest transcript SHA-256 `eccf9f1c1f1b8478191daa60d430c50c1415130a48bf79a69c024bd938546fd3`.

### Matched normal-scheduling Release workloads

The paired benchmarks compare the starting source `8c430fe3202f6a9bd6157a031bf3fb353ce79e05` with the final source on each host. The archived starting binary was built at `53c5632`. The subsequent changes through `8c430fe` were documentation only. Run the fixed workload ROMs described in [Performance.md](Performance.md) with `tools/measure-clock-workload.py`, using the matching Release CLI, `--host-process` and the indicated clock mode. Both hosts used normal scheduler and runtime settings. The five pairs alternated build order and discarded the first pair. WSL2 followed Windows with no qualification or benchmark workloads running concurrently. Descriptive medians below use the four retained pairs.

| Workload and unit in millions per host second | Windows start → final | Ubuntu WSL2 start → final |
|---|---:|---:|
| Deterministic integer retired loop instructions | 34.265 → 35.205 | 32.244 → 33.429 |
| Deterministic 32-bit memory accesses | 12.040 → 12.280 | 11.164 → 11.559 |
| Deterministic REP byte elements | 18.520 → 18.721 | 17.844 → 17.558 |
| Deterministic x87 FADD operations | 1.315 → 1.326 | 1.431 → 1.454 |
| Deterministic mixed x87 FDIV and FMUL operations | 1.284 → 1.287 | 1.424 → 1.423 |
| Deterministic integer retired loop instructions with idle UDP loopback | 33.061 → 33.278 | 29.983 → 30.935 |
| Real-time integer retired loop instructions | 19.109 → 20.296 | 18.034 → 18.454 |
| Real-time masked-PIT retired loop instructions | 18.281 → 19.825 | 17.445 → 18.623 |
| Real-time active-IRQ retired loop instructions | 18.054 → 19.869 | 17.466 → 18.525 |

The deterministic comparisons matched their guest work, output checks, TSC ticks and IRQ counts. The REP loop contains 3,000 retired instructions and processes 8,192,000 byte elements. Its element throughput describes the work of separate interpreter boundaries. The WSL2 REP median fell 1.6%. Its observed elapsed ranges overlap at 0.446–0.467 s for the starting build and 0.455–0.498 s for the final build.

The active real-time workload uses a periodic PIT with a nominal rate near 1 kHz. It completed the same 60 million loop instructions in median Windows times of 3.324 → 3.020 s, with 3,309 → 3,003 IRQ0 deliveries. Under WSL2 the median times were 3.435 → 3.239 s, with 3,416 → 3,222 deliveries. Elapsed time explains the different counts. This test measures useful work with live IRQ servicing. The masked case completed the same loop work with zero deliveries. The final integer workloads consumed roughly one logical CPU and had median process RSS near 25–28 MiB on Windows and 38–41 MiB on WSL2. The x87 workloads reported about 43 MiB and 55 MiB respectively and used additional process-wide CPU time during the shorter measurement interval.

The final microbenchmark JSONL SHA-256 values are `a38278680bf066155129e630877909dfaa67db63d303ad57e16edad8292400a8` on Windows and `74569c10cb189f79390552a9492a38f84e3ab79582bca76f02cd7d58f6323dd3` on WSL2. Windows one-CPU investigation hashes are `a07a8b240c70c8b0b9d96c685912d6422471b7132454201186195145edd7a1c3` for default scheduling, `4d4be585e7b5bf4233e954ca8690df46ebaf376931fd7d4589e1bdf3c1aaf019` for the diagnostic processor-count override, and `2083599d68502f2e0260aa18bf60b380a89e75580ced23e3fd967b90d0451f50` for the fast and slow JIT capture observations.

### Matched stock firmware-boot comparison

Run `tools/measure-stock-boot.py` with the two pinned Release binaries, the same SD-BIOS and golden disk, and `--steps 6000000000`. The Windows pair started with the baseline. The WSL2 pair started with the final build. Image copying happened outside the measurement, and each run used a fresh copy. Both hosts used normal scheduling, default JIT settings and a quiet, serialized test sequence. Host-level CPU utilization before the Windows sequence was 1.4%, and WSL2 reported 0.0% before its sequence.

| Host | Starting elapsed | Final elapsed | Elapsed reduction | Million scheduler boundaries/s, start → final |
|---|---:|---:|---:|---:|
| Windows x64 | 295.375 s | 235.563 s | 20.2% | 20.313 → 25.471 |
| Ubuntu WSL2 | 329.799 s | 246.564 s | 25.2% | 18.193 → 24.334 |

The paired cold processes each reached the six-billion-boundary limit and wrote the same 14,860 serial bytes, SHA-256 `70c9be56734125c1e8da01440064b83b9a6c36e238146e3748442979a0d2a487`. These counts include REP continuation and board events. The exact retired-instruction rates are available for the separately counted diagnostic phases. The fixed stock timing transcripts have SHA-256 `030ab982071ca23981c28ee8d1834696e66eff4c75cef110be36e1087e7c42ae` on Windows and `c3a1a238b9552617c3fe45b83d0f32501507ff545d3fb7f1b0c0b35b1742fded` on WSL2. The golden disk digest matched again after the comparisons.

The bounded investigation retained four production changes across five work packages. The processor and board still use the same managed source on both hosts. Production grew by 132 C# lines from the starting source, concentrated in the paging contract, physical RAM paths and reset/invalidation handling. The final results preserve the stock deterministic qualification and measure faster firmware and guest work on both platforms. Ordinary write intent and stores still walk pages, and the sampled stock workload still spends time in decoding, guest arithmetic and board scheduling. The final real-time replays leave the systemd dependency failure open. Future work should first measure the actual userspace interval and interrupt delivery around that deadline. [Owner review](EngineeringLog.md#final-owner-review-queue).

## Real-time userspace profiling

The follow-on investigation starts at repository revision `52e003d20c47c4009924fcf93cf95c439c32109e` with qualified production source `3aaa05891afe01a08a01e55a1908444ce7a68faa`. The previous boot profile characterized paged kernel arithmetic. The new measurement window begins when systemd queues the serial-device job and covers udev coldplug and the job outcome.

Add `--startup-timeline TIMELINE.jsonl` to the existing Debian acceptance command. The file records the guest process ID, elapsed host time and host UTC for each selected serial marker as the harness reads it from the pipe. It also records a guest timestamp when the serial message contains one. These are receipt times and can include UART and pipe delivery delays. The timeline records event names and timestamps without recording serial message bodies or authentication data.

The early markers record SD-BIOS POST, GRUB's serial-ready marker and the first Linux version line. They provide separate receipt times for firmware, bootloader and kernel output when comparing a late `/init` marker between stock runs. Fragmented-stream checks used the cumulative Windows captures and the constrained QEMU success capture, with chunks as small as one byte.

The daemon start marker accepts the full service name and the shortened systemd console text. Reading the preserved QEMU and Windows streams in 11-, 127- and 65,536-byte chunks reproduced the event order. On the counted and cumulative SD-X86 Windows replays, the root-system daemon's start message followed the serial-device timeout. It preceded expiry on QEMU shift 6, where completion was still too late. The start and completion markers distinguish delayed service activation from time spent starting the service.

For managed stacks on Windows, attach `dotnet-trace collect --profile dotnet-sampled-thread-time` to the disposable guest's exact process ID. In a separate replay, create the diagnostic archive with `tools/prepare-execution-profile.py OUTPUT --revision 3aaa05891afe01a08a01e55a1908444ce7a68faa --read-cache --realtime-counters`. Build that archive in Release and set `SDX86_LOCAL_PROFILE` to a fresh JSONL path. The additional counters report real-time clock updates, idle boundaries, IRQ0 rising inputs, rising inputs received with a PIC request already pending, and IRQ0 acknowledgements. An acknowledgement counts acceptance by the PIC, and the rising-input counters describe inputs visible at the PIC. The archive also records the board tick and guest TSC. Compare diagnostic intervals with the serial timeline and use ordinary Release builds for throughput pairs.

The native Windows baseline replay used the qualified CLI assembly, normal scheduling, a fresh golden disk copy and the existing isolated TAP. The serial trace records `/init` at guest monotonic 340.850416 s, the serial-device job at 543.029175 s and coldplug at 565.316648 s. Root filesystem remount finished at 608.401710 s and journald started at 615.503209 s. The stock serial-device wait expired and the getty dependency failed. The observer closed the disposable guest after another 120 host seconds without a login. Serial SHA-256 `1f16806317f9b5d19c319d3d3b5feca5fdbab5897ca79fdcd1a0ae8e0a10d8a6`.

The 100-second Windows EventPipe capture started when the observer read the serial-job marker from the harness log. The main sampled worker was attributed overwhelmingly to a runtime polling frame, `Thread.<PollGC>g__PollGCWorker`, with some samples in the interpreter. This capture provides insufficient method attribution to rank emulator costs. The separate counter replay supplies guest throughput, elapsed time and IRQ0 observations across the startup markers. EventPipe trace SHA-256 `8be876209ec78e92cd0c08a9914a8a356e1c088ae554a37d7c2eab75ec79036a`. Speedscope SHA-256 `5ced78b5bd8229f3bb332e1c277e9cedc256245b61b6b4246872bd9fcc5e34c7`.

The counted Windows replay on the same Ryzen 9 5950X left affinity unrestricted and started at 1.8% host CPU utilization. It reached `/init` at guest time 321.397 s. The harness received the serial-device job and coldplug markers 669.344 and 691.188 host seconds after launch. It received the timeout 90.926 seconds after the serial job and 69.085 seconds after coldplug. Each window below uses the first and last complete counter snapshots within the corresponding marker interval. Diagnostic code adds overhead, so these rates describe the counted run.

| Observation | Serial job to timeout | Coldplug to timeout |
|---|---:|---:|
| Host monotonic interval, s | 81.993 | 61.903 |
| Board elapsed time, s | 81.993 | 61.903 |
| Host process CPU time, s | 81.766 | 61.766 |
| Execution boundaries | 1,073,741,824 | 805,306,368 |
| Retired guest instructions | 967,346,241 | 712,348,590 |
| REP continuations | 106,322,416 | 92,894,269 |
| PAE walks | 288,033,238 | 232,830,956 |
| Read translation misses | 13,731,423 | 10,608,494 |
| Linear writes | 261,155,711 | 211,652,337 |
| Operand decodes | 686,219,038 | 487,209,454 |
| Device advances | 97,063,918 | 73,259,572 |
| PIC IRQ0 rising inputs | 20,456 | 15,443 |
| IRQ0 rising inputs with a request pending | 109 | 91 |
| PIC IRQ0 acknowledgements | 20,347 | 15,352 |

The longer window processed 13.10 million boundaries and retired 11.80 million guest instructions per second. The process used nearly one full host CPU, sampled the clock on every boundary and reported zero idle boundaries. It allocated 9.30 MB without any observed collections and ended at 142.5 MiB RSS. The PIC counters describe the rising inputs that reached the PIC and its acknowledgements. They do not count edges coalesced by the PIT before signaling the PIC. Steady board time and the observed IRQ0 activity focus the next experiment on execution capacity, while the exact cause of udev's missed deadline remains open. Linear writes and write-intent walks are recurring work in this window, and a cache for successful write translations is the first candidate. A controlled Release replay of any retained implementation must determine whether reducing that work changes the real-time outcome.

Systemd reported the coldplug job finished and the udev daemon started after the serial-device timeout. No getty appeared during the 120 seconds of observation after the timeout was detected. Serial SHA-256 `abb36d5dbf6017443f7caf82492f8689eff677b3d23593de672e94ce85ac5cb9`, timeline SHA-256 `595f5c6e3669f62bd4d00f0529318b40b136c0c567ae7436fdd27dec66af821b`, counter stream SHA-256 `d2a43a4e7546a50846c64d63c3b685d7fa58c15027b639b0a3c305ae47870a36`.

At QEMU `-icount shift=5`, coldplug completed and the root-system udev daemon started before the console last displayed 50 seconds elapsed on the 90-second serial-device job. Systemd then found `/dev/ttyS0` and reached login. At shift 6, coldplug completed before the serial-device job expired. The daemon reported startup after expiry and the capture ended without serial login. At shift 7, both events were observed after expiry, as in the counted SD-X86 replay. The console lines establish event order and give approximate time only for the displayed job progress. Track coldplug completion, daemon startup and serial-device discovery in subsequent stock replays. [Constrained QEMU transcripts](EngineeringLog.md#independent-debian-throughput-diagnostic).

The guest PC samples give a separate lead for REP execution. The counter archive samples the next guest PC every 65,536 boundaries. Summing the `pcs` histograms for the 12 complete intervals between coldplug and timeout gives 12,288 samples. The busiest address, `c58e3ce0`, accounted for 1,005 samples (8.2%). Matching the earlier MPI loop offsets identifies the runtime text base as `c5000000`. In the extracted stock kernel ELF, whose text is linked at `c1000000`, that address maps to `c18e3ce0` and starts with `f3 aa` (REP STOSB). Two other sampled addresses map to REP OUTSW (116 samples) and REP STOSD (63 samples). The ELF SHA-256 is `e226f47d27d86e795e6f27cba0ab09778ad4a7ac4ee2653295d2357c2f69c02d`. These are periodic boundary samples, so a long REP can contribute repeatedly while EIP stays at the same instruction. They support measuring the cost of one REP element while retaining interrupt, fault and virtual-time boundaries.

The same counter stream tallies fresh decodes by primary opcode after prefix parsing. Subtracting the first complete snapshot in each window from the last shows 161,610,030 decodes of `89` and 150,108,060 of `8B` between the serial-job marker and timeout, together 32.2% of 967,354,430 decodes. From coldplug to timeout those opcodes accounted for 222,465,222 of 712,354,502 decodes, or 31.2%. The next most frequent classes in that shorter window were `0F` extended opcodes, `83` group arithmetic and `8D` LEA. The histogram excludes continued REP elements and does not distinguish register-to-register MOV from memory transfers or measure host CPU time. It supports classifying the operand forms before choosing another optimization. [Earlier MOV experiments](#mov-operand-experiments).

The uninstrumented Windows Release replay with the retained write cache at `318b9384622c889bf4f642f7393b09401cf0dd0b` used a fresh copy of the golden disk, unrestricted affinity and the same isolated TAP. Host CPU utilization before launch was 2.0%. The harness received `/init` at 463.593 host seconds and the serial-device job and coldplug at 653.578 and 675.328 seconds. Their guest timestamps were 318.651, 508.655 and 530.409 seconds. The timeout was recorded at 743.797 host seconds, 90.219 seconds after the serial job. Systemd finished coldplug and started the udev daemon after the timeout. The observer closed the guest after 120 more seconds without a serial getty.

In this replay the guest switched to TSC at 15.128 guest seconds and its watchdog marked TSC unstable at 445.036 seconds. In the earlier baseline replay Linux switched from TSC-early to PIT at 14.661 seconds. Both runs timed out on the serial-device job. The different clocksource histories and single runs limit the use of these elapsed times as a boot performance comparison. The write cache alone has not resolved stock Debian real-time acceptance. Retained Release CLI SHA-256 `a6843de778808628de3717476f0f0201e96a4389c1b9872d5dfe9ce46c197eff`, serial SHA-256 `914617899204ba6c4dc57c13b9126ea6788100f3095f8b440c6d07b9b01c1459`, timeline SHA-256 `edf7fb824f5c69c2e8918748be7803cd79a2483332c75a674cc19e6ac1323d3a`.

## Write translation caching

The qualified baseline still walks on linear writes, write-permission probes and reads performed with write intent. A write cache entry can be reused only after validating permission and updating the dirty state for the current translation. CR0, CR3, CR4, INVLPG, fault, reset and A20 invalidation apply to both caches. Supervisor and user translations remain distinct. An unflushed guest page-table edit can leave a cached translation or cached dirty state in use, as permitted by the architecture. A split store still validates both pages before making either dirty or writing either data fragment. A read-modify-write uses the same write translation for its read and store. [Intel SDM, sections 4.8 and 4.10](https://www.intel.com/content/dam/www/public/us/en/documents/manuals/64-ia-32-architectures-software-developer-vol-3a-part-1-manual.pdf#page=148).

Build the baseline and candidate `SDX86.Checks` in Release with .NET SDK 10.0.401 and runtime 10.0.12. Assemble `tools/benchmarks/pae-arithmetic.asm` with NASM 2.16.01, `-f bin`, and add `-DWRITE_RMW` for the alternate workload. The ROM hashes are `3d09af57359b175fb10ec48ce17e6f661ae50259bcde02bd8d93e9bafe9e8812` and `a12ce01efc5be6b945fc56ed264aa8f784136ce50ca860664e2ea1ccd97f11ad`. Run `SDX86.Checks.dll --benchmark-rom ROM 32000000 64000000` in alternating pairs. The ROM cases time identical execution boundaries after warmup. The mixed Linux/BusyBox case uses the pinned Stage 1 kernel and validation initramfs with `--probe-linux KERNEL INITRAMFS 450000000 "console=ttyS0,115200 loglevel=4 panic=-1"` and measures the child process from launch to exit. The pairs ran serially with ordinary host scheduling.

The first shared-table candidate used separate read and write tags in the existing 16-byte entry. Its Windows mean moved from 1.936 to 1.923 s in the store ROM and from 1.990 to 1.888 s in the read-modify-write ROM. The smaller difference was within the spread. Disabling dynamic PGO moved the store mean from 3.399 to 3.448 s, with a 0.344 s range across candidate trials. Disabling tiering yielded 3.441 and 3.427 s. These diagnostic modes change absolute rates and did not reproduce a large Windows regression.

The second candidate took split stores and dirty-bit updates out of the common store path. In the Tier 1 store ROM listings its `WriteLinear` code used 773 bytes on Windows and 796 bytes on WSL2, compared with 2,872 and 2,834 bytes on the baseline. Guarded inlining gave a direct cache lookup in the default listings. The hit loads the tag and frame directly through a checked index. The first candidate copied the 24-byte page-walk result on its miss path. In the second WSL2 candidate the default store reserved 24 stack bytes and saved six registers, compared with 280 stack bytes and six saved registers on the baseline. With PGO disabled, the lookup remained a separate call in the WSL2 listing. Code size and stack frames describe the emitted methods for this ROM.

The second candidate improved the WSL2 store and read-modify-write ROM means by 1.3% and 3.7%. Its first two mixed WSL2 pairs averaged 16.098 s for the baseline and 16.472 s for the candidate. The repeat averaged 16.439 and 16.419 s, with identical serial and state output within all pairs. The first slowdown did not recur. The listings and pre-run CPU samples leave the variation between the two series unexplained.

The third candidate uses separate fixed 256-entry read and write arrays. A store cannot evict a read entry, and the write path can check its array directly. This uses about 4 KiB more per processor with the board's write-cache opt-in. Compared directly with the second candidate on Windows, the separate arrays cut store and read-modify-write elapsed time by 2.1% and 1.8% respectively. The separate-table comparison with the qualified executable follows. Each ROM result is the mean of four alternating pairs, and each mixed result initially used two pairs.

| Host and workload | Qualified executable | Separate tables | Elapsed change |
|---|---:|---:|---:|
| Windows paged store ROM | 1.969 s | 1.861 s | −5.5% |
| Windows paged read-modify-write ROM | 1.972 s | 1.901 s | −3.6% |
| Windows mixed Stage 1 | 15.852 s | 15.101 s | −4.7% |
| WSL2 paged store ROM | 1.991 s | 2.009 s | +0.9% |
| WSL2 paged read-modify-write ROM | 2.127 s | 1.994 s | −6.3% |
| WSL2 mixed Stage 1, initial | 16.119 s | 16.660 s | +3.4% |

All paired ROM snapshots agreed, as did the complete fixed Stage 1 reports within each host. The WSL2 store difference is comparable to the trial spread. The initial WSL2 mixed pair included a 17.316 s candidate run, compared with 16.003 s for the other candidate run.

Two further alternating WSL2 pairs with ordinary scheduling averaged 16.226 s for the baseline and 16.157 s for separate tables. Their mean child CPU times were 16.324 and 16.258 s. With affinity restricted to virtual CPU 8 and the runtime's reported processor count preserved, two more pairs averaged 16.538 and 16.500 s, with 16.460 and 16.431 child CPU seconds. These follow-ups did not reproduce a substantial mixed-workload regression. The original outlier lacks a matching scheduling or JIT trace, so its cause is unresolved. The default runtime and unrestricted scheduling remain the production settings.

The separate tables are retained for the improvement in write-intensive work on both hosts, the mixed and store improvements on Windows, and the follow-up mixed result on WSL2. The shared layouts saved one array but allowed stores to evict read translations. The production processor grew by 79 C# lines and the board by one, for 9,278 production lines total. The write path uses the existing walker on misses and a separate bus opt-in. Buses using the prior read-only cache contract retain their existing store behavior.

Both hosts passed 71 directed groups. The added group covers repeated writes, a read-modify-write, dirty tracking after INVLPG, remapping after a same-value CR3 load, and write protection restored after a CR0 change. WSL2 matched the pinned executable and independent QEMU 8.2.2 on the six focused ROMs for classic paging, PAE, usable translation invalidation, read-modify-write fault handling, alignment priorities and paged task switching, including the existing QEMU fault-bit reconciliation. Native Windows passed the full Stage 1 Linux/BusyBox fixture in both clock modes. The real-time two-second sleep measured 2.008 guest and 2.000 host seconds. Stock Debian real-time qualification remains open.

The archive tool still instruments the historical and qualified baseline revisions. On the new tree, add `--write-cache` to count write lookups separately. A 67,108,864-boundary Windows real-time PAE ROM smoke run recorded 7,456,537 write-cache hits, one write-cache miss and three page walks across reads and writes.

### Unpaged Windows and stock checkpoint

One follow-up stock deterministic pair under normal Windows scheduling compared `3aaa05891afe01a08a01e55a1908444ce7a68faa` and `318b9384622c889bf4f642f7393b09401cf0dd0b` with `tools/measure-stock-boot.py --steps 6000000000 --trials 1`. The fixed point took 230.813 and 229.984 host seconds. Both 14,860-byte serial streams had SHA-256 `70c9be56734125c1e8da01440064b83b9a6c36e238146e3748442979a0d2a487`. The single pair gives no clear stock boot throughput gain.

The short unpaged Windows CLI memory loop averaged 1.286 s on the baseline and 1.341 s with the cache in four alternating pairs. REP averaged 0.437 and 0.424 s. With idle loopback Ethernet the memory loop averaged 1.342 and 1.338 s. The real-time interrupt workload averaged 3.002 and 3.048 s, including one 3.165 s candidate trial. Deterministic reports agreed on work, TSC, RTC and IRQ observations.

The first memory-only follow-up measured three pairs per runtime setting, with identical fixed guest observations. Pinning preserved the 32-processor runtime setting and restricted the process to logical CPU 8.

| Native Windows setting | Qualified executable | Separate tables |
|---|---:|---:|
| Default | 1.295 s | 1.370 s |
| Pinned | 1.459 s | 1.465 s |
| Dynamic PGO disabled | 2.200 s | 2.249 s |
| Tiering disabled | 2.070 s | 2.082 s |

The default Tier 1 listings showed that the cache's paged `out` argument put the shared physical-address local on the stack. The unpaged path stored its address there and loaded it back. The baseline kept that address in a register. Both versions inlined the relevant aligned board-store path and neither unpaged path copied a page-walk result or indexed a translation array. A small test revision gave the paged lookup its own local and eliminated the observed unpaged store/reload. In a four-triplet comparison the baseline, retained cache and test revision averaged 1.317, 1.321 and 1.422 s. The CPU spill and its removal did not explain the timing by themselves. The test revision was discarded.

Six alternating unpaged ROM pairs with an 8-million-boundary warmup and a 24-million-boundary measured window under default Windows scheduling averaged 0.605 and 0.601 s. All snapshots matched. The slower short CLI results remain an unexplained cold-process variation to revisit in final cumulative timing. Warmed execution, pinned runs, the independent idle-loopback series and the later unpinned triplets showed similar throughput. The warmed result SHA-256 is `0c43e6491bab76d3376551772c54d685e23a4baaf068019a3ca46b5ba72a2829f`.

## Instruction-path counts

An archived Windows Release diagnostic of `318b9384622c889bf4f642f7393b09401cf0dd0b` ran the pinned Stage 1 Linux/BusyBox kernel and validation archive to 900 million deterministic boundaries. Use `--read-cache --write-cache --instruction-paths` with the profile archive tool. From the samples at 469,762,048 and 872,415,232 boundaries, 398,575,470 guest instructions retired and 402,649,808 processor steps were paged. The operand decoder produced 98,430,521 register and 80,395,087 memory operands. All 94,577,423 segment resolutions in this interval used flat, writable, ordinary data segments. Every four-byte immediate except 72 fit within one code page and the instruction and segment limits. The eligible count was 62,571,314, with 24,598,630 aligned to four bytes. These counts support focused segment and fetch experiments. They measure opportunities to remove work and do not assign CPU time. Counter stream SHA-256 `c0dc59884ac28302e6d1e70ab9c7cf8435f8c41ef89d0950af3a159b7f90ab8b`.

Three native Windows Release experiments used the existing cache revision as the baseline, normal scheduling, four warmed pairs per PAE ROM and two alternating mixed Stage 1 checkpoint pairs. All variants passed 71 directed groups and matched the paired ROM and Stage 1 snapshots.

| Experiment | Mixed Stage 1 baseline → candidate | Other observations |
|---|---:|---|
| Collapse presence, type and writable checks into one accepting mask for ordinary data segments | 15.844 → 15.977 s | Paged store was flat. A slow baseline trial accounted for the lower read-modify-write mean. |
| Fetch aligned four-byte immediates through the existing wide read API after checking instruction length, segment limit and page fit | 16.016 → 16.000 s | Paged ROM results were within trial spread. |
| Fetch aligned or unaligned same-page immediates through an optional ordinary-RAM bus method | 16.024 → 15.852 s | One mixed pair was flat and one favored the candidate. Paged store took about 1% longer. |

The three changes were discarded. The segment experiment added a common-path condition without measurable mixed benefit. The aligned fetch experiment added guards before width-specific work with a flat mixed result. The broader fetch experiment required a new bus method and duplicated the page-boundary check at the bus, for a mixed change that varied between pairs.

## Equal real-time samples

A Windows diagnostic build compared the newly supplied nominal elapsed TSC ticks with the previous sample at the board entry. Between 16,777,216 and 33,554,432 execution boundaries, 6,672,257 samples in the PAE ROM and 8,312,366 in the integer ROM repeated the previous value. The proportions were 39.8% and 49.5%. The diagnostics run at 10 MHz Stopwatch frequency on this host. The instrumentation changes execution cost, and the proportion depends on the workload and host.

The first candidate returned early from the board only when the sample repeated. A backwards sample still failed, and positive elapsed time used the existing path. The directed guest TSC write and PIT wake check explicitly replayed the equal timestamp and passed. Four native Release pairs measured 2.215 → 2.183 s for the real-time memory ROM, 2.923 → 3.033 s for integer and 3.018 → 3.038 s for active IRQ work. The integer slowdown outweighed the memory result.

The second candidate samples Stopwatch on each real-time CLI iteration before external input and the CPU boundary. If the raw host value repeats, conversion would produce the same nominal elapsed time and board synchronization would apply a zero delta. The CLI reuses that result by keeping the last raw value local to the loop. The exact converter and deadline-wait sampling are shared with the previous implementation.

The initial Windows integer mean was 3.094 → 2.891 s, influenced by a 3.509 s baseline trial. Four new alternating pairs produced 2.937 → 2.869 s for integer and 2.991 → 2.989 s for active IRQ work. The corresponding first-series real-time memory result was 2.192 → 2.181 s. WSL2 measured 3.249 → 3.243 s for integer and 3.235 → 3.271 s for active IRQ work. The latter difference is comparable to the trial spread. The paired ROM harnesses confirmed the fixed guest work, and the deterministic Windows memory observations agreed.

Both hosts passed 71 directed groups, independent exact conversion checks at their 10 MHz and 1 GHz frequencies, and the 1 kHz and 20 Hz halted PIT workloads. The 1 kHz case delivered all 1,000 requested interrupts, and the 20 Hz case delivered all 20 with no missed periods before suspension. Each host then recorded four elapsed periods without delivery during the 250 ms suspension case, while the ROM still received its 20 IRQs. Host and guest elapsed time and RTC checks passed.

The mixed Windows comparison ran Linux/BusyBox through the production CLI in real time to 450 million boundaries. The first pair measured 26.203 → 26.922 s and the reversed pair 30.422 → 27.422 s. All four serial streams matched. The pairs point in opposite directions because of the wider baseline spread. The repeated integer gain alone did not justify adding cached host state to the serial loop, so both clock experiments were discarded. The production sampling and synchronization path is unchanged.

## Direct memory access for string operands

The highest sampled PC in the stock real-time coldplug window was a REP byte store. String memory operands always address memory, with ES fixed for the destination. The retained implementation uses the existing segment resolver and data access methods directly instead of constructing generic register-or-memory operands. Source overrides, alignment checks, debug access recording, port access order, and paging and segment faults use the existing paths. Each execution boundary still completes at most one REP element and retains the same register update and restart order.

The baseline is production source `318b9384622c889bf4f642f7393b09401cf0dd0b`. Assemble `tools/benchmarks/pae-stos.asm` with `nasm -f bin`, adding `-DWRITE_DWORDS` for the dword variant. The ROMs fill 64 KiB of writable RAM mapped through PAE, check both ends and store the last verified fill value. Run `SDX86.Checks.dll --benchmark-rom ROM 32000000 64000000`. Four alternating Release pairs ran with ordinary host scheduling. The fixed Stage 1 comparison used two alternating pairs at 450 million boundaries with the same kernel and initramfs as the earlier paging checks.

| Host and workload | Baseline | Direct string memory | Elapsed change |
|---|---:|---:|---:|
| Windows REP STOSB | 1.640 s | 1.574 s | −4.1% |
| Windows REP STOSD | 1.590 s | 1.577 s | −0.8% |
| Windows mixed Stage 1 | 16.203 s | 15.352 s | −5.3% |
| WSL2 REP STOSB | 1.901 s | 1.812 s | −4.7% |
| WSL2 mixed Stage 1 | 16.274 s | 15.205 s | −6.6% |

All ROM observations and complete fixed Stage 1 reports matched within their pairs. Both hosts passed 71 directed groups, including the repeated-store debug trap, partial MOVS progress and CMPS fault flags. Under WSL2 the candidate matched the pinned executable and the four applicable QEMU 8.2.2 comparisons for REP interrupt recovery, I/O permissions, alignment and paged VM86. The existing REP oracle reconciliation accounts for QEMU delivering its timer interrupt after the last iteration, while the directed managed case requires restart during REP. The production processor gained five C# lines, bringing the repository total to 9,283. The implementation keeps the string instructions' memory-only operands explicit.

Byte ROM SHA-256 `b60045a235b89fc31f058b8ff6549163bf8a9bc9701dcbec89c4c4fd391e4229`, dword ROM SHA-256 `bdff1d17c020415b4a1c94ef8ca5a22ce7e9ad5dac5e87ee7486cdd388821143`.

### Preserve the existing REP context between elements

A continued REP element formerly reassigned its unchanged decoded string context and left EIP at its existing value. The change stores that context when a repetition first needs it and clears it when execution advances. Fault recovery still discards the context and restores the starting flags for CMPS and SCAS. Interrupt and trap recovery still use the existing restart address. Each element continues to observe its own execution boundary, register state and memory accesses.

Against the direct-string revision `add8877c262458e67f898fbce888424038cf434c`, four warmed Windows REP STOSB pairs averaged 1.534 → 1.304 s and REP STOSD averaged 1.575 → 1.329 s. WSL2 averaged 1.801 → 1.425 s and 1.802 → 1.382 s respectively. The mixed Stage 1 pairs averaged 15.352 → 15.454 s on Windows and 15.933 → 15.713 s on WSL2. Those pairs show no clear mixed-workload gain. The ROM observations and fixed Stage 1 reports matched within their pairs.

Both hosts passed 71 directed groups on that source, including partial progress, repeat compare flags on fault and the repeated-store debug trap. The pinned and QEMU REP interrupt and paged VM86 cases passed under WSL2 with the existing REP timing reconciliation. The implementation adds seven processor C# lines.

The Windows source with both instruction-page reuse and the REP context change passed 73 directed groups. Compared with instruction-page reuse alone, the four byte and four dword ROM pairs averaged 1.491 → 1.344 s and 1.616 → 1.344 s. Two mixed Stage 1 pairs averaged 15.258 → 15.289 s with matching deterministic reports. The cumulative production source contains 9,299 C# lines.

## Reuse across instruction starts

The instruction-local fetch path consults the read cache on the first byte of every paged instruction. A diagnostic archive of `4a81dedf53be6ee5328341730f320e7e7dff745d` built with `--read-cache --write-cache --code-page-reuse` counted 398,575,507 paged starts from boundary 469,762,048 to 872,415,232 in the fixed Linux/BusyBox boot. For 397,159,010 starts (99.6%), the previous fetch translation matched the current page and access class and survived CPU and bus invalidations. Counter stream SHA-256 `bcb0cceaf46143f8d2674933008fd2ec65eea1956a69e1e095b658fcba74d587`.

The first prototype checked the existing code page, a separate tag and the physical address mapping version before reusing the frame at an instruction start. All instruction bytes still passed through the existing code limit checks and ordered bus reads. The native paged store and read-modify-write ROMs took 1.890 → 1.714 s and 1.908 → 1.725 s. The WSL2 read-modify-write ROM took 2.001 → 1.815 s. Paired ROM observations agreed. The fixed Windows Stage 1 comparison took 16.188 → 15.915 s.

The first WSL2 Stage 1 pair was 16.210 → 16.483 s and the reversed pair 16.345 → 22.584 s. Two new alternating pairs with ordinary scheduling averaged 16.418 → 16.121 s. Two pairs pinned to virtual CPU 8, preserving the runtime's reported processor count, averaged 16.505 → 16.210 s. Mean child CPU time followed those small improvements and the paired schedule-switch counts were similar. All fixed reports agreed. The original 22.584 s run lacks child CPU, switching and native code records, so its cause is unresolved.

In the WSL2 native listings for the mixed boot, the tier-1 `Fetch` method stayed at 563 bytes with the same reported inlining counts. The candidate's paged instruction translation shrank from 431 to 341 bytes, saved six registers as before, and reserved 24 stack bytes instead of 56. The direct reuse path needs no translation array bounds check or structure copy. In 280-million-boundary unpaged captures, disabling PGO or tiering produced the same method sizes and comparable elapsed times. The listings and controlled timing do not identify a persistent Linux regression or reconstruct the outlier.

The smaller implementation reuses the existing page and frame fields and records the privilege level in one byte. The CPU checks the page, privilege, address mapping version and the bus's cross-instruction opt-in on each fresh decode. Invalidating translations also invalidates that privilege marker. The CPU still checks each byte against the instruction and code-segment limits and reads the byte from the physical bus. Buses that opt in only to stable instruction fetch still translate at each instruction start.

Against the same write-cache baseline, the smaller implementation reduced native paged store time from 1.875 to 1.669 s and paged read-modify-write time from 1.906 to 1.708 s. The WSL2 read-modify-write pairs averaged 1.991 → 1.792 s. The fixed WSL2 Stage 1 result was 16.310 → 16.067 s. The two Windows mixed pairs pointed in opposite directions and included an 18.469 s baseline run. The short Windows unpaged CLI means were 1.358 → 1.363 s under ordinary scheduling and 1.444 → 1.505 s with pinned affinity, including a 1.609 s candidate run. Warmed unpaged pairs averaged 0.620 → 0.601 s. The byte-marker variant's native tier-1 `Fetch` listing is instruction-for-instruction identical to the write-cache baseline in the unpaged test. The cause of the pinned outlier remains unresolved.

Windows and WSL2 each passed 73 directed groups for the smaller implementation. The directed evidence separates same-page ring-3 fetch permission, physical address map changes, an instruction-local-only bus and a precise cross-page instruction restart. The six focused ROMs under WSL2 matched the pinned executable and QEMU 8.2.2 for paging, PAE, explicit invalidation, paged task switching, VM86 and privilege. The retained implementation adds nine processor C# lines and takes the production total to 9,292.

Built together with the retained string-memory change, the Windows source passed the same 73 directed groups. Four paged read-modify-write ROM pairs averaged 1.908 → 1.706 s. Two mixed Stage 1 pairs averaged 15.328 → 15.508 s, a 1.2% increase. The deterministic reports matched. [Cumulative stock replay](#cumulative-windows-stock-realtime-replay).

## A20 address mask experiment

The counted stock coldplug window issued 2.22 billion physical byte reads and 647 million aligned reads. The board applies A20 decoding on each access, so the experiment replaced the enable test on that path with an address mask configured when A20 changes. Real transitions still advanced the mapping version. A directed check verified that writing the same enable value left the version unchanged. The Windows Release candidate passed all 71 directed groups and matched the paired paged, unpaged and Stage 1 observations.

The paged store and read-modify-write means were 1.882 → 1.900 s and 1.903 → 1.890 s. Two mixed Stage 1 pairs averaged 15.414 → 15.422 s. Six warmed unpaged pairs averaged 0.601 → 0.595 s. These small changes varied across workloads and overlapped the trial ranges. The experiment was discarded in favor of the existing explicit A20 enable state.

## Cumulative Windows checks

The archived production source at `5b008d5ac9a3f919dd52e033cf216a205d3fbff7` built on native Windows x64 with .NET SDK 10.0.401 and runtime 10.0.12 without warnings or errors. It passed 73 directed groups, 7,296 native scalar cases, 3,840 SoftFloat cases, 2,560 MPFR cases and 20 host x87 constants. The independent Stopwatch conversion check passed across its single-word and wide arithmetic boundary at 10 MHz.

The BIOS fixtures and service disk passed. The production CLI passed COM1 echo and shutdown, ATA write/flush/reopen, wrapped Ethernet loopback and independent native TAP ARP in both clock modes. The bounded CLI exit released the adapter, and the adapter reopened. The serial wake test matched deterministic TSC 10,412 and exercised real-time wake with an idle Ethernet backend. Both Stage 1 direct boots passed the serial shell, timer IRQ, process, privilege and arithmetic cases. The real-time two-second sleep measured 2.020 guest and 2.016 host seconds. All three 1 kHz runs received their 1,000 requested IRQs. The 20 Hz idle test received all 20 IRQs, with a separate 250 ms host suspension trial reporting four elapsed periods without delivery.

Release CLI SHA-256 `1305c3a5586fd79daca02d8bd297dd4482434b95682bad5f81d133eeecc2ef61`, checks assembly SHA-256 `d5a473d55dc861ed384007716c7d3508127a94f2b3655ef5cc341732313bdb50`, main build and regression transcript SHA-256 `5110330ba741b62f52a4bbc823db88e13d1a309fe6668290922581c57761dba1`.

Four alternating Release pairs per ROM compared this cumulative source with the earlier qualified production source `3aaa05891afe01a08a01e55a1908444ce7a68faa` under ordinary Windows scheduling. The paged cases used a 32-million-boundary warmup and a 64-million-boundary measurement. Unpaged memory used 8 million and 24 million boundaries respectively. All paired deterministic observations matched.

| Workload | Qualified baseline | Cumulative Windows | Elapsed change |
|---|---:|---:|---:|
| Paged read-modify-write | 2.004 s | 1.703 s | −15.0% |
| Paged REP STOSB | 1.834 s | 1.302 s | −29.0% |
| Paged REP STOSD | 1.851 s | 1.338 s | −27.7% |
| Warmed unpaged memory | 0.612 s | 0.595 s | −2.6% |

The REP ROMs report execution boundaries and include individual string elements. These comparisons time fixed synthetic work.

### Cumulative Windows stock real-time replay

The same Release CLI booted a fresh copy of the stock Debian disk with native TAP, unrestricted affinity and 1.9% host CPU utilization before launch. The Linux watchdog marked TSC unstable and selected PIT at guest monotonic 13.156 s. The observer received `/init` at 460.422 host seconds, the serial-device job at 644.266 s and coldplug start at 664.625 s. The corresponding guest times were 314.120, 497.716 and 517.946 s. The serial job appeared 9.312 host seconds earlier than in the write-cache replay. These two runs used different clocksource histories and provide single observations for each revision.

The timeout reached the observer 90.656 host seconds after the serial-job marker. The console then reported the getty dependency failure, coldplug completion and root-system udev daemon startup, in that order. The observer continued for 120 seconds after detecting the timeout in the recorded serial stream and closed the disposable guest with exit status 42. Serial login, authenticated networking and cold persistence could not be exercised in this real-time run. Serial SHA-256 `a4fa8ad6307c868794083e3d1deaf6a6eb4c70f42ce7af13789ad220a3597f92`, timeline SHA-256 `fb68645f02770b10ee499891ae90deebce9cb55cec387eaca680ffc0f31e382d`.

The direct-stack revision `f8ab38f593668d7f72a78dca86db30780adee73a` repeated the Windows real-time stock replay with a fresh copy, native TAP and unrestricted scheduling. Host CPU utilization was 5.8% before launch. The guest selected PIT at 17.161 guest seconds. The observer received `/init` at 525.234 host seconds and the serial-device job at 734.672 s. Those markers were 64.812 and 90.406 s later than in the preceding replay. These single real-time runs demonstrate a difference in observed startup duration. A fixed six-billion-boundary deterministic comparison is needed to distinguish changed interpreter throughput from other effects of real-time boot.

In the direct-stack replay the serial job lasted 90.672 host seconds. The daemon's start message preceded expiry by 4.203 s. Coldplug completed 3.468 s after expiry and the daemon reported ready 20.218 s after expiry. The live timeline recorded no login after another 136.6 host seconds. The raw transcript writer had retained a trailing chunk while waiting for the login marker. The observer verified the CLI, image and process ancestry against the timeline and closed the owned disposable guest. The acceptance harness now writes any pending diagnostic bytes on EOF or timeout and supplies the absolute monotonic timestamp for live observers. Credential suppression remains in force during authentication. Release CLI SHA-256 `b9d18b0ef3e64044acd4e9edf85a524fe66f41b2fb43a2addfecfa3da6a9cd7c`, timeline SHA-256 `9dea9f5d8c8168201fe623f868f2e7431a2d0beeac5ced94766e74beef9f1cf4`, incomplete raw transcript SHA-256 `9fcf63edba2d87c16b2085142940cb64b48b5e79fff774295c32636e55b1c719`.

## Focused cumulative WSL2 checks

The same archived production source passed all 73 directed groups in Release under Ubuntu WSL2. The TLB invalidation, PAE, REP interrupt and paged VM86 interrupt ROMs passed the pinned snapshots and independent QEMU 8.2.2 comparisons. Full WSL2 clock-mode and stock Debian acceptance testing remains scheduled for the final cumulative revision. Checks SHA-256 `45d2e634e5cb032b10f4cbe6a1fde882e8c3f4e5a6d43e18d5a5a52b89f61a5f`, build and check transcript SHA-256 `0633ce3b4e1e8aff1d793748d1146cc272586dd316f7dfdacd74d0c8e8a0db11`.

Four alternating pairs per warmed ROM used the same work and qualified baseline `3aaa05891afe01a08a01e55a1908444ce7a68faa` as the Windows comparison. The Stage 1 test used two alternating 450-million-boundary Release pairs with the pinned validation initramfs. All comparable state matched, as did the Stage 1 serial bytes. Programs ran serially with unrestricted affinity and 0.0–3.2% reported WSL2 CPU utilization before each measurement.

| Workload | Qualified baseline | Cumulative WSL2 | Elapsed change |
|---|---:|---:|---:|
| Paged read-modify-write | 2.103 s | 1.811 s | −13.9% |
| Paged REP STOSB | 2.195 s | 1.423 s | −35.1% |
| Paged REP STOSD | 2.197 s | 1.396 s | −36.5% |
| Warmed unpaged memory | 0.632 s | 0.635 s | +0.5% |
| Fixed Stage 1 checkpoint | 16.805 s | 15.084 s | −10.2% |

Both hosts showed improvements in the paged workloads. The small WSL2 unpaged mean change is within the observed run-to-run spread. Stage 1 checkpoint state and serial SHA-256 `b874818e95d299012db8aa5ff35898a5457327a94befd2da10a8727721afa9e8`. Raw WSL2 timing SHA-256 values in table order `0f56f8ffffc2fdfeff5215c2f3f96dcb3c270c171ade57183dd0f79ce2a7ef0e`, `fab3cc967f4bd668e27fed52a7517fd5d580e3ea09daf9f327edd7b0951e9d1c`, `26ab7bb116c3e2ae89063a870c881dd9437d71603040869086feb295e56de4fc`, `58193df30812920f41e1302820e0b05d342af0d6a29ff2ac8fcee9c3fab9b6d6`, `5151428d80e6d6c1f6cb2a5efc10bf4be0cc3f0fd9619a8d375e34410d16efad`.

## Serial readiness and UART timer measurements

The CLI checks guest UART input readiness on every iteration. A Windows Release archive of `5b008d5ac9a3f919dd52e033cf216a205d3fbff7` moved the existing host input task check ahead of the UART check. Pending input still requires both conditions at the same execution boundary. Five fresh-process pairs of the real-time PAE IRQ ROM, bounded at 64 million steps, had medians of 3.610 and 3.606 s. Three pairs of the Stage 1 production CLI at 450 million steps had medians of 15.465 and 15.208 s in deterministic mode and 25.963 and 25.423 s in real time. The deterministic serial bytes matched exactly. Each Stage 1 mode had one pair that favored the baseline and two that favored the candidate. Both real-time variants produced differing serial volumes between runs. The experiment was discarded because these timings did not establish a repeatable representative benefit. Windows CPU before trials was 0.0–11.5%. Timing transcript SHA-256 `6ec3a65fca499b98987ab43dd9d2f39ee6ebd5ff809e4bd19b3fa6c19c750cbe`.

A separate Windows diagnostic archive counted device advances, UART deadlines, serial IRQ reevaluations and actual IRQ level changes. The quiet real-time PAE fixture had 1,156,402 device advances and the same number of reevaluations between boundaries 16,777,216 and 33,554,432, with no UART deadlines or IRQ level changes. The verbose real-time Stage 1 boot had 30,777,138 device advances, 30,915,897 reevaluations and 7,405 advances that reached a UART deadline between boundaries 16,777,216 and 436,207,616. It recorded no UART IRQ level changes in that interval. These are operation counts from an instrumented build. The IRQ4 timing regression for the follow-up experiment exercises an actual receive timeout and loopback receive event. Counter transcript SHA-256 values `413c667e7ac19ad0952e4c457fe4dd4347515aee369c3f7275c369d160da33d5` and `bb3a8752b913936f1d8e1c084f56e14be6975faecdc1587dd6ca9680128bc3ce`.

The timer candidate reevaluated IRQ4 after a transmit completion or a newly reached receive timeout, with existing checks on UART accesses and host input. It passed all 74 native Windows Release directed groups including the new board-level IRQ4 test. COM1 echo and redirected shutdown passed in both clock modes. Median host time in four alternating real-time PAE ROM pairs was 3.607 → 3.643 s. Three verbose Stage 1 real-time pairs measured 25.512 → 25.677 s. Two deterministic Stage 1 pairs measured 16.193 → 15.982 s with identical serial bytes. The real-time streams varied in both builds. The timer guard eliminated many IRQ checks in principle, but its measured real-time cost did not justify retaining it. Windows CPU before the trials ranged from 0.0% to 9.6%. Timing and check transcript SHA-256 `23858531a43129261be7ab229ca8f1350a782561056ddbccb1b4908995883bc9`.

## Arithmetic and stack access counts

Generate a Windows Release diagnostic archive with `python tools/prepare-execution-profile.py OUTPUT --revision 5b008d5ac9a3f919dd52e033cf216a205d3fbff7 --read-cache --write-cache --instruction-paths --arithmetic-paths`. Run the CLI with `SDX86_LOCAL_PROFILE` set to a fresh path, the pinned Stage 1 inputs, `--append "console=ttyS0,115200 loglevel=4 panic=-1"` and `--steps 900000000` in deterministic mode. The tracked command reproduced every file in the measured archive byte for byte.

From 469,762,048 to 872,415,232 boundaries, 398,575,470 guest instructions retired. The common arithmetic handler received 120,894,663 register destinations, 16,201,317 read-only memory destinations and 2,563,573 modifying memory destinations. There were 2,771,277 linear reads with write intent across all paths and none crossed a page boundary. As a reference for the effect of workload mix, the synthetic PAE read-modify-write ROM executed 7,456,537 modifying memory arithmetic operations in its first 67,108,864 boundaries. These counts favor investigating common register and general operand paths before specializing read-modify-write addressing for the Stage 1 checkpoint. Stage 1 and ROM counter SHA-256 `ecd5bed44cbe6ddb0bbe2900237f2d9e245e377c5dcc658cebf29ad4e8ba900d` and `30700c5cd42613275e01c20576a7e8bd858e359629fcc91403f1843336193f68`.

The archived stock Debian real-time profile of `3aaa05891afe01a08a01e55a1908444ce7a68faa` shows a separate stack-access lead. Between the first and last complete snapshots after the serial job was queued and before it expired, the interpreter called `Push` 74,889,873 times and `Pop` 42,147,924 times. That is 12.1 calls per 100 retired instructions. In the coldplug-to-timeout subset the corresponding counts were 60,935,679 and 34,408,337, or 13.4 calls per 100 retirements. These are method call counts. They include internal stack operations and are not a share of host time. [Stock startup capture](#real-time-userspace-profiling).

### Compact decoded operand experiment

The candidate used byte-sized fields for the decoded register and segment while retaining the complete 32-bit offset and the existing register-or-memory interpretation. A single constructor narrowed register indices supplied by the decoder. The Windows Release build passed all 73 directed groups. Four warmed pairs per ROM and two fixed Stage 1 pairs matched the baseline state and serial observations. With default settings and unrestricted scheduling, means were 1.730 → 1.724 s for paged read-modify-write, 1.318 → 1.329 s for paged REP STOSB and 15.281 → 15.219 s for the Stage 1 checkpoint.

Unpaged memory slowed from 0.601 to 0.641 s. A reverse-order unrestricted repeat measured 0.602 → 0.616 s, and the candidate was slower in all four repeat pairs. With each process restricted to logical CPU 8, the same workload measured 1.735 → 1.667 s under default tiering and PGO, 2.191 → 2.159 s with dynamic PGO disabled, and 1.168 → 1.117 s with tiering disabled. The pinned baseline and candidate times were substantially longer than their unrestricted counterparts. Pre-run host utilization across the two unrestricted series was 0.4–7.5%. The affinity and runtime trials did not isolate a cause for the unrestricted regression.

The default unpaged Tier 1 decoder shrank from 183 to 157 native bytes and its stack reservation fell from 72 to 64 bytes. The Tier 1 read and write operand routines each grew by 20 bytes and emitted additional narrow-field extensions. `ApplyArithmetic` grew from 2,319 to 2,417 bytes and its stack reservation grew from 136 to 168 bytes. The operand routines and arithmetic each retained one bounds-failure site, with the same numbers of saved registers in those three routines. The paged listings also showed larger operand consumers. This confirms opposing code-generation effects. The listings alone cannot assign the measured slowdown to a particular instruction or scheduling outcome. The candidate was discarded. Unrestricted unpaged series SHA-256 `8c178831121ee68cafabcc09b2a80b49c82cd5e12f4705311cf995e16315063c` and `9cac9aa7d0913ea5b023780259095655b3eb36eb54c7ebc5173d50e02fe0fd11`. Unpaged JIT listings SHA-256 `010ae291cf6b8c5e8e751d424cdf65ad8b3e5c1935e68e83fe7dd2d5ee4366b1` and `d602b1a85c5ae0155e56c756d5e36c3039e2e4f7249333a4a61b74aded6de371`.

### Prefix and MOV operand counts

Generate the Windows Release decoder diagnostic with `python tools/prepare-execution-profile.py OUTPUT --revision f8ab38f593668d7f72a78dca86db30780adee73a --read-cache --write-cache --instruction-paths --decoder-paths`. Run the same 900-million-boundary deterministic Stage 1 CLI command used for the arithmetic counts. The tracked command reproduced the measured archive byte for byte.

Between boundaries 469,762,048 and 872,415,232, 336,165 of 398,575,507 fresh decodes consumed a prefix. A primary opcode from `68` through `EF`, which contains no legacy prefixes, accounted for 51.8% of Stage 1 decodes and 66.3% in the archived Debian serial-deadline window. The generic ModR/M decoder resolved 80,395,087 memory operands in Stage 1, all with 32-bit addressing. The addressing breakdown included 1,651,623 SIB forms, 909,215 direct displacements without SIB and 8,658,760 plain bases without displacement. The `88` through `8B` MOV handler saw 10,669,640 register copies, 26,340,971 memory loads and 3,750,552 memory stores. These are Stage 1 counts for operand form distribution. The archived Debian primary opcode histogram gives a separate measure of the stock workload. Stage 1 counter SHA-256 `15cd714bc20fb0a9adb6fdaa9d08ee974e327d875fc5a9dcf2eab797e0eea082`.

A Windows candidate bypassed the prefix switch for `68` through `EF` after fetching the same instruction byte. All 73 directed groups passed on the archived direct-stack baseline with that change, and all paired state and serial observations matched. Four warmed pairs per ROM averaged 1.727 → 1.686 s for paged read-modify-write, 0.547 → 0.541 s for integer and 0.602 → 0.608 s for unpaged memory. Both fixed Stage 1 pairs took longer, averaging 15.188 → 15.508 s. The candidate was discarded because the mixed workload did not reproduce the paged ROM gain. Paged and Stage 1 timing SHA-256 `4453426d806130209c51fa364ff9df4593be024695b59a99c76c1f0879ce3223` and `534e286bad5b264997e28fd077a9581d1b62db787f71fc503a4f8290c2934347`.

A second Windows experiment handled ordinary 32-bit bases separately and moved SIB decoding to its own method. It used the same displacement reads, SS defaults and ESP adjustment for `POP r/m`. All 73 groups and paired observations matched. The paged read-modify-write mean was 1.712 → 1.724 s, with both unpaged ROM means within 0.6% of baseline. The Stage 1 pairs were 15.281 → 15.984 s and 15.328 → 15.328 s. The experiment was discarded. The decoder profile also found that 31,978,528 of 32,474,679 dword reads were aligned in this Stage 1 window, leaving about 1.5% of dword reads eligible for a new unaligned RAM path. Paged and Stage 1 timing SHA-256 `d6a1565f8ab83c6f9fee347796f3f1aeecf018e1461a1f5f71d21c95030e1433` and `b3c3415cdd6dfd0652089d64287c4032c725e13bbdeb6b04547c310452fc50b7`.

### Direct stack memory access

`Push` and `ReadStack` always address memory through SS. They now invoke the existing segment resolver and data access methods directly. Stack width and wrapping are computed at the same point, the same checks determine segmentation, alignment, paging and debug behavior, and the stack pointer is committed in the existing order. The decoder still handles the separately encoded destination of `POP r/m`. This adds two production C# lines, taking the processor from 5,747 to 5,749 lines.

Assemble `tools/benchmarks/pae-arithmetic.asm` with NASM 2.16.01 and `-DSTACK_ACCESS -f bin`. For four alternating pairs per ROM, run the Release `SDX86.Checks.dll --benchmark-rom ROM 32000000 64000000` against `5b008d5ac9a3f919dd52e033cf216a205d3fbff7` and this change. The mean paged stack ROM time fell from 1.605 to 1.536 s on Windows and from 1.749 to 1.630 s under WSL2. Every pair favored the candidate. The paged read-modify-write control measured 1.705 → 1.715 s on Windows and 1.814 → 1.814 s under WSL2. Two native Windows 450-million-boundary Stage 1 pairs averaged 15.367 → 15.461 s. All paired deterministic state and Stage 1 serial output matched. [Stock Debian real-time replay](#cumulative-windows-stock-realtime-replay).

Both hosts passed all 73 directed groups. WSL2 also matched the pinned executable and QEMU 8.2.2 on real-mode stack frames, protected call gates, 16-bit task switching, and protected alignment and page-fault priority. ROM SHA-256 `796fc2c8a70a943ca0fe2c0dc0f8b926c29b467060ec36cdd297339c43241212`. Windows and WSL2 stack timing SHA-256 `f209f29c05703035f539d033ece51895e2c4c46df5bbe2f51090f72c70bdece6` and `b968153ac2b6962e9c089dfb3cccfc1a58141752656f5990a56635147f538f30`. WSL2 validation transcript SHA-256 `c857ea53542852e14c223ccdfdb40b513e803de09215fd3f6f14c2c0e3f1c1e5`.

The native Windows stock comparison used `tools/measure-stock-boot.py --steps 6000000000 --trials 1 --candidate-first` with the pinned Release CLIs and fresh disk copies. The candidate took 240.125 s and the baseline 224.891 s, a 6.8% increase for the same boundary count. Both runs produced 14,860 identical serial bytes, SHA-256 `70c9be56734125c1e8da01440064b83b9a6c36e238146e3748442979a0d2a487`. Host CPU utilization was 3.3% before the pair. The representative slowdown accompanied the earlier delay in the direct-stack real-time replay. The direct-stack production change was rolled back to the source of `5b008d5ac9a3f919dd52e033cf216a205d3fbff7`. The original commit, benchmark ROM recipe and paired evidence remain available for attributing the regression. Pair transcript SHA-256 `c078cbb0f0d48a342f949ab25ccf5eda4d14654c49b3a47beaba95a7e0291328`.

Windows Tier 1 listings for the paged stack ROM show `Push` growing from 1,272 to 1,781 native bytes and `ReadStack` from 339 to 1,712. Their stack reservations grew from 72 to 96 and 64 to 112 bytes respectively. Their bounds-failure site counts stayed at one. PGO inlined more work into the stack routines and less into the generic operand routines. `ExecuteInstruction` varied by only two native bytes and kept its stack reservation. The separately warmed paged read-modify-write run emitted no Tier 1 stack routines and kept the generic read and write code sizes. These observations identify a substantial change in code placement and stack reservations on a stack-heavy workload. That same ROM improved, so the listings leave the cause of the stock regression open. Baseline and candidate stack ROM listings SHA-256 `cf9f513d7a7ece1a0050ff907ef5fa955c36049b76e79071b012aed1b940e617` and `6376bc2044fd69250ed42d0ec6dddcc90f25d956875ba980870a7fa1569a1968`.

The reverse-order stock repeat used fresh images and 4.9% host CPU utilization before launch. The baseline took 228.250 s and the direct-stack candidate took 233.172 s, a 2.2% increase with the same 14,860 serial bytes. Both orders favored the earlier production path. The size of the slowdown varied between pairs, and the focused JIT evidence does not isolate a stock-boot cause. The rollback stands. Reverse-pair and JIT-run transcript SHA-256 `bbb7476b140f950e3cb49d5807a184c97e52d8788471b322a1486fbed865c27d`.

### One-page linear reads

The candidate replaced `Math.Min` and the subsequent equality test with a direct comparison against the bytes remaining in the first page. It preserved first-page translation, the ordered physical reads and second-page translation for split operands. All 73 Windows Release directed groups passed, and all deterministic paired observations matched. Four warmed pairs per ROM averaged 1.698 → 1.695 s for paged read-modify-write and 0.599 → 0.598 s for unpaged memory. Two native 450-million-boundary Stage 1 pairs averaged 15.352 → 15.407 s. These changes were within trial variation. The experiment was discarded. Timing SHA-256 values `6b0cdc6e4ed7b4ab3ccdc33a3332f7b8316eb7123a1f24b8a3fbfe14d6ea6b9f`, `ec7e0e0c36bf47692ed3c234b5dd3e937bb91ef95a4c4f04f440fdbc1945e461` and `923c894ce3c99a216bb31cfb1f88b6b70df238c4810e51f42179afdb5a6a7a4c`.

### Direct register arithmetic experiment

The candidate passed a register number directly to arithmetic when the destination was already known to be a register. It used the existing width-aware register accessors and flag calculation. The native Windows Release candidate passed 73 directed groups and 7,296 independent scalar cases in 47,050 executions. Four warmed pairs per ROM matched all deterministic observations. Mean time increased from 0.547 to 0.572 s for the integer ROM and from 1.731 to 1.780 s for paged read-modify-write. The candidate was slower in every focused pair. Two 450-million-boundary Stage 1 pairs averaged 15.399 → 15.297 s with matching state and serial bytes. One Stage 1 baseline trial started at 18.1% host utilization.

Under default Windows tiering, `ExecuteArithmetic` emitted 1,848 → 1,711 bytes, with 136 → 120 bytes of stack reservation. The baseline Tier 1 `ApplyArithmetic` already inlined operand access and register operations. The candidate's generic handler emitted calls to `ReadOperand` and `WriteOperand` for memory destinations and emitted a separate 378-byte register helper. Both generated code shapes retained one bounds-failure site in `ExecuteArithmetic`. The listings show changed inlining and calls without isolating a cycle-level cause for the slowdown. The candidate was discarded. Integer and paged timing SHA-256 `d76b80f4b43e5d665bb2aa2f2b1fb26713d4ab329eec176904369598e2531a7e` and `6c0dbd8be0a161ce0f726925634885cb8070745371e47c62e3f1fdc090bcf3e9`. Baseline and candidate JIT listings SHA-256 `96f6e0aa2b89aabcf4a28c477ebc992e959070e57ac803fc26caddc892096ed8` and `569836c14c21d98905bad9fb6da460b54de4fc1c4f170adec9b6e61aea4d0502`.

### RTC periodic interval calculation

An RTC experiment compared oscillator tick offsets by masking the low bits for the selected power-of-two period. It left oscillator conversion, event setting, absolute deadlines and IRQ updates in the existing paths. The bit-mask comparison matched the quotient comparison at interval boundaries and for sampled 64-bit values at all 15 nonzero rate selections. The native Windows candidate passed 73 directed groups. Default Tier 1 listings show that the mask removed both integer divides from the periodic test, with stack reservation increasing from 40 to 48 bytes.

Four alternating Windows real-time pairs per ROM gave median seconds of 2.976 → 2.950 for integer, 2.218 → 2.219 for memory and 3.010 → 3.016 for interrupt servicing. The two alternating 450-million-boundary Stage 1 pairs measured 25.935 → 25.769 s and 25.164 → 29.337 s. Serial byte counts differed in the second pair. The controlled ROM spread and the Stage 1 observations provided insufficient support for a representative improvement. The larger Stage 1 observation remains unexplained, and the candidate was discarded. Timing SHA-256 `c4f0ca5e2a2fb17a90cbcade48ef93337adf67e33a5b077d22a975de514d9802`. Baseline and candidate JIT capture SHA-256 `01fe5b9c40ca71ad0bc58b51bb9f4eb39b7bc5f386bf78fc572f244ea3ebab83` and `a275d69d7a60e838e1d9560195e27d3e43e49a33d2c6f349454fa574728c8b0b`.

### Sampled Windows real-time loop phases

A Release diagnostic archive of `f8ab38f593668d7f72a78dca86db30780adee73a` sampled one CLI iteration per 4,093 advancing boundaries. In the sampled iteration it read `Stopwatch.GetTimestamp` immediately before and after reading the scaled clock, after synchronizing the motherboard, after checking input, and after `AtMachine.Advance`. It also recorded a back-to-back timestamp pair as a measurement cost reference. The continuous real-time clock sampling and existing operation order were preserved. Totals were flushed every 4,096 samples. The quiet PAE IRQ run used a 67,108,864 boundary budget and the verbose real-time Stage 1 run used a 450,000,000 boundary budget. The table uses the first and last complete snapshots of each run.

| Mean sampled interval, ns | PAE IRQ ROM | Stage 1 |
|---|---:|---:|
| Clock sample and exact scaling | 41.37 | 40.17 |
| Board clock synchronization | 23.23 | 23.54 |
| Console and network ingress checks | 20.09 | 20.76 |
| Machine advance | 45.18 | 58.16 |
| Back-to-back timestamp reads | 19.93 | 20.07 |

The 10 MHz Stopwatch quantization and probe overhead apply to these interval averages. The synchronization and ingress results are close to the probe reference. Clock sampling and scaling deserve a generated-code check on the restored baseline. The measurements exclude output handling and idle waits and cannot rank individual subroutines. PAE and Stage 1 counter SHA-256 `3b0005fb457b9cad7805d7a3d9d4309ba38f9b59ce3f5069421b273fede9c807` and `4cf6b40aa02693f36748b82969da1a2fe372c9c278260fe193573866cfca8cd5`.

On the restored Windows Release baseline, the 67,108,864-boundary real-time PAE IRQ run emitted Tier 1 `ScaleElapsed` with literal numerator 596,591 and denominator 50,000. Its hot path uses an exact integer reciprocal multiply and shifts in place of the initial tier's divide. The wide integer fallback remains available after the overflow guard. Specializing those constants in C# would repeat the JIT's hot-path optimization. The per-boundary Stopwatch sampling and exact scale remain in production. Windows JIT capture SHA-256 `a77a2b304bfb4633030714f90b62083c86734cbddaf6630200a021dae5a2ae17`.

### Exact x87 product experiment

The candidate multiplied the two 64-bit significands in `UInt128` and passed the exact product to the existing `BigInteger` rounding path. Windows Release passed all 73 directed groups, the SoftFloat, MPFR and x87 constant checks. A warmed fixed-board diagnostic between the serial markers of the mixed x87 loop reduced managed allocation from 276 to 244 bytes per arithmetic operation. The mixed ROM median elapsed time was 0.3820 → 0.3830 s across four alternating pairs. The FADD control measured 0.3828 → 0.3807 s. The allocation reduction did not translate into an elapsed-time improvement and the candidate was discarded. Timing SHA-256 `c217bd2f4c38f391e2b8727068708779d8867865f274637d92134b885a2bbfcf`.

## Cumulative qualification baseline

Use production source `5b008d5ac9a3f919dd52e033cf216a205d3fbff7` for the final comparisons. The current `src` tree matches that revision after the direct-stack rollback. The previously qualified production baseline for the cumulative follow-on measurements is `3aaa05891afe01a08a01e55a1908444ce7a68faa`. The default and timeout-adjusted Debian tests have separate fixture digests, disk copies, serial transcripts, and startup timelines. [Debian configuration and acceptance](DebianFixture.md#serial-device-timeout-experiment).

| Production C# lines | Initial `0e7f881` | Timing `fd44861` | Previous `3aaa058` | Cumulative `5b008d5` |
|---|---:|---:|---:|---:|
| Turtel.X86 | 5,537 | 5,537 | 5,647 | 5,747 |
| SDX86.Core | 2,422 | 2,464 | 2,513 | 2,514 |
| SDX86.Boot | 162 | 162 | 162 | 162 |
| SDX86.Cli | 679 | 865 | 876 | 876 |
| Total | 8,800 | 9,028 | 9,198 | 9,299 |

These counts include tracked `src/**/*.cs` files in each Git archive. The four retained follow-on production commits add 101 lines net, mainly for successful write translations and their invalidation. The processor uses fixed read and write arrays and the existing translated instruction frame. The string changes use the established segment and data access methods and retain one element per boundary. [Write translation evidence](#write-translation-caching), [string operands](#direct-memory-access-for-string-operands), [REP continuation](#preserve-the-existing-rep-context-between-elements) and [instruction-page reuse](#reuse-across-instruction-starts).

### Final focused measurements

Both Release builds used normal host scheduling on each host. Each workload used four alternating pairs with 32 million warmup boundaries and 64 million measured boundaries per run. All eight runs of each workload had the same deterministic state digest. Times are medians.

Assemble the three ROMs and run both Release check binaries with `--benchmark-rom ROM 32000000 64000000`. In table order the ROM SHA-256 values are `a12ce01efc5be6b945fc56ed264aa8f784136ce50ca860664e2ea1ccd97f11ad`, `b60045a235b89fc31f058b8ff6549163bf8a9bc9701dcbec89c4c4fd391e4229` and `bdff1d17c020415b4a1c94ef8ca5a22ce7e9ad5dac5e87ee7486cdd388821143`. [Paged read-modify-write recipe](#write-translation-caching) and [REP ROM recipe](#direct-memory-access-for-string-operands).

| PAE workload | Windows previous → cumulative seconds | Windows elapsed change | WSL2 previous → cumulative seconds | WSL2 elapsed change |
|---|---:|---:|---:|---:|
| Read-modify-write | 2.008 → 1.707 | −15.0% | 2.116 → 1.760 | −16.9% |
| REP STOSB | 1.852 → 1.322 | −28.6% | 2.139 → 1.418 | −33.7% |
| REP STOSD | 1.860 → 1.354 | −27.2% | 2.134 → 1.404 | −34.2% |

The cumulative Windows rates were 37.5, 48.4 and 47.3 million boundaries per second in table order. WSL2 measured 36.4, 45.1 and 45.6 million boundaries per second. The REP measurements count element boundaries.

Windows timing transcript SHA-256 values in table order are `d03479c3f9b5a7286306f2ddbaba1c766fef5647bebef64965525f4ddad15911`, `d374a2027a5119e10ed83ad56db183e7543173b515c947ea132cbd7cab6707bf` and `a9dc885a8dbec313e51b76e9d628b61721d229d4eaa4f36db7e831255a257ea9`. The WSL2 values are `4c584e6a00958dc5cd82c6a547b026884754fca88884fc2e598470c2a85fb6b2`, `7ae1014f1ffdc78a702ae2e582c66a11d6783d5c130780700077117e68b8abac` and `b8676c1c22dde159f62e360290245bf07732e286c39be2e7fa71f4f8db676850`.

### Final fixed Debian startup measurements

Use `tools/measure-stock-boot.py` with the two Release CLIs, the same SD-BIOS, the default golden image, a new output directory and `--steps 6000000000`. Pass `--candidate-first` to reverse the order. The harness excludes image copying from elapsed time and compares the serial bytes.

The native Windows pair started with the previously qualified source. The fixed six-billion-boundary run from SD-BIOS through stock Debian startup measured 238.843 → 225.297 host seconds (−5.67%) or 25.12 → 26.63 million boundaries per host second. Both runs used a fresh copy of the default fixture and produced 14,860 identical serial bytes with SHA-256 `70c9be56734125c1e8da01440064b83b9a6c36e238146e3748442979a0d2a487`. The pair measures the same amount of startup work. Timing transcript SHA-256 `fa4e38c6c8591dd4e1a894a0490023dd0df28f4d33ac3615eaf6bdd134067489`.

The WSL2 pair started with the cumulative source. The same work measured 244.514 → 236.273 host seconds (−3.37%) or 24.54 → 25.39 million boundaries per host second. Both WSL2 runs produced all 14,860 serial bytes with the Windows digest. Timing transcript SHA-256 `9b45f1469b0fccb49607145a95227de8b5bea3335b195ceed558cd17bc1eebcc`. One pair per host establishes the observed direction for this checkpoint. Cold boot to login and guest application run time have separate measurements.

### Final complete-machine performance controls

The controls ran the existing fixed-workload ROMs through both Release CLIs in four alternating pairs per host with normal scheduling. Each run started a fresh process. All deterministic comparisons matched the workload, ROM digest, guest TSC and interrupt count. Times are medians.

| Workload | Windows previous → cumulative seconds | WSL2 previous → cumulative seconds |
|---|---:|---:|
| Integer | 1.707 → 1.716 | 1.796 → 1.804 |
| Unpaged memory | 1.296 → 1.440 | 1.392 → 1.394 |
| x87 FADD | 0.389 → 0.394 | 0.346 → 0.347 |
| Mixed x87 | 0.403 → 0.401 | 0.350 → 0.351 |
| Real-time masked PIT | 3.032 → 3.008 | 3.269 → 3.262 |
| Real-time serviced PIT | 3.003 → 3.014 | 3.269 → 3.247 |

The serviced PIT case delivered a median 2,986 → 2,997 IRQs on Windows and 3,252 → 3,228 on WSL2. Integer and memory used approximately one host core, with cumulative median final RSS of 25.4 MiB on Windows and 37.9 MiB on WSL2. The x87 controls used approximately 43 MiB and 56 MiB respectively.

Windows fresh-process memory took 11.2% longer and all four individual pairs slowed. The WSL2 difference was 0.2%. The earlier warmed Windows check at the same production source showed a small improvement. Windows elapsed time and child CPU time increased together in the fresh-process case. This is an open performance discrepancy. The follow-up compares two independently built copies of the cumulative source under default settings, measures each intervening production commit, separates tiering and PGO, controls process placement with the detected processor count retained, and captures JIT listings. [Earlier unpaged evidence](#unpaged-windows-and-stock-checkpoint).

The two archived Windows comparisons of the write-cache commit used the same unpaged ROM digest and the same 40,000,008 guest TSC ticks as this control. The first default-scheduling series had medians of 1.303 → 1.369 s. The separate later triplet series had medians of 1.313 → 1.318 s for the same source pair. In default Tier 1 listings for that pair, `Fetch` emitted 573 bytes and one bounds-failure site on both sides, `ReadLinearValue` emitted 688 → 670 bytes, and `WriteLinear` emitted 725 → 580 bytes. These code sizes describe the emitted routines. The old trials leave the cause of the final cold-process gap unresolved. Archived timing SHA-256 values `9067843d3371df1b2d3f7c7bd2c1d3bbf9ce74c724c0a70e26e469c5247ab710` and `c3fb0ad8f9f81376d21d914f62503d2dec6e743db60c4d30ec510ad6be321c85`.

The two cumulative Windows builds have matching method definitions and IL across 514 processor, 213 board, 131 CLI and 28 boot methods. The PE metadata comparison included method signatures, local signatures, stack metadata and exception regions. Both builds and the previous baseline used identical runtime configuration files, SHA-256 `c230a317a54dd960bcbeb5f347f52e18dc665a26f7efda2159fced9a5ac7e097`. The timing follow-up can compare the independently built cumulative artifacts with the same managed method bodies.

Timing transcript SHA-256 `c6f646d298b1101dcb85b5ec7ddc1c8e59550edf53dcac7233b8082ec3253b7d` on Windows and `fa1151c8d126925dac805f0994ec6464520323d56af56fcda9c645dcc0beb7cd` on WSL2. [Control workloads and reproduction](#matched-normal-scheduling-release-workloads).

### Windows unpaged memory follow-up

The native Windows recheck measured identical guest work and observations in all 63 runs. Six balanced fresh-process triplets gave median seconds of 1.323 for the previous source, 1.374 for the frozen build and 1.347 for the independently built frozen source. The respective elapsed ranges were 1.291–1.334, 1.307–1.497 and 1.285–1.493 s. Pre-run aggregate host utilization was at most 5.2%. This series reproduced a smaller gap than the initial 11.2%.

Five balanced rounds through the exact production commits measured 1.289 s at the previous source, 1.359 s after successful write translations, 1.378 s after direct string access, 1.398 s after instruction-frame reuse and 1.356 s at the frozen source. The gap first appeared at the write-cache change. With dynamic PGO disabled, the previous and frozen sources measured 2.260 and 2.326 s. Without tiering the pair measured 2.064 and 2.044 s. Pinning both builds to logical CPU 8 with the detected processor count retained gave 1.449 and 1.442 s. These settings changed absolute throughput and show that the gap depends on runtime or placement conditions.

The default Tier 1 listings repeat the same 573-byte `Fetch` size, inline counts and bounds-failure site. `ReadLinearValue` emitted 688 → 670 bytes and reduced stack reservation from 88 to 56 bytes. `WriteLinear` emitted 725 → 580 bytes, reserved 96 → 56 stack bytes and saved seven → six registers. The frozen unpaged path stores and reloads the physical address through the local shared with the paged lookup. The observed unpaged branch has no translation-array access or page-walk-result copy. The native code and timing establish a candidate cost without isolating a cycle-level cause. Timing SHA-256 `7ef083a3efb03dfa9815ec7877d7ed7b5709cad93c855867ca90a503e7de4c7b`. JIT SHA-256 `2a645f391c49908ed4297b2c8783a6878748dfa35414d79ae9f0c3f1373c8ca9` and `b25b00906f09f2c8d73be5b86a234274b2ba9a66e56ddcf4ef7413a29ea06aa0`.

An explicit unpaged return after the split-store check removed the address spill from the hot unpaged branch. The Tier 1 routine still reserved 56 stack bytes and saved six registers. It passed all 73 directed checks and matched deterministic observations. Six alternating triplets measured 1.290 s for the earlier baseline, 1.320 s for the frozen source and 1.393 s for the experiment. The warmed paged read-modify-write and REP STOSD medians stayed within 0.004 s of the frozen source. The fresh-process result rejected the experiment. Timing and native listing SHA-256 `73a9852e85a27aae7f271baab6a60881d7001872652ea57a5ccacc24b032ce58` and `42ef37e534eca96851d886107de79ef1a93bf19c6845d399bb644d1af82219f7`.

### Separate paged-store call experiment

A local candidate places the successful paged lookup, miss handling and physical write in one helper with `NoInlining`. The existing split-store check still runs first, and the unpaged branch calls the same physical store directly. Both hosts passed 73 directed tests and matched the ROM and deterministic state observations. The fixed Stage 1 Linux checkpoint matched the frozen build in both environments at 450 million boundaries.

| Host and series | Previous unpaged seconds | Frozen unpaged seconds | Candidate unpaged seconds | Frozen → candidate paged read-modify-write seconds | Frozen → candidate paged REP STOSD seconds |
|---|---:|---:|---:|---:|---:|
| Windows first | 1.291 | 1.417 | 1.307 | 1.687 → 1.708 | 1.349 → 1.395 |
| Windows repeat | 1.287 | 1.357 | 1.272 | 1.693 → 1.709 | 1.342 → 1.378 |
| WSL2 | 1.373 | 1.371 | 1.344 | 1.775 → 1.794 | 1.382 → 1.429 |

Times are medians of six alternating fresh-process triplets for unpaged memory and four alternating warmed pairs for each paged ROM. On Windows, Tier 1 `WriteLinear` emitted 527 bytes with the same 56 stack bytes and six saved registers as the frozen build. The emitted unpaged path used a register for the physical address and omitted the lookup local's initialization. The earlier in-method experiment removed the address spill while retaining that initialization. WSL2 emitted a 515-byte Tier 1 routine. The exact instruction-level cause of the throughput difference remains unproven. The observed improvement in unpaged memory comes with a cost in the warmed paged controls.

Timing SHA-256 values in table order are `0c2cc83fc7cbe19088fe7391534c2ed40a5e056218baf1b2a8e4fd5e013a09c7`, `a8db1d97dc1a4841a571fe252fdc124e06c7f547a315aacb8d85dfb94cdede3f` and `b6463b6d62ae370b1a1e028bb811c38fa08407fae9c4386db88e670597988a3e`. Native listings SHA-256 `a1bfa92523d70de85a51813b952be22abcd2a4cb003108eaab1e4a450612089b` on Windows and `0b88daa23738cb3f88e807deef330e05662b83df208c36cbfbf2e76cf64eff77` on WSL2.

The Windows six-billion-boundary stock Debian benchmark ran the candidate first. The frozen source took 244.062 seconds and the candidate took 219.015 seconds, a 10.3% reduction in that pair. Both copies produced 14,860 identical serial bytes. There was one pair in this order. WSL2 matched the frozen executable and independent QEMU snapshots for classic paging, PAE and paged task switching. The WSL2 stock pair uses the opposite order. Windows stock transcript SHA-256 `73ab0737073bf42b4c1e84e8d5845b8f3ec0eb3132dd1155d42de4c19420b3aa`. WSL2 QEMU transcript SHA-256 `ba1b23a9898a298c7307a727d58b5fcbf136344b192cebb99182fd82d810b214`.

The WSL2 six-billion-boundary pair ran the frozen source first and measured 237.582 → 233.768 seconds (−1.6%) with the same serial digest as the Windows pair. Its transcript SHA-256 is `d30c3fb4520a07b302a82abd2d657d80b0c0d2bbe5aa99697fbc96fb72153eda`. Both fixed boot pairs use fresh image copies and measure host monotonic elapsed time.

The separate paged call is retained because it removes the repeated Windows fresh-process memory regression and keeps the representative startup gain on both hosts. The warmed paged ROMs took about 1% more time for read-modify-write and 3% more for REP STOSD than the frozen source. Those ROMs remain materially faster than the earlier `3aaa058` baseline. The helper adds eleven tracked C# lines including the reason for the inlining decision. The final processor has 5,758 C# lines and total production source has 9,310. The exact final revision has its own cumulative qualification replay.
