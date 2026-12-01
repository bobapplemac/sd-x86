"""Time a fixed guest workload between independent serial markers."""

import argparse
from contextlib import ExitStack
import datetime
import hashlib
import json
from pathlib import Path
import queue
import socket
import struct
import subprocess
import tempfile
import threading
import time


TSC_RATE = 119_318_200
IDLE_PERIODS = {"idle": 59_659 * 100, "fast-idle": 1_193 * 100}
CHECK_WORDS = {"integer": 36_000_000, "masked": 36_000_000, "interrupt": 36_000_000,
               "x87": 500_000, "x87-mixed": 1,
               "memory": 16_000_001, "rep": 0x444C, "idle": 0, "fast-idle": 0}
WORK_COUNTS = {"integer": 60_000_000, "masked": 60_000_000, "interrupt": 60_000_000,
               "x87": 500_000, "x87-mixed": 500_000,
               "memory": 16_000_000, "rep": 8_192_000, "idle": 20, "fast-idle": 1_000}
WORK_UNITS = {"integer": "loop instructions", "masked": "loop instructions",
              "interrupt": "loop instructions", "x87": "FADD operations", "x87-mixed": "FDIV and FMUL operations",
              "memory": "32-bit memory accesses", "rep": "REP byte elements",
              "idle": "PIT IRQs", "fast-idle": "PIT IRQs"}
LOOP_INSTRUCTIONS = {"integer": 60_000_000, "masked": 60_000_000, "interrupt": 60_000_000,
                     "x87": 1_500_000, "x87-mixed": 1_000_000, "memory": 40_000_000, "rep": 3_000}


def read_console(guest, chunks):
    while chunk := guest.stdout.read1(256):
        chunks.put(chunk)
    chunks.put(None)


def read_until(chunks, pending, length, timeout):
    deadline = time.monotonic() + timeout
    while len(pending) < length:
        try:
            chunk = chunks.get(timeout=max(0, deadline - time.monotonic()))
        except queue.Empty:
            raise RuntimeError("Timed out waiting for the workload serial report") from None
        if chunk is None:
            raise RuntimeError("The guest exited before reporting the workload result")
        pending.extend(chunk)
    result = bytes(pending[:length])
    del pending[:length]
    return result


def process_sample(process):
    cpu = process.cpu_times()
    return cpu.user + cpu.system, process.memory_info().rss


def bcd_seconds(value):
    return 10 * (value >> 4) + (value & 15)


def run(args, rom):
    idle_period = IDLE_PERIODS.get(args.workload)
    command = [args.dotnet, args.cli, "--bios", rom, "--memory", "2M"]
    if not args.implicit_clock:
        command.extend(["--clock", args.clock])
    with ExitStack() as resources:
        if args.loopback:
            peer = resources.enter_context(socket.socket(socket.AF_INET, socket.SOCK_DGRAM))
            peer.bind(("127.0.0.1", 0))
            with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as reservation:
                reservation.bind(("127.0.0.1", 0))
                guest_port = reservation.getsockname()[1]
            command.extend(["--network", f"loopback:{guest_port}:{peer.getsockname()[1]}"])
        guest = resources.enter_context(subprocess.Popen(command, stdin=subprocess.PIPE, stdout=subprocess.PIPE))
        process = None
        if args.host_process or args.pause_host_ms:
            import psutil
            process = psutil.Process(guest.pid)
        chunks = queue.Queue()
        pending = bytearray()
        reader = threading.Thread(target=read_console, args=(guest, chunks), daemon=True)
        reader.start()
        try:
            if read_until(chunks, pending, 1, args.timeout) != b"R":
                raise RuntimeError("Expected the serial ready marker")
            start = time.perf_counter_ns()
            utc = datetime.datetime.now(datetime.timezone.utc)
            start_process = process_sample(process) if process is not None else None
            if idle_period is not None:
                if read_until(chunks, pending, 1, args.timeout) != b"S":
                    raise RuntimeError("Expected the timer-armed marker")
                if args.pause_host_ms:
                    process.suspend()
                    try:
                        time.sleep(args.pause_host_ms / 1000)
                    finally:
                        process.resume()
            if read_until(chunks, pending, 1, args.timeout) != b"T":
                raise RuntimeError("Expected the serial completion marker")
            wall = (time.perf_counter_ns() - start) / 1_000_000_000
            end_process = process_sample(process) if process is not None else None
            ticks, irqs, rtc_start, rtc_end, check = struct.unpack(
                "<QIBBI", read_until(chunks, pending, 18, args.timeout))
        finally:
            if guest.poll() is None:
                guest.kill()
            reader.join(5)

    if check != CHECK_WORDS[args.workload]:
        raise RuntimeError(f"Unexpected guest arithmetic or memory result {check:#x}")
    if idle_period is not None and irqs != WORK_COUNTS[args.workload]:
        raise RuntimeError(f"Expected {WORK_COUNTS[args.workload]} PIT wakeups, observed {irqs}")
    if args.workload == "interrupt" and irqs == 0:
        raise RuntimeError("The interrupt workload did not service IRQ0")
    if args.workload == "masked" and irqs:
        raise RuntimeError("The masked workload unexpectedly serviced IRQ0")
    if idle_period is not None and args.clock == "realtime":
        guest_seconds = ticks / TSC_RATE
        if abs(guest_seconds - wall) > max(0.10, 0.05 * wall):
            raise RuntimeError(f"TSC elapsed {guest_seconds:.3f} s differs from host elapsed {wall:.3f} s")
        rtc_delta = (bcd_seconds(rtc_end) - bcd_seconds(rtc_start)) % 60
        if guest_seconds < 59 and abs(rtc_delta - guest_seconds) > 1.05:
            raise RuntimeError("RTC elapsed seconds disagree with the shared clock")
        if (bcd_seconds(rtc_start) - utc.second) % 60 not in (0, 1, 59):
            raise RuntimeError("RTC start does not agree with host UTC")
        missed = max(0, ticks // idle_period - irqs)
        if missed < max(0, args.pause_host_ms // 50 - 1):
            raise RuntimeError("The PIT appeared to replay interrupts during the host pause")

    results = {
        "workload": args.workload, "clock": args.clock, "host_wall_seconds": wall,
        "guest_tsc_ticks": ticks, "nominal_tsc_seconds": ticks / TSC_RATE, "irq0_deliveries": irqs,
        "work": WORK_COUNTS[args.workload], "work_unit": WORK_UNITS[args.workload],
        "work_per_host_second": WORK_COUNTS[args.workload] / wall,
        "rtc_start_seconds_bcd": f"{rtc_start:02x}", "rtc_end_seconds_bcd": f"{rtc_end:02x}",
        "host_start_utc": utc.isoformat(), "rom_sha256": hashlib.sha256(rom.read_bytes()).hexdigest(),
        "requested_host_pause_ms": args.pause_host_ms,
        "idle_loopback": args.loopback,
    }
    if args.clock == "deterministic" and idle_period is None:
        results["interpreter_boundaries_per_host_second"] = ticks / wall
    if args.workload in LOOP_INSTRUCTIONS:
        instructions = LOOP_INSTRUCTIONS[args.workload]
        results["loop_instructions_retired"] = instructions
        results["loop_instructions_per_host_second"] = instructions / wall
    if idle_period is not None:
        results["periods_without_delivery"] = max(0, ticks // idle_period - irqs)
    if start_process is not None:
        cpu_seconds = end_process[0] - start_process[0]
        results.update(host_cpu_seconds=cpu_seconds, host_cpu_percent_of_one_core=100 * cpu_seconds / wall,
                       host_rss_start_bytes=start_process[1], host_rss_end_bytes=end_process[1])
    print(json.dumps(results, sort_keys=True))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("workload", choices=WORK_COUNTS)
    parser.add_argument("--clock", choices=("deterministic", "realtime"), default="deterministic")
    parser.add_argument("--implicit-clock", action="store_true",
                        help="Omit --clock for the historical deterministic CLI")
    parser.add_argument("--cli", required=True, type=Path)
    parser.add_argument("--nasm", default="nasm")
    parser.add_argument("--rom", type=Path, help="Use a ROM assembled for this workload on another host")
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--timeout", type=float, default=180)
    parser.add_argument("--host-process", action="store_true", help="Sample CPU and RSS using installed psutil")
    parser.add_argument("--loopback", action="store_true", help="Attach an isolated, idle loopback Ethernet peer")
    parser.add_argument("--pause-host-ms", type=int, default=0,
                        help="Suspend the real-time idle guest process for this many milliseconds")
    args = parser.parse_args()
    if args.implicit_clock and args.clock != "deterministic":
        parser.error("--implicit-clock requires deterministic time")
    if args.pause_host_ms < 0 or (args.pause_host_ms and (args.clock, args.workload) != ("realtime", "idle")):
        parser.error("--pause-host-ms requires the real-time idle probe and a nonnegative duration")
    if args.rom is not None:
        run(args, args.rom)
        return
    source = Path(__file__).resolve().parents[1] / "tests" / "fixtures" / "clock-workload.asm"
    with tempfile.TemporaryDirectory() as directory:
        rom = Path(directory) / "clock-workload.bin"
        subprocess.run([args.nasm, "-f", "bin", f"-DWORKLOAD={args.workload}", source, "-o", rom], check=True)
        run(args, rom)


if __name__ == "__main__":
    main()
