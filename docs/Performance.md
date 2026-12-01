# Performance investigation

| Baseline | Immutable Git revision |
|---|---|
| Initial Stage 1 and 2 qualification | `0e7f881491119327597437fbdb1398a6bccde809` |
| Completed timing and networking revision | `fd448618847a48855dc4ff9e80a0bd717b4b9383` |

The timing revision is the pre-optimization executable reference. Both revisions build independently in Release with .NET SDK 10.0.401 and runtime 10.0.12. The qualification workstation uses an AMD Ryzen 9 5950X, Windows x64 build 26200 and Ubuntu 24.04 x64 under WSL2 6.18.54.1. The system fixtures and prior boot times are recorded in the [engineering log](EngineeringLog.md).

## Build and measure

Extract each revision to its own directory with `git archive` and build the extracted solution. Use the same SDK, runtime and Release configuration for the candidate. The checkout used to assemble the original workload ROMs can be shared across the executables.

```sh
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

## Source size before production optimization

Counts include blank lines and comments in the tracked C# sources.

| Subsystem | Initial files / lines | Timing files / lines |
|---|---:|---:|
| Turtel.X86 | 45 / 5,537 | 45 / 5,537 |
| SDX86.Core | 10 / 2,422 | 10 / 2,464 |
| SDX86.Boot | 1 / 162 | 1 / 162 |
| SDX86.Cli | 6 / 679 | 8 / 865 |

## Profiling

Microsoft-signed `dotnet-trace` and `dotnet-counters` 10.0.750501 were obtained from NuGet for local diagnostics. Package SHA-256 is `ef17f25724a55f9685bfaf8506a778ea87c2b62783eca2ca73263226128b0d4e` and `5b4e39b182b5d4e23ef4501101081b6adfa3ca8f9368cbf1c084b8eb7cba3090`. [Trace collection](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/dotnet-trace), [runtime counters](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/dotnet-counters).

```sh
dotnet-trace collect --process-id PID --profile dotnet-sampled-thread-time \
  --duration 00:00:25 --format Speedscope --output profile.nettrace
```

A 25-second Windows Stage 1 trace began 20 seconds into the unmodified deterministic guest boot. The serial path repeatedly appeared in `BoundedChannelReader<byte>.TryRead` and `Monitor.Enter_Slowpath`. The independent fixed integer trace also repeatedly sampled the monitor under the same CLI loop. EventPipe managed sampling favors safe points, so the share of samples in those frames gives a lead and does not measure the share of CPU time they consume. The bounded channel implementation acquires the monitor even when its queue is empty. Its dequeue is called on every eligible instruction boundary. Windows Speedscope SHA-256 `4f89f9e8e1c81de5589263071e6acb0c94b94245225af8698c75f50f21e298b8` for Stage 1 and `9c3a150a63fcf524333aea3a473ed65b86438dcc7bb3a2304d5f869d76be9f7d` for the integer ROM. [Bounded channel implementation](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Threading.Channels/src/System/Threading/Channels/BoundedChannel.cs), [managed sampling limitations](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/debug-highcpu).

## Differential checks

`tests/compare-real-mode.py --all --checks CANDIDATE_CHECKS --baseline-checks TIMING_CHECKS` runs the pinned executable on the same ROM image and compares its raw managed snapshot before any independent QEMU reconciliation. The check includes clock, IRQ, serial, Ethernet, restart and fault observations where the individual ROM reports them. The independent reference checks remain in the same run.

The two historical executables agreed on all 44 ROM snapshots and the applicable fixture variants. The same run passed the independent QEMU comparisons.
