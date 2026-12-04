# Guest profiles and Phase 4 qualification

Phase 4 builds on the accepted [Phase 3 workflow](Build.md) at `0cbe7af` and the existing [qualification records](QualificationMatrix.md). Run performance comparisons serially. Real-time acceptance uses one emulated guest per physical host, including across Windows and WSL2. [Validation scheduling](ValidationStrategy.md#scheduling-qualification-runs)

The original stock qualification disk, the historical 300/180-second derivative and the Phase 3 cache-replay disk were read back and matched their recorded SHA-256 values. The Git comparison against `0cbe7af` also matched the production source, test fixtures and historical Debian, hardware qualification and execution performance records. [Historical Debian fixtures](DebianFixture.md#turtel-real-time-configuration)

## Build and boot

| Profile | Build target | Contents |
|---|---|---|
| `busybox` | `make busybox` | Linux 6.1.175 and BusyBox 1.36.1 in RAM, with serial and Telnet login. |
| `debian-stock` | `make debian-stock` | Debian 12 i386 with the official 686 PAE kernel, ext4, GCC and apt/dpkg, with serial, Telnet and SSH login. |
| `debian` | `make debian` | Recommended for everyday use. The same Debian userspace with Linux 6.1.175 configured for the SD-x86 motherboard. |
| `debian-fast` | `make debian-fast` | Performance-first Linux 6.1.175 and Debian 12 for trusted lab use, with deliberately reduced kernel hardening. |

`make images` builds all four guest disks and the BIOS. Copy `artifacts/PROFILE/disk.img` to a new writable disk for each machine. For example, run the commands below on Linux after building `debian-stock`. Use `artifacts/win-x64/sd-x86.exe` as the executable on Windows.

For packaged use, the [native launcher](QuickStart.md) creates and reopens the writable copy and keeps the machine's settings and MAC with its disk.

```sh
mkdir -p machines
cp --no-clobber artifacts/debian-stock/disk.img machines/debian-stock.img
artifacts/linux-x64/sd-x86 --bios artifacts/bios/sd-x86-bios.bin \
  --disk machines/debian-stock.img --clock realtime
```

The BusyBox disk loads a RAM filesystem. Use `--kernel` and `--initrd` with its `bzImage` and `initramfs.cpio.gz` for optional direct boot. Files written to BusyBox during a session reside in RAM. The Debian profiles mount a writable ext4 root filesystem. Shut down a guest cleanly before closing the host executable or reusing the disk.

The [Bookworm i386 package reference](guest-profiles/debian-bookworm-packages.tsv) lists the 182 shared Debian packages and versions from the pinned 2026-11-23 snapshot. The `debian-stock` manifest adds `linux-image-6.1.0-47-686-pae-unsigned` version `6.1.170-3`. The packaged `installed-packages.txt` files carry the complete lists for each image. [Builder inputs and provenance](Build.md#container-builds)

The first network-disabled BusyBox replay matched the kernel, configuration and license files. The initramfs and disk hashes differed. A comparison of the decompressed CPIO archives isolated the change to modification times on `/etc/passwd`, `/etc/group`, `/etc/shadow`, `/etc/inittab` and `/etc/rcS`. The profile builder now sets those times to the same `SOURCE_DATE_EPOCH` as the BusyBox executable and `/init`. [Initramfs builder](../tools/build-stage1-fixtures.sh)

Two independent builds after that change used the pinned Docker toolchain and cached archives with networking disabled. They matched byte for byte on the disk (`1fdc5da1efbc20e8e4659e734439e3f83feddbe1b63efabf98c292790c394d91`), kernel, initramfs (`b7270585f8eb2734fc4c245e6560151641021dd11dc19ccf7a3ac317450d23a9`), configuration and license files. Compared with the previous build, the kernel and the disk's first MiB match exactly, and the decompressed initramfs differs only in those five CPIO timestamp fields. The build log is `.build/phase4/busybox-normalized-rebuild.log`.

| Resolved configuration | SHA-256 |
|---|---|
| BusyBox profile Linux | `513fe28784fb4273c251a9a49846c799fbc3d8935e3cb0095dd87f56752d717f` |
| BusyBox applets | `8caf4a7107eb2e98ed9aa26493929a37781b7235e4e86c957b758035b2ed2f6c` |
| Debian stock kernel | `61c9c9570175f7d142bfd7a579135ecf169befb8183e9e2860a17a3d81f9959a` |
| Tailored Debian kernel | `1c1fbf8a96bc9911bc0f69ba8d06bdcbf315cbaef31dda6601c1ae614cf4d301` |

## Login and networking

Use the [networking guide](Networking.md) to set up and inspect a dedicated host link. The machine keeps its MAC in `machine.conf`. Every TAP launch requires explicit exposure acknowledgement, and bridged and NAT setup also require acknowledgement.

The profiles use the public lab account `root` with password `turtel`. The BIOS boot command above leaves the machine offline. Attach a dedicated host-only adapter with `--network tap:INTERFACE` on Linux or `--network tap-windows:GUID` on Windows, together with `--acknowledge-exposure`. Configure the guest interface with `ip link set eth0 up` and `ip addr add 192.0.2.2/30 dev eth0`. Use `telnet 192.0.2.2` on any profile or `ssh root@192.0.2.2` on a Debian profile. Telnet sends passwords and session contents in cleartext. Keep these public-credential images on an isolated lab network. External exposure would let any reachable party try the published root password, and `debian-fast` provides fewer defenses if guest software is compromised. Keep it offline or use a trusted, isolated lab network. [Host TAP setup](Networking.md)

Each Debian disk creates an OpenSSH Ed25519 host key the first time it boots with Ethernet enabled. OpenSSH reuses that key on subsequent boots of the same disk. Start new machines from the pristine image to create separate identities. Clients need Ed25519 host-key support. OpenSSH still supports additional host keys through `HostKey` configuration. [OpenSSH key generation](https://manpages.debian.org/bookworm/openssh-client/ssh-keygen.1.en.html) · [OpenSSH host-key configuration](https://manpages.debian.org/bookworm/openssh-server/sshd_config.5.en.html#HostKey)

Use `--clock realtime` for the first network-enabled boot of a new disk. Fresh deterministic boots are designed to replay the same virtual hardware inputs, so independent host-key generation in that mode is unverified. Later deterministic boots can use the host key already stored on that disk. [Clock modes](ClockModes.md)

## Guest timeouts and host deadlines

All Debian profiles give `dev-ttyS0.device` a `JobRunningTimeoutSec=900s` systemd drop-in and set `LOGIN_TIMEOUT=600` in `/etc/login.defs`. These guest settings allow time for device discovery and normal login on slower or busy hosts. Qualification records boot and login duration descriptively. Earlier qualification used separate unmodified and 300/180-second fixtures. [Stock fixture and timeout evidence](DebianFixture.md#debian-stock-profile)

`tests/check-debian-console.py` has separate host-monotonic deadlines for boot (5,400 seconds), authentication (900 seconds per wait, including SSH key exchange), command response (1,800 seconds, including the SSH command and its exit status), and shutdown (1,800 seconds). Override them with `--boot-timeout`, `--auth-timeout`, `--command-timeout` and `--shutdown-timeout`. `--expect-serial-device-timeout 900 --expect-login-timeout 600` checks settings inside the guest. For a distribution image, use `--public-login` and a fresh `--copy` path. [Acceptance commands](DebianFixture.md#acceptance-checks)

For a measured cold boot, select the published executable with `--app` and pass `--measure-interactive --startup-timeline NEW_LOG`. The harness measures the guest C build and, when `--package` supplies the pinned i386 `hello` package, times its installation and execution after the transfer to the guest. This keeps the serial transfer out of the package workload measurement. `--reboot` checks ext4 persistence after a new cold boot and checks the SSH host key when the first boot exercised SSH. Use `--reboot-offline` to include an offline boot after the initial TAP run on the same writable disk. [Acceptance harness](../tests/check-debian-console.py)

### Reproduce the profile checks

From the repository root, use fresh output names. On Linux, run the Debian command in the private TAP namespace with Paramiko 2.12 or later installed and `HELLO_DEB` pointing to the pinned package. [Private TAP setup](DebianFixture.md#linux-tap) · [Pinned package](DebianFixture.md#archive-inputs) · [Paramiko transport configuration](https://docs.paramiko.org/en/stable/api/client.html#paramiko.client.SSHClient.connect)

```sh
mkdir -p .build/profile-checks
python3 tests/check-debian-console.py --app artifacts/linux-x64/sd-x86 \
  --bios artifacts/bios/sd-x86-bios.bin --disk artifacts/debian/disk.img \
  --copy .build/profile-checks/debian.img --log .build/profile-checks/debian.log \
  --startup-timeline .build/profile-checks/debian.jsonl --public-login \
  --clock realtime --tap sdx86-tap --acknowledge-exposure --telnet --ssh --reboot-offline \
  --expect-serial-device-timeout 900 --expect-login-timeout 600 \
  --measure-interactive --package "$HELLO_DEB"

python3 tests/check-stage1-fixture.py artifacts/busybox --app artifacts/linux-x64/sd-x86 \
  --bios artifacts/bios/sd-x86-bios.bin --boot-disk artifacts/busybox/disk.img \
  --public-login --clock deterministic --log .build/profile-checks/busybox.log
```

Select `artifacts/debian-stock/disk.img` to exercise the official kernel. For deterministic offline Debian, use `--clock deterministic` and omit `--tap`, `--telnet`, `--ssh` and `--reboot-offline`. For Windows, use `artifacts/win-x64/sd-x86.exe` and replace the Debian harness's `--tap sdx86-tap` with `--tap-windows GUID`. [Windows TAP configuration](DebianFixture.md#native-windows-tap)

For BusyBox real-time acceptance, use `--clock realtime --timeout 600`. Run once offline, then in the private TAP namespace with `--network tap:sdx86-tap --acknowledge-exposure` to check authenticated Telnet. On Windows, use `--network tap-windows:GUID` for the TAP check. For the offline direct boot check, omit `--bios` and `--boot-disk`.

## Tailored Debian kernel

The candidate uses conventional paging, one processor, the PIC, and built-in ISA ATA, ext4, serial and optional NE2000 support. GRUB loads the kernel, which mounts the root disk directly. The kernel omits loadable modules and the initramfs. The fragment includes common facilities such as nftables filtering, loop devices and FUSE as built-ins. The configuration keeps the official kernel's 250 Hz timer choice. The builder extracts the official PAE configuration from the pinned Debian archive, clears its module selections, and applies the fragment to upstream Linux. It checks the resolved options and records the compiler versions and source and output hashes. [Kernel fragment](../tools/guest-config/debian-kernel.config) · [Kernel builder](../tools/build-debian-kernel.sh)

The standard guest's 256 MiB of RAM fits in the tailored kernel's directly mapped memory. Turtel supports both conventional paging and PAE, so either official kernel can run on the same processor. Disabling APIC, machine-check support, PCI, USB, ACPI and EFI in the tailored kernel follows the CPU and motherboard specifications. [Processor profile](ProcessorProfile.md) · [Motherboard and host specification](DevelopmentSpecification.md#motherboard-and-host) · [Project charter](ProjectCharter.md)

An initial `i386_defconfig` bring-up disk at `2fe4ddc9a25165fc42431cbaf6ad104fbf7e48fd3fbe68662bb84fbadffb99f6` reached getty in 173.516 host seconds on native Windows in deterministic mode. Authentication took 41.750 seconds, median shell response took 0.063 seconds, and C compilation and execution took 12.016 seconds. It reported 244096 KiB total and 222544 KiB available. BIOS/GRUB boot, offline serial authentication, the guest timeout settings, Debian `hello` package installation, and clean shutdown passed. This build inherited upstream defaults that disabled crypto self-tests, AppArmor, hardened usercopy and allocation initialization. The Debian-based build supersedes it for qualification.

The resolved Debian-based configuration keeps crypto self-tests enabled and retains AppArmor, Yama, compiler hardening and allocation initialization. Linux page-table isolation depends on PAE for 32-bit x86, so that mitigation is unavailable in the conventional paging configuration. The guest uses x86 privilege levels and page permissions for process isolation. Workloads that require optional Debian kernel modules such as generic ECDH or GCM use `debian-stock`. The stock and tailored userspace package manifests match. [Linux page-table isolation configuration](https://github.com/torvalds/linux/blob/v6.1/arch/x86/Kconfig#L2268)

The Debian-based candidate built from the verified caches with SHA-256 `d3445e31592ad1d87e428d8050b1dd4ca18ff4fd0db4098ab78c346fa51af9da` for the disk and `c8f8be5776a290325108726b0282cefee0295ba87520061ce9d6ed96bd107a0b` for `bzImage`.

The tailored gzip kernel is 6,693,376 bytes. The official xz kernel is 5,755,392 bytes, and Linux reports freeing another 6,464 KiB of initrd pages after booting it. The tailored boot loads one compressed image and mounts the root filesystem directly. Both kernels use a 250 Hz tick configuration and enable the kernel crypto self-tests.

In the isolated Windows real-time TAP runs on the rebuilt images, GRUB became ready at about 3.27 host seconds in both cases. The first kernel message reached serial at 32.359 host seconds for `6.1.175-sdx86` and 152.672 host seconds for Debian `6.1.0-47-686-pae`. On WSL2, the corresponding first messages arrived at 33.176 and 153.723 host seconds. The interval covers GRUB disk reads, decompression and kernel startup before the first logged message.

In the first isolated Windows real-time boot of the Debian-based image, Linux detected the ISA NE2000 at guest monotonic 18.490 s. The last EVM message arrived at 19.329 s, the kernel reported its random generator initialized at 79.681 s, and the next recorded kernel milestone was the unused-clock pass at 416.218 s. The direct ext4 mount followed at 416.344 s. This locates a remaining interval in late kernel initialization before the root mount. The serial timestamps alone cannot identify the work performed during that interval.

### Kernel initialization diagnostics

Two Windows deterministic diagnostic boots enabled `initcall_debug` and `loglevel=8` in GRUB on disposable copies. Each kept its published kernel and root filesystem. In the pinned Linux 6.1.175 source, `crypto_algapi_init` starts and waits for built-in cryptographic self-tests. Its recorded duration covers the whole call and leaves individual algorithm costs unresolved. [Linux crypto initialization](https://github.com/torvalds/linux/blob/v6.1/crypto/algapi.c#L1163-L1216)

| Kernel | Certificate loading (guest s) | Crypto self-test initialization (guest s) | First userspace (guest s) |
|---|---:|---:|---|
| `debian-stock` | 4.722820 | 26.431039 | 42.712877, initramfs `/init` |
| `debian` | 0.004864 | 45.028280 | 53.104203, root filesystem `/sbin/init` |

The stock kernel loaded its build-time X.509 signing certificate in this diagnostic. The tailored kernel has no additional built-in trust keys configured. The two userspace markers represent different boot stages. The getty measurements below compare the full paths to a login prompt.

The diagnostic transcripts under `.build/phase4/` have SHA-256 `43252a5316c0dbf4a6ef1192f1909ef6ce90ba9a9c49bfbc06690b7f00871b48` for `debian-stock-win-deterministic-initcall.log` and `33df21eb980f55ccd4d82a0d85c852944be8ea655b1866cf4459aa8c3cb9776a` for `debian-win-deterministic-initcall.log`.

## Performance-first Debian lab profile

`debian-fast` builds the same pinned upstream Linux version from `i386_defconfig` with a separate fragment. GRUB loads its LZ4-compressed kernel, which mounts the ext4 root filesystem directly. The artifact includes the resolved configuration and its delta from the upstream default. Keep the accepted `debian` image for everyday use. [Kernel fragment](../tools/guest-config/debian-fast-kernel.config) · [Reconstruction and measurements](DebianFastResearch.md)

The lab configuration disables AppArmor and Yama, kernel auditing, hardened usercopy and fortified kernel calls, the kernel stack protector, default zeroing of allocations, and kernel address randomization. These changes remove policy enforcement, forensic records and defenses against kernel bugs. The kernel still enforces process address spaces, Unix permissions and seccomp filters.

The lab kernel also skips the kernel crypto API's startup self-tests. Userspace SSH and APT still use their normal cryptography and authentication. The shared Debian userspace, console password checking and SSH host-key generation use the existing profile mechanisms. [Linux security configuration](https://github.com/torvalds/linux/blob/v6.1/security/Kconfig) · [Debian archive authentication](https://manpages.debian.org/bookworm/apt/apt-secure.8.en.html)

Built-in ISA ATA, ext4, serial, IPv4, IPv6 and optional ISA NE2000 remain available. This kernel omits packet filtering, VPN facilities provided by IPsec, and network filesystems. Those features and the additional kernel defenses are available through the existing Debian profiles.

The selected image passed authenticated serial, Telnet and password SSH checks on native Windows x64 and Ubuntu WSL2 in both clock modes. Each isolated TAP run was followed by an offline cold boot that checked disk persistence and retained the same SSH host identity. An offline Windows real-time test also verified the signed Bookworm index and installed and ran a Debian package through APT. The guest uses a 900-second serial-device allowance and a 600-second login allowance. [Selected-image qualification](DebianFastResearch.md#selected-image-qualification)

## Official Debian kernel comparison

The first comparison uses the two official i386 `6.1.170-3` kernel packages with the same Bookworm package inputs, guest timeout settings, RAM configuration, BIOS and published host executable. The Debian kernel flavors have configuration differences beyond paging. The comparison measures the effect of switching official flavors as shipped.

The unsigned `6.1.0-47-686` package has SHA-256 `625458620accbbce334c0ed8d093c5e2cb3a3fac705208d6150f9d793c3551aa`. Its Debian snapshot file identifier is `ab3947392ed8092ed7ff8592826cb94cae5ca346`. The Bookworm security signing key `B0CAB9266E8C3929798B3EEEBDE6D2B9216EC7A8` verified the 2026-05-10 `InRelease`. Its SHA-256 entry authenticated the i386 package index, and that index authenticated the package. Use `tools/build-debian-disk.sh --profile debian-stock --kernel-variant official-686` with the package and a fresh output directory in the documented isolated build namespace. [Debian kernel package listing](https://packages.debian.org/bookworm/kernel/) · [Debian security snapshot](https://snapshot.debian.org/archive/debian-security/20260511T000000Z/dists/bookworm-security/) · [Historical PAE reference](DebianFixture.md#archive-inputs)

Run the [Debian acceptance harness](DebianFixture.md#acceptance-checks) with `--app`, `--clock deterministic`, `--measure-interactive`, and the 900/600 expected guest settings against a fresh copy of each disk. Use each disk's own build credential. The harness reports boot and authentication times, guest total and available memory, serial shell latency, and the host time for the same C compile and run.

The comparison disks had identical installed-package manifests after excluding the kernel package. The PAE disk is the Phase 3 cache replay at `a1588faf983f02a9bf22a49eae9438c2cdd523ad21fce6ecbbc54f86a933942f`. The independently built 686 disk is `4dc279faba9317589f26fecf80d8ca8670a796aae529adb18b333a6b09f12e24`.

| Native Windows x64, deterministic | Getty (host s) | Authentication (host s) | Shell round trip median (host s) | C compile and run (host s) | Guest total / available (KiB) |
|---|---:|---:|---:|---:|---:|
| Official 686 PAE | 521.438 | 41.312 | 0.078 | 14.093 | 243468 / 216836 |
| Official 686 non-PAE | 530.985 | 58.438 | 0.078 | 14.672 | 243708 / 217696 |

The official non-PAE flavor took 9.547 additional host seconds to reach getty in this pair of runs. It reported 240 KiB more total memory and 860 KiB more available memory. Median shell latency matched. These single-run figures give no evidence of a usability gain from switching the stock profile to the official non-PAE flavor. The tailored experiment combines conventional paging with changes to drivers, processor count and boot initialization.

Both runs checked the effective 900/600 guest settings, authenticated, compiled and ran the same C program and shut down cleanly. The serial logs under `.build/phase4/` have SHA-256 `f60073fb76622172fa0bd0f919cfcd1f77b411fa24fc4fa392c8b7e7092927fa` for PAE and `50beaa2a51344bcd780ce58641a3bf6e237a3e0df2f63028ae6ee0a42e06b6ea` for non-PAE.

Both serial logs show about 26 guest seconds between the early integrity initialization and the next reported kernel event, plus about 4.7 guest seconds during compiled-in X.509 certificate loading. Earlier PC samples locate multi-precision arithmetic without call stacks. The certificate parser verifies self-signatures. Linux also waits for built-in cryptographic self-tests in the late `crypto_algapi_init` call. Those tests exercise private-key operations, making them a candidate for the sustained multi-precision work. The available traces cannot attribute the sample counts to either caller. [Earlier boot profile](ExecutionPerformance.md#stock-debian-boot-profile) · [Linux X.509 signature checking](https://github.com/torvalds/linux/blob/v6.1/crypto/asymmetric_keys/x509_public_key.c#L82) · [Linux late crypto initialization](https://github.com/torvalds/linux/blob/v6.1/crypto/algapi.c#L1163-L1216) · [Linux asymmetric algorithm tests](https://github.com/torvalds/linux/blob/v6.1/crypto/testmgr.c#L3872)

The rebuilt stock image's Windows real-time boot reported `Problem loading in-kernel X.509 certificate (-110)` 60.076 guest seconds after starting to load the compiled-in certificates. It later loaded `scsi_common` and logged a module-verification taint under the official kernel's permissive signature policy. Historical Windows and WSL2 real-time traces report the same sequence. The deterministic official PAE comparison successfully loaded the certificate in 4.720 guest seconds. Linux's crypto API waits up to 60 seconds for an algorithm lookup, which is consistent with the observed timeout. The serial messages leave the exact timed-out lookup unconfirmed. [Historical Debian configuration](DebianFixture.md#turtel-real-time-configuration) · [Linux crypto lookup](https://github.com/torvalds/linux/blob/v6.1/crypto/api.c#L192-L220) · [Linux module signature policy](https://docs.kernel.org/6.1/admin-guide/module-signing.html#non-valid-signatures-and-unsigned-modules)

## Profile acceptance

Native Windows x64 build `10.0.26200.0` and Ubuntu 24.04 under WSL2 kernel `6.18.54.1-microsoft-standard-WSL2` share this workstation. The published executable and BIOS bytes matched their artifact manifests. The production tree also matches the Phase 3 baseline. [Published artifacts and host setup](Build.md#standalone-execution)

The three original Phase 4 profiles passed real-time and deterministic offline acceptance on both hosts. Isolated real-time TAP runs verified Telnet on those profiles and password SSH on the two Debian profiles. The Debian runs also verified C compilation, package installation, ext4 persistence, SSH host-key reuse and clean shutdown.

| Qualification executable or ROM | SHA-256 |
|---|---|
| Windows x64 `sd-x86.exe` | `ab81c73161fec2dcacf537532af103508cb928612d1a82e3557a2004bda5f502` |
| Linux x64 `sd-x86` | `9c35fb9f9b1e43f8dfac2d19b0d59339b9ac37371beea5d25ed06b92dcf75a2c` |
| `sd-x86-bios.bin` | `0024377e978b6b7b2ac4a7114db3628e4937bb6307b14e71a35d62320198572a` |

- `debian-stock` disk `0b5439fe16ce7a906dd7fb28a37212250aac27de8f0c25a2a01481cd3f453087` passed Windows deterministic BIOS/GRUB boot, offline serial authentication, both guest timeout checks, C compilation, installation and execution of Debian `hello 2.10-3`, and clean shutdown. A separate deterministic BusyBox correctness check overlapped part of the boot, so this observation is excluded from the isolated timing comparison.
- The first isolated Windows real-time `debian` TAP run reached serial getty in 693.032 host seconds and authenticated in 164.641 host seconds. It verified both guest timeout settings and reported 245508 KiB total and 222936 KiB available. Median serial shell round trip was 0.203 host seconds, and the C compile and run took 52.532 host seconds. Debian `hello 2.10-3` installed and ran. Bidirectional ICMP and authenticated Telnet passed on the dedicated TAP.
- In that run, an authenticated Telnet probe found `ssh-keygen -A` still running at 978 guest seconds elapsed and 8 min 45 s of guest CPU time. No host public keys had been written, and `ssh.service` remained inactive. The OpenSSH implementation starts with RSA, using 3072 bits by default. The disposable run was stopped before SSH or the cold restart completed. The revised overlay generates and serves an Ed25519 host key. It publishes the private key last so an interruption before that rename leaves generation eligible to retry. The guest authenticates users with packaged OpenSSH and PAM. [OpenSSH generation order](https://github.com/openssh/openssh-portable/blob/V_9_2_P1/ssh-keygen.c#L983-L1050) · [OpenSSH key defaults](https://manpages.debian.org/bookworm/openssh-client/ssh-keygen.1.en.html)
- The rebuilt Ed25519 profile disks have SHA-256 `f4e7c445c84990b2a94214df1a6b2edff6321e0c31080b247a0298a38e60f052` for `debian-stock` and `2b3632531e150719b6dae8071804ee0c574845018778b666b295ad544ee41f19` for `debian`. Read-only checks with e2fsprogs 1.47.0 verified clean ext4, the installed SSH unit and host-key setting, the 900/600 guest defaults and the absence of any pre-generated host key. The tailored `bzImage` matched the earlier build byte for byte.
- An independent QEMU test with SeaBIOS and ISA NE2000 booted two pristine copies of the revised tailored disk in a private WSL2 TAP namespace. Both passed ordinary serial, Telnet and password SSH login and verified offline startup, ext4 persistence and the same host key after cold restart. The fresh machines' host-key SHA-256 fingerprints were `44d23de75c25251920370767dfb10d3bf68164bd11c7dc6016be058fc0415bac` and `2dcbad8eb848593ea971a8843d6f95e8f3c75fb9331bb269c0a534391aee27ce`.
- On the published Windows executable, the rebuilt `debian` disk finished Ed25519 generation during real-time startup and confirmed both guest timeouts. It passed bidirectional ICMP, authenticated Telnet and authenticated password SSH with the host key read independently over serial. The host-key SHA-256 fingerprint was `9a59ef44b17bdafb8e9dde41bd770163730f47b74afeefc513adf9313f369417`.
- That Windows case completed clean shutdown and an offline cold boot of the same writable disk. The restart reached getty in 734.610 host seconds and authenticated in 77.453 host seconds. The harness verified the absence of Ethernet and remote services, both guest timeouts, the ext4 marker, the unchanged SSH host key and a second clean shutdown. The serial transcript SHA-256 is `0d1aa2a8e4fc34f2fdb7dfc7e52b58aab3f775b44a7aa1dd854700b7374acca8`; the startup timeline SHA-256 is `80dbee04add77836d88b188471434a0b6d4db7e6cbb579e9e71664a585ab6edb`.
- The rebuilt `debian-stock` profile passed Windows real-time serial authentication, both guest timeout checks, bidirectional ICMP, authenticated Telnet and password SSH on its first boot. Its independently matched SSH host-key SHA-256 fingerprint was `83f70a07e2505e1dc083a626247b4fd35f2b6bf4302b997b54e09a08c7c72887`.
- The Windows stock case shut down, then restarted with the same writable disk and no Ethernet. It reached getty in 900.703 host seconds and authenticated in 73.297 host seconds. Both guest timeout checks passed. The ext4 marker and SSH host key survived, remote login services stayed inactive, and the second shutdown completed. The serial transcript SHA-256 is `2e28cab2b37c188ab417e67f5c1158ef75e6406a10a4432c7dc1b5815ee5106f`; the startup timeline SHA-256 is `a291a8748b274b1e6d6bb8bce8504a1b119dbd6cb9ace1f88090f26b782bc7b8`.
- Before timestamp normalization, `busybox` disk `ae7d9aee029f4afb0eff8a8ddee7b787f8b5b4a0286c1af9c7a91f79b7fd5ed0` passed four isolated real-time runs using the published executable on each host. Offline runs checked BIOS/GRUB boot, serial authentication, absence of Ethernet, a RAM file round trip and shutdown. The Windows TAP-Windows6 and private WSL2 TAP runs added an independent authenticated Telnet session. The preceding build's TCP connection closed before login because BusyBox lacked its `FEATURE_DEVPTS` setting. The rebuilt configuration enables the Linux and BusyBox Unix98 PTY options. [BusyBox PTY configuration](https://github.com/mirror/busybox/blob/1_36_1/Config.in)

The first Windows offline real-time run of the normalized disk authenticated, verified offline operation and read back a RAM file. The host test then waited 600 seconds for the halt marker. The guest accepted `halt`, ran the shutdown unmount command and reported sending SIGTERM. The BusyBox source places a filesystem sync and a one-second sleep before the next process-termination step. The trace leaves the exact point of the stall unresolved. The failed transcript `busybox-win-realtime-normalized-serial.log` has SHA-256 `9d8932c548713fcbb9f3100ac0bb1c7fefda6ca246c2ef547203e9f94b3f5b81`. [BusyBox shutdown source](https://github.com/mirror/busybox/blob/1_36_1/init/init.c#L718-L735)

| BusyBox real-time before timestamp normalization | Offline authenticated shell (host s) | TAP authenticated serial shell (host s) | Telnet |
|---|---:|---:|---|
| Windows x64 | 128.297 | 118.500 | Passed |
| Ubuntu 24.04 WSL2 x64 | 110.008 | 120.209 | Passed |

| BusyBox real-time serial transcript in `.build/phase4/` | SHA-256 |
|---|---|
| `busybox-win-realtime-serial.log` | `301602acf1221904195af546ac37c7aa9bb2afe7a3f2648efa90ed429ad47855` |
| `busybox-win-realtime-tap-serial.log` | `221349f9f23493cfa9d94205d93d86cafdfdb1c343dc1f1db2baa94bcd63b65e` |
| `busybox-linux-realtime-serial.log` | `bbcf43181be921fe4444612aef589a1f772b21d855718bb475e852b338713fc4` |
| `busybox-linux-realtime-tap-serial.log` | `f5d5d8126414a02254724a44eead17531d51d580f731d3a5a5a047bbe23e181d` |

The normalized Windows TAP and WSL2 TAP runs passed serial login, authenticated Telnet and shutdown. The normalized WSL2 offline run and Windows offline retry passed serial login, the no-Ethernet check and shutdown. All four read back a RAM file.

| Normalized BusyBox real-time serial transcript in `.build/phase4/` | Authenticated serial prompt (host s) | SHA-256 |
|---|---:|---|
| `busybox-win-realtime-normalized-retry-serial.log` | 126.360 | `e09f23aac6967df2fd5ba1230f6935ab05db77a4d9276d3bf3cfc1ba1143517a` |
| `busybox-win-realtime-tap-normalized-serial.log` | 130.500 | `f2a710dbff61ecbe09c82b3f9e7792f3875307da73fe937884aa3c4fa174b0e8` |
| `busybox-linux-realtime-normalized-serial.log` | 109.654 | `ace1bee608dfa6eaf3a56200b92c80f9b6df54c9c50c1acab9184df3486abcbe` |
| `busybox-linux-realtime-tap-normalized-serial.log` | 123.810 | `a9611c03311a1460cc975533d045bc9ba0c05a1f2b0188927ca5d6dddaa1178a` |

### Windows real-time comparison

Both first boots used the published Windows executable, the dedicated TAP and a new writable disk. Each ran alone. The guest installed and ran Debian `hello 2.10-3` after the C check. Package timings begin after the serial package transfer.

| Rebuilt profile | Getty (host s) | Authentication (host s) | Median shell round trip (host s) | C build and run (host s) | Package install and run (host s) | Guest total / available memory (KiB) |
|---|---:|---:|---:|---:|---:|---:|
| `debian-stock` | 1046.469 | 91.250 | 0.125 | 24.110 | 21.860 | 243500 / 216460 |
| `debian` | 674.359 | 90.641 | 0.110 | 21.735 | 18.922 | 245396 / 222624 |

The tailored image reached getty 372.110 host seconds sooner in this pair and reported 6164 KiB more available memory. These are observations from two cold boots on the same workstation.

Each run also measured three `sleep 5` commands against guest `/proc/uptime` and host monotonic time. The observed guest/host pairs in seconds were 5.350/5.359, 5.490/5.500 and 5.270/5.266 for `debian-stock`, and 5.250/5.266, 5.220/5.219 and 5.230/5.235 for `debian`. The measurement includes the guest shell work needed to read uptime and write the serial markers. [Clock modes](ClockModes.md)

### WSL2 real-time acceptance

Both first boots used the published Linux executable and a private TAP namespace. Each ran alone from a fresh writable copy. Package timings begin after transfer.

| Rebuilt profile | Getty (host s) | Authentication (host s) | Median shell round trip (host s) | C build and run (host s) | Package install and run (host s) | Guest total / available memory (KiB) |
|---|---:|---:|---:|---:|---:|---:|
| `debian-stock` | 900.174 | 81.321 | 0.132 | 25.445 | 23.475 | 243596 / 216568 |
| `debian` | 666.808 | 89.246 | 0.124 | 23.354 | 20.711 | 245380 / 222540 |

In this pair, tailored Debian reached getty 233.366 host seconds sooner and reported 5972 KiB more available memory. Its measured serial authentication took 7.925 seconds longer.

Both guest timeout checks, bidirectional ICMP, authenticated Telnet, password SSH and clean shutdown passed on the tailored first boot. The independently verified SSH host-key SHA-256 fingerprint was `6583f27a1f7b3a2d651df929e119a10ad918bb5ce44f10f3db95a208b1d659fb`.

The stock first boot passed both timeout checks, bidirectional ICMP and authenticated Telnet. Paramiko completed key exchange and host-key verification, then raised `AuthenticationException` from its inactive-transport branch while waiting for password authentication to finish. A read-only extraction of the first boot's persistent journal passed `journalctl --verify`. It records normal startup and shutdown of `ssh.service`, with no daemon message identifying why the transport closed. The recovered `.build/phase4/debian-stock-linux-first-boot-system.journal` has SHA-256 `b41ab5b76fa725173efa7e90e7d719d2b8c596589976891526e04448dfd2d80c`. The first case exited with status 1. [Paramiko authentication handling](https://github.com/paramiko/paramiko/blob/2.12.0/paramiko/auth_handler.py)

The harness originally inherited Paramiko's separate 15-second handshake limit after the banner. The handshake now uses the finite host `--auth-timeout` alongside the other SSH login waits. A host-side check exercised the selected transport and pinned host key with Paramiko 3.5.1 on Windows and 2.12.0 in WSL2. The cause of the original failed session is still unconfirmed. [Paramiko transport source](https://github.com/paramiko/paramiko/blob/3.4.0/paramiko/transport.py)

The fresh isolated stock retry reached getty in 896.819 host seconds and authenticated on serial in 82.082 seconds. Both guest timeouts, C compilation, package installation, bidirectional ICMP, authenticated Telnet, password SSH and clean shutdown passed. The SSH client recorded password authentication 73.877 seconds after starting its transport and successfully checked root identity over the SSH session. The host-key SHA-256 fingerprint was `aee666160ea904a43728ae4bbef26c142a9180b31c88009b66c0c2d062edeb02`. The SSH client trace `.build/phase4/debian-stock-linux-realtime-tap-retry-ssh-client.log` has SHA-256 `651a2951195205ed6634e371ae897cc16ec355342ed628cc26ab5b05673811d5`.

The five independent Debian disk copies started on Windows and WSL2 generated five distinct host keys, including the disk from the first stock WSL2 attempt whose SSH transport closed.

The tailored offline restart of the same disk reached getty in 655.438 host seconds and authenticated in 77.985 seconds. Both guest timeout checks passed, Ethernet and remote login services stayed inactive, and the ext4 marker and SSH host key survived the restart. The second shutdown completed. The serial transcript SHA-256 is `57ffc522a444b3c728e97bb4ccca1951ffea56f7aa8368d73bd930ee2599f15f`; the startup timeline SHA-256 is `7fee2eea6dee98cbca3d5aade6a4bd85bd232cd7888bf13e8982532dec4c321b`.

The original stock offline restart reached getty in 855.338 host seconds and authenticated in 70.490 seconds. Both guest timeout checks, offline operation, ext4 marker persistence and clean shutdown passed. A separate read-only ext4 inspection confirmed the same SSH public key from the first boot with SHA-256 fingerprint `459f9e6a2004bb874cf26b0e5094b9621ecb2644474c1c6f95c73b4dcfa3107c`. The serial transcript SHA-256 is `ec89c48b50e7cdd36470eb3e0c4976bcc3b119df46237e6e578dd21f4b714b7f`; the startup timeline SHA-256 is `315752699faed46a48d77051e504f3fdd4d54e6e3128d8dcf623949bd70e2e11`.

The successful stock retry restarted the same writable disk offline. It reached getty in 879.125 host seconds and authenticated in 72.670 seconds. Both timeout checks, offline operation, ext4 marker persistence, SSH host-key reuse and clean shutdown passed. The serial transcript SHA-256 is `b17961b667c3784f0901b0d1166f0780ef7a67eca12f0b4622fb506322ada620`; the timeline SHA-256 is `9752d07a01c71886f9c1316303c859c9bbca63ca6b9337aad3ca1e6d8902d43d`. The Python harness completed successfully. The local Bash launcher reported an error after the success marker because it was edited while waiting for the child. The launcher now hands control directly to the harness.

### Deterministic offline acceptance

The published Windows executable booted a fresh `debian` copy through BIOS and GRUB and reached getty in 403.390 host seconds. Serial authentication took 41.141 seconds. Both guest timeout checks, offline operation, the guest C build and run, and clean shutdown passed. Three `sleep 5` probes advanced guest uptime by 5.020, 5.020 and 5.030 seconds in 0.359, 0.750 and 0.344 host seconds respectively. The serial transcript SHA-256 is `ec1eabfd99b01d77dca7a6240930674f4a4461a587f37b373c5aed6bbd52b7ce`; the startup timeline SHA-256 is `8120d81702147e9245ccf7463f5039d1ce6ff5c84f9b3c6065f88145d1abefe0`. [Clock modes](ClockModes.md)

The Windows `debian-stock` check passed the same offline tests from a fresh disk. It reached getty in 525.610 host seconds and authenticated in 42.329 seconds. The three five-second probes each advanced guest uptime by 5.030 seconds. They took 0.656, 0.562 and 0.407 host seconds. The serial transcript SHA-256 is `023d27c2298589d12b1d39bb74b576ce91e2c02d4b49e46f9244ca0b5238e3aa`; the startup timeline SHA-256 is `dc829e77a264b269cdce7382b654ff3f81ea8f57e1bccb07ac94595d5b6a764d`.

The published Linux executable passed the same offline `debian` checks on WSL2. It reached getty in 379.738 host seconds and authenticated in 38.140 seconds. Linux logged the transition to `init` at the same 49.079804 guest seconds on Windows and WSL2. The serial transcript SHA-256 is `8d7a816f746fcb23d4b1ad1a52d2fcfa69ae5ad258c2d06f49a474310a2f72df`; the startup timeline SHA-256 is `7d8dfc06f7819a7e547d9a1c9a42ea73eae1745d6913bcfc404bc77c6961e16a`.

The WSL2 `debian-stock` run passed the same checks. It reached getty in 499.704 host seconds and authenticated in 39.690 seconds. The official kernel logged its transition to `init` at 37.513151 guest seconds on both hosts. The serial transcript SHA-256 is `1f517c8cba747a48d77795bd11dff9309a87dd2e793b8f11248cce114b1c035f`; the startup timeline SHA-256 is `f162deb37146d838ffdab4e8f6cb1c0482352a3bc99b5ebbef2bff17882daaac`.

BusyBox passed deterministic BIOS/GRUB boot from the disk and direct boot from `bzImage` and `initramfs.cpio.gz` on both published executables. Every run authenticated on serial, confirmed offline operation, reported `i686`, read back a file it created in RAM and halted cleanly. All four were repeated on the timestamp-normalized artifacts.

| BusyBox deterministic serial transcript before normalization in `.build/phase4/` | SHA-256 |
|---|---|
| `busybox-win-deterministic-final-serial.log` | `a4b27f401838e2cc3a341fbdcc0a98d6df50b103a219baea4b60fc419dc06bcf` |
| `busybox-win-direct-serial.log` | `aa0598d5469fc02d1a2d2c3f653dda907ed31b41883938b875a031ed3fce927b` |
| `busybox-linux-deterministic-final-serial.log` | `8ca31984d802d9e660efc1e5cc656228ddee9687286fdee465c257b8f4e59999` |
| `busybox-linux-direct-serial.log` | `376b33aded36bfb31c1b3ff916d772fc49afcc2fbf87a71ba215c25514a8d74e` |

| Normalized BusyBox deterministic serial transcript in `.build/phase4/` | SHA-256 |
|---|---|
| `busybox-win-deterministic-bios-normalized-serial.log` | `b4212d130fe8421ac6f186d7e90537cdc0bd6cfcfc66aa9abc52dd198224240b` |
| `busybox-win-deterministic-direct-normalized-serial.log` | `6aba5ecddd9a36ad37ef1471cbc7d13862146ab947708f8d91bbe9995da29284` |
| `busybox-linux-deterministic-bios-normalized-serial.log` | `461eaa7d8cb5c58ff9fafd4ce018df077c4910525c95fc5649c106079212f6df` |
| `busybox-linux-deterministic-direct-normalized-serial.log` | `411d1a4bec93cb72a97be0b9323f213f5b57029407efefea06b841ae07e78277` |

### Local packaging

Native Windows GNU Make produced six local archives for both hosts, BIOS and all three guests, including the Ed25519 Debian disks. An independent archive read verified the outer and internal SHA-256 values, the Linux executable mode and inclusion of the profile guide. The historical Phase 3 archives were retained separately.
