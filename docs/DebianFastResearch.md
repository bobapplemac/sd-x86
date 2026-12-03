# Debian-fast research

This work starts from the accepted Phase 4 revision `4767a64151ea7abcf725f07968cd07fd18b9b65a`. The comparisons use the published SD-x86 binaries and the existing 256 MiB guest setup. The benchmark harness takes host-monotonic times and creates a fresh writable disk for each boot. Run one guest at a time with build and packaging work stopped. Compare getty, authentication, shell response and guest memory separately from C compilation, package installation, process creation, gzip and SHA-256. The runtime samples each include the serial command round trip.

The native screening workstation has a Ryzen 9 5950X with 16 cores and 32 logical processors, Windows build 26200, and WSL2 kernel `6.18.54.1-microsoft-standard-WSL2`. Both published executables carry .NET 10.0.12. Host timings describe this workstation and run conditions.

## Reconstructing the early kernel

The initial Phase 4 disk with SHA-256 `2fe4ddc9a25165fc42431cbaf6ad104fbf7e48fd3fbe68662bb84fbadffb99f6` reached getty in 173.516 host seconds in deterministic mode. The preserved `.build/phase4/debian-build-retry.log` shows the use of upstream `i386_defconfig`, the options redefined by the fragment and the kernel objects compiled. The corresponding console log identifies Linux 6.1.175, the build timestamp, and the kernel command line. [Phase 4 result](GuestProfiles.md#tailored-debian-kernel)

The first reconstruction used that upstream default with the [Phase 4 tailored fragment](../tools/guest-config/debian-kernel.config). It removed the explicit AppArmor, Yama, strong stack protector, hardened usercopy, fortified source and initialization-on-allocation settings and enabled `CONFIG_CRYPTO_MANAGER_DISABLE_TESTS`. It used the current image builder with the same Bookworm package set, 900/600 timeouts, GRUB boot path and shared login configuration. Its full kernel config SHA-256 is `7dcbd759d2ecef19d894f3c5d1d35dd2d9252b142edbc96f06ce643ac8be549d`, and its disk hash is `9ad1d85d39f57995c3c1a14e0727d344574d168b28c73a2fa1d39fd35f9f0a65`. The first screening boot reached getty in 172.578 host seconds on Windows in deterministic mode. The disk bytes and kernel configuration are separate from the recorded historical build.

The same run authenticated in 41.328 s. It reported 243876 KiB total RAM and 222568 KiB available. Median serial round trip was 0.063 s. C compilation and execution took 11.766 s, and installation and execution of Debian `hello` took 8.719 s. Runtime medians were 1.953 s for 32 process launches, 21.797 s for gzip and 12.844 s for SHA-256. Offline checks, the two timeout checks and normal shutdown passed. The transcript under `.build/debian-fast-research/` has SHA-256 `f7cad2d09c5140bef5009c106b66dd95f8e5452184486d55a29ddc471b07f743`, and its startup timeline has SHA-256 `c57ad7f125dd6f1c54f2de98de4f398a1183cac98e1d9ccd591317d445336e9c`.

Comparing the lists of compiled C and assembler objects showed five paths present only in the historical build and 43 paths present only in the first reconstruction. The historical build included the 32-bit high-memory support and crash-dump objects. The first reconstruction added FUSE, socket diagnostics and nftables. The [closer reconstruction fragment](guest-profiles/debian-fast-reconstruction.config) restores the upstream high-memory choice and removes those added selections. The earlier build log records redefinitions for the timer and supported hardware. The closer fragment keeps those settings.

The corrected reconstruction built successfully after removing the explicit TCP-diagnostic selection, which requires the omitted socket-diagnostic parent. All 1,828 compiled C and assembler object paths matched the historical log. The reconstruction produced config SHA-256 `7d1b4b5a6abe5d4bc1608302d1c851b78603da78387a2f5860f09ccaf8e4224c`, kernel SHA-256 `b9538b18c2418aeca8102ad4c991451666bb2c4161cdae5e1887c69b02830cef` and disk SHA-256 `03ebb98f277660b62b65b8e92bd2890767a0b585c5bb8b8910c136139755a93e`. The original kernel binary and resolved configuration are unavailable for a byte comparison.

The corrected kernel reached getty in 171.281 host seconds in the Windows deterministic batch. It authenticated in 41.250 s, verified both timeout settings and offline operation, compiled and ran C in 12.657 s, and shut down normally. Its serial transcript has SHA-256 `ee13e0059a27f820594d46e99986f50474eb4d6e113c97dbcb2a4b3090153cb8`, and its timeline has SHA-256 `493dce85b12f258d783b5435869e5a905c1c2be8cabbcb69ad05dcaab471fd60`.

To rebuild the closer reconstruction, first populate the verified cache with `make debian-fast`. Run the commands below from a Linux or WSL2 checkout with access to the same Docker engine. The bind mount substitutes the research Kconfig fragment inside the container. The reconstruction keeps the earlier kernel release suffix, so its disk is assembled by the `debian` image task into the separate scratch directory.

```bash
work=$(mktemp -d "$PWD/.build/debian-reconstruction.XXXXXX")
inputs=(--rm --platform linux/amd64 --pull never --network none
    --security-opt no-new-privileges
    --mount "type=bind,source=$PWD,target=/src,readonly"
    --mount "type=bind,source=$PWD/.build/cache/debian-fast,target=/cache,readonly"
    --mount "type=bind,source=$work,target=/out")
docker run "${inputs[@]}" --cap-drop ALL \
    --mount "type=bind,source=$PWD/docs/guest-profiles/debian-fast-reconstruction.config,target=/src/tools/guest-config/debian-fast-kernel.config,readonly" \
    sdx86-build:bookworm-20261123 bash tools/containers/build-artifact.sh debian-fast-kernel
docker run "${inputs[@]}" --cap-add SYS_ADMIN \
    sdx86-build:bookworm-20261123 bash tools/containers/build-artifact.sh debian
sha256sum "$work"/{linux.config,bzImage,disk.img}
```

## Benchmark procedure

Use the same published executable, BIOS and clock mode for each profile. The native Windows executable and the Ubuntu WSL2 executable are distinct comparison hosts for reporting, but share the same physical host for scheduling. For each disk, run the Debian harness with `--public-login --measure-interactive --measure-workloads --expect-serial-device-timeout 900 --expect-login-timeout 600 --package PATH_TO_HELLO_DEB`. Set a distinct `--log` and `--startup-timeline` path for every run. The harness validates the same Debian `hello` package and records results without reserving a writable disk beyond the run.

The kernel self-test toggle controls tests of the in-kernel crypto API during initialization. The APT signature chain uses the Debian archive keys and the signed package indexes. Test both properties separately. [Linux crypto configuration](https://github.com/torvalds/linux/blob/v6.1/crypto/Kconfig) · [Debian APT archive authentication](https://manpages.debian.org/bookworm/apt/apt-secure.8.en.html)

For authenticated APT qualification, stage the signed index from the verified builder cache on a new test disk under Linux or WSL2. The fixture builder needs `debugfs` and `e2fsck` from e2fsprogs. The pristine disk remains available for the regular offline and isolated TAP runs.

```sh
index_sha=900739f3ad35b689d23f4a97ee2dc7943bebb3763c7c41f9a03072d639444e4d
curl --fail --location \
    "https://snapshot.debian.org/archive/debian/20261123T000000Z/dists/bookworm/main/binary-i386/by-hash/SHA256/$index_sha" \
    --output .build/bookworm-Packages.xz
python3 tests/fixtures/prepare-signed-bookworm-mirror.py \
    artifacts/debian-fast/disk.img .build/debian-fast-apt.img \
    .build/cache/debian-fast/bookworm-i386-profiles.tar.gz \
    .build/bookworm-Packages.xz /path/to/hello_2.10-3_i386.deb
python3 tests/check-debian-console.py --app artifacts/linux-x64/sd-x86 \
    --bios artifacts/bios/sd-x86-bios.bin --disk .build/debian-fast-apt.img \
    --public-login --clock realtime --log .build/debian-fast-apt.log \
    --signed-apt-mirror /var/tmp/sdx86-mirror \
    --expect-serial-device-timeout 900 --expect-login-timeout 600
```

APT uses a fresh list directory and a single local `file:` source verified with the guest's Debian archive keyring. The source contains the original signed Bookworm `InRelease`, the original i386 `Packages.xz` covered by that signature, and the official `hello` package. The fixture builder verifies the downloaded index's SHA-256 before staging it. Use the real-time clock so the guest RTC can check the archive date. Deterministic runs use the fixed board epoch and can install the pinned `hello` package with `--package`. The harness requires the index update, package installation and execution to succeed. Remove the prepared test disk after preserving the log.

The first QEMU reference run authenticated `InRelease` and rejected the index fetch because the fixture contained only the uncompressed index. The serial transcript has SHA-256 `79604cbec5ed105e68a59250569dc5780e46ac30c49aaf009b44352c03f52584`. With the exact snapshot `Packages.xz`, the fixture passed `e2fsck -fn`, and Debian APT accepted the archive in the offline toolchain container. The corrected QEMU run authenticated on serial, verified 900/600, installed and ran `hello` through APT, and shut down. Its serial transcript has SHA-256 `d882b39ccc6f25bfc55f3d59eaeb04ba6bc9ec7879bf9a48160beae5cc0df1ca`, and its startup timeline has SHA-256 `24ebedfff199371fabecda82a918b6f057e402f9e6e660bea06027f8ac87a432`.

On a configured, isolated Windows TAP, `--host-initiated-network` uses the existing host firewall policy. The Windows host sends three echo requests, verifies three guest replies, and opens the authenticated Telnet and SSH sessions. WSL2 uses a private network namespace and the harness's usual bidirectional ping check. For separate new machine disks, generate each SSH identity during a real-time boot. Use the retained disk for its deterministic network replay.

For the selected-image qualification, use the [published-executable profile checks](GuestProfiles.md#reproduce-the-profile-checks) with `artifacts/debian-fast/disk.img` and `--check-process-isolation`. The extra check compiles a small program that verifies private memory across `fork` and confirms that an unprivileged process cannot read `/etc/shadow`. Give every run its own log and timeline paths. Keep each host's first real-time writable copy for its deterministic replay, and omit `--copy` when replaying so the harness creates a fresh disposable copy of that machine disk. `--reboot-offline` checks cold persistence and the absence of active remote services after the TAP is detached.

## First debian-fast build

The first [debian-fast fragment](../tools/guest-config/debian-fast-kernel.config) built Linux 6.1.175 through the pinned container with network access disabled. The kernel is 4,555,264 bytes, compared with 7,066,112 bytes for the first reconstruction. The build produced disk SHA-256 `675ab65037bc886e303b38a8e59974ef235f5decee3107c936569f19d54ddb3b`, kernel SHA-256 `17916e2ba485dcb29c30fd84f9c98c42b6fe453176e7a5feaba2b69e04023f5b` and config SHA-256 `246c80a14659c2962e38b93293669fe466126d739259822f87df15caf5e525ed`.

| Windows deterministic milestone | First reconstruction, host s | First debian-fast build, host s |
|---|---:|---:|
| GRUB ready | 2.344 | 2.313 |
| First Linux log | 19.141 | 12.281 |
| First userspace init | 61.281 | 22.500 |
| Serial getty | 172.578 | 124.469 |

These observations measure the combined configuration. Of the 48.109 s saved to getty, 38.781 s occurred before the first userspace init message. Separate configuration trials are needed to attribute the effect of the timer frequency, compression or individual kernel facilities.

| Windows deterministic workload | First reconstruction | First debian-fast build |
|---|---:|---:|
| Authentication, host s | 41.328 | 39.969 |
| Median interactive serial round trip, host s | 0.063 | 0.062 |
| C compile and run, host s | 11.766 | 11.516 |
| Package install and run, host s | 8.719 | 8.469 |
| Median 32-process launch workload, host s | 1.953 | 1.828 |
| Median gzip workload, host s | 21.797 | 21.984 |
| Median 4 MiB SHA-256 workload, host s | 12.844 | 12.937 |
| MemTotal / MemAvailable, KiB | 243876 / 222568 | 249512 / 231160 |

The first fast boot passed offline login, both guest timeout checks, C compilation, installation and execution of Debian `hello`, and normal shutdown. The serial transcript has SHA-256 `a7e8c0cfb4f947f1072b8fa63b202ca59829adb665cbb24f0d18d3e923c30147`, and its startup timeline has SHA-256 `9e1ab54846a7684548a80c10df08ba7d94aee72d6d110b15aa226516c9d2e9e3`. The CPU-bound application measurements differ by less than 1% in this screening pair. The boot gain and additional free guest memory are larger than the changes in sustained CPU work.

## Matched Windows comparisons

All runs below used the published Windows executable, the same BIOS, the deterministic clock, fresh copies of the pristine images and the same post-login work. The selected LZ4 image reached getty 279.016 host seconds sooner than `debian` and 397.328 s sooner than `debian-stock`. It also completed the process launch workload faster, while its gzip and SHA-256 medians remained within 1% of `debian`.

| Measure | `debian-stock` | `debian` | First fast build, gzip | Selected `debian-fast`, LZ4 |
|---|---:|---:|---:|---:|
| Getty, host s | 516.203 | 397.891 | 124.469 | 118.875 |
| Authentication, host s | 40.922 | 40.625 | 39.969 | 40.125 |
| Median interactive serial round trip, host s | 0.078 | 0.063 | 0.062 | 0.063 |
| C compile and run, host s | 14.015 | 13.047 | 11.516 | 11.578 |
| Package install and run, host s | 12.125 | 10.657 | 8.469 | 8.422 |
| Median 32-process launch workload, host s | 3.032 | 2.641 | 1.828 | 1.891 |
| Median gzip workload, host s | 22.250 | 21.844 | 21.984 | 21.985 |
| Median 4 MiB SHA-256 workload, host s | 13.485 | 12.984 | 12.937 | 12.891 |
| MemTotal / MemAvailable, KiB | 243628 / 217632 | 245316 / 223108 | 249512 / 231160 | 249512 / 231068 |

The `debian` serial transcript has SHA-256 `125979ad348e9b22c6114f80cab92344486e5ed810cf3aa8453915fa84464ebd`, and its startup timeline has SHA-256 `e36822a491908ca9de28cf325e60189785c59877d1690305b46a917fa1247245`.

The stock image reached its first kernel message at 90.375 s and began initramfs userspace at 291.766 s. The `debian` and `debian-fast` kernels mount their root filesystem directly and reached the root userspace entry at 279.204 s and 22.500 s respectively. Getty provides the common end-to-end milestone across all three boot paths. The stock serial transcript has SHA-256 `cb6b38b27b6fd6890ba1bedbb93dfca9c332fc77438b4ea370aa1b7a5037b049`, and its timeline has SHA-256 `82d67c4cbab19796a1ae07c57c6dffbc602f1945eb1eb8675887bf968241f927`.

The selected LZ4 disk passed serial authentication, offline operation, both timeout checks, compilation, package installation and shutdown. Its serial transcript has SHA-256 `97fcab9112f45e1f525ca2247d57d9236e65ba1c3002a164858d2fbed52882b6`, and its timeline has SHA-256 `582b69d3355c0b142ecac2f7df8a9099d17f508e682333613afd51ccde7b3cf0`.

### Windows real-time comparison

All three runs used fresh offline disks, the same published executable, and the same workloads. Each passed authenticated login, both timeout checks, C compilation, package installation and normal shutdown.

| Measure | `debian-stock` | `debian` | Selected `debian-fast` |
|---|---:|---:|---:|
| Getty, host s | 880.828 | 688.375 | 176.343 |
| Authentication, host s | 70.875 | 78.563 | 65.500 |
| Median interactive serial round trip, host s | 0.125 | 0.110 | 0.141 |
| C compile and run, host s | 23.469 | 21.703 | 18.297 |
| Package install and run, host s | 23.719 | 18.625 | 13.204 |
| Median 32-process launch workload, host s | 5.797 | 4.484 | 2.906 |
| Median gzip workload, host s | 35.047 | 34.906 | 34.000 |
| Median 4 MiB SHA-256 workload, host s | 21.344 | 21.219 | 19.954 |
| MemTotal / MemAvailable, KiB | 243276 / 217472 | 245460 / 223584 | 249512 / 231680 |

The fast disk reached getty 512.032 s sooner than `debian` and 704.485 s sooner than stock. Its 32-process workload improved substantially in this batch. Its median serial round trip was slower, and its sustained gzip and SHA-256 times improved by much smaller proportions than boot or process launches. The three measured five-second sleeps advanced guest uptime by 5.140–5.160 s and took 5.140–5.172 host seconds.

The `debian-stock` serial transcript has SHA-256 `00b9835c8280aec504c246a25c4de4eeea79b966a7afc06f9f9375407b68ed0f` and its timeline has SHA-256 `4d8e40ee005ccd968b225c60cc0f7f0146e23fc01c743f95713e070c206f5444`. The `debian` serial transcript has SHA-256 `f8623e6c28a3e0d99fb8c5b0363ff2aa2ba7533caaff260ca8eb39bbf93caaf4` and its timeline has SHA-256 `d88a4b24c3d02009844f258898d5cb21cef28a1d0a26dc704d2796aef041ada0`.

The `debian-fast` serial transcript has SHA-256 `96bb888e6103228ea2a36d9d9996ca9801c664492fcc9fcca010f006b08433e3`, and its timeline has SHA-256 `2cfb1f577b29a883779a5ffafd7a6a04689b0e9871daa951310128ef9b07b0f1`.

## Controlled configuration trials

The trials start from the first fast configuration. Kernel variants replace its fragment in the read-only source mount and assemble disposable images with the same Debian package cache. Userspace variants start from the same fast disk and change one configuration file in a copy. The pristine kernel and image remain available for the repeated control run.

The unchanged gzip control reached getty in 124.469 s in the first batch and 133.204 s in the repeated batch. Its root userspace marker moved from 22.500 s to 23.704 host seconds and stayed at 2.836027 guest seconds. A difference of a few host seconds in a single end-to-end trial needs a paired repeat before it supports a configuration change.

The repeated control authenticated in 41.766 s and compiled and ran C in 12.719 s. Its median times were 1.875 s for 32 process launches, 22.750 s for gzip and 13.485 s for SHA-256. It verified the guest timeouts and shut down normally. The serial transcript has SHA-256 `2df7ea3e4ab3d0b1840c10bdffab9fcfafb0616b3e97ae2d3e81fd41316f4444`, and its timeline has SHA-256 `b71f35b3e90c6152d23e355b6f106065c99bc6e1b223e468c8901cd1a63505b6`.

| Trial | Change | Built kernel bytes |
|---|---|---:|
| Gzip control | First fast fragment | 4,555,264 |
| XZ | Replace `CONFIG_KERNEL_GZIP=y` with `CONFIG_KERNEL_XZ=y`. Only the compression choice changed in the resolved config. | 3,539,456 |
| LZ4 | Replace `CONFIG_KERNEL_GZIP=y` with `CONFIG_KERNEL_LZ4=y`. Only the compression choice changed in the resolved config. | 5,452,288 |
| 250 Hz | Replace `CONFIG_HZ_100=y` with `CONFIG_HZ_250=y`. Only the timer choice and its derived value changed. | 4,555,264 |
| Crypto self-tests | Set `CONFIG_CRYPTO_MANAGER_DISABLE_TESTS=n`. This was the sole resolved difference. | 4,764,160 |
| Hardening group | Re-enable auditing, the Linux security framework, AppArmor, Yama, strong stack protection, hardened usercopy, fortified calls, allocation initialization, and kernel address randomization. Kconfig also enabled SELinux and related dependencies. The trial measures the group. | 4,932,096 |

The LZ4 build extracted Debian's amd64 `lz4` 1.9.4-1 package into the disposable toolchain container and added its binaries to that build's `PATH`. The package SHA-256 `e80f95e36453ced14839f6c5f128e43ac3471cadf3cf2fd0fa48cc21680f445d` matched the amd64 package index covered by the signed snapshot metadata. The LZ4 kernel SHA-256 is `dfec37341e69f68ff5b68a667ad2573a95be7a36e64580c5786373a230ea4fe0`. The compiler and all other resolved kernel options match the gzip control.

The first reduced-startup fragment requested disabling debugfs, configfs, hugetlbfs and the virtual terminal together. Kconfig retained the virtual terminal and the builder rejected the fragment before compiling a kernel. The userspace variants use `Storage=volatile` in a journald drop-in and `children_max=1` in `/etc/udev/udev.conf`, each on a separate image. A volatile journal loses its records on reboot. A single udev worker processes one device event at a time. [Debian journald configuration](https://manpages.debian.org/bookworm/systemd/journald.conf.5.en.html) · [Debian udev configuration](https://manpages.debian.org/bookworm/udev/udev.conf.5.en.html)

XZ reached getty in 170.390 s. GRUB was ready at 2.343 s and the first kernel log arrived at 54.109 s. On the repeated gzip control those timestamps were 2.360 s and 12.829 s. The interval before the first kernel message includes loading and decompression. The smaller XZ image increased that interval by about 41 host seconds, so XZ was rejected for this profile. The XZ run completed authenticated login, native C compilation and shutdown. Its serial transcript has SHA-256 `e030814f4a8c36f32cdc23c7b34b9948f5075d962663dc009067fd84e4a0447d`, and its timeline has SHA-256 `48649ba1c7b8c2082590fa3ae9670a8dc0b6890cb515236872d52570c11de25b`.

LZ4 reached getty in 121.922 s. GRUB was ready at 2.313 s, the first kernel log arrived at 6.875 s, and the kernel entered userspace at 17.344 s. Both gzip observations had first kernel logs later than 12 s. LZ4 reduced the interval from GRUB to the first kernel message from 9.968–10.469 s to 4.562 s, so it was chosen for the next profile build. The end-to-end getty measurements show more host variation than this early interval. The LZ4 run passed offline login, both timeout checks, C compilation and shutdown. Its serial transcript has SHA-256 `7ec64b8ad4da59d7881004b1c36cfff2ed1c80db08c45a16fb723ce84ebdc387`, and its timeline has SHA-256 `40dccabb04f745794539f5c6c4693dc6314b5ae2188bd9db4253f0b23f3207ea`.

The 250 Hz trial reached getty in 131.484 s, 1.720 s earlier than the repeated 100 Hz gzip control. The 250 Hz trial took 1.922 s for the median 32-process workload, 23.281 s for gzip and 13.453 s for SHA-256. The 100 Hz control took 1.875 s, 22.750 s and 13.485 s respectively. The boot difference falls within the control's observed variation, and the application measurements do not consistently favor 250 Hz. The fast profile retains 100 Hz. The 250 Hz serial transcript has SHA-256 `0e8c7540a57b917fe42d06839cd34c3f3ce5e5a176c4393b89752ba68a303c89`, and its timeline has SHA-256 `b16cddd55a45bd6b5ee3926dbedea30aba95030a196cf3a1a75f84f0d06e70d9`.

Re-enabling crypto self-tests moved getty to 224.390 s and the first userspace init marker to 119.234 s. The repeated control reached those markers at 133.204 s and 23.704 s. Its first kernel log arrived at 12.829 s, close to 12.953 s in the self-test trial. Most of the extra time was spent in kernel initialization. The trial passed serial authentication, C compilation and shutdown. The profile retains disabled kernel startup self-tests, trading that assurance for a shorter boot. Userspace archive verification is exercised separately with the signed APT fixture. The trial's serial transcript has SHA-256 `be8a7a9b9cf69080fc69a457ac043da18abcb3ccbb3139029245001f66c60840`, and its timeline has SHA-256 `33aef5e8dada4b8931fb8b0ef50dbfc2b9301f98f229986acb7eb9dac47490fd`.

The hardening group reached getty in 138.297 s, 5.093 s after the repeated control. That difference falls within the control's observed boot variation. The median 32-process workload rose from 1.875 s to 2.078 s, with ranges of 1.859–1.891 s and 2.047–2.078 s. Gzip and SHA-256 changed from 22.750 s and 13.485 s to 22.953 s and 13.500 s. These measurements support a process-launch benefit for the lighter kernel configuration as a group. Individual mitigation effects remain unmeasured. The trial passed serial authentication, C compilation and shutdown. Its serial transcript has SHA-256 `156285111d58c8bf4577a9d26344e6aad31a24947a3844d69ad332a66d0e69dc`, and its timeline has SHA-256 `eb117b4a42eda2e9fbf4f005f2f61dae6ff9e28c4e9dd4406a96f5fa42403b6b`.

The volatile-journal trial reached getty in 126.766 s, within the 124.469–133.204 s range of the two unchanged gzip controls. It authenticated, compiled and ran C, and shut down normally. The guest keeps Debian's normal journal configuration so logs remain available after a reboot. The volatile-journal transcript has SHA-256 `cc27376085eb656b3fb222197e34bb858c3f841673966f2fb22b585406350161`, and its timeline has SHA-256 `edfc0857343a0348668cdac45d96f642cab78a83d5f7312f49b2bb7cc3176709`.

The single-worker udev trial reached getty in 132.500 s, also within the control range. The serial device appeared at 119.875 s with one worker and at 111.454 s in the repeated control. The trial passed authentication, the timeout checks, C compilation and shutdown. The guest keeps Debian's worker policy. The single-worker transcript has SHA-256 `8e8ed4bca7fda4b94913a7203750483774c091239c9a71f01278c3fc9cbcb3d8`, and its timeline has SHA-256 `20b8884d3fbdf2b17cfba009a771a940a0b583c078646358f7559826188aca08`.

## Selected LZ4 image

The official `make debian-fast` path built the selected LZ4 image with the pinned Docker toolchain and verified caches, with networking disabled. It reproduced the research kernel byte for byte. The image uses `6.1.175-sdx86-fast` and the same installed-package manifest as the recommended `debian` profile. All 12 entries in the output checksum manifest passed independent readback. The build log is `.build/debian-fast-research/selected1-build.log`.

| Output | SHA-256 |
|---|---|
| `disk.img` | `352a5b21b4c8268c20e4a2e86d04fdd9f6fac0c971dd4addf5ea964660d99004` |
| `bzImage` | `dfec37341e69f68ff5b68a667ad2573a95be7a36e64580c5786373a230ea4fe0` |
| `linux.config` | `556f8c8b76a2524592e57f85f1e9e834a9f7b72071e272bb94b5505688c0d98a` |
| `linux-config.delta` | `6c5671551409179ae0db938d104662fc55a367449ded20c6f0a3cb86bfb7b7c6` |
| `installed-packages.txt` | `cb013ecdbb0d5367a877c533269e5d99beccb8f4102182136969f99e3401c19e` |

## Selected-image qualification

The acceptance runs used the selected disk above, BIOS SHA-256 `0024377e978b6b7b2ac4a7114db3628e4937bb6307b14e71a35d62320198572a`, the published Windows executable SHA-256 `ab81c73161fec2dcacf537532af103508cb928612d1a82e3557a2004bda5f502`, and the published Linux executable SHA-256 `9c35fb9f9b1e43f8dfac2d19b0d59339b9ac37371beea5d25ed06b92dcf75a2c`. Runs were serialized across Windows and WSL2.

The Windows real-time TAP boot reached getty in 183.406 host seconds and authenticated in 71.297 s. Both guest timeouts, private memory across `fork`, unprivileged file permissions, C compilation, package installation, host ICMP echo replies, authenticated Telnet, and password SSH passed. The verified SSH host identity SHA-256 was `99f38bedd801dafbb0606a78f1269747afd0fbe64ffbb99085c52330ca467ab0`. The offline restart reached getty in 174.172 s and authenticated in 62.891 s. It verified the absence of active network services, the saved ext4 marker, and the unchanged host key. Both shutdowns completed. Serial and timeline SHA-256 values are `a7c49211c3476101ea2a742ea3728ee5670926e5a980a0881189797f3ab3fa87` and `a5818a6812dfbec315e95abf4b198cf0c1c9ab2a8e58a810538b2fe6c70f842e`.

The Ubuntu WSL2 real-time TAP boot reached getty in 183.973 s and authenticated in 72.523 s. It passed the same guest checks and verified ICMP in both directions, authenticated Telnet, and password SSH. Its separately generated SSH host identity SHA-256 was `f6b17fccd08e437c945d5826cd05258d4a9f0fae79e43b6f15a2d4b66bcfbb5d`. The offline restart reached getty in 173.943 s and authenticated in 58.667 s. It verified the offline state, both timeouts, the ext4 marker, and the unchanged host key. Both shutdowns completed. Serial and timeline SHA-256 values are `3dbea079743758e35f4d2f7b3726eb570e8ff70c45dea7318e293cba47c526b4` and `8f8b7531d8a3702d10839086fc419096f60be9cbaf6ce369df9ff61d78a94f64`.

The Windows deterministic TAP replay used a copy of the Windows real-time test disk. It reached getty in 132.234 s and authenticated in 41.953 s. The package, process isolation, ICMP, Telnet and password SSH checks passed with the same host identity. The offline restart reached getty in 117.781 s and authenticated in 40.156 s. The marker and host key stayed on the disk, both timeout checks passed, and both boots shut down cleanly. Serial and timeline SHA-256 values are `0e102ab51d7ba2febcf26fa860c449c3ab4029c2cee3b5623386f6074654b31a` and `de9fd04f60293a50b6af049b1fb92c2e3162ee769d4056a13b59ffe576662f18`.

The WSL2 deterministic TAP replay used a copy of the WSL2 real-time test disk. It reached getty in 125.736 s and authenticated in 39.315 s. The package, process isolation, bidirectional ICMP, Telnet and password SSH checks passed with the same host identity. The offline restart reached getty in 113.582 s and authenticated in 37.225 s. Both timeouts, the ext4 marker, and the saved host key passed readback, and both shutdowns completed. Serial and timeline SHA-256 values are `2feb5e7e6c356f82b7a4299d5f0053ff12b62c32e744adf3028f5fa0f2a80ec9` and `548651f610c7b92ff9cb8abffab0aff63e6b9dbf783a46f66b420bd531aa87b8`.

On native Windows in real time, the staged offline mirror passed Debian APT's signed index update. APT installed and ran the official `hello` 2.10-3 i386 package in 193.000 host seconds after the index update. Both offline boots verified 900/600 and shut down normally. They reached getty in 177.828 s and 171.359 s, authenticated in 62.859 s and 60.172 s, and recovered the ext4 marker after restart. Serial and timeline SHA-256 values are `06424b9dcc212f0c3d38ea9f3b28face880eefe43f014fa50e7fa7f927530395` and `35ea7b97eee9b567aeab4b989039a94d8bb4d0c99c3ee39f9817fbe4982e7447`.

Read-only `e2fsck -fn` passed on the pristine image and both closed real-time TAP disks. The pristine image contains the selected kernel and configuration, the 900/600 files, and no pre-generated SSH host keys. Both TAP disks contain the persistence marker and a distinct root-owned Ed25519 identity with private mode `0600`. The stored public keys match the fingerprints verified during SSH authentication. The readback log SHA-256 is `455296cb55422830599b077280925ee0646f32f92fa430e02857b3a7cc6e6860`.

The preservation audit matched 51 files from the existing profiles and historical fixtures, all six original Phase 4 archives, and the production source at `4767a64`. The two writable TAP disks and the staged mirror disk were removed after readback. The raw transcripts, timelines and readback logs remain under `.build/debian-fast-research/`.

## Local release candidate

`make package` built seven local archives covering both hosts, the BIOS and all four guest profiles. Independent archive readback verified every outer checksum and each archived payload against its own manifest. The fast profile package includes the selected disk and kernel, the resolved configuration and delta, the pinned input and installed-package manifests, provenance, license notices and the build and guest guides.

`artifacts/release/sd-x86-debian-fast.tar.gz` has SHA-256 `8519a34dc6a6c3471de69762742e4c86986355cf22ed28e81ac957a37d69cc54`. The six original Phase 4 archives remain available byte for byte at `.build/debian-fast-research/phase4-release/`. Publication remains an owner decision.
