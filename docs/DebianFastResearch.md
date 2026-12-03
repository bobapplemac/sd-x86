# Debian-fast research

This work starts from the accepted Phase 4 revision `4767a64151ea7abcf725f07968cd07fd18b9b65a`. The comparisons use the published SD-x86 binaries and the existing 256 MiB guest setup. The benchmark harness takes host-monotonic times and creates a fresh writable disk for each boot. Run one guest at a time with build and packaging work stopped. Compare getty, authentication, shell response and guest memory separately from C compilation, package installation, process creation, gzip and SHA-256. The runtime samples each include the serial command round trip.

## Reconstructing the early kernel

The initial Phase 4 disk with SHA-256 `2fe4ddc9a25165fc42431cbaf6ad104fbf7e48fd3fbe68662bb84fbadffb99f6` reached getty in 173.516 host seconds in deterministic mode. The preserved `.build/phase4/debian-build-retry.log` shows the use of upstream `i386_defconfig`, the options redefined by the fragment and the kernel objects compiled. The corresponding console log identifies Linux 6.1.175, the build timestamp, and the kernel command line. [Phase 4 result](GuestProfiles.md#tailored-debian-kernel)

The first reconstruction used that upstream default with the [Phase 4 tailored fragment](../tools/guest-config/debian-kernel.config). It removed the explicit AppArmor, Yama, strong stack protector, hardened usercopy, fortified source and initialization-on-allocation settings and enabled `CONFIG_CRYPTO_MANAGER_DISABLE_TESTS`. It used the current image builder with the same Bookworm package set, 900/600 timeouts, GRUB boot path and shared login configuration. Its full kernel config SHA-256 is `7dcbd759d2ecef19d894f3c5d1d35dd2d9252b142edbc96f06ce643ac8be549d`, and its disk hash is `9ad1d85d39f57995c3c1a14e0727d344574d168b28c73a2fa1d39fd35f9f0a65`. The first screening boot reached getty in 172.578 host seconds on Windows in deterministic mode. The disk bytes and kernel configuration are separate from the recorded historical build.

The same run authenticated in 41.328 s. It reported 243876 KiB total RAM and 222568 KiB available. Median serial round trip was 0.063 s. C compilation and execution took 11.766 s, and installation and execution of Debian `hello` took 8.719 s. Runtime medians were 1.953 s for 32 process launches, 21.797 s for gzip and 12.844 s for SHA-256. Offline checks, the two timeout checks and normal shutdown passed. The transcript under `.build/debian-fast-research/` has SHA-256 `f7cad2d09c5140bef5009c106b66dd95f8e5452184486d55a29ddc471b07f743`, and its startup timeline has SHA-256 `c57ad7f125dd6f1c54f2de98de4f398a1183cac98e1d9ccd591317d445336e9c`.

Comparing the lists of compiled C and assembler objects showed five paths present only in the historical build and 43 paths present only in the first reconstruction. The historical build included the 32-bit high-memory support and crash-dump objects. The first reconstruction added FUSE, socket diagnostics and nftables. The [closer reconstruction fragment](guest-profiles/debian-fast-reconstruction.config) restores the upstream high-memory choice and removes those added selections. The earlier build log records redefinitions for the timer and supported hardware. The closer fragment keeps those settings.

## Benchmark procedure

Use the same published executable, BIOS and clock mode for each profile. The native Windows executable and the Ubuntu WSL2 executable are distinct comparison hosts for reporting, but share the same physical host for scheduling. For each disk, run the Debian harness with `--public-login --measure-interactive --measure-workloads --expect-serial-device-timeout 900 --expect-login-timeout 600 --package PATH_TO_HELLO_DEB`. Set a distinct `--log` and `--startup-timeline` path for every run. The harness validates the same Debian `hello` package and records results without reserving a writable disk beyond the run.

The kernel self-test toggle controls tests of the in-kernel crypto API during initialization. The APT signature chain uses the Debian archive keys and the signed package indexes. Test both properties separately. [Linux crypto configuration](https://github.com/torvalds/linux/blob/v6.1/crypto/Kconfig) · [Debian APT archive authentication](https://manpages.debian.org/bookworm/apt/apt-secure.8.en.html)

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
