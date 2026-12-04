# Machine clocks

Both boot paths support `deterministic` and `realtime`. The direct diagnostic CLI defaults to deterministic. The launchers create machines with `clock=realtime` in `machine.conf`, and later runs use the saved value. Pass `--clock` for a temporary override. [Machine configuration](MachineConfiguration.md)

| Clock | Unit and owner |
|---|---|
| Board tick | One tick at the 1,193,182 Hz PIT input rate. `AtMachine` advances the PIT, RTC oscillator conversion, UART and ATA against this time. |
| Guest TSC | Nominally 100 ticks per board tick. The processor holds the guest-visible value and permits ring 0 to write it. |
| Host Stopwatch tick | A unit of the host monotonic timer at `Stopwatch.Frequency`. The realtime runner scales elapsed host ticks to nominal TSC units, independently of writes to the guest TSC. |

```sh
./sd-x86 --config machines/lab/machine.conf --clock deterministic
```

## Deterministic

The RTC begins at the board's fixed epoch. Each interpreter boundary advances nominal TSC time by one tick, including individual REP elements. Every 100 TSC ticks advance the board by one tick. A halted processor advances directly to the next device event. The clock, interrupt boundary and device behavior replay with the same starting state and external input sequence. This mode preserves the historical initial qualification at `0e7f881491119327597437fbdb1398a6bccde809`.

## Real time

The CLI snapshots host UTC for the RTC and samples .NET `Stopwatch` for elapsed time. The board receives elapsed time converted to nominal 119,318,200 Hz TSC ticks by exact integer scaling rounded down. It derives its 1,193,182 Hz device ticks from that value. The RTC derives its 32,768 Hz phase from board time. UART shift timing, ATA deadlines and PIT edges use the same board time. A guest write to IA32_TSC changes subsequent processor timestamp reads. Board deadlines continue on elapsed time from launch.

The CLI updates time before accepting external input and attempting the next processor boundary. The CPU and device implementations are shared. The interpreter runs at available host speed. When the CPU halts, the host waits for an interrupt-capable device deadline, serial input or an Ethernet frame. Windows uses a high-resolution waitable timer and Linux x64 uses `ppoll` with an eventfd for cancellation. Other hosts and Windows versions without the timer flag use whole-millisecond waits. The host operating system can resume the process after the requested deadline. The next sample accounts for the full interval. For overdue periodic PIT transitions, the scheduler preserves the counter phase and delivers an edge to the PIC. The PIC retains one pending request per line.

Host scheduling, I/O or interpreter throughput can delay guest interrupt handling. The guest can observe a lower interrupt count than the number of elapsed timer periods. A reliable host elapsed clock therefore still allows Linux to report a clocksource watchdog warning, select a fallback clocksource, or experience late wakeups under load. Use deterministic mode for repeatable boundary-level traces. See the [engineering log](EngineeringLog.md) for the clocksource investigation and measurements.
