# Guest profiles and Phase 4 qualification

Phase 4 builds on the accepted [Phase 3 workflow](Build.md) at `0cbe7af` and the existing [qualification records](QualificationMatrix.md). Run performance comparisons serially. Real-time acceptance uses one emulated guest per physical host, including across Windows and WSL2. [Validation scheduling](ValidationStrategy.md#scheduling-qualification-runs)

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

Both serial logs show about 26 guest seconds between the early integrity initialization and the next reported kernel event, plus about 4.7 guest seconds during compiled-in X.509 certificate loading. Earlier PC samples locate multi-precision arithmetic, but do not identify its callers. The upstream certificate parser verifies self-signatures. The kernel crypto manager also runs algorithm tests. The message gaps alone cannot assign the earlier sample counts to either path. [Earlier boot profile](ExecutionPerformance.md#stock-debian-boot-profile) · [Linux X.509 signature checking](https://github.com/torvalds/linux/blob/v6.1/crypto/asymmetric_keys/x509_public_key.c#L82) · [Linux crypto tests](https://github.com/torvalds/linux/blob/v6.1/crypto/testmgr.c)
