"""Cold-boot the Debian fixture and exercise its serial console and services."""

import argparse
import base64
from contextlib import nullcontext
import hashlib
import json
import os
from pathlib import Path
import queue
import re
import shlex
import shutil
import statistics
import subprocess
import sys
import tempfile
import threading
import time
import uuid

from guest_network import expected_guest_mac
from guest_telnet import check_telnet


HELLO_SHA256 = "1c85790d934517fc7ca4ca3207db85c3cd4aab4b795809d77c38a6fbf2e529b1"


def guest_command(args):
    if args.qemu:
        command = [args.qemu, "-machine", "pc,accel=tcg", "-cpu", "pentium2", "-m", "256",
                   "-boot", "c", "-nodefaults", "-no-reboot", "-vga", "none", "-display", "none",
                   "-monitor", "none", "-serial", "stdio", "-bios", args.bios,
                   "-drive", f"file={args.copy},format=raw,if=ide"]
        if args.tap:
            command += ["-netdev", f"tap,id=lab,ifname={args.tap},script=no,downscript=no",
                        "-device", "ne2k_isa,netdev=lab,iobase=0x300,irq=5,mac=02:53:44:58:38:36"]
        else:
            command += ["-nic", "none"]
    else:
        launcher = [args.app.resolve()] if args.app else [args.dotnet, args.cli]
        command = [*launcher, "--bios", args.bios, "--disk", args.copy, "--clock", args.clock]
        if args.tap_windows:
            command += ["--network", "tap-windows:" + args.tap_windows, "--acknowledge-exposure"]
        if args.mac_file:
            command += ["--mac-file", args.mac_file]
    if args.tap and not args.qemu:
        command += ["--network", "tap:" + args.tap, "--acknowledge-exposure"]
    return command


class StartupTimeline:
    markers = {
        "firmware-post": re.compile(rb"SD(?:x86)?-BIOS POST"),
        "grub-ready": re.compile(rb"SDX86_GRUB_SERIAL_READY"),
        "kernel-log": re.compile(rb"Linux version [0-9]"),
        "init": re.compile(rb"Run /(?:sbin/)?init as init process"),
        "serial-job": re.compile(rb"Expecting device dev-ttyS0[.]device"),
        "coldplug": re.compile(rb"Starting systemd-udev-trigger[.]service"),
        "udevd": re.compile(rb"Starting [^\r\n]{0,32}systemd-udevd[.]ser(?:vice|[^\r\n]{0,100}for Device Events and Files)"),
        "coldplug-finished": re.compile(rb"Finished [^\r\n]{0,140}Coldplug All udev Devices"),
        "udevd-started": re.compile(rb"Started [^\r\n]{0,32}systemd-udevd[.]serv[^\r\n]{0,100}for Device Events and Files"),
        "serial-found": re.compile(rb"Found device [^\r\n]{0,140}dev-ttyS0[.]device"),
        "serial-timeout": re.compile(rb"Timed out waiting for device[^\r\n]{0,140}dev-ttyS0[.]device"),
        "getty": re.compile(rb"sdx86-bookworm login:"),
    }

    def __init__(self, output, pid, boot_start, persisted):
        self.output = output
        self.pid = pid
        self.boot_start = boot_start
        self.persisted = persisted
        self.pending = b""
        self.remaining = self.markers.copy()
        self.record("boot", time.monotonic(), time.time())

    def record(self, event, received, utc, guest_seconds=None):
        print(json.dumps(dict(event=event, pid=self.pid, restart=self.persisted,
                              host_seconds=received - self.boot_start, unix_seconds=utc,
                              monotonic_seconds=received,
                              guest_seconds=guest_seconds)),
              file=self.output, flush=True)

    def observe(self, chunk):
        if not self.remaining:
            return
        received, utc = time.monotonic(), time.time()
        window = self.pending + chunk
        hits = []
        for event, pattern in self.remaining.items():
            match = pattern.search(window)
            if match:
                line_start = window.rfind(b"\n", 0, match.start()) + 1
                prefix = window[line_start:match.start()]
                timestamp = re.match(rb"\[\s*([0-9]+\.[0-9]+)\]", prefix.lstrip(b"\r"))
                hits.append((match.end(), event, float(timestamp[1]) if timestamp else None))
        for _, event, guest_seconds in sorted(hits):
            self.record(event, received, utc, guest_seconds)
            del self.remaining[event]
            if event == "getty":
                self.remaining.clear()
                self.pending = b""
                return
        self.pending = window[-256:]


class SerialLoginFailure(RuntimeError):
    def __init__(self, marker):
        super().__init__("Debian authentication response " + repr(marker))
        self.marker = marker


class Serial:
    def __init__(self, guest, log, password, command_timeout, timeline=None):
        self.guest = guest
        self.log = log
        self.password = password
        self.command_timeout = command_timeout
        self.chunks = queue.Queue()
        self.pending = bytearray()
        self.authenticating = False
        self.timeline = timeline
        self.reader = threading.Thread(target=self.read, daemon=True)
        self.reader.start()

    def read(self):
        try:
            while chunk := self.guest.stdout.read1(65536):
                if self.timeline is not None:
                    self.timeline.observe(chunk)
                self.chunks.put(chunk)
        finally:
            self.chunks.put(None)

    def await_text(self, marker, timeout, rejections=()):
        deadline = time.monotonic() + timeout
        try:
            while marker not in self.pending:
                remaining = deadline - time.monotonic()
                if remaining <= 0:
                    raise RuntimeError(f"Host deadline of {timeout} s expired awaiting {marker!r}")
                try:
                    chunk = self.chunks.get(timeout=remaining)
                except queue.Empty:
                    raise RuntimeError(f"Host deadline of {timeout} s expired awaiting {marker!r}") from None
                if chunk is None:
                    raise RuntimeError("Guest exited before " + repr(marker))
                self.pending.extend(chunk)
                for rejection in rejections:
                    if rejection in self.pending:
                        raise SerialLoginFailure(rejection)
                if marker not in self.pending and len(self.pending) > 8192:
                    self.record(bytes(self.pending[:-4096]))
                    del self.pending[:-4096]
        except RuntimeError:
            self.record(bytes(self.pending))
            self.pending.clear()
            raise
        end = self.pending.index(marker) + len(marker)
        result = bytes(self.pending[:end])
        self.record(result)
        del self.pending[:end]
        return result

    def record(self, contents):
        if not self.authenticating:
            self.log.write(contents.replace(self.password, b"<redacted>"))

    def send(self, text):
        self.guest.stdin.write(text + b"\r")
        self.guest.stdin.flush()

    def run(self, shell):
        token = uuid.uuid4().hex
        marker = ("\r\nDONE_" + token + "_").encode()
        wrapped = shell + "; rc=$?; printf '\\n%s%s_%s\\n' DONE_ " + token + ' "$rc"'
        self.send(wrapped.encode("ascii"))
        output = self.await_text(marker, self.command_timeout)
        status = self.await_text(b"\n", self.command_timeout).strip()
        if status != b"0":
            raise RuntimeError("Guest command failed with status " + repr(status))
        return output


def public_key(output):
    match = re.search(rb"(?:^|[\r\n])(ssh-ed25519 [A-Za-z0-9+/=]+)(?: |[\r\n])", output)
    if not match:
        raise RuntimeError("Expected an Ed25519 public key from the guest")
    return match[1].decode("ascii")


def check_ssh(serial):
    with tempfile.TemporaryDirectory() as directory:
        keys = Path(directory)
        host_key = keys / "host"
        host_client = keys / "client"
        for key in (host_key, host_client):
            subprocess.run(["ssh-keygen", "-q", "-t", "ed25519", "-N", "", "-f", key],
                           check=True, timeout=serial.command_timeout)

        guest_host = public_key(serial.run("cat /etc/ssh/ssh_host_ed25519_key.pub"))
        known_hosts = keys / "known_hosts"
        known_hosts.write_text(f"192.0.2.2 {guest_host}\n", encoding="ascii")
        host_client_pub = shlex.quote(host_client.with_suffix(".pub").read_text(encoding="ascii").strip())
        serial.run("install -d -m 0700 -o sdx86 -g sdx86 /home/sdx86/.ssh"
                   f" && printf '%s\\n' {host_client_pub} > /home/sdx86/.ssh/authorized_keys"
                   " && chown sdx86:sdx86 /home/sdx86/.ssh/authorized_keys"
                   " && chmod 0600 /home/sdx86/.ssh/authorized_keys"
                   " && systemctl is-active ssh")
        output = subprocess.check_output(
            ["ssh", "-F", os.devnull, "-o", "BatchMode=yes", "-o", "IdentitiesOnly=yes",
             "-o", "StrictHostKeyChecking=yes", "-o", f"UserKnownHostsFile={known_hosts}",
             "-i", host_client, "sdx86@192.0.2.2", "test \"$(id -un)\" = sdx86 && echo SDX86_SSH_GUEST"],
            timeout=serial.command_timeout)
        if output.strip() != b"SDX86_SSH_GUEST":
            raise RuntimeError("Expected the command result from the guest OpenSSH server")
        print("PASS independent host OpenSSH authenticated to the Debian guest", flush=True)

        guest_client = keys / "guest.pub"
        guest_client.write_text(public_key(serial.run(
            "ssh-keygen -q -t ed25519 -N '' -f /tmp/sdx86-peer && cat /tmp/sdx86-peer.pub")) + "\n")
        host_pub = shlex.quote("[192.0.2.1]:2222 " + host_key.with_suffix(".pub").read_text().strip())
        serial.run(f"printf '%s\\n' {host_pub} > /tmp/sdx86-peer-host")
        peer_script = Path(__file__).parent / "fixtures" / "debian-ssh-peer.py"
        with subprocess.Popen([sys.executable, peer_script, host_key, guest_client],
                              stdout=subprocess.PIPE) as peer:
            try:
                ready = queue.Queue()
                threading.Thread(target=lambda: ready.put(peer.stdout.readline()), daemon=True).start()
                try:
                    greeting = ready.get(timeout=serial.command_timeout)
                except queue.Empty:
                    raise RuntimeError("Host deadline expired awaiting SSH peer startup") from None
                if greeting.strip() != b"Ready isolated SSH peer":
                    raise RuntimeError("The independent SSH server did not listen")
                serial.run("test \"$(ssh -F /dev/null -o BatchMode=yes -o IdentitiesOnly=yes"
                           " -o StrictHostKeyChecking=yes -o UserKnownHostsFile=/tmp/sdx86-peer-host"
                           " -p 2222 -i /tmp/sdx86-peer sdx86-lab@192.0.2.1 sdx86-peer-check)\""
                           " = SDX86_INDEPENDENT_PEER")
                if (peer.wait(timeout=serial.command_timeout)
                        or peer.stdout.readline().strip() != b"PASS independent SSH server authenticated 192.0.2.2"):
                    raise RuntimeError("Expected the independently verified SSH peer result")
                print("PASS Debian guest OpenSSH authenticated to the independent SSH peer", flush=True)
            finally:
                if peer.poll() is None:
                    peer.kill()


def check_ssh_identity(client, timeout):
    result = queue.Queue()

    def run():
        try:
            _, output, _ = client.exec_command('test "$(id -u)" = 0 && echo SDX86_SSH_PASSWORD', timeout=timeout)
            if output.read().strip() != b"SDX86_SSH_PASSWORD" or output.channel.recv_exit_status():
                raise RuntimeError("The SSH password session did not execute the root identity check")
        except Exception as error:
            result.put(error)
        else:
            result.put(None)

    # Paramiko's exec request and exit status waits can outlast the channel read timeout.
    threading.Thread(target=run, daemon=True).start()
    try:
        error = result.get(timeout=timeout)
    except queue.Empty:
        raise RuntimeError(f"Host deadline of {timeout} s expired awaiting the guest SSH command") from None
    if error is not None:
        raise error


def check_ssh_password(serial, password, timeout):
    import paramiko

    def create_transport(socket, **options):
        transport = paramiko.Transport(socket, **options)
        transport.handshake_timeout = timeout
        return transport

    _, encoded = public_key(serial.run("systemctl start ssh.service && cat /etc/ssh/ssh_host_ed25519_key.pub")).split()
    key_bytes = base64.b64decode(encoded)
    try:
        with paramiko.SSHClient() as client:
            client.get_host_keys().add("192.0.2.2", "ssh-ed25519", paramiko.Ed25519Key(data=key_bytes))
            client.connect("192.0.2.2", username="root", password=password.decode("ascii"),
                           allow_agent=False, look_for_keys=False, timeout=timeout,
                           banner_timeout=timeout, auth_timeout=timeout, transport_factory=create_transport)
            check_ssh_identity(client, serial.command_timeout)
    except (paramiko.SSHException, EOFError, OSError) as error:
        try:
            serial.run("journalctl --unit ssh.service --lines 25 --no-pager --output short-monotonic")
        except (RuntimeError, OSError) as journal_error:
            print(f"Could not read the guest SSH journal: {journal_error}", file=sys.stderr, flush=True)
        raise RuntimeError(f"SSH password check failed ({type(error).__name__}): {error}") from error
    print("PASS SSH authenticated root by password and matched the serially read host key", flush=True)
    print(f"Guest SSH host key SHA-256 {hashlib.sha256(key_bytes).hexdigest()}", flush=True)
    return encoded


def authenticate_serial(serial, password, timeout, retry_once):
    login_prompt = b"sdx86-bookworm login:"
    rejections = (b"Login incorrect", login_prompt)
    for attempt in range(2 if retry_once else 1):
        retry_available = retry_once and attempt == 0
        serial.send(b"root")
        serial.await_text(b"Password:", timeout)
        serial.authenticating = True
        submitted = time.monotonic()
        serial.send(password)
        try:
            serial.await_text(b"root@sdx86-bookworm:~#", timeout,
                              rejections=rejections if retry_available else (*rejections, b"Login timed out"))
        except SerialLoginFailure as error:
            if not retry_available or error.marker != login_prompt:
                raise
            elapsed = time.monotonic() - submitted
            print(f"Debian restarted the serial login after {elapsed:.3f} host seconds. "
                  "Retrying once at the fresh prompt.", flush=True)
            serial.authenticating = False
        else:
            serial.authenticating = False
            print(f"Host monotonic serial authentication {time.monotonic() - submitted:.3f} s", flush=True)
            return


def measure_interactive_shell(serial):
    memory = serial.run("grep -E '^(MemTotal|MemAvailable):' /proc/meminfo")
    for match in re.finditer(rb"(MemTotal|MemAvailable):[ \t]+([0-9]+) kB", memory):
        print(f"Guest {match[1].decode('ascii')} {match[2].decode('ascii')} KiB", flush=True)
    samples = []
    for _ in range(5):
        start = time.monotonic()
        response = serial.run(r"printf '\n%s\n' SDX86_SHELL_OK")
        samples.append(time.monotonic() - start)
        if b"\r\nSDX86_SHELL_OK\r\n" not in response:
            raise RuntimeError("Missing interactive shell response")
    print(f"Interactive serial shell round trip, median {statistics.median(samples):.3f} s, "
          f"range {min(samples):.3f} to {max(samples):.3f} s", flush=True)

    for _ in range(3):
        serial.send(b"read first idle </proc/uptime; printf '\\n%s %s\\n' SDX86_CLOCK_START \"$first\"; "
                    b"sleep 5 && read last idle </proc/uptime && printf '\\n%s %s\\n' SDX86_CLOCK_END \"$last\"")
        serial.await_text(b"\r\nSDX86_CLOCK_START ", serial.command_timeout)
        first = float(serial.await_text(b"\n", serial.command_timeout).strip())
        host_start = time.monotonic()
        serial.await_text(b"\r\nSDX86_CLOCK_END ", serial.command_timeout)
        last = float(serial.await_text(b"\n", serial.command_timeout).strip())
        host_elapsed = time.monotonic() - host_start
        if last <= first:
            raise RuntimeError("Guest monotonic uptime did not advance")
        print(f"Five-second guest sleep: {last - first:.3f} guest s, {host_elapsed:.3f} host s", flush=True)


def measure_runtime_workloads(serial):
    workloads = (
        ("32 process launches", "for i in $(seq 32); do /bin/true || exit 1; done"),
        ("gzip of Debian Bash", "set -o pipefail; gzip -n -c /bin/bash | gzip -t"),
        ("SHA-256 of 4 MiB", "set -o pipefail; head -c 4194304 /dev/zero | sha256sum"),
    )
    for name, command in workloads:
        samples = []
        for _ in range(3):
            start = time.monotonic()
            serial.run(f"({command})")
            samples.append(time.monotonic() - start)
        print(f"Host monotonic {name}: median {statistics.median(samples):.3f} s, "
              f"range {min(samples):.3f} to {max(samples):.3f} s", flush=True)


def check_signed_apt(serial, mirror):
    source = shlex.quote("deb [arch=i386 by-hash=no signed-by=/usr/share/keyrings/debian-archive-keyring.gpg] "
                         f"file:{mirror} bookworm main")
    serial.run('apt_fixture=$(mktemp -d) && chmod 0755 "$apt_fixture"'
               ' && mkdir "$apt_fixture/lists"'
               f' && printf "%s\\n" {source} > "$apt_fixture/sources.list"')
    apt = ('apt-get -o Dir::Etc::sourcelist="$apt_fixture/sources.list" -o Dir::Etc::sourceparts=-'
           ' -o Dir::State::lists="$apt_fixture/lists" -o Acquire::Languages=none')
    serial.run(f"{apt} -o APT::Update::Error-Mode=any update")
    start = time.monotonic()
    serial.run(f"{apt} -y --no-install-recommends install hello=2.10-3"
               ' && test "$(dpkg-query -W hello | cut -f2)" = 2.10-3'
               ' && test "$(LC_ALL=C hello)" = "Hello, world!"')
    print("PASS APT authenticated the Debian archive and installed hello 2.10-3 i386", flush=True)
    print(f"Host monotonic authenticated APT install and run {time.monotonic() - start:.3f} s", flush=True)


def check_process_isolation(serial):
    fixture = Path(__file__).parent / "fixtures" / "debian-process-isolation.c"
    encoded = base64.b64encode(fixture.read_bytes()).decode("ascii")
    serial.run('isolation=$(mktemp -d)'
               f' && printf %s {encoded} | base64 -d > "$isolation/probe.c"'
               ' && gcc -O2 -Wall -Wextra -Werror "$isolation/probe.c" -o "$isolation/probe"'
               ' && "$isolation/probe"')
    serial.run("""runuser -u nobody -- sh -c 'test "$(id -u)" -ne 0 && test ! -r /etc/shadow'""")
    print("PASS private virtual memory across fork and unprivileged file permissions", flush=True)


def cold_boot(args, command, password, package, log, persisted, timeline=None, expected_host_key=None):
    network_error = None
    boot_start = time.monotonic()
    host_key = None
    with subprocess.Popen(command, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.STDOUT) as guest:
        startup = None if timeline is None else StartupTimeline(timeline, guest.pid, boot_start, persisted)
        serial = Serial(guest, log, password, args.command_timeout, startup)
        try:
            serial.await_text(b"sdx86-bookworm login:", args.boot_timeout)
            print("PASS cold boot reached Debian serial getty", flush=True)
            print(f"Host monotonic boot to getty {time.monotonic() - boot_start:.3f} s", flush=True)
            authenticate_serial(serial, password, args.auth_timeout, args.retry_serial_login_once)
            serial.run("test \"$(id -u)\" = 0 && test \"$(cat /etc/debian_version | cut -d. -f1)\" = 12")
            print("PASS authenticated Debian serial login", flush=True)
            if args.mac_file:
                address = expected_guest_mac(args.mac_file)
                serial.run(f'test "$(cat /sys/class/net/eth0/address)" = {address}')
                print(f"PASS Debian sees machine station address {address}", flush=True)
            if args.public_login and not (args.tap or args.tap_windows):
                serial.run("test ! -d /sys/class/net/eth0 && ! systemctl is-active --quiet ssh.service"
                           " && ! systemctl is-active --quiet sdx86-telnet.socket")
                print("PASS offline Debian boot with no Ethernet adapter or remote services", flush=True)
            if args.expect_serial_device_timeout is not None:
                serial.run('actual=$(systemctl show --property=JobRunningTimeoutUSec --value dev-ttyS0.device)'
                           f' && expected=$(LC_ALL=C systemd-analyze timespan {args.expect_serial_device_timeout}s'
                           " | sed -n 's/^[[:space:]]*Human:[[:space:]]*//p')"
                           ' && printf "ttyS0 device running timeout is %s\\n" "$actual"'
                           ' && test -n "$expected" && test "$actual" = "$expected"')
                print(f"PASS ttyS0 device running timeout is {args.expect_serial_device_timeout} s", flush=True)
            if args.expect_login_timeout is not None:
                serial.run("test \"$(awk '$1 == \"LOGIN_TIMEOUT\" {print $2}' /etc/login.defs)\""
                           f" = '{args.expect_login_timeout}'")
                print(f"PASS guest login timeout is {args.expect_login_timeout} s", flush=True)
            if persisted:
                serial.run("test \"$(cat /var/tmp/sdx86-persistence)\" = SDX86_STAGE2_DISK")
                print("PASS filesystem marker survived cold boot", flush=True)
                if expected_host_key is not None:
                    _, actual = public_key(serial.run("cat /etc/ssh/ssh_host_ed25519_key.pub")).split()
                    if actual != expected_host_key:
                        raise RuntimeError("The SSH host key changed across the cold boot")
                    print("PASS SSH host key survived cold boot", flush=True)
            else:
                if args.measure_interactive:
                    measure_interactive_shell(serial)
                serial.run("printf '%s\\n' SDX86_STAGE2_DISK > /var/tmp/sdx86-persistence && sync")
                compile_start = time.monotonic()
                serial.run("printf '%s\\n' '#include <stdio.h>' 'int main(void){puts(\"SDX86_NATIVE_GCC\");return 0;}' > /tmp/sdx86.c && gcc /tmp/sdx86.c -o /tmp/sdx86 && test \"$(/tmp/sdx86)\" = SDX86_NATIVE_GCC")
                print("PASS compiled and ran a C program inside Debian", flush=True)
                print(f"Host monotonic guest C compile and run {time.monotonic() - compile_start:.3f} s", flush=True)
                if args.check_process_isolation:
                    check_process_isolation(serial)
                if package is not None:
                    serial.run("stty -echo && : > /tmp/sdx86-package.b64")
                    encoded = base64.b64encode(package).decode("ascii")
                    for offset in range(0, len(encoded), 2048):
                        block = encoded[offset:offset + 2048]
                        serial.run(f"printf '%s' '{block}' >> /tmp/sdx86-package.b64")
                    serial.run("stty echo && base64 -d /tmp/sdx86-package.b64 > /tmp/sdx86-hello.deb"
                               f" && printf '%s  %s\\n' {HELLO_SHA256} /tmp/sdx86-hello.deb | sha256sum --check")
                    install_start = time.monotonic()
                    serial.run("dpkg --install /tmp/sdx86-hello.deb"
                               " && test \"$(dpkg-query -W hello | cut -f2)\" = 2.10-3"
                               " && test \"$(LC_ALL=C hello)\" = 'Hello, world!'")
                    print("PASS installed and ran Debian hello 2.10-3 i386", flush=True)
                    print(f"Host monotonic guest package install and run {time.monotonic() - install_start:.3f} s", flush=True)
                if args.signed_apt_mirror is not None:
                    check_signed_apt(serial, args.signed_apt_mirror)
                if args.measure_workloads:
                    measure_runtime_workloads(serial)
                if args.tap or args.tap_windows:
                    try:
                        serial.run("(test -d /sys/class/net/eth0 || modprobe ne io=0x300 irq=5)"
                                   " && ip link set eth0 up && ip addr add 192.0.2.2/30 dev eth0")
                        if not args.host_initiated_network:
                            serial.run("ping -I eth0 -c 3 -W 10 192.0.2.1")
                        if args.tap_windows:
                            ping = subprocess.check_output(
                                ["ping", "-S", "192.0.2.1", "-n", "3", "-w", "10000", "192.0.2.2"],
                                timeout=args.command_timeout)
                            print(ping.decode(errors="replace").strip(), flush=True)
                            # Windows can return success for a locally generated unreachable message.
                            if len(re.findall(rb"192\.0\.2\.2:[^\r\n]*\bTTL=\d+", ping, re.I)) != 3:
                                raise RuntimeError("Expected three IPv4 echo replies from the Debian guest")
                        else:
                            subprocess.run(["ping", "-I", args.tap, "-c", "3", "-W", "10", "192.0.2.2"],
                                           check=True, timeout=args.command_timeout)
                        if args.host_initiated_network:
                            print("PASS host ICMP echo requests received guest replies", flush=True)
                        else:
                            print("PASS ICMP reached the independent host and guest stacks", flush=True)
                        if args.telnet:
                            check_telnet("192.0.2.2", password, args.auth_timeout)
                        if args.ssh:
                            if args.public_login:
                                host_key = check_ssh_password(serial, password, args.auth_timeout)
                            else:
                                check_ssh(serial)
                    except (RuntimeError, OSError, subprocess.SubprocessError) as error:
                        network_error = error
                        print(f"FAIL Debian network exercise: {error}", file=sys.stderr, flush=True)
            serial.send(b"systemctl halt")
            serial.await_text(b"System halted", args.shutdown_timeout)
            print("PASS Debian completed shutdown", flush=True)
        finally:
            if guest.poll() is None:
                guest.kill()
            serial.reader.join(5)
            while not serial.chunks.empty():
                chunk = serial.chunks.get_nowait()
                if chunk:
                    serial.pending.extend(chunk)
            serial.record(bytes(serial.pending))
    return network_error, host_key


def positive_seconds(value):
    seconds = int(value)
    if seconds <= 0:
        raise argparse.ArgumentTypeError("expected a positive number of seconds")
    return seconds


def run_acceptance(args, password, package):
    with args.disk.open("rb") as source, args.copy.open("xb") as output:
        shutil.copyfileobj(source, output)
    command = guest_command(args)
    with args.log.open("xb", buffering=0) as log:
        timeline_file = args.startup_timeline.open("x", encoding="utf-8") if args.startup_timeline else nullcontext()
        with timeline_file as timeline:
            network_error, host_key = cold_boot(args, command, password, package, log, persisted=False, timeline=timeline)
            if args.reboot or args.reboot_offline:
                restart_args = args
                if args.reboot_offline:
                    restart_args = argparse.Namespace(**vars(args))
                    restart_args.tap = None
                    restart_args.tap_windows = None
                    restart_args.mac_file = None
                cold_boot(restart_args, guest_command(restart_args), password, None, log, persisted=True, timeline=timeline,
                          expected_host_key=host_key)
            if network_error is not None:
                raise network_error


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    engine = parser.add_mutually_exclusive_group(required=True)
    engine.add_argument("--cli", type=Path)
    engine.add_argument("--app", type=Path, help="Run the published standalone executable")
    engine.add_argument("--qemu", type=Path)
    parser.add_argument("--bios", required=True, type=Path)
    parser.add_argument("--disk", required=True, type=Path)
    parser.add_argument("--copy", type=Path,
                        help="Retain the writable guest disk at this new path; otherwise use a temporary copy")
    credentials = parser.add_mutually_exclusive_group(required=True)
    credentials.add_argument("--key", type=Path, help="Read the private qualification fixture credential")
    credentials.add_argument("--public-login", action="store_true", help="Use the official guest profile's public login")
    parser.add_argument("--log", required=True, type=Path)
    parser.add_argument("--startup-timeline", type=Path,
                        help="Write host receipt times for selected startup markers to a new JSONL file")
    network = parser.add_mutually_exclusive_group()
    network.add_argument("--tap", help="Linux TAP interface in a private network namespace")
    network.add_argument("--tap-windows", help="Dedicated TAP-Windows6 GUID with the isolated fixture subnet")
    parser.add_argument("--acknowledge-exposure", action="store_true", help="Confirm the qualification TAP is isolated")
    parser.add_argument("--mac-file", type=Path, help="Check the guest MAC against this host machine identity file")
    parser.add_argument("--host-initiated-network", action="store_true",
                        help="Use host-originated ICMP and client sessions on Windows TAP")
    parser.add_argument("--clock", choices=("deterministic", "realtime"), default="deterministic")
    parser.add_argument("--ssh", action="store_true", help="Check SSH using the selected profile's authentication")
    parser.add_argument("--telnet", action="store_true", help="Check authenticated Telnet on an isolated TAP")
    package_source = parser.add_mutually_exclusive_group()
    package_source.add_argument("--package", type=Path)
    package_source.add_argument("--signed-apt-mirror", metavar="GUEST_PATH",
                                help="Install hello from the staged signed Bookworm mirror (use the real-time clock)")
    parser.add_argument("--boot-timeout", type=positive_seconds, metavar="SECONDS",
                        help="Host seconds from launch to each login prompt (default: 5400)")
    parser.add_argument("--auth-timeout", type=positive_seconds, metavar="SECONDS",
                        help="Host seconds per login wait, including SSH key exchange (default: 900)")
    parser.add_argument("--timeout", type=positive_seconds, metavar="SECONDS",
                        help="Legacy host deadline for both boot and authentication unless set separately")
    parser.add_argument("--command-timeout", type=positive_seconds, default=1800, metavar="SECONDS",
                        help="Host seconds per serial command response wait or network check (default: 1800)")
    parser.add_argument("--shutdown-timeout", type=positive_seconds, default=1800, metavar="SECONDS",
                        help="Host seconds from halt request to guest shutdown (default: 1800)")
    parser.add_argument("--expect-serial-device-timeout", type=positive_seconds, metavar="SECONDS",
                        help="Verify the running timeout of the guest ttyS0 device job after each login")
    parser.add_argument("--expect-login-timeout", type=positive_seconds, metavar="SECONDS",
                        help="Verify the guest login.defs deadline after each login")
    parser.add_argument("--measure-interactive", action="store_true",
                        help="Measure serial shell responsiveness and guest sleep on the first boot")
    parser.add_argument("--measure-workloads", action="store_true",
                        help="Time fixed process launch, gzip, and SHA-256 workloads on the first boot")
    parser.add_argument("--check-process-isolation", action="store_true",
                        help="Verify private virtual memory across fork and unprivileged file permissions")
    parser.add_argument("--retry-serial-login-once", action="store_true",
                        help="Retry the fixture login once if Debian presents a new login prompt")
    restart = parser.add_mutually_exclusive_group()
    restart.add_argument("--reboot", action="store_true", help="Check persistence after a second cold boot")
    restart.add_argument("--reboot-offline", action="store_true",
                         help="Check persistence and offline operation after a network-enabled cold boot")
    args = parser.parse_args()
    args.boot_timeout = args.boot_timeout or args.timeout or 5400
    args.auth_timeout = args.auth_timeout or args.timeout or 900
    if (args.tap or args.tap_windows) and not args.acknowledge_exposure:
        parser.error("TAP qualification requires --acknowledge-exposure after verifying isolation")
    if args.ssh and not (args.tap or args.tap_windows):
        parser.error("--ssh requires an isolated TAP")
    if args.telnet and (not args.public_login or not (args.tap or args.tap_windows)):
        parser.error("--telnet requires a public guest profile and an isolated TAP")
    if args.host_initiated_network and not args.tap_windows:
        parser.error("--host-initiated-network requires --tap-windows")
    if args.reboot_offline and (not args.public_login or not (args.tap or args.tap_windows)):
        parser.error("--reboot-offline requires a public guest profile and an isolated TAP on the first boot")
    if args.tap_windows and (args.qemu or os.name != "nt"):
        parser.error("--tap-windows requires the native Windows CLI")
    if args.mac_file and (args.qemu or not (args.tap or args.tap_windows)):
        parser.error("--mac-file requires the managed CLI and an isolated TAP")
    if args.qemu and args.clock != "deterministic":
        parser.error("--clock realtime applies only to the managed CLI")
    if args.signed_apt_mirror is not None and not re.fullmatch(r"/[a-zA-Z0-9_./-]+", args.signed_apt_mirror):
        parser.error("--signed-apt-mirror expects an absolute guest path without spaces")
    if args.cli and shutil.which(args.dotnet) is None:
        parser.error("Could not find the requested .NET executable")
    password = b"turtel" if args.public_login else args.key.read_bytes().strip()
    if not args.public_login and (len(password) != 32 or any(byte not in b"0123456789abcdef" for byte in password)):
        raise ValueError("Expected the fixture's disposable console credential")
    package = args.package.read_bytes() if args.package else None
    if package is not None and hashlib.sha256(package).hexdigest() != HELLO_SHA256:
        raise ValueError("Expected Debian hello 2.10-3 i386")
    if args.copy is not None:
        run_acceptance(args, password, package)
    else:
        with tempfile.TemporaryDirectory(prefix="sdx86-debian-check-") as directory:
            args.copy = Path(directory) / "disk.img"
            run_acceptance(args, password, package)


if __name__ == "__main__":
    main()
