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
