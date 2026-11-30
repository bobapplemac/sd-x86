"""Replay a PC/AT PIC port and IRQ script against Turtel and QEMU qtest."""
import argparse
import json
import os
import pathlib
import subprocess


def qemu_snapshot(options, fixture):
    command = [
        options.qemu, "-machine", "pc,accel=tcg", "-nodefaults", "-nic", "none", "-display", "none",
        "-bios", options.bios, "-monitor", "none", "-serial", "none", "-S", "-qtest", "stdio",
        "-qtest-log", os.devnull,
    ]
    if options.qemu_data:
        command.extend(["-L", options.qemu_data])

    values = []
    with subprocess.Popen(command, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                          text=True, bufsize=1) as qemu:
        try:
            for line in fixture.read_text().splitlines():
                words = line.split()
                if words[0] == "irq":
                    irq = int(words[1])
                    # These QOM paths identify the master and slave in QEMU 8.2.2's PC machine.
                    device = options.master_pic if irq < 8 else options.slave_pic
                    line = f"set_irq_in {device} unnamed-gpio-in {irq % 8} {words[2]}"
                qemu.stdin.write(line + "\n")
                qemu.stdin.flush()
                reply = qemu.stdout.readline().split()
                if not reply or reply[0] != "OK":
                    raise RuntimeError(f"qtest command {line!r} failed: {reply}")
                if words[0] == "inb":
                    values.append(int(reply[1], 0))
        finally:
            qemu.kill()
    return values


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--qemu", default="qemu-system-i386")
    parser.add_argument("--qemu-data")
    parser.add_argument("--bios", default="/usr/share/seabios/bios-256k.bin")
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--checks", type=pathlib.Path)
    parser.add_argument("--master-pic", default="/machine/unattached/device[6]")
    parser.add_argument("--slave-pic", default="/machine/unattached/device[7]")
    options = parser.parse_args()

    root = pathlib.Path(__file__).resolve().parents[1]
    fixture = root / "tests" / "fixtures" / "pic-registers.txt"
    checks = options.checks or root / "tests/SDX86.Checks/bin/Release/net10.0/SDX86.Checks.dll"
    observed = subprocess.check_output([options.dotnet, str(checks), "--pic-snapshot", str(fixture)], text=True)
    actual = json.loads(observed)
    reference = qemu_snapshot(options, fixture)
    if actual != reference:
        raise SystemExit(f"PIC snapshot mismatch\nSD-X86: {actual}\nQEMU:   {reference}")
    print(f"PASS PIC qtest snapshot: {actual}")


if __name__ == "__main__":
    main()
