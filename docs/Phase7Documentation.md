# Phase 7 documentation checks

The public entry points are the [quick start](QuickStart.md), [image recipes](GuestRecipes.md), [machine configuration](MachineConfiguration.md), [architecture](Architecture.md), [build guide](Build.md) and [network setup](Networking.md). The [distribution guide](Distribution.md) identifies the materials needed for a public release, including the GRUB boot code in the guest disks and the exact Debian source-package mapping still to be prepared.

## Configuration reference and recipe selector

At `76690d3`, native Windows and Ubuntu under WSL2 generated the same `machine.example.conf`, with SHA-256 `12bb4673fc945721877b3c2695e7252a62e04c8dabed21e0d07583ac1579f6ab`. Ubuntu ran `make config-reference test` using the pinned SDK. The native Windows build tool ran the same generation and test commands. The 85 managed checks passed on each host.

The reference regression inspected the active BIOS example and all four replacement examples. It also rejected an intentionally stale reference in a temporary workspace. The Windows ZIP and Linux tar archive emitted the checked-in reference from an extracted standalone executable in an empty working directory with an empty `PATH`. The reference action used no guest images or TAP, and ran from normal user sessions.

On both hosts the packaged launcher accepted the recipe option, rejected the retired creation flag, and preserved the disk and MAC in the legacy migration check. The configuration parser rejected recipe keys in runtime files. The image build scripts passed Bash syntax checks, and the old BusyBox builder selector and an unknown Debian recipe were rejected before image work.

## Guide and evidence review

The local link audit checked 136 repository-relative links and heading targets across the current guides. The CPU, board and BIOS sources, guest configuration inputs, qualification matrices and Phase 6 evidence matched `4490b36`. Historical reproduction text was updated only where a renamed guide or current builder option required a corrected reference. Real-time guest checks used a single guest on the workstation and disposable extracted packages.

## Final archive replay

The staged archives are under `.build/phase7-reference/artifacts/release/`. On native Windows and Ubuntu WSL2, each packaged launcher created a machine using the BusyBox recipe, booted through BIOS with the default real-time clock, authenticated over serial, and halted. The tests ran outside the source tree. They verified that the machine booted after moving aside the pristine BIOS and recipe disk and that disposable machine storage was removed.

| Evidence | SHA-256 |
|---|---|
| Windows serial transcript | `15ce4fa7b8b1c67aba89ace2eb5699ebaad5222bd8b4cedaa8e98b915ae37cd9` |
| Ubuntu serial transcript | `43b0e39fdfc82333f0b59bc20d79aa15e65ed44129cb9223e2c1e2dd4cb4ad9b` |
| Windows host ZIP | `af8831f66da244e4f95c4b2090d0753bcdc04a9d3f7e53a16c4396e0c84a8e66` |
| Linux host archive | `0d536a7656abfbac0d48a8c57e2002df179099b85a16573c473aa3d49711f43a` |

All seven final candidate archives and all seven previously staged Phase 6 archives matched their own manifests. Both final packages contained the reference and distribution guide. The staged Phase 7 archives use the accepted BIOS and guest image inputs. The clean guest rebuild and remaining platform combinations belong to Phase 8.
