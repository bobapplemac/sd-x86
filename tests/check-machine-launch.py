"""Exercise a packaged launcher and one guest in disposable storage outside the tree."""

import argparse
import hashlib
import os
from pathlib import Path
import runpy
import shutil
import subprocess
import tarfile
import tempfile
import time
import zipfile


PROFILES = ("busybox", "debian-stock", "debian", "debian-fast")
WINDOWS = os.name == "nt"
ROOT = Path(__file__).resolve().parents[1]


def unpack(archive, destination):
    destination.mkdir(parents=True, exist_ok=True)
    if archive.suffix == ".zip":
        with zipfile.ZipFile(archive) as package:
            for name in package.namelist():
                if not (destination / name).resolve().is_relative_to(destination.resolve()):
                    raise ValueError(f"Unsafe archive entry {name!r}")
            package.extractall(destination)
    else:
        with tarfile.open(archive) as package:
            for entry in package.getmembers():
                if not entry.isfile() or not (destination / entry.name).resolve().is_relative_to(destination.resolve()):
                    raise ValueError(f"Unsafe archive entry {entry.name!r}")
                package.extract(entry, destination)


def checksum(path):
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(block)
    return digest.hexdigest()


class Package:
    def __init__(self, root, archives, profile):
        self.root = root
        self.profile = profile
        self.env = os.environ.copy()
        if WINDOWS:
            system = Path(os.environ["SystemRoot"]) / "System32"
            self.command = [str(system / "WindowsPowerShell/v1.0/powershell.exe"), "-NoProfile",
                            "-NonInteractive", "-ExecutionPolicy", "RemoteSigned", "-File", str(root / "sd-x86.ps1")]
            self.env["PATH"] = str(system)
        else:
            self.command = ["/bin/bash", str(root / "sd-x86.sh")]
            self.env["PATH"] = "/usr/bin:/bin"
        if shutil.which("dotnet", path=self.env["PATH"]):
            raise RuntimeError("Qualification PATH must exclude dotnet")

        unpack(archives / ("sd-x86-win-x64.zip" if WINDOWS else "sd-x86-linux-x64.tar.gz"), root)
        unpack(archives / "sd-x86-bios.tar.gz", root / "artifacts/bios")
        unpack(archives / f"sd-x86-{profile}.tar.gz", root / f"artifacts/{profile}")
        self.app = root / ("sd-x86.exe" if WINDOWS else "sd-x86")
        self.rom = root / "artifacts/bios/sd-x86-bios.bin"
        self.template = root / f"artifacts/{profile}/disk.img"
        self.machine = root / "machines/lab1"
        self.config = self.machine / "machine.conf"
        self.disk = self.machine / "disk.img"

    def option(self, name, value=None):
        flag = "-" + "".join(word.title() for word in name.split("-")) if WINDOWS else "--" + name
        return [flag] if value is None else [flag, value]

    def launch(self, *args, standalone=False):
        command = [self.app] if standalone else self.command
        return subprocess.Popen([*command, *args], cwd=self.root.parent, env=self.env,
                                stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)

    def stop(self, proc):
        if proc.poll() is None:
            if WINDOWS:
                taskkill = Path(os.environ["SystemRoot"]) / "System32/taskkill.exe"
                subprocess.run([str(taskkill), "/PID", str(proc.pid), "/T", "/F"],
                               stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=15)
            else:
                proc.kill()
        proc.wait(timeout=15)

    def invoke(self, *args, expected=None, timeout=45, standalone=False):
        with self.launch(*args, standalone=standalone) as proc:
            try:
                output, _ = proc.communicate(timeout=timeout)
            finally:
                self.stop(proc)
        if expected is None:
            if proc.returncode != 0:
                raise RuntimeError(output.decode(errors="replace"))
        elif proc.returncode == 0 or expected.lower() not in output.lower():
            raise RuntimeError(f"Expected rejection containing {expected!r}: {output!r}")
        return output


def saved_mac(config):
    return next(line[4:] for line in config.read_text().splitlines() if line.startswith("mac="))


def boot(package, args, serial_api, log, persist, host_timeout, network, saved_key=None, *, standalone=False, linux=False):
    password = b"turtel"
    busybox = package.profile == "busybox"
    start = ["--config", package.config] if standalone else ["start", "lab1"]
    with package.launch(*start, *args, standalone=standalone) as proc, log.open("xb", buffering=0) as transcript:
        serial = serial_api["Serial"](proc, transcript, password, host_timeout or 300)
        try:
            if not linux:
                serial.await_text(b"SDx86-BIOS", host_timeout or 30)
            serial.await_text(b" login:", host_timeout or 1800)
            serial.send(b"root")
            serial.await_text(b"Password:", host_timeout or 300)
            serial.authenticating = True
            serial.send(password)
            time.sleep(0.1)
            # Avoid matching boot text or the echoed command as proof of a shell.
            serial.await_text(b"# ", host_timeout or 900)
            serial.authenticating = False
            serial.run('test "$(id -u)" = 0')
            if network != "none":
                mac = saved_mac(package.config)
                serial.run(f'test "$(cat /sys/class/net/eth0/address)" = {mac}')
                if network == "host-only":
                    if saved_key is None:
                        serial.run("ip link set eth0 up && ip addr add 192.0.2.2/30 dev eth0")
                        saved_key = serial_api["check_ssh_password"](serial, password, host_timeout or 900)
                    else:
                        output = serial.run("cat /etc/ssh/ssh_host_ed25519_key.pub")
                        if serial_api["public_key"](output).split()[1] != saved_key:
                            raise RuntimeError("The SSH host key changed across launcher starts")
                elif network == "tap-check":
                    from guest_telnet import check_telnet

                    serial.run("ip link set eth0 up && ip addr add 192.0.2.2/30 dev eth0")
                    check_telnet("192.0.2.2", password, host_timeout or 300)
                elif network == "nat":
                    serial.run("ip link set eth0 up && ip addr add 192.168.247.2/24 dev eth0"
                               " && ip route add default via 192.168.247.1 && ping -c 2 -W 5 198.51.100.2")
                    print("PASS launcher NAT reached the controlled uplink peer", flush=True)
            else:
                serial.run('test ! -e /sys/class/net/eth0')
            if persist == "write":
                serial.run("printf '%s\\n' phase6 > /root/phase6-marker && sync")
                package.invoke("start", "lab1", *package.option("clock", "deterministic"), expected=b"disk.img", timeout=20)
                print("PASS second cooperating process could not open the writable disk", flush=True)
            elif persist == "read":
                serial.run('test "$(cat /root/phase6-marker)" = phase6')
            serial.send(b"halt" if busybox else b"systemctl halt")
            serial.await_text(b"System halted", host_timeout or 600)
            if proc.poll() is None:
                proc.stdin.close()
                try:
                    proc.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    # The guest is already halted. This pipe-based harness has no interactive exit key.
                    package.stop(proc)
        finally:
            package.stop(proc)
            serial.reader.join(5)
            serial.record(bytes(serial.pending))
            while not serial.chunks.empty():
                chunk = serial.chunks.get_nowait()
                if chunk:
                    serial.record(chunk)
    return saved_key


def check_creation_race(package, template_hash, bios_hash):
    args = ["create", "race", *package.option("profile", package.profile)]
    with package.launch(*args) as first, package.launch(*args) as second:
        try:
            outputs = [process.communicate(timeout=60)[0] for process in (first, second)]
        finally:
            package.stop(first)
            package.stop(second)
        if sorted((first.returncode, second.returncode)) != [0, 1]:
            raise RuntimeError(f"Expected one successful create and one refusal: {outputs!r}")
    machine = package.machine.parent / "race"
    assert checksum(machine / "disk.img") == template_hash
    assert checksum(machine / "bios.bin") == bios_hash
    assert saved_mac(machine / "machine.conf") != saved_mac(package.config)
    assert not any(package.machine.parent.glob(".creating-*"))
    print("PASS concurrent creates left exactly one complete machine at the requested name", flush=True)


def check_configuration(package, config):
    invalid = package.machine / "invalid.conf"
    cases = (
        ("\n[boot]\n", "Repeated section"),
        ("\nbackend=host-only\n", "selected boot method or Ethernet state"),
        ("\nconnected=false\n", "Repeated setting"),
        ("\nprofile=busybox\n", "Unknown setting"),
        ("\nacknowledge-exposure=true\n", "Unknown setting"),
    )
    for addition, error in cases:
        invalid.write_text(config + addition)
        package.invoke("--inspect-config", invalid, expected=error.encode(), standalone=True)
    for changed, error in (
        (config.replace("connected=false", "connected=true"), "requires ethernet.present"),
        (config.replace("method=bios", "method=linux"), "selected boot method"),
        (config.replace("clock=realtime", "clock=host"), "Clock must be"),
        (config.replace("memory=256", "memory=2048"), "Memory must be"),
        (config.replace("disk=disk.img", "disk="), "boot.disk needs a value"),
        (config.replace("present=false", "present=true").replace("connected=false", "connected=true"),
         "ethernet.backend needs a value"),
        (config.replace("present=false", "present=true").replace(
            "connected=false", "connected=true\nbackend=tap-windows\ninterface=invalid"), "TAP-Windows adapter GUID"),
    ):
        invalid.write_text(changed)
        package.invoke("--inspect-config", invalid, expected=error.encode(), standalone=True)
    package.invoke("--config", package.config, "--disk", package.disk, standalone=True, expected=b"with --config")
    backend = "tap-windows:11111111-2222-4333-8444-555555555555" if WINDOWS else "tap:missing"
    package.invoke("--bios", package.rom, "--network", backend, standalone=True, expected=b"acknowledge-exposure")
    package.invoke("--config", package.config, "--network", backend, standalone=True, expected=b"acknowledge-exposure")
    print("PASS strict configuration and acknowledgement on both CLI entry paths", flush=True)


def migrate(package, machine, profile, mac, bios_hash):
    legacy = f"profile={profile}\nmemory=128\nclock=deterministic\n"
    config = machine / "machine.conf"
    config.write_bytes(legacy.encode())
    old_mac = machine / "machine.mac"
    if mac:
        old_mac.write_text(mac + "\n")
    disk = machine / "disk.img"
    original = checksum(disk)
    package.invoke("inspect", machine.name, expected=b"legacy machine")
    package.invoke("migrate", machine.name)
    assert checksum(disk) == original and checksum(machine / "bios.bin") == bios_hash
    assert (machine / "machine.conf.phase6").read_bytes() == legacy.encode()
    contents = config.read_text()
    assert "memory=128\nclock=deterministic" in contents and "profile=" not in contents
    assert "present=false" in contents and "connected=false" in contents
    if mac:
        assert saved_mac(config) == mac and old_mac.read_text().strip() == mac
    else:
        assert saved_mac(config) and not old_mac.exists()
    package.invoke("migrate", machine.name, expected=b"expected a legacy")
    print("PASS migration retained the disk bytes and converted settings and identity", flush=True)


def terminal_exit(package, log, host_timeout):
    import errno
    import pty
    import select
    import signal

    child, terminal = pty.fork()
    if not child:
        os.chdir(package.root.parent)
        command = [*package.command, "start", "lab1", *package.option("clock", "deterministic")]
        os.execve(command[0], command, {**package.env, "TERM": "xterm"})

    transcript = bytearray()

    def expect(marker, start=0):
        deadline = time.monotonic() + (host_timeout or 600)
        while marker not in transcript[start:]:
            if not select.select([terminal], [], [], max(0, deadline - time.monotonic()))[0]:
                raise RuntimeError(f"Terminal timed out awaiting {marker!r}")
            transcript.extend(os.read(terminal, 4096))

    try:
        expect(b" login:")
        os.write(terminal, b"root\r")
        expect(b"Password:")
        start = len(transcript)
        os.write(terminal, b"turtel\r")
        expect(b"# ", start)
        os.write(terminal, b"halt\r")
        expect(b"System halted", start)
        if os.waitpid(child, os.WNOHANG)[0]:
            child = 0
            raise RuntimeError("The host closed the interactive terminal on guest halt")
        os.write(terminal, b"\x1d")
        deadline = time.monotonic() + 15
        while time.monotonic() < deadline:
            completed, status = os.waitpid(child, os.WNOHANG)
            if completed:
                child = 0
                if os.waitstatus_to_exitcode(status) != 0:
                    raise RuntimeError("Ctrl+] did not exit the packaged host successfully")
                print("PASS interactive host stayed open at guest halt and exited cleanly on Ctrl+]", flush=True)
                return
            if select.select([terminal], [], [], 0.05)[0]:
                try:
                    transcript.extend(os.read(terminal, 4096))
                except OSError as error:
                    if error.errno != errno.EIO:  # Linux pty EOF after the child closes its end.
                        raise
        raise RuntimeError("The packaged launcher did not exit after Ctrl+]")
    finally:
        if child:
            os.kill(child, signal.SIGKILL)
            os.waitpid(child, 0)
        os.close(terminal)
        with log.open("xb") as output:
            output.write(transcript.replace(b"turtel", b"<redacted>"))


def main():
    serial_api = runpy.run_path(str(ROOT / "tests/check-debian-console.py"))
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--archives", type=Path, required=True)
    parser.add_argument("--logs", type=Path, required=True)
    parser.add_argument("--profile", choices=PROFILES, required=True)
    parser.add_argument("--host-timeout", type=serial_api["positive_seconds"], metavar="SECONDS",
                        help="Override each host-side wait for a guest response; defaults vary by stage")
    parser.add_argument("--realtime", action="store_true", help="Exercise the default interactive clock on the first boot")
    parser.add_argument("--reopen", action="store_true", help="Write a Debian marker, then check it on a second boot")
    network_options = parser.add_mutually_exclusive_group()
    network_options.add_argument("--host-only", metavar="TAP", help="Exercise a prepared TAP and persistent Debian SSH identity")
    network_options.add_argument("--disconnected", action="store_true", help="Check the MAC with a NIC and no host backend")
    network_options.add_argument("--nat", metavar="TAP", help="Check NAT in a lab with the controlled peer at 198.51.100.2")
    network_options.add_argument("--tap-check", metavar="TAP", help="Check BusyBox Telnet on the isolated host-only TAP")
    parser.add_argument("--acknowledge-exposure", action="store_true", help="Confirm the qualification TAP is isolated")
    parser.add_argument("--direct-linux", action="store_true", help="Boot the packaged BusyBox kernel and initramfs directly")
    parser.add_argument("--checks-only", action="store_true", help="Check machine files and the CLI without booting Linux")
    parser.add_argument("--terminal-exit", action="store_true", help="Exercise Linux BusyBox halt and Ctrl+] on a terminal")
    options = parser.parse_args()
    if options.reopen and options.profile == "busybox":
        parser.error("The BusyBox guest filesystem is in RAM")
    if options.host_only and not options.reopen:
        parser.error("Host-only qualification requires two Debian boots with --reopen")
    tap = options.host_only or options.nat or options.tap_check
    if tap and not options.acknowledge_exposure:
        parser.error("Verify the TAP is isolated and pass --acknowledge-exposure")
    if (options.tap_check or options.direct_linux) and options.profile != "busybox":
        parser.error("The TAP Telnet check and direct Linux recipe use BusyBox")
    if options.terminal_exit and (WINDOWS or options.profile != "busybox"):
        parser.error("The terminal replay uses BusyBox on Linux")
    options.logs.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="sdx86-launch check ") as temporary:
        root = Path(temporary).resolve() / "unpacked host"
        if root.is_relative_to(ROOT):
            raise RuntimeError("Choose a host temporary directory outside the repository")
        package = Package(root, options.archives.resolve(), options.profile)
        template_before = checksum(package.template)
        manifest = dict((name, digest) for digest, name in
                        (line.split("  ", 1) for line in package.template.with_name("SHA256SUMS").read_text().splitlines()))
        assert template_before == manifest["disk.img"]
        package.invoke("create", "lab1", *package.option("profile", options.profile))
        assert checksum(package.disk) == template_before
        bios_hash = checksum(package.rom)
        assert checksum(package.machine / "bios.bin") == bios_hash
        config = package.config.read_text()
        assert "memory=256\nclock=realtime" in config and "profile=" not in config
        assert "present=false" in config and "connected=false" in config
        mac = saved_mac(package.config)
        assert int(mac[:2], 16) & 3 == 2
        assert not (package.machine / "machine.mac").exists()
        assert b"NE2000: absent" in package.invoke("inspect", "lab1")
        if options.profile == "busybox":
            check_creation_race(package, template_before, bios_hash)
            check_configuration(package, config)
            old = package.machine.with_name("oldbox")
            old.mkdir()
            (old / "disk.img").write_bytes(b"legacy".ljust(512, b"\x00"))
            migrate(package, old, "busybox", None, bios_hash)
        package.invoke("create", "lab1", *package.option("profile", options.profile), expected=b"cannot create")
        package.invoke("create", "../escape", *package.option("profile", options.profile), expected=b"machine name")
        package.invoke("start", "lab1", *package.option("memory", "2048"), expected=b"memory")
        package.invoke("start", "lab1", *package.option("clock", "deterministic"), *package.option("memory", "64"),
                       *package.option("network", "disconnected"), *package.option("steps", "10"))
        assert package.config.read_text() == config
        assert checksum(package.disk) == template_before
        if options.checks_only:
            print("PASS machine-file checks; scratch data will be removed", flush=True)
            return

        label = ("windows" if WINDOWS else "linux") + "-" + options.profile
        mode = "none"
        if options.disconnected or tap:
            mode = "disconnected"
            config = config.replace("present=false", "present=true")
        network = []
        if tap:
            mode = "host-only" if options.host_only else "nat" if options.nat else "tap-check"
            backend = "tap-windows" if WINDOWS else "tap"
            config = config.replace("connected=false", f"connected=true\nbackend={backend}\ninterface={tap}")
            network = ["--acknowledge-exposure"]
        if options.direct_linux:
            kernel = package.machine / "Linux kernel"
            initramfs = package.machine / "BusyBox initramfs"
            shutil.copyfile(package.template.with_name("bzImage"), kernel)
            shutil.copyfile(package.template.with_name("initramfs.cpio.gz"), initramfs)
            config = config.replace("method=bios\nrom=bios.bin\ndisk=disk.img",
                                    f"method=linux\nkernel={kernel.name}\ninitramfs={initramfs.name}\n"
                                    "command-line=console=ttyS0,115200 loglevel=4 panic=-1")
        package.config.write_text(config)
        if tap:
            package.invoke("--config", package.config, "--steps", "1", standalone=True, expected=b"acknowledge-exposure")
            package.invoke("start", "lab1", *package.option("steps", "1"), expected=b"acknowledge-exposure")
            package.invoke("--config", package.config, "--steps", "1", "--network", "none", standalone=True)

        # Save the original inputs under different names. Every boot must use the machine's own copies.
        pristine_disk = package.template.rename(package.template.with_suffix(".pristine"))
        pristine_rom = package.rom.rename(package.rom.with_suffix(".pristine"))
        first = network.copy()
        if not options.realtime:
            first += ["--clock", "deterministic"]
        standalone = options.direct_linux or bool(tap)
        if not standalone and not options.realtime:
            first = package.option("clock", "deterministic")
        saved_key = boot(package, first, serial_api, options.logs / f"{label}-first.log",
                         "write" if options.reopen else None, options.host_timeout, mode,
                         standalone=standalone, linux=options.direct_linux)
        print(f"PASS {label} {'direct Linux' if options.direct_linux else 'BIOS'} {mode} login and halt", flush=True)
        assert package.config.read_text() == config
        if options.reopen:
            (package.machine / "bios.bin").unlink()
            pristine_rom.rename(package.rom)
            migrate(package, package.machine, options.profile, mac, bios_hash)
            package.rom.rename(pristine_rom)
            config = package.config.read_text()
            if mode != "none":
                config = config.replace("present=false", "present=true")
                if tap:
                    config = config.replace("connected=false", f"connected=true\nbackend={backend}\ninterface={tap}")
                package.config.write_text(config)
            reopen = package.option("clock", "deterministic")
            if tap:
                reopen += package.option("acknowledge-exposure")
            boot(package, reopen, serial_api,
                 options.logs / f"{label}-reopen.log", "read", options.host_timeout, mode, saved_key)
            print(f"PASS {label} reopened the migrated disk with the same marker, MAC and applicable SSH identity", flush=True)
        if options.terminal_exit:
            terminal_exit(package, options.logs / f"{label}-terminal.log", options.host_timeout)
        assert package.config.read_text() == config and saved_mac(package.config) == mac
        assert checksum(pristine_disk) == template_before and checksum(pristine_rom) == bios_hash
        print(f"PASS {label} booted without the recipe artifacts and kept the saved settings", flush=True)
    print("PASS disposable extracted package and test machine cleaned up", flush=True)


if __name__ == "__main__":
    main()
