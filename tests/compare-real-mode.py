"""Compare an assembled reset ROM in SD-X86 and QEMU's Pentium II model."""
import argparse
import json
import pathlib
import re
import subprocess
import tempfile
import time


def qemu_snapshot(command, rom, data_directory, halted_eip, serial):
    arguments = [
        command, "-machine", "pc,accel=tcg", "-cpu", "pentium2", "-m", "16",
        "-nodefaults", "-display", "none", "-nic", "none", "-bios", str(rom),
        "-qmp", "stdio", "-S",
    ]
    if serial:
        arguments.extend(["-serial", "null"])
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
                if "HLT=1" in registers:
                    break
                if time.monotonic() >= deadline:
                    raise RuntimeError("ROM did not reach HLT")
                time.sleep(0.01)

            if f"EIP={halted_eip:08X}" not in registers.upper():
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


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--nasm", default="nasm")
    parser.add_argument("--qemu", default="qemu-system-i386")
    parser.add_argument("--qemu-data")
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--checks", type=pathlib.Path)
    parser.add_argument("--fixture", default="real-mode-mov.asm")
    parser.add_argument("--halted-eip", type=lambda text: int(text, 0), default=0x801)
    parser.add_argument("--serial", action="store_true")
    parser.add_argument("--fault-resume-image", action="store_true",
                        help="Check the required saved RF in ESI even when QEMU omits it")
    options = parser.parse_args()

    root = pathlib.Path(__file__).resolve().parents[1]
    subprocess.run([options.qemu, "--version"], check=True)
    subprocess.run([options.nasm, "-v"], check=True)
    with tempfile.TemporaryDirectory() as directory:
        rom = pathlib.Path(directory) / "test.bin"
        source = root / "tests" / "fixtures" / options.fixture
        subprocess.run([options.nasm, "-f", "bin", str(source), "-o", str(rom)], check=True)
        checks = options.checks or root / "tests" / "SDX86.Checks" / "bin" / "Release" / "net10.0" / "SDX86.Checks.dll"
        observed = subprocess.check_output([options.dotnet, str(checks), "--rom", str(rom)], text=True)
        actual = json.loads(observed)
        reference = qemu_snapshot(options.qemu, rom, options.qemu_data, options.halted_eip, options.serial)
        if options.fault_resume_image:
            resume = 1 << 16
            if not actual["ESI"] & resume:
                raise SystemExit(f"Turtel did not save RF on #PF: {actual['ESI']:#x}")
            if not reference["ESI"] & resume:
                print(f"QEMU omitted saved RF: QEMU={reference['ESI']:#x}, Turtel={actual['ESI']:#x}")
                reference["ESI"] |= resume

        if len(reference) != 10 or len(reference["memory"]) != 8 or actual != reference:
            raise SystemExit(f"Snapshot mismatch\nTurtel: {actual}\nQEMU:   {reference}")
        print(f"PASS {source.name} snapshot: {actual}")


if __name__ == "__main__":
    main()
