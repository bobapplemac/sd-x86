# Build and package SD-x86

Run the commands from the repository root with GNU Make, Python 3.9 or newer and the .NET SDK pinned in [global.json](../global.json). The host targets work on Windows and Linux. On Windows, use `mingw32-make` if GNU Make is installed under that name. Choose local tools with `PYTHON`, `DOTNET` or `DOCKER` on the Make command line. The guest targets need a Linux x64 Docker engine, space for the kernel working tree and guest disks, and access to the official image and source archives for the first build.

## Commands

| Command | Result |
|---|---|
| `make` or `make help` | Lists available targets. |
| `make build` | Builds the Release solution under `.build/host/`. |
| `make test` | Builds and runs the managed correctness checks. |
| `make publish` | Publishes the native Windows or Linux x64 executable. |
| `make publish-win` | Produces `artifacts/win-x64/sd-x86.exe`. |
| `make publish-linux` | Produces `artifacts/linux-x64/sd-x86`. |
| `make container` | Builds the pinned Linux toolchain image. |
| `make bios` | Assembles `artifacts/bios/sd-x86-bios.bin`. |
| `make busybox` | Builds `artifacts/busybox/bzImage` and `initramfs.cpio.gz`. |
| `make debian-stock` | Builds `artifacts/debian-stock/disk.img`. |
| `make images` | Builds BIOS, BusyBox and stock Debian. |
| `make all` | Tests, publishes for the native host and builds the images. |
| `make package` | Validates and archives built products under `artifacts/release/`. |
| `make clean` | Cleans this host's managed build and publish intermediates. |

To package both host platforms, run `make publish-win publish-linux`, `make images` and `make package`. The packages are local release candidates for owner review. The optimized `debian` profile belongs to Phase 4.

## Files and clean builds

- `src/` contains the production projects and independently assembled BIOS. `tests/` holds regression code and fixtures. `tools/` holds build and qualification tools.
- `artifacts/` contains finished executables, pristine guest inputs, notices, manifests, checksums and local archives. Each package includes the project's license and its product's checksum manifest.
- `.build/host/` contains per-host and per-target .NET intermediates. `.build/cache/` holds verified guest inputs. An empty cache makes the next guest build fetch the pinned inputs. `.build/private/` holds each Debian image's generated console credentials and matching disk digest.
- Copy pristine disks to `machines/` before booting. `make clean` preserves disks, artifacts, cached inputs and credentials.

## Standalone execution

The checked-in Release profiles produce self-contained x64 executables with embedded first-party managed PDBs. The .NET runtime uses JIT compilation and may extract bundled native libraries at startup. `DOTNET_BUNDLE_EXTRACT_BASE_DIR` selects a writable, user-private extraction directory. On Linux, use a supported glibc-based distribution with the .NET native dependencies, including the system C and C++ libraries, ICU and OpenSSL. To run offline, launch the executable directly with the chosen guest files. [Microsoft single-file deployment](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview) · [Linux native dependencies](https://learn.microsoft.com/en-us/dotnet/core/install/linux-debian#dependencies)

```sh
./sd-x86 --kernel /path/to/bzImage --initrd /path/to/initramfs.cpio.gz --append 'console=ttyS0,115200 loglevel=4 panic=-1'
./sd-x86 --bios /path/to/sd-x86-bios.bin --disk /path/to/machines/debian.img
```

Use `sd-x86.exe` on Windows. The BIOS, BusyBox and Debian test harnesses accept `--app` for standalone verification. [BIOS entry and boot path](Stage2Contracts.md#sdx86-bios-and-boot) · [Qualification scheduling](ValidationStrategy.md#scheduling-qualification-runs)

## Container builds

The [Dockerfile](../tools/containers/Dockerfile) pins the Debian base by digest and uses signed archive snapshots. The builders bind-mount the repository read-only plus separate download cache and output directories. Debian needs Linux i386 executable support for its chroot. Its image assembly runs offline and adds `SYS_ADMIN` for a private `/proc` mount during initramfs creation. `SDX86_DOCKER_MOUNT_PROFILE=apparmor=PROFILE` can select a profile with that mount permission. BIOS and BusyBox drop Linux capabilities. An isolated build daemon can select its outbound build network with `SDX86_DOCKER_FETCH_NETWORK`.

- BIOS provenance includes NASM version, source hashes and the ROM checksum.
- The BusyBox builder pins Linux 6.1.175 and BusyBox 1.36.1 by SHA-256 and uses a fixed build epoch. The outputs include both configs, the Linux config delta and compiler versions. Set `JOBS` in the environment to adjust compiler parallelism.
- The Debian builder gets packages from a pinned Bookworm archive using debootstrap signature verification. It verifies the qualified 6.1.0-47-686-pae kernel package against its recorded SHA-256. The image includes the 900/600 guest settings. Its manifest records installed packages and initramfs contents. Generated credentials, host keys and filesystem metadata can vary on a clean build. [Debian profile settings](DebianFixture.md#debian-stock-profile)

## Qualification records

For processor and device evidence from earlier revisions, see the [qualification matrix](QualificationMatrix.md), [engineering log](EngineeringLog.md) and [Phase 2 source audit register](reviews/Consolidated-Source-Audit.md).

## Redistribution inputs

Preserve the project's MIT license and the bundled .NET runtime's license and third-party notices. The Linux and BusyBox binaries are governed by GPL-2.0 terms. Preserve their license and notices and arrange complete corresponding source under the applicable GPL distribution option, including exact sources, configurations and build scripts. For the Debian image, use its package manifest to retain copyright notices, identify exact source packages and review any additional distribution terms. Review the source and notice set before public distribution. [Linux kernel licensing](https://www.kernel.org/doc/html/latest/process/license-rules.html) · [BusyBox license](https://busybox.net/license.html) · [Debian copyright policy](https://www.debian.org/doc/debian-policy/ch-docs.html#copyright-information)
