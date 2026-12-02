"""Compare an assembled reset ROM in SD-X86 and QEMU's Pentium II model."""
import argparse
import json
import pathlib
import re
import subprocess
import tempfile
import time


def qemu_snapshot(command, rom, data_directory, halted_eip, serial, clock_driven=False, ethernet=False):
    machine = "pc,accel=tcg,hpet=off" if clock_driven else "pc,accel=tcg"
    processor = "pentium2,apic=off" if clock_driven else "pentium2"
    arguments = [
        command, "-machine", machine, "-cpu", processor, "-m", "16",
        "-nodefaults", "-display", "none", "-nic", "none", "-bios", str(rom),
        "-qmp", "stdio", "-S",
    ]
    if serial:
        arguments.extend(["-serial", "null"])
    if clock_driven:
        arguments.extend(["-icount", "shift=0,sleep=off", "-rtc", "base=2000-01-01T00:00:00,clock=vm"])
    if ethernet:
        arguments.extend(["-netdev", "hubport,id=wire,hubid=0",
                          "-device", "ne2k_isa,netdev=wire,iobase=0x300,irq=5,mac=02:53:44:58:38:36"])
    if data_directory:
        arguments.extend(["-L", data_directory])

    with subprocess.Popen(arguments, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                          text=True, bufsize=1) as emulator:
        try:
            def receive():
                line = emulator.stdout.readline()
                if not line:
                    raise RuntimeError("QEMU closed its monitor")
                return json.loads(line)

            def execute(name, **parameters):
                message = {"execute": name, "arguments": parameters}
                emulator.stdin.write(json.dumps(message) + "\n")
                emulator.stdin.flush()
                while True:
                    response = receive()
                    if "return" in response:
                        return response["return"]
                    if "error" in response:
                        raise RuntimeError(response["error"])

            receive()
            execute("qmp_capabilities")
            execute("cont")
            deadline = time.monotonic() + 3
            while True:
                registers = execute("human-monitor-command", **{"command-line": "info registers"})
                at_endpoint = f"EIP={halted_eip:08X}" in registers.upper()
                if "HLT=1" in registers and (at_endpoint or not clock_driven):
                    break
                if time.monotonic() >= deadline:
                    pic = execute("human-monitor-command", **{"command-line": "info pic"})
                    raise RuntimeError(f"ROM did not reach the halted fixture endpoint:\n{registers}\n{pic}")
                time.sleep(0.01)

            if not at_endpoint:
                raise RuntimeError(f"QEMU halted outside the fixture endpoint:\n{registers}")
            memory = execute("human-monitor-command", **{"command-line": "xp /8bx 0x200"})
            values = dict(re.findall(r"\b(EAX|ECX|EDX|EBX|ESP|EBP|ESI|EDI)=([0-9a-fA-F]{8})", registers))
            result = {name: int(value, 16) for name, value in values.items()}
            flags = re.search(r"\bEFL=([0-9a-fA-F]{8})", registers)
            if flags is None:
                raise RuntimeError(f"Could not read QEMU EFLAGS:\n{registers}")
            result["EFLAGS"] = int(flags.group(1), 16)
            result["memory"] = [int(value, 16) for value in re.findall(r"\b0x([0-9a-fA-F]{2})\b", memory)]
            return result
        finally:
            emulator.kill()


# The reset ROMs included in the independent regression matrix.
FIXTURES = {
    "real-mode-mov.asm": (0x801, False, False),
    "real-mode-arithmetic.asm": (0x801, False, False),
    "real-mode-clocks.asm": (0x801, False, False),
    "real-mode-rep-interrupt.asm": (0x801, False, False),
    "real-mode-decimal.asm": (0x801, False, False),
    "real-mode-system-tables.asm": (0x801, False, False),
    "real-mode-stack-frames.asm": (0x801, False, False),
    "real-mode-loops.asm": (0x801, False, False),
    "real-mode-legacy-encodings.asm": (0x801, False, False),
    "real-mode-prefix-fallback.asm": (0x801, False, False),
    "real-mode-control.asm": (0x801, False, False),
    "real-mode-multiply.asm": (0x801, False, False),
    "protected-alignment.asm": (0xF0801, False, False),
    "protected-paging.asm": (0xF0801, False, False),
    "protected-pae.asm": (0xF0801, False, False),
    "protected-tlb-invalidation.asm": (0xF0801, False, False),
    "uart-registers.asm": (0x801, True, False),
    "real-mode-uart-interrupt.asm": (0x801, True, False),
    "real-mode-ne2000.asm": (0x801, False, False),
    "real-mode-atomic.asm": (0x801, False, False),
    "real-mode-bits.asm": (0x801, False, False),
    "real-mode-x87.asm": (0x801, False, False),
    "protected-descriptor-queries.asm": (0xF0801, False, False),
    "protected-io-bitmap.asm": (0xF0801, True, False),
    "protected-task-switch.asm": (0xF0801, False, False),
    "paged-task-switch.asm": (0xF0801, False, False),
    "protected-task-switch16.asm": (0xF0801, False, False),
    "protected-virtual-8086.asm": (0xF0801, False, False),
    "paged-virtual-8086-interrupt.asm": (0xF0801, False, False),
    "protected-call-gate.asm": (0xF0801, False, False),
    "protected-privilege.asm": (0xF0801, False, False),
    "protected-page-fault.asm": (0xF0801, False, True),
    "protected-rmw-page-fault.asm": (0xF0801, False, True),
    "protected-debug-access.asm": (0xF0801, False, False),
    "protected-debug-boundaries.asm": (0xF0801, False, False),
    "real-mode-debug.asm": (0x801, False, False),
    "real-mode-x87-context.asm": (0x801, False, False),
    "real-mode-segments.asm": (0x801, False, False),
    "real-mode-x87-integer.asm": (0x801, False, False),
    "real-mode-x87-formats.asm": (0x801, False, False),
    "real-mode-x87-specials.asm": (0x801, False, False),
    "protected-x87-faults.asm": (0xF0801, False, False),
    "real-mode-x87-data.asm": (0x801, False, False),
    "real-mode-x87-aliases.asm": (0x801, False, False),
    "real-mode-x87-exponents.asm": (0x801, False, False),
}


def managed_snapshot(options, checks, mode, rom, scenario):
    actual = json.loads(subprocess.check_output([options.dotnet, str(checks), mode, str(rom)], text=True))
    if options.baseline_checks:
        baseline = json.loads(subprocess.check_output(
            [options.dotnet, str(options.baseline_checks), mode, str(rom)], text=True))
        if actual != baseline:
            raise SystemExit(f"Baseline mismatch in {scenario}\nBaseline: {baseline}\nCurrent:  {actual}")
    return actual


def compare(options, checks, source, halted_eip, serial, fault_resume_image):
    with tempfile.TemporaryDirectory() as directory:
        rom = pathlib.Path(directory) / "test.bin"
        subprocess.run([options.nasm, "-f", "bin", str(source), "-o", str(rom)], check=True)
        clock_driven = source.name in {"real-mode-clocks.asm", "paged-virtual-8086-interrupt.asm",
                                       "real-mode-rep-interrupt.asm", "real-mode-uart-interrupt.asm"}
        ethernet = source.name == "real-mode-ne2000.asm"
        mode = "--clock-rom" if clock_driven else "--nic-rom" if ethernet else "--rom"
        actual = managed_snapshot(options, checks, mode, rom, source.name)
        reference = qemu_snapshot(options.qemu, rom, options.qemu_data, halted_eip, serial, clock_driven, ethernet)
        if source.name == "protected-alignment.asm":
            # QEMU TCG 8.2.2 performs the unaligned store without #AC.
            subprocess.run([options.nasm, "-DCHECK_ALIGNMENT", "-f", "bin", str(source), "-o", str(rom)],
                           check=True)
            alignment = managed_snapshot(options, checks, "--rom", rom, "unaligned and split-page accesses")
            if (alignment["memory"] != [0, 0, 0, 0, 1, 0, 0, 0] or alignment["EBP"] != 0 or
                    alignment["EBX"] != 5 or alignment["EDX"] != 0x4000):
                raise SystemExit(f"Incorrect #AC or split-page fault behavior: {alignment}")
            print("PASS directed #AC before store and #PF priority at the split page")
        if source.name == "protected-debug-boundaries.asm":
            # QEMU takes an extra #DB at the instruction in the SS shadow.
            subprocess.run([options.nasm, "-DCHECK_SS_SHADOW", "-f", "bin", str(source), "-o", str(rom)],
                           check=True)
            shadow = managed_snapshot(options, checks, "--rom", rom, "MOV SS shadow")
            if shadow["EDI"] != 2 or shadow["EBX"] != 2 or shadow["EDX"] != shadow["ESI"]:
                raise SystemExit(f"Incorrect #DB instruction or trap boundary in the SS shadow: {shadow}")
            print("PASS directed instruction breakpoint suppression and single-step boundary after MOV SS")
        if source.name == "real-mode-legacy-encodings.asm":
            # QEMU faults on group 3 /1. The native probe checks both encodings.
            subprocess.run([options.nasm, "-DCHECK_TEST_ALIAS", "-f", "bin", str(source), "-o", str(rom)],
                           check=True)
            alias = managed_snapshot(options, checks, "--rom", rom, "group 3 TEST alias")
            if alias != actual:
                raise SystemExit(f"Group 3 /1 disagrees with TEST: {alias}")
            print("PASS directed group 3 /1 TEST in byte and word forms")
        if source.name == "protected-privilege.asm":
            # QEMU's Pentium II decoder faults on F1. The native probe checks #DB and saved IP.
            subprocess.run([options.nasm, "-DCHECK_INT1", "-f", "bin", str(source), "-o", str(rom)],
                           check=True)
            debug = managed_snapshot(options, checks, "--rom", rom, "ring-3 INT1")
            if debug["memory"] != [27, 0, 35, 0, 15, 1, 10, 1]:
                raise SystemExit(f"Incorrect INT1 or INT imm8 privilege behavior: {debug}")
            print("PASS directed ring-3 INT1 preserves DR6 causes and bypasses the gate DPL check")
        if source.name == "paged-task-switch.asm":
            # QEMU TCG 8.2.2 does not deliver the trap requested by the TSS debug bit.
            subprocess.run([options.nasm, "-DCHECK_TASK_TRAP", "-f", "bin", str(source), "-o", str(rom)],
                           check=True)
            trap = managed_snapshot(options, checks, "--rom", rom, "paged TSS debug trap")
            if trap["EDX"] != 0x18002 or trap["memory"] != actual["memory"]:
                raise SystemExit(f"Incorrect first task instruction or debug status: {trap}")
            print("PASS directed paged task-switch trap, DR6.BT and local DR7 clearing")
        if fault_resume_image:
            resume = 1 << 16
            if not actual["ESI"] & resume:
                raise SystemExit(f"Turtel did not save RF on #PF: {actual['ESI']:#x}")
            if not reference["ESI"] & resume:
                print(f"QEMU omitted saved RF: QEMU={reference['ESI']:#x}, Turtel={actual['ESI']:#x}")
                reference["ESI"] |= resume
        if source.name == "protected-rmw-page-fault.asm":
            if actual["ECX"] != 2 or actual["memory"][4:] != [2, 0, 0, 0]:
                raise SystemExit(f"LOCK INC must report a supervisor write to a non-present page: {actual}")
            # The separate native LOCK INC probe reports W/R=1. QEMU faults during its read.
            if reference["ECX"] == 0 and reference["memory"][4:] == [0, 0, 0, 0]:
                print("QEMU omitted the write bit for LOCK INC on a non-present page")
                reference["ECX"] = 2
                reference["memory"][4] = 2
        if source.name == "real-mode-x87-aliases.asm":
            if actual["EAX"] != 0x3f800000 or actual["memory"][6:] != [0, 0x38]:
                raise SystemExit(f"D9 D9 must pop without changing the live destination: {actual}")
            # The native probe confirms the value 1.0 remains when the source is empty.
            if reference["EAX"] == 0:
                print("QEMU overwrote the live destination with the empty source's old value")
                reference["EAX"] = 0x3f800000
        if source.name == "real-mode-x87-specials.asm":
            if actual["memory"] != [1, 0, 1, 0, 2, 0, 4, 0] or actual["ESI"] != 1:
                raise SystemExit(f"Incorrect x87 special operand or status result: {actual}")
            if reference["memory"][4] == 0:
                print("QEMU omitted the denormal operand status bit for extended FADDP")
                reference["memory"][4] = 2
        if source.name == "real-mode-rep-interrupt.asm":
            if actual["memory"] != [1, 1, 1, 1, 0x5a, 0x5a, 0, 0]:
                raise SystemExit(f"IRQ0 must restart the incomplete REP STOSB: {actual}")
            # The TCG timer did not interrupt the REP; both engines completed the same stores.
            if reference["memory"][:4] == [0, 1, 0, 1]:
                print("QEMU delivered IRQ0 after the last REP iteration with the following IP")
                reference["memory"][:4] = [1, 1, 1, 1]

        if len(reference) != 10 or len(reference["memory"]) != 8 or actual != reference:
            raise SystemExit(f"Snapshot mismatch in {source.name}\nTurtel: {actual}\nQEMU:   {reference}")
        print(f"PASS {source.name} snapshot: {actual}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--nasm", default="nasm")
    parser.add_argument("--qemu", default="qemu-system-i386")
    parser.add_argument("--qemu-data")
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--checks", type=pathlib.Path)
    parser.add_argument("--baseline-checks", type=pathlib.Path,
                        help="Also compare exact managed snapshots with this independently built checks DLL")
    group = parser.add_mutually_exclusive_group()
    group.add_argument("--all", action="store_true", help="Run the full independent ROM matrix")
    group.add_argument("--fixture", help="Run a single ROM, defaulting to real-mode-mov.asm")
    parser.add_argument("--halted-eip", type=lambda text: int(text, 0))
    parser.add_argument("--serial", action="store_true")
    parser.add_argument("--fault-resume-image", action="store_true",
                        help="Check the required saved RF in ESI even when QEMU omits it")
    options = parser.parse_args()

    root = pathlib.Path(__file__).resolve().parents[1]
    checks = options.checks or root / "tests" / "SDx86.Checks" / "bin" / "Release" / "net10.0" / "SDx86.Checks.dll"
    if options.all:
        if options.halted_eip is not None or options.serial or options.fault_resume_image:
            parser.error("Single-ROM options cannot be used with --all")
        cases = FIXTURES
    else:
        fixture = options.fixture or "real-mode-mov.asm"
        default_eip, default_serial, default_resume = FIXTURES.get(fixture, (0x801, False, False))
        halted_eip = default_eip if options.halted_eip is None else options.halted_eip
        cases = {fixture: (halted_eip, options.serial or default_serial, options.fault_resume_image or default_resume)}

    subprocess.run([options.qemu, "--version"], check=True)
    subprocess.run([options.nasm, "-v"], check=True)
    for fixture, (halted_eip, serial, fault_resume_image) in cases.items():
        compare(options, checks, root / "tests" / "fixtures" / fixture, halted_eip, serial, fault_resume_image)
    if options.baseline_checks:
        print(f"PASS exact baseline snapshots for {len(cases)} ROMs and their applicable variants")


if __name__ == "__main__":
    main()
