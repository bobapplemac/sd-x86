# Debian 12 i386 cold-boot fixture

The fixture uses the original Debian 6.1.0-47-686-pae kernel and modules, packaged GRUB 2.06-13+deb12u2, and a preinstalled Debian Bookworm userspace. Build on Linux x64 with IA32 userspace support, debootstrap, the Debian archive keyring, Python 3, e2fsprogs, OpenSSL and iproute2. Keep the raw disks, package archives, package cache and credentials in an ignored local directory.

## Archive inputs

| Input | Reference SHA-256 |
|---|---|
| `debootstrap_1.0.128+nmu2+deb12u2_all.deb` | `63f354316e9bbe747b143b7b0d83e5f237c90314a17734fba9ff202c2ef02760` |
| `debian-archive-keyring_2023.3+deb12u2_all.deb` | `f699e2f88dca05212f2a452b58475f2993cb6993dfbafb1d0205a3291eb8b4b8` |
| `linux-image-6.1.0-47-686-pae-unsigned_6.1.170-3_i386.deb` | `2645dcbbab250ec2694044e5cb1c3979270f9f20c90494f298311a50986f9750` |
| Unpacked stock `vmlinuz-6.1.0-47-686-pae` | `be44f030bfae26e411dce9a1cfe0dbabaee543d9bb9f55809b5c8451818d5c13` |
| Verified Bookworm package tarball used in the reference | `dff417be890423abb0221c4df620a1b74b999774c780b1e4c560cb8ec9cc99be` |
| `hello_2.10-3_i386.deb` | `1c85790d934517fc7ca4ca3207db85c3cd4aab4b795809d77c38a6fbf2e529b1` |

Extract the debootstrap and keyring archives into the same local sysroot using `dpkg-deb -x`. Extract Debian's i386 GRUB BIOS modules and Linux x64 `grub-mkimage` separately as described in the [reference engineering log](EngineeringLog.md). The original package tarball was authenticated by Debian's Bookworm release key `4D64FEC119C2029067D6E791F8D2585B8783D481`. The archive index inside that tarball authenticated the separate `hello` package. To collect the package set, run the following with absolute paths for the extracted `BOOTSTRAP`, fresh temporary `DOWNLOAD_ROOT` and new `PACKAGE_TARBALL`.

```sh
export DEBOOTSTRAP_DIR="$BOOTSTRAP/usr/share/debootstrap"
bash "$BOOTSTRAP/usr/sbin/debootstrap" --arch=i386 --variant=minbase --force-check-gpg \
  --keyring="$BOOTSTRAP/usr/share/keyrings/debian-archive-keyring.gpg" \
  --include=systemd-sysv,udev,kmod,initramfs-tools,cpio,openssh-server,iproute2,iputils-ping,ca-certificates,gcc,libc6-dev,binutils \
  --make-tarball="$PACKAGE_TARBALL" bookworm "$DOWNLOAD_ROOT" https://deb.debian.org/debian
```

Current archive updates can change this tarball. Preserve the validated tarball to replay the same package versions. Filesystem metadata, separate fixture credentials, initramfs and system keys can make separately built disks differ in bytes. The builder emits the package manifest and input digests.

## Build and boot

Use an isolated Linux root session for the offline build. The output directory must be fresh. The command uses the extracted `BOOTSTRAP`, verified `PACKAGE_TARBALL` and `KERNEL_DEB`, and packaged `GRUB_MODULES` and `GRUB_MKIMAGE`.

```sh
sudo unshare --mount --propagation private --net --uts --pid --fork --mount-proc -- \
  bash tools/build-debian-disk.sh "$BOOTSTRAP" "$PACKAGE_TARBALL" "$KERNEL_DEB" \
  "$GRUB_MODULES" "$GRUB_MKIMAGE" "$OUTPUT"
nasm -f bin -Wall -Werror -I src/SDx86-BIOS/ src/SDx86-BIOS/sd-x86-bios.asm -o "$ROM"
dotnet build SDx86.slnx -c Release
cp "$OUTPUT/bookworm-i386.img" "$DISPOSABLE_DISK"
dotnet src/SDx86.Host/bin/Release/net10.0/sd-x86.dll --bios "$ROM" --disk "$DISPOSABLE_DISK"
```

The fixture composes a gzip initramfs with `pata_legacy`, `ata_piix`, `sd_mod` and `ext4`. The first driver binds the SD-X86 legacy ATA channel. The second driver lets the same disk boot on the QEMU PC reference. GRUB uses the ext4 UUID, COM1 and the normal initramfs entry. The ext4 build disables the `metadata_csum_seed` and `orphan_file` features for GRUB compatibility. The system enables a stock serial getty and disables password and root SSH authentication. Use the fixture's generated local console credential and keep it outside transcripts. There is no stock kernel configuration or source delta.

The managed interpreter may take many wall-clock minutes in stock kernel arithmetic before launching the first userspace process. The QEMU reference and measured managed progress are recorded in the [engineering log](EngineeringLog.md).

## Acceptance checks

Use `tests/check-debian-console.py` to boot a new writable copy of the golden disk, authenticate at the serial console, compile and run a C program, and shut down. The optional `--package` exercises offline installation of the verified Debian `hello` archive. With `--reboot`, a fresh VM reopens the same disk and verifies a file from the first boot. The command accepts a private fixture console credential file. If the root builder and the test run under different users, transfer the file to the test account with mode 0600 and leave both paths outside Git.

```sh
python3 tests/check-debian-console.py \
  --cli src/SDx86.Host/bin/Release/net10.0/sd-x86.dll --bios "$ROM" \
  --disk "$OUTPUT/bookworm-i386.img" --copy "$NEW_DISPOSABLE_DISK" \
  --key "$LOCAL_KEY" --log "$NEW_TRANSCRIPT" --package "$HELLO_DEB" --reboot
```

The harness accepts `--clock deterministic` (default) and `--clock realtime`. Run real-time acceptance with one emulated guest per physical host. [Validation scheduling convention](ValidationStrategy.md#scheduling-qualification-runs)

The network checks bind the stock Debian `ne` module at 300h and IRQ5 and configure 192.0.2.2/30. They exercise IPv4 and ICMP in both directions. The optional SSH checks use ephemeral client keys and verify the two host keys. The independent SSH peer accepts only the test command and client key at 192.0.2.1:2222. The host needs OpenSSH client tools, Python Paramiko and `ping`.

### Host-side test deadlines

The harness measures these finite deadlines with the host clock. Each applies again on a persistence reboot.

| Option | Default host seconds | What it bounds |
|---|---:|---|
| `--boot-timeout` | 5,400 | Guest process launch to the serial login prompt, including firmware, GRUB and startup before systemd queues the device job. |
| `--auth-timeout` | 900 | Each wait for the password prompt or authenticated shell. The optional fresh-getty retry uses this same budget per wait. |
| `--command-timeout` | 1,800 | Each serial command response wait and host network check. |
| `--shutdown-timeout` | 1,800 | Halt request to the guest shutdown marker. |

Set specific host limits when replaying on slower hosts. The legacy `--timeout` supplies a shared boot and authentication budget where the specific options are omitted. `--expect-serial-device-timeout` and `--expect-login-timeout` verify guest settings after login. They are independent of the host test budgets.

### debian-stock profile

The distribution profile allows more time for Debian to discover the serial device and finish interactive login on slower hosts or under variable host load. These settings govern guest operation. CPU qualification uses architectural regressions and separate measured evidence.

| File | Guest setting |
|---|---|
| `/etc/systemd/system/dev-ttyS0.device.d/90-serial-job-timeout.conf` | `[Unit]` drop-in with `JobRunningTimeoutSec=900s` |
| `/etc/login.defs` | `LOGIN_TIMEOUT 600` |

The device timer starts when the queued job begins running. The login deadline applies to the stock Debian `login(1)`. Keep the same defaults in the future optimized `debian` profile unless subsequent operating evidence justifies a change. [systemd 252 unit settings](https://www.freedesktop.org/software/systemd/man/252/systemd.unit.html#JobTimeoutSec=) · [Debian Bookworm login.defs](https://manpages.debian.org/bookworm/login/login.defs.5.en.html)

Build from the verified Debian package inputs in the same private namespaces as above. The builder installs both settings in the unpacked root before assembling the disk. Its output is `$OUTPUT/bookworm-i386.img`.

```sh
sudo unshare --mount --propagation private --net --uts --pid --fork --mount-proc -- \
  bash tools/build-debian-disk.sh --profile debian-stock "$BOOTSTRAP" "$PACKAGE_TARBALL" \
  "$KERNEL_DEB" "$GRUB_MODULES" "$GRUB_MKIMAGE" "$OUTPUT"
```

To reproduce the profile from the exact qualification image, use `python3 tools/prepare-turtel-debian.py --profile debian-stock "$STOCK_DISK" "$PROFILE_DISK"`. The tool writes a fresh derivative and verifies the stock digest. The original fixture and historical 300/180-second Turtel image remain separate. In the [serial acceptance command](#acceptance-checks), supply the profile image as `--disk`, use the matching local console credential, and add `--clock realtime --expect-serial-device-timeout 900 --expect-login-timeout 600`.

#### Real-time verification

The real-time harness passed with default host budgets on native Windows x64 using the qualification-image derivative, and on Ubuntu 24.04 WSL2 using a fresh package-built image. Both offline boots reached GRUB, authenticated at the serial console, read the running device deadline and the configured login deadline, compiled and ran C, and shut down through systemd. Getty appeared after 830.812 and 873.853 host seconds, respectively. Authentication took 66.531 and 71.806 host seconds. These times describe the observed runs.

E2fsprogs 1.47.0 verified the exact configuration and clean ext4 on both templates. It also read the saved marker and verified ext4 on both closed boot disks. The original stock and historical Turtel template hashes matched their recorded values. The original builder invocation still prepares a separate 300/180-second image.

| Run | Template SHA-256 | Startup timeline SHA-256 | Serial transcript SHA-256 |
|---|---|---|---|
| Windows derivative | `ec8b3176e362cfc4b6c036e6b87ecf5095cfef2125a089c3cb892d02867deb29` | `99e8c5cb2fd0ee53c8d7c807a5978ec3bc083718d38575ce5dfc6fec48d3cb2d` | `59eefcff69ba959fb81082330b3205ff22d6447c85636e76e40ddd23759824a1` |
| WSL2 fresh build | `f1fe781c8efadc71fe9817500d10d3b7a8704d5af11e10a4ec427e5d22d79ef0` | `2ae420a0b508b1b3d79915948fb23f055916bbbbf8eefc74425482c19f972abc` | `02a05c5a5d7b631cd4c504427615eec7b51c6a01dd6e9ef4196ca9241dba6967` |

### Serial-device timeout experiment

The timeout-adjusted experiment uses a disposable derivative of the default Debian image. Add `/etc/systemd/system/dev-ttyS0.device.d/90-serial-job-timeout.conf` to the derivative's root filesystem with the following contents.

```ini
[Unit]
JobRunningTimeoutSec=300s
```

Systemd 252 applies the 90-second manager default to device job runtime and loads per-device drop-ins. This override is scoped to `dev-ttyS0.device`. Use the adjusted image as `--disk`, a new copy path, and `--clock realtime --expect-serial-device-timeout 300 --startup-timeline NEW_TIMELINE` with the same acceptance options. The timeout check reads the live systemd unit property after each login, including the persistence reboot. Report this result separately from the default image. [Systemd 252 unit settings](https://www.freedesktop.org/software/systemd/man/252/systemd.unit.html#JobTimeoutSec=) and [device unit loading](https://github.com/systemd/systemd/blob/v252/src/core/device.c#L107-L147).

The minimal fixture has no system bus socket. The root console uses `systemctl show --property=JobRunningTimeoutUSec --value dev-ttyS0.device` to query PID 1 through its private socket. The check compares the reported value with the duration formatted by the fixture's `systemd-analyze timespan`. [Systemd 252 manager connection](https://github.com/systemd/systemd/blob/v252/src/shared/bus-util.c#L183-L210) and [duration formatting](https://github.com/systemd/systemd/blob/v252/src/shared/bus-print-properties.c#L89-L104).

For the measured derivative, the stock raw disk had one Linux partition beginning at LBA 2,048 and extending for 3,145,728 sectors of 512 bytes. Extract the partition to a new file, create the drop-in with `debugfs -w`, and reassemble it with the first 1,048,576 original bytes. Verify ext4 before and after with `e2fsck -fn`, check the drop-in bytes and compare the unmodified boot prefix. The source image SHA-256 was `706406e76cc9ac5dac2b5c027a78a2320258ed75e005c470368c450ac6a608de` before and after preparation. The adjusted image SHA-256 was `cf78ab58bbc5db65a8b9e0f2d17c2198c92e13baf4057a7e8673e9c0c447c7e3`. That digest identifies the prepared copy. Separate ext4 edits can produce different metadata and image digests.

A raw comparison of the templates found nine changed 4 KiB ext4 blocks. E2fsprogs 1.47.0 mapped six to filesystem metadata and three to the existing systemd unit directory, the new device drop-in directory and the drop-in file. The original boot prefix includes GRUB and its embedded configuration. This layout has no separate in-guest `/boot/grub/grub.cfg` to compare.

The adjusted replay can use `--retry-serial-login-once` to send the same fixture credential once more if Debian presents a fresh login prompt. Credential rejection ends the test immediately. The original experiment allowed 300 host seconds per password submission. Use `--auth-timeout 300` to reproduce that host budget. The harness reports host elapsed time for those observations and suppresses authentication output from the transcript.

Read-only inspection of the stock filesystem identifies yescrypt as the root credential's hash algorithm and `LOGIN_TIMEOUT` as 60 seconds. The initial adjusted Windows journal recorded a serial getty restart after the password prompt. The retry option exercises the existing guest login policy on a fresh prompt. [Adjusted qualification evidence](QualificationMatrix.md#timeout-adjusted-debian-real-time).

### Turtel real-time configuration

The permanent compatibility reference is the default image with its 90-second device job deadline and 60-second login deadline. The device-only derivative and its results are preserved separately. The Turtel real-time fixture is a new derivative of the default image with two configuration differences.

| File | Setting | Purpose |
|---|---|---|
| `/etc/systemd/system/dev-ttyS0.device.d/90-serial-job-timeout.conf` | `JobRunningTimeoutSec=300s` | Gives udev time to discover the serial device. |
| `/etc/login.defs` | `LOGIN_TIMEOUT 180` | Gives the stock console login and PAM authentication more time. |

The fixture carries Debian `login` version `1:4.13+dfsg1-1+deb12u2` and systemd `252.39-1~deb12u2`. The serial-getty service binds to the tty device, starts after the device and user-sessions ordering dependencies, and invokes the usual login program through agetty. Debian's login process reads `LOGIN_TIMEOUT`, arms its alarm before initializing PAM, and cancels it after successful authentication. Its alarm handler reports the observed timeout and exits. Systemd then restarts the getty under its existing policy. The 180-second value is a finite allowance for the measured 65–66 host seconds before getty restarted in the device-only replays. It applies to programs using this fixture's stock `login(1)` configuration. [Debian login source](https://sources.debian.org/src/shadow/1%3A4.13%2Bdfsg1-1%2Bdeb12u2/src/login.c/), [Debian login.defs reference](https://manpages.debian.org/bookworm/login/login.defs.5.en.html), and [systemd serial-getty unit](https://github.com/systemd/systemd/blob/v252/units/serial-getty%40.service.in).

Prepare the derivative offline under Linux or WSL2 with Python 3 and e2fsprogs. Supply the qualified stock disk and a fresh regular-file output path. The tool checks the stock digest, copies the embedded GRUB region, edits the extracted ext4 partition, checks it before and after editing, and verifies the existing password database, login executable, PAM files, serial-getty unit, kernel and initramfs byte for byte. The configured template stays offline. Each acceptance run uses a fresh writable copy. The first prepared template SHA-256 is `a0569d90a3738d3aea80892f8761fb2e18d39a9d310f8cfb6b5697e25b7bc9b9`. Independently prepared copies can have different ext4 metadata.

```sh
python3 tools/prepare-turtel-debian.py "$STOCK_DISK" "$TURTEL_TEMPLATE"
```

Use the same Debian acceptance command and native TAP setup with `--disk TURTEL_TEMPLATE --clock realtime --expect-serial-device-timeout 300 --expect-login-timeout 180 --measure-interactive --ssh --reboot`. The harness verifies both timeouts after each login. The first boot measures five serial shell round trips and compares guest uptime with host monotonic elapsed time across three five-second guest sleeps.

After the guest shuts down for the second time, independently check the marker in the closed disk. Use a fresh scratch file for the extracted partition. The expected marker is `SDX86_STAGE2_DISK`. The filesystem check is read-only.

```sh
dd if="$CLOSED_DISPOSABLE_DISK" of="$SCRATCH_EXT4" bs=4M iflag=skip_bytes,count_bytes \
  skip=1048576 count=1610612736 conv=excl status=none
debugfs -R 'cat /var/tmp/sdx86-persistence' "$SCRATCH_EXT4"
e2fsck -fn "$SCRATCH_EXT4"
```

### Linux TAP

Enter a private namespace with `unshare --user --map-root-user --net -- bash`. In that namespace create the TAP with the commands below, then add `--tap sdx86-tap --ssh` to the acceptance command. Closing the namespace removes the transient TAP.

```sh
ip tuntap add dev sdx86-tap mode tap
ip link set dev sdx86-tap up
ip addr add 192.0.2.1/30 dev sdx86-tap
```

For a raw frame check in that namespace, use `tests/check-linux-tap.py sdx86-tap --cli CLI --clock MODE`. The test compares both frames with an independent Linux packet socket.

### Native Windows TAP

Select a dedicated TAP-Windows6 adapter by its interface GUID. In an administrator session configure only that interface with IPv4 address 192.0.2.1/30 and no default gateway. Leave it unbridged. Add `--tap-windows ADAPTER_GUID --ssh` to the acceptance command. A direct CLI boot takes `--network tap-windows:ADAPTER_GUID`. Under a default inbound block policy, permit the guest's ICMPv4 echo requests and the reverse SSH peer's TCP port 2222 only on that adapter, from 192.0.2.2 to 192.0.2.1. Remove the two temporary rules after the tests. The qualification adapter was classified Public.

For the independent frame and handle-reuse probe, close any VM using the adapter. Assemble `tests/fixtures/windows-tap-arp.asm` with `nasm -f bin`, then run `tests/check-windows-tap.py --rom ROM --cli CLI --adapter ADAPTER_GUID --host-mac ADAPTER_MAC --clock MODE` with native Windows Python. It uses Windows IP Helper's ARP request and the guest NE2000 ROM's frame reply. The guest checks the host hardware address and the host checks the guest address. The CLI reaches its step limit and closes the handle before the probe opens the same TAP again. [Windows SendARP API](https://learn.microsoft.com/en-us/windows/win32/api/iphlpapi/nf-iphlpapi-sendarp).

### QEMU reference

For the independent reference, use `--qemu PATH_TO_QEMU_SYSTEM_I386` instead of `--cli` and pass the packaged SeaBIOS ROM with `--bios`. The reference uses its own Pentium II, PIIX ATA and ISA NE2000 implementations and the same original Debian guest software.
