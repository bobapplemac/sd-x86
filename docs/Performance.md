# Performance investigation

| Version | Immutable Git revision |
|---|---|
| Initial Stage 1 and 2 qualification | `0e7f881491119327597437fbdb1398a6bccde809` |
| Completed timing and networking revision | `fd448618847a48855dc4ff9e80a0bd717b4b9383` |
| Final optimized production source | `53c5632200051368bf69aaf73f7d18bff627a8fe` |

The timing revision is the pre-optimization executable reference. Both revisions build independently in Release with .NET SDK 10.0.401 and runtime 10.0.12. The qualification workstation uses an AMD Ryzen 9 5950X, Windows x64 build 26200 and Ubuntu 24.04 x64 under WSL2 6.18.54.1. The system fixtures and prior boot times are recorded in the [engineering log](EngineeringLog.md).

## Build and measure

Extract each revision to its own directory with `git archive` and build the extracted solution. Use the same SDK, runtime and Release configuration for the candidate. The checkout used to assemble the original workload ROMs can be shared across the executables.

```sh
mkdir -p BASELINE_DIRECTORY
git archive --format=tar REVISION | tar -x -C BASELINE_DIRECTORY
dotnet build BASELINE_DIRECTORY/SDX86.slnx -c Release --artifacts-path BASELINE_ARTIFACTS

python3 tools/measure-clock-workload.py integer --cli BASELINE_CLI --host-process
python3 tools/measure-clock-workload.py integer --cli INITIAL_CLI --implicit-clock --host-process
```

Repeat for `x87`, `memory` and `rep`. Alternate the executable order in each pair. The reported series has one untimed trial and six retained trials per executable and workload, with fresh CLI processes and the default runtime JIT settings. The first trial warms host caches and the workload code in each timed guest continues through the usual tiered JIT. The host uses a monotonic timer between serial markers. Run one host series at a time since Windows and WSL2 share the workstation. Rapid processes can include runtime helper thread CPU time. RSS is the resident memory of the 2 MiB fixture process.

The exact guest loop counts distinguish retired instructions from interpreter boundaries. The integer loop retires 60,000,000 instructions. The x87 loop retires 1,500,000 instructions including 500,000 additions. The memory loop retires 40,000,000 instructions and performs 16,000,000 accesses. The REP loop retires 3,000 instructions including 500 REP instructions and processes 8,192,000 byte elements. Deterministic RDTSC reports 60,000,008, 1,500,011, 40,000,008 and 8,194,510 boundaries for the respective measured intervals, including the short setup and stop sequences. All runs agreed on these counts and checked the same result word and ROM digest.

## Paired deterministic baseline results

Rates are medians, in the indicated units per host second.

| Workload | Windows initial | Windows timing | WSL2 initial | WSL2 timing |
|---|---:|---:|---:|---:|
| Integer, M retired loop instructions | 27.993 | 26.595 | 26.069 | 25.631 |
| x87, M FADD operations | 1.208 | 1.224 | 1.368 | 1.372 |
| Memory, M 32-bit accesses | 9.371 | 9.202 | 9.079 | 9.051 |
| REP, M byte elements | 16.738 | 16.778 | 16.087 | 15.873 |

The timing build measured about 25–43 MiB median RSS on Windows and 38–56 MiB under WSL2. The active loop intervals used approximately one core. The Windows JSONL SHA-256 is `98808b5d72a279cdb7d4c6c49f42cd693dcf4bdb3aa7c21d314291441be20fd3`. The WSL2 SHA-256 is `318c43d6bf587203b0bc0dfb5447bcd29f9785ec4ecd919354dc4bdeb6cc5e9b`.

### Stock Debian application baseline

The pinned timing build cold-booted the same stock Debian disk in deterministic mode on both hosts. Windows reached the serial getty in 1,505.610 host seconds and WSL2 in 1,484.489 seconds. The host timed the console command from submission through completion, including the native guest GCC compile and execution of the resulting program. It took 64.610 s on Windows and 51.059 s on WSL2. Both replays then installed the original Debian `hello` package, passed ICMP and authenticated SSH in both directions over isolated TAP, and shut down. Host runs overlapped with work-package validation, so these are representative observations on the shared workstation. Serial SHA-256 `140c708ce922ab21337637fd142a4f541587f9998332be8ebd7fe31ad991642e` and `775ab6740ae1c72606f2ee97f5037c706e057597401c77907e806b023f2f4ff0`. [Replay commands](DebianFixture.md).

## Production source size

Counts include blank lines and comments in the tracked C# sources.

| Subsystem | Initial files / lines | Timing files / lines | Optimized files / lines |
|---|---:|---:|---:|
| Turtel.X86 | 45 / 5,537 | 45 / 5,537 | 45 / 5,547 |
| SDX86.Core | 10 / 2,422 | 10 / 2,464 | 10 / 2,481 |
| SDX86.Boot | 1 / 162 | 1 / 162 | 1 / 162 |
| SDX86.Cli | 6 / 679 | 8 / 865 | 8 / 876 |

The processor retains one interpreter and one x87 arithmetic implementation. The memory change adds one optional operation to the existing byte bus. The CLI reuses the channels and the existing clock and wait types. The firmware and bootloader sources match the timing revision. These counts describe the scope of the changes.

## Profiling

Microsoft-signed `dotnet-trace` and `dotnet-counters` 10.0.750501 were obtained from NuGet for local diagnostics. Package SHA-256 is `ef17f25724a55f9685bfaf8506a778ea87c2b62783eca2ca73263226128b0d4e` and `5b4e39b182b5d4e23ef4501101081b6adfa3ca8f9368cbf1c084b8eb7cba3090`. [Trace collection](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/dotnet-trace), [runtime counters](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/dotnet-counters).

```sh
dotnet-trace collect --process-id PID --profile dotnet-sampled-thread-time \
  --duration 00:00:25 --format Speedscope --output profile.nettrace
```

A 25-second Windows Stage 1 trace began 20 seconds into the unmodified deterministic guest boot. The serial path repeatedly appeared in `BoundedChannelReader<byte>.TryRead` and `Monitor.Enter_Slowpath`. The independent fixed integer trace also repeatedly sampled the monitor under the same CLI loop. EventPipe managed sampling favors safe points, so the share of samples in those frames gives a lead and does not measure the share of CPU time they consume. The bounded channel implementation acquires the monitor even when its queue is empty. Its dequeue is called on every eligible instruction boundary. Windows Speedscope SHA-256 `4f89f9e8e1c81de5589263071e6acb0c94b94245225af8698c75f50f21e298b8` for Stage 1 and `9c3a150a63fcf524333aea3a473ed65b86438dcc7bb3a2304d5f869d76be9f7d` for the integer ROM. [Bounded channel implementation](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Threading.Channels/src/System/Threading/Channels/BoundedChannel.cs), [managed sampling limitations](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/debug-highcpu).

The cross-host `dotnet-counters collect --counters System.Runtime --refresh-interval 1` runs captured nine complete intervals each after the fixed loops were active. The integer workload allocated about 28 KB/s on Windows and 35 KB/s on WSL2 with zero observed collections. The x87 workload allocated roughly 467 MB/s and 450 MB/s, with 28.0 and 26.9 generation-zero collections/s respectively. The longer profiling ROM increases the loop counts to 100 million integer iterations and 20 million FADDs. It uses the same loop bodies as the counted benchmarks. The WSL2 kernel sampling attempt reported permission denied. The current profiles combine EventPipe, runtime counters and controlled workload measurements.

The fixed integer and RAM kernels exercise common decode, operand, register and flag work. The counting build gave separate physical-bus and page-walk work counts during Linux execution. Managed sampling did not reliably apportion time among individual short decoder, segmentation and flag methods. Exception and restart paths are covered by the independent state comparisons. The masked and unmasked PIT loops expose the cost of active IRQ service, and the halted 1 kHz loop measures guest delivery and host-wait CPU use separately. Stage 1 and Stage 2 wall times include the processor, motherboard and asynchronous host I/O together.

## Differential checks

`tests/compare-real-mode.py --all --checks CANDIDATE_CHECKS --baseline-checks TIMING_CHECKS` runs the pinned executable on the same ROM image and compares its raw managed snapshot before any independent QEMU reconciliation. The check includes clock, IRQ, serial, Ethernet, restart and fault observations where the individual ROM reports them. The independent reference checks remain in the same run.

The two historical executables agreed on all 44 ROM snapshots and the applicable fixture variants. The same run passed the independent QEMU comparisons.

`tests/compare-linux-boundaries.py` compares the same pinned Linux boot inputs using the existing managed probe at each requested boundary. It checks the reported processor state, board time, TSC and serial bytes. The historical executables agreed at 1,000, 1,000,000, 40,000,000 and 100,000,000 boundaries.

## Reuse the serial input readiness task

The CLI now keeps a single readiness task for its bounded serial queue and checks that task at each boundary. It rearms the task after each input byte and uses the same task when the processor waits for a timer or Ethernet. The producer still uses the 4,096-byte bounded queue and the CLI delivers one byte to an available UART at the normal CPU boundary. Cancellation of a timer race leaves the serial readiness task available to the next boundary.

| Workload | Windows timing → candidate | WSL2 timing → candidate |
|---|---:|---:|
| Integer, M retired loop instructions/s | 27.349 → 34.234 | 25.624 → 32.884 |
| x87, M FADD/s | 1.252 → 1.264 | 1.370 → 1.379 |
| Memory, M 32-bit accesses/s | 9.308 → 11.855 | 9.039 → 11.274 |
| REP, M elements/s | 16.977 → 18.933 | 16.142 → 18.590 |

Six alternating retained pairs on each host produced identical deterministic result and boundary counts. The x87 ranges overlapped. The integer, memory and REP ranges were separate on both hosts. The Windows interval used about 101–117% of one core and ended at 25–43 MiB RSS. WSL2 observed 103–118% and 38–56 MiB. Raw numbered trials including the warm-up have SHA-256 `837d4823324064102ef2908a999ea3bffb2e9d3e4d2e733a4734553d842e9548` on Windows and `a6cb34b7c8b9535b0c8edc6d1e1b7a85bf7bc3f6cae8b6d5959f9584b5388f27` on WSL2.

Three alternating cold Stage 1 pairs gave Windows timing/candidate medians of 91.703/85.063 s and WSL2 medians of 95.219/89.025 s. The three Windows timing runs took 84.547, 94.531 and 91.703 s. The candidate took 86.265, 84.000 and 85.063 s. The WSL2 timing runs took 95.219, 95.632 and 94.318 s. Its candidate took 89.025, 87.613 and 89.894 s. Host series overlapped. Every boot passed all guest checks. Differences in the interactive transcripts began at the uptime query and included IRQ counts, which also varied between repeated runs of the same executable because host input arrives asynchronously. Fixed-boundary comparisons agreed.

Both real-time Stage 1 replays passed the guest diagnostics. The two-second request took 2.016 host seconds on Windows and 2.020 on WSL2. Windows selected PIT at observation and WSL2 selected TSC. Both release builds also passed the active serial echo and redirected EOF tests in each mode. Assemble `tests/fixtures/real-mode-uart-interrupt.asm` with `-DHOST_INPUT`, then run `tests/check-serial-wakeup.py --rom ROM --baseline-cli TIMING_CLI --cli CANDIDATE_CLI`. The ready marker leaves COM1 after HLT and the host then sends the same byte. Both deterministic executables reported TSC 10,412 after IRQ4 on both hosts. The real-time case returned the same byte and exited after EOF. The fixture SHA-256 is `0b679622455a3a335159f9fc73883990afeac069d360c6efd125e3a6c4ec45c0`.

The production change is confined to the CLI entry point, which went from 295 to 302 lines. The serial path uses the existing channel and its readiness task, with no additional queue or transport thread.

## Avoid constructing x87 rounding bounds on the normal path

A normalized positive significand is quantized at the selected x87 precision. A carry is the only way its rounded integer can acquire an additional bit. Checking its bit length tests the same carry boundary. For subnormal packing, reaching the first normal value is equivalent to reaching the selected bit length. The saturation bound is constructed when overflow produces a finite result. The quantizer and all rounding controls use the existing exact arithmetic.

| Workload | Windows previous → bounds | WSL2 previous → bounds |
|---|---:|---:|
| FADD, M operations/s | 1.240 → 1.283 | 1.384 → 1.440 |
| Mixed FDIV/FMUL, M operations/s | 1.216 → 1.258 | 1.356 → 1.408 |

The `x87-mixed` ROM divides and multiplies by three 250,000 times each. It verifies the result integer and agrees on 1,000,012 deterministic boundaries. Both arithmetic workloads used six rotating retained trials per executable after an initial trial. The Windows and WSL2 three-way records have SHA-256 `57aeae527f153607070d0192195a4c843baab6ddaacbc7b9b2a6dbb84b36bf33` and `d5f602e1d632ba11e9c49543604d5d9ab4024cb695864516fcf7afcf891d9829`.

The first experiment combined the bound change with a special case for a ratio denominator of one. Windows FADD improved from 1.227 to 1.303 M/s. WSL2 FADD fell from 1.382 to 1.160 M/s, with separated ranges. Runtime counters showed that the combined change allocated less on both hosts. The isolated ratio special case was faster than the prior executable in the separate test, with FADD medians of 1.260 and 1.412 M/s. The bound change gave the best isolated medians for both workloads on both hosts. The combined result and the smaller ratio result led to retaining only the bound change. The cause of the host-specific interaction remains uncertain. Combined experiment SHA-256 `db05c425067179855fc26e18da2fe81c942cced3328c5b0c14d4b6abbe1c054e` for Windows and `3c99e8bd2a2a3de8b915f447e61feec56acf7912249567de963ae9631b9026c5` for WSL2.

A WSL2 repeat reproduced the combined regression with default runtime settings at 1.386 → 1.155 M FADD/s. Running the same executables with `DOTNET_TieredCompilation=0` gave 1.767 → 2.287 M FADD/s. This establishes sensitivity to the runtime configuration. Release qualification and retained measurements use the defaults. Repeat SHA-256 `6f89149a079202e35271238511333d6bef0060efb81b4fd6dcd12597bd606d60`.

A diagnostic process ran the fixed 500,000-FADD ROM twice through the public deterministic board API. It sampled `GC.GetAllocatedBytesForCurrentThread` between serial markers on the second run. The previous and retained math paths allocated 288.016 and 216.016 bytes per FADD on both hosts. Windows runtime counters in the long FADD workload fell from 448 to 314 MB/s and from 26.8 to 18.8 generation-zero collections/s. The WSL2 rate series included intervals after the guest finished the arithmetic loop. The fixed-work allocation counts give both hosts the same comparison.

The selected build passed 65 directed groups, 3,840 SoftFloat cases, 2,560 MPFR cases and 20 host x87 constant checks on both hosts. WSL2 matched the pinned timing executable and independent QEMU on all 44 ROMs and their applicable variants. The Windows and WSL2 check transcript SHA-256 values are `3fa46243616539bc35ab43b9f5ec63ed47dd901ca1520695cb9ed5efafd9c22a` and `6d26edfb0539d378140c1fda73739e2e9fccffe95d24a6c4ef8aa19668d8d938`. Both cold Stage 1 executable pairs passed the full guest checks. Windows took 124.781 and 125.844 s and WSL2 took 91.866 and 91.468 s, with the prior executable listed first. There is no clear boot-time effect in these pairs. The x87 arithmetic source went from 225 to 224 lines.

## Read aligned dwords and qwords from RAM

A separate counting build of the timing revision ran the existing deterministic Linux entry probe. After 100 million boundaries it had made 381.9 million physical byte reads and 19.4 million aligned four-byte reads, with paging disabled. At 900 million boundaries it had made 10.51 billion byte reads, 1.666 billion page walks and 1.958 billion aligned four-byte reads. An additional direct diagnostic using the stock Debian bzImage and initrd reached 1.85 billion boundaries in its unpaged decompressor and had read 344.1 million aligned four-byte values. These are work counts recorded by diagnostics. The timing comparisons use ordinary Release binaries. Stage 1 counter transcript SHA-256 `6a6e18244374157131768e8273acd8d9afa32c9817aa6702d9610053e1cd1421`.

The physical bus offers an optional aligned read for ordinary memory. Declining the operation leaves the bus untouched. Byte-only bus implementations keep the existing ordered byte reads. The board can load aligned four- and eight-byte values from installed RAM with managed little-endian primitives. RAM endpoints and the A20 boundary align to both widths. The processor keeps the existing translation, permission checks, accessed and dirty bits, and byte fallback for other physical addresses. The same read serves aligned classic and PAE page entries and aligned data.

| Workload | Windows previous → wide | WSL2 previous → wide |
|---|---:|---:|
| Integer, M retired loop instructions/s | 33.530 → 33.443 | 31.591 → 31.450 |
| Memory, M 32-bit accesses/s | 11.558 → 11.624 | 10.788 → 10.946 |
| REP, M elements/s | 18.442 → 18.586 | 17.960 → 17.583 |
| x87, M FADD/s | 1.288 → 1.294 | 1.442 → 1.440 |

The small real-mode ranges overlap. WSL2's REP median was about 2% lower in this series. The complete deterministic Stage 1 boot reached the shell in 121.157 → 113.562 s on Windows and 94.489 → 79.796 s on WSL2, and both executables passed the full guest checks. The paired host series ran while the stock Debian baseline runs were also active. The Windows and WSL2 fixed-work records have SHA-256 `cc0508a3653bbb9fdb118bf83a582899d83542fe633158408e5b476769731afa` and `63c6d2d338ab565af264f94a3693e8aff2509c1b034fadca6dfc699f47a3a8e4`.

The board test exercises both widths, the last conventional RAM dword, an A20 alias, and the fallback for unaligned, firmware and unmapped addresses. Both hosts passed 66 directed groups and 7,296 native scalar cases. WSL2 also passed the independent x87 checks and the 44 QEMU and timing executable ROM comparisons. The pinned Linux boot state and serial output matched at 40, 100, 450 and 900 million boundaries. Transcript SHA-256 `e3da81ddda2f13c64ee12924d13a2e6af9075cd330bb19458ad08dc74cf6f5c3`. The processor gained 11 physical lines and the motherboard gained 17.

## Reuse the host Ethernet receive readiness task

The Windows integer profile with an idle localhost peer repeatedly sampled the bounded Ethernet channel's monitor. Its Speedscope SHA-256 is `187746358da729112e4865b38f0cb8528ceefc08fbba8cbcf4dce0c07236313a`. The single guest-side reader now checks a readiness task before attempting a dequeue. It takes at most one frame per boundary and rearms the task after delivery. The same pending task participates in serial and deadline waits. The channel still has 64 slots and the same drop and error handling.

| Workload with idle Ethernet | Windows previous → candidate | WSL2 previous → candidate |
|---|---:|---:|
| Integer, M retired loop instructions/s | 26.575 → 33.242 | 23.567 → 30.052 |
| Memory, M 32-bit accesses/s | 9.517 → 11.762 | 8.465 → 10.381 |
| REP, M elements/s | 16.493 → 18.937 | 14.062 → 15.928 |
| x87, M FADD/s | 1.045 → 1.053 | 1.024 → 1.051 |

Six alternating retained pairs used `tools/measure-clock-workload.py --loopback --host-process`. The peer socket listened on IPv4 localhost and sent no frames. The deterministic result and boundary counts agreed in all pairs. Median CPU use was approximately 101–113% of one core and end RSS 27.5–45 MiB on Windows. WSL2 observed 101–112% and 40–58 MiB. Raw JSONL SHA-256 `6b3b0564da865812aa264b54b75c83b607b1908c8ad4dd8f56bbc13aae6f0a6f` and `967ce9e453122652714bf139d5eed405724acb399a9cf62dac62afa00eee2090`.

With an idle localhost peer, the cold deterministic Stage 1 pairs reached the serial prompt in 87.687 → 82.203 s on Windows and 93.086 → 79.493 s on WSL2. The host series overlapped and ran in opposite build order. All four passed the full guest checks. In both clock modes, both hosts passed production loopback frame tests against an independent UDP socket and private TAP tests against their native network stack or raw packet peer. Windows verified release and reopen of the dedicated TAP adapter. The halted UART fixture woke with the correct input through the same wait while Ethernet was idle. Its deterministic TSC remained 10,412. Host regression transcript SHA-256 `a43e602dfdd99abfa324366279dbd95a5d8bdb5369050ea7cd879f6e0310e5f2` and `5627346120f647c1c7e9595567eab7a8dab44b86ff84ea7c7acea1ad373c3b9f`. The two CLI files together lost eight physical lines.

## RTC oscillator conversion experiment

An active Windows real-time integer profile after the channel changes still sampled predominantly at runtime poll points, with too few device frames to estimate RTC or clock cost. Speedscope SHA-256 `ab5bed8f8d9a29c2df7d578f7c9ef9791b29ec8fb4801048f5660f18e989aed9`. The RTC computes the previous oscillator time from the same absolute board tick it converted on the previous advancement. An isolated experiment retained that conversion and skipped calendar and IRQ work between oscillator ticks. The absolute phase still advanced during oscillator disable.

In six alternating retained real-time pairs, integer throughput changed from 18.729 to 18.768 M retired instructions/s on Windows and 17.020 to 16.795 M/s on WSL2. Memory changed from 6.826 to 6.810 and 6.308 to 6.239 M accesses/s. The ranges overlap. The 1 kHz halted IRQ test passed all trials on both hosts. Its host elapsed medians changed from 1.01157 to 1.00912 s and 1.00310 to 1.00207 s. The change introduced derived RTC state without a measurable advantage, so it was reverted. Windows and WSL2 JSONL SHA-256 `01535197c60c79f4e4c2c23974311e4ee33d878e386d866eb95163560058c4f0` and `af0022176c8da764d343da1b7292ea9b8d91a86cbe3087f394dd45db1913351c`.

## Use a single-word product for exact host-clock conversion

The CLI converts elapsed Stopwatch ticks to nominal TSC ticks at each real-time execution boundary. Reducing the ratio once preserves its exact floor and extends the range over which the product fits in 64 bits. For greater elapsed values the same reduced ratio uses the existing wide arithmetic. The fast path covers about 8.6 hours at 1 GHz under WSL2 and 35.8 days at 10 MHz on Windows. The monotonic origin, per-boundary sampling, deadline rounding and guest-writable counter semantics are the same.

| Real-time workload | Windows previous → candidate | WSL2 previous → candidate |
|---|---:|---:|
| Integer, M retired loop instructions/s | 18.598 → 19.171 | 17.113 → 18.118 |
| Memory, M 32-bit accesses/s | 6.857 → 7.063 | 6.279 → 6.623 |
| Active PIT IRQs, M retired loop instructions/s | 17.634 → 18.155 | 16.612 → 17.605 |

The six retained alternating trials showed disjoint integer and memory ranges on each host. The IRQ workload ranges overlap. CPU use and RSS remained within roughly 102% of one core and 27 MiB on Windows, and 102% and 41 MiB on WSL2. SHA-256 `e0ea86fad8778ee5cb6af93300d4233c62cf96903a199fc30403e761d258272d` and `6301255ed59468c8d47969bc1cee49124487472a92f37e34bcd754ed58965683`.

`dotnet SDX86.Checks.dll --realtime-scale SDX86.Cli.dll` compared the conversion to the unreduced exact ratio using BigInteger. Both hosts passed at zero, around one second, on each side of the single-word product limit and at the largest signed and unsigned tick values. The code uses the same elapsed-time conversion for active execution and idle deadline checks.

One real-time Stage 1 pair per host compared the prior Release executable and the final source. Windows reached the prompt in 317.234 → 223.469 host seconds and measured the two-second guest sleep as 2.016 host seconds in both runs. WSL2 reached the prompt in 167.904 → 174.022 seconds, with host sleep durations 2.006 → 2.014 seconds. All guest checks passed. The Windows guest selected PIT in both runs, while WSL2 reported PIT in the prior run and TSC in the optimized run. These cold boots overlapped with other qualification and used opposite build order across hosts. They demonstrate full guest behavior and give no reliable estimate of the isolated conversion's boot-time effect.

## Paired final fixed-workload results

These are direct comparisons of the pinned timing revision with optimized production revision `53c5632200051368bf69aaf73f7d18bff627a8fe`. Each row uses six retained alternating pairs after one initial trial. The Windows and WSL2 series ran consecutively on the same workstation while qualification boots were active. Rates are millions per host monotonic second.

| Workload and unit | Windows timing → optimized | WSL2 timing → optimized |
|---|---:|---:|
| Deterministic integer, retired loop instructions | 25.883 → 32.843 | 23.631 → 30.449 |
| Deterministic memory, 32-bit accesses | 8.669 → 11.542 | 8.421 → 10.539 |
| Deterministic REP, byte elements | 16.056 → 18.014 | 15.236 → 17.590 |
| Deterministic x87, FADD operations | 1.191 → 1.253 | 1.335 → 1.417 |
| Deterministic mixed x87, FDIV and FMUL operations | 1.179 → 1.251 | 1.340 → 1.397 |
| Deterministic integer with idle Ethernet, retired loop instructions | 21.559 → 31.550 | 18.178 → 28.523 |
| Real-time integer, retired loop instructions | 15.150 → 17.507 | 14.287 → 17.149 |
| Real-time 1 kHz PIT masked, retired loop instructions | 13.879 → 16.968 | 14.040 → 16.518 |
| Real-time 1 kHz PIT serviced, retired loop instructions | 13.425 → 17.236 | 13.983 → 16.311 |

All deterministic pairs agree on each ROM digest, result and exact boundary count. The optimized memory kernel measured 28.855 and 26.349 million interpreter boundaries/s on Windows and WSL2. The REP kernel measured 18.019 and 17.596 million boundaries/s, with about 6,600 and 6,440 retired loop instructions/s. Realtime RDTSC reports elapsed nominal host time and cannot count interpreter boundaries.

The optimized masked runs delivered no IRQ0s. The unmasked medians delivered 3,460.5 and 3,674 IRQ0s in Windows and WSL2 while completing the same fixed number of loop instructions. The two real-time ranges overlap within each host, so this pair of kernels does not reliably isolate the per-IRQ cost. The separate halted tests measure delivery and host wait CPU use. Median fixed-workload CPU use ranged from 100.6 to 121.6% of one core on Windows and 100.5 to 117.4% on WSL2. End RSS ranged from 25.1 to 42.8 MiB and 37.9 to 55.7 MiB. Raw paired series SHA-256 `c21fa67eaa413296834c2a5a7bf6976f33d6821e17c421676f8d1c88ca563a20` and `feff3b925c2c0f9ce1c2deca7ffe8bbcedf927b01aa12822deb0e74a3fa03434`. [Clock and IRQ qualification](EngineeringLog.md).

## Complete-machine comparison

Each host ran three alternating deterministic direct-boot pairs with the same Linux 6.1.175 kernel, BusyBox 1.36.1 validation archive and guest checks. Windows timing builds took 147.188, 142.563 and 124.703 s to the prompt. Optimized builds took 109.547, 120.313 and 96.296 s. WSL2 timing builds took 103.100, 100.881 and 104.396 s. Optimized builds took 81.984, 81.301 and 82.020 s. All passed the serial, IRQ, process, privilege and arithmetic checks.

| Deterministic workload, host seconds | Windows timing → optimized | WSL2 timing → optimized |
|---|---:|---:|
| Direct Linux and BusyBox cold boot, median of three | 142.563 → 109.547 | 103.100 → 81.984 |
| Stock Debian cold boot to serial getty | 1,505.610 → 1,193.047 | 1,484.489 → 823.701 |
| Stock Debian guest C compile and run | 64.610 → 38.156 | 51.059 → 25.328 |

The stock Debian rows are single fresh runs per executable and host. They use the same verified disk, ordinary SD-BIOS and GRUB boot, RAM configuration, versioned console harness and isolated native TAP. The C measurement includes serial submission, compilation and execution. The cold system runs shared the physical workstation with other qualification, and the Debian timings describe these replays. The optimized guests also installed the original `hello` package, exchanged ICMP and authenticated SSH in both directions, and halted normally. [Debian reproduction](DebianFixture.md).

## Single-byte data read experiment

An isolated build returned one physical byte immediately after translating a one-byte linear data access. That operand cannot span a page, so the experiment skipped the split-access setup. Other widths continued through the existing path. Six retained alternating pairs agreed on the exact deterministic result and boundary counts. Windows REP throughput changed from 18.693 to 19.347 M elements/s and WSL2 from 17.764 to 18.582 M/s. Integer and dword memory differences were under 1% on each host with overlapping ranges. Windows and WSL2 JSONL SHA-256 `5d12efda4ba79b423e961a388a5c0f30984da323782c4c7bc574c10507a72aff` and `5a0d72c0d9d4cd7804309e856eb82d33aec70a5fd0670517100d7fb4f2d735e1`.

Two alternating deterministic Stage 1 pairs gave production/candidate medians of 118.000/117.977 s on Windows and 78.069/78.394 s on WSL2. All eight boots passed the full guest checks. The shortcut improved the byte-heavy REP kernel and had no clear effect on complete-machine execution. Production retains the common read path.

## Remaining investigations

Paging traffic is still substantial after the aligned RAM improvement. A translation cache would require a contract and independent tests for CR0, CR3, CR4, INVLPG, privilege, page aliases, page-table modifications and accessed and dirty bits before it could be evaluated. Repeated instruction fetches also cross segment and page limits and may hit a byte-only physical bus. A useful next measurement is the distribution of same-page multi-byte fetches and the time attributable to those translations in a native CPU profile. The current implementation retains the existing ordered fetch path.

The independent allocation counts and the JIT experiment support further focused x87 profiling if it can identify an exact-arithmetic improvement that survives both host runtimes. Retain the default runtime settings in qualification. The existing counted workloads give repeatable within-project comparisons. A comparison with historical processors still needs matched benchmark versions, compilers and methodology.
