# Build and package SD-x86

Run the commands from the repository root with GNU Make, Python 3.9 or newer and a stable .NET 10 SDK. The host targets work on Windows and Linux. On Windows, use `mingw32-make` if GNU Make is installed under that name. Choose local tools with `PYTHON`, `DOTNET` or `DOCKER` on the Make command line. The guest targets need a Linux x64 Docker engine, space for the kernel working tree and guest disks, and access to the official image and source archives for the first build.

## Set up the host SDK

From the repository root, run `dotnet --version` to see the SDK selected for `make build`. [global.json](../global.json) selects the newest installed stable SDK in the .NET 10.0 line. Use `dotnet --list-sdks` to see the available versions. The commands below install the latest stable .NET 10 SDK for the current user on Linux if needed. Install any system libraries required by your distribution first. [Microsoft's Linux SDK installation guide](https://learn.microsoft.com/en-us/dotnet/core/install/linux-scripted-manual)

```sh
(
    set -e
    installer=$(mktemp)
    trap 'rm -f -- "$installer"' EXIT
    curl -fsSL https://dot.net/v1/dotnet-install.sh -o "$installer"
    bash "$installer" --channel 10.0 --quality GA --install-dir "$HOME/.dotnet" --no-path
)
"$HOME/.dotnet/dotnet" --version
make build DOTNET="$HOME/.dotnet/dotnet"
```

Use the recorded toolchain when reproducing a qualified release. For example, Phase 8 used SDK `10.0.401` and bundled runtime `10.0.12`. Install the recorded SDK into a separate directory and pass that directory's executable with `DOTNET`. Run that executable with `--version` from the checkout before building. [Phase 8 build evidence](Phase8Qualification.md#clean-builds-and-host-bundles)

For the clean-host offline replay, copy the staged archives and launch the packaged executable. A fresh clone is for source builds. [Phase 8 clean-host replay](Phase8OwnerReplay.md)

## Commands

| Command | Result |
|---|---|
| `make` or `make help` | Lists available targets. |
| `make build` | Builds the Release solution under `.build/host/`. |
| `make test` | Builds and runs the managed checks and the configuration reference regression. |
| `make publish` | Publishes the native Windows or Linux x64 executable. |
| `make publish-win` | Produces `artifacts/win-x64/sd-x86.exe`. |
| `make publish-linux` | Produces `artifacts/linux-x64/sd-x86`. |
| `make config-reference` | Prints the reference from a temporary native publication into `docs/machine.example.conf` and checks its examples. |
| `make container` | Builds the pinned Linux toolchain image. |
| `make bios` | Assembles `artifacts/bios/sd-x86-bios.bin`. |
| `make busybox` | Builds `artifacts/busybox/disk.img` and the direct-boot kernel and initramfs. |
| `make debian-stock` | Builds `artifacts/debian-stock/disk.img`. |
| `make debian` | Builds `artifacts/debian/disk.img` with the tailored Linux kernel. |
| `make debian-fast` | Builds `artifacts/debian-fast/disk.img` with the performance-first lab kernel. |
| `make images` | Builds the BIOS and all four recipe images. |
| `make all` | Tests, publishes for the native host and builds the images. |
| `make package` | Validates and archives built products under `artifacts/release/`. |
| `make clean` | Cleans this host's managed build and publish intermediates. |

To package both host platforms, run `make publish-win publish-linux`, `make images` and `make package`. The `debian-fast` package is `artifacts/release/sd-x86-debian-fast.tar.gz`. Verify the archives against `artifacts/release/SHA256SUMS`. The packages are local release candidates for owner review. [Guest image recipes](GuestRecipes.md)

The Windows and Linux host archives include the standalone executable, native launcher, optional network provisioning script, launch guides and generated `machine.example.conf`. The BIOS and guest archives supply the templates for machine creation. A created machine boots from its own ROM and disk without the recipe files. [Extract and run the archives](QuickStart.md)

After editing configuration support or comments, run `make config-reference` and review the generated diff. `make test` compares the checked-in reference to `--config-help` and checks each documented example through the host parser with `--inspect-config`. Neither operation opens guest media or a TAP.

## Files and clean builds

- `src/` contains the production projects and independently assembled BIOS. `tests/` holds regression code and fixtures. `tools/` holds build and qualification tools.
- `artifacts/` contains finished executables, pristine guest inputs, notices, manifests, checksums and local archives. Each package includes the project's license and its product's checksum manifest.
- `.build/host/` contains per-host and per-target .NET intermediates. `.build/cache/` holds verified guest inputs. An empty cache makes the next guest build fetch the pinned inputs. Historical qualification builds stored their generated Debian credentials separately under `.build/private/`.
- Copy pristine disks to `machines/` before booting. `make clean` preserves disks, artifacts, cached inputs and credentials.

## Standalone execution

The checked-in Release profiles produce self-contained x64 executables with embedded first-party managed PDBs. The .NET runtime uses JIT compilation and may extract bundled native libraries at startup. `DOTNET_BUNDLE_EXTRACT_BASE_DIR` selects a writable, user-private extraction directory. On Linux, use a supported glibc-based distribution with the .NET native dependencies, including the system C and C++ libraries, ICU and OpenSSL. The host reads `machine.conf` directly. Relative media paths are based on that file. The individual boot arguments below remain available for diagnostic and qualification use. [Machine configuration](MachineConfiguration.md) · [Microsoft single-file deployment](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview) · [Linux native dependencies](https://learn.microsoft.com/en-us/dotnet/core/install/linux-debian#dependencies)

```sh
./sd-x86 --config machines/lab1/machine.conf
./sd-x86 --kernel /path/to/bzImage --initrd /path/to/initramfs.cpio.gz --append 'console=ttyS0,115200 loglevel=4 panic=-1'
./sd-x86 --bios /path/to/sd-x86-bios.bin --disk /path/to/machines/debian.img
```

Use `sd-x86.exe` on Windows. The BIOS, BusyBox and Debian test harnesses accept `--app` for standalone verification. [BIOS entry and boot path](Stage2Contracts.md#sdx86-bios-and-boot) · [Qualification scheduling](ValidationStrategy.md#scheduling-qualification-runs)

For optional networking, use a dedicated host link and store the machine's MAC and TAP attachment in `machine.conf`. [Network setup and remote access](Networking.md)

## Container builds

The [Dockerfile](../tools/containers/Dockerfile) pins the Debian base by digest and uses signed archive snapshots. The builders bind-mount the repository read-only plus separate download cache and output directories. Debian needs Linux i386 executable support for its chroot. The image assembly stage runs offline under Docker's default security policy. The stock recipe builds its initramfs from an explicit module list and the Debian image builder creates no `/proc` mount inside the chroot. BIOS assembly and the Linux and BusyBox compilation stages drop Linux capabilities. An isolated build daemon can select its outbound build network with `SDX86_DOCKER_FETCH_NETWORK`.

- BIOS provenance includes NASM version, source hashes and the ROM checksum.
- The BusyBox builder pins Linux 6.1.175 and BusyBox 1.36.1 by SHA-256 and uses a fixed build epoch. The outputs include both configs, the Linux config delta and compiler versions. Set `JOBS` in the environment to adjust compiler parallelism.
- All Debian recipes use debootstrap signature verification against the same pinned Bookworm archive and record installed packages. `debian-stock` verifies the official 6.1.0-47-686-pae kernel package by SHA-256 and records the initramfs contents. `debian` and `debian-fast` build the pinned upstream Linux with checked-in configuration fragments and record the expanded configurations, deltas and compiler versions. Debian disk bytes may vary because the installed password salt and filesystem metadata are created during assembly. [Guest image configuration](GuestRecipes.md)
- The `debian-fast` builder verifies and extracts the pinned Debian amd64 LZ4 tool into its kernel build container. The cache retains the Debian package, and the kernel provenance records its SHA-256 and version. [Compression measurements](DebianFastResearch.md#controlled-configuration-trials)

If an older checkout stops at `cannot mount proc read-only`, update the checkout and retry `make debian-stock` to reuse its downloaded inputs. `debootstrap` can still warn about its own optional `/proc` mount and continue installing the guest. For a host with a custom AppArmor policy, `SDX86_DOCKER_MOUNT_PROFILE=apparmor=PROFILE` selects a locally installed profile for the offline Debian image assembly container. [Debian debootstrap source](https://sources.debian.org/src/debootstrap/1.0.128%2Bnmu2%2Bdeb12u2/functions/) · [Docker AppArmor profiles](https://docs.docker.com/engine/security/apparmor/)

## Qualification records

For processor and device evidence from earlier revisions, see the [qualification matrix](QualificationMatrix.md), [engineering log](EngineeringLog.md) and [Phase 2 source audit register](reviews/Consolidated-Source-Audit.md).

The Phase 3 Release solution built and passed all 84 managed checks on native Windows x64 and Ubuntu 24.04 WSL2 with SDK 10.0.401. Both profiles bundled .NET 10.0.12. PE debug directory inspection found embedded portable PDBs in all four first-party assemblies. Native GNU Make 4.4.1 on Windows and GNU Make 4.3 on WSL2 exercised the host targets. A disposable disk and existing finished products survived `make clean` with matching checksums.

Both native-format executable files ran from temporary directories without the SDK on their executable search paths. Windows ran with a non-administrator token. Both executables passed the BIOS service, official GRUB and BusyBox serial shell checks with the container outputs.

Docker Engine 29.1.3 on WSL2 built the pinned x64 toolchain. The clean Debian input fetch verified the signed Bookworm Release file, and the final `make images` replay completed with verified caches and container networking disabled. NASM 2.16.01 reproduced the accepted BIOS byte for byte. The repeated BusyBox builds matched at the kernel and initramfs outputs. The Debian image reproduced the qualified kernel digest, the 900/600 settings and a clean ext4 check.

| Repeated artifact | SHA-256 |
|---|---|
| BIOS ROM | `0024377e978b6b7b2ac4a7114db3628e4937bb6307b14e71a35d62320198572a` |
| BusyBox profile `bzImage` | `8430d55237f04f5cf9be0059f836351cb828a97abb5ed73e02a9b854b49dc71f` |
| BusyBox profile `initramfs.cpio.gz` | `26cd5a4a5f7ff4f7ecbf8b0f0db15d717e1b4ffd473461fc7ec704bcceae2c41` |

The standalone Windows executable completed offline deterministic Debian acceptance with `check-debian-console.py --app` from a temporary directory. It booted the clean-cache disk through BIOS and GRUB, authenticated on the serial console, confirmed 900/600, compiled and ran C, and shut down normally. The booted template SHA-256 was `e5292286d394a1234278350ebd04ec3a4349dc332787a2e7504cbf44a17fb06e`. The cached rebuild passed independent filesystem, kernel and settings checks and produced template SHA-256 `a1588faf983f02a9bf22a49eae9438c2cdd523ad21fce6ecbbc54f86a933942f`. The startup timeline SHA-256 was `bcd8c7175564cd3225f3053dc747d05d2340604e058164933aee0663d21e6e75` and the serial transcript SHA-256 was `9fc2cdf0f1045ba14a8568c52b3ba75301b1daeee383e9b6de0aca189a95a6b3`.

Native Windows `make package` produced five local archives. Independent checks hashed the archives and their manifest-listed contents and verified the Linux executable mode and the separation of Debian console credentials from the package.

## Redistribution inputs

See the [distribution guide](Distribution.md) for the license and provenance inventory, including the GRUB code inside the boot disks and the corresponding-source work for public release.
