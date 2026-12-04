# Distribution and source materials

SD-x86's original host, CPU, motherboard and BIOS source is MIT licensed. Each binary archive includes `SD-x86-LICENSE.txt`. Guest software and the bundled runtime retain their own terms.

| Component | What the archive contains | Source and notice review |
|---|---|---|
| .NET runtime | The host archives embed runtime code and include `dotnet-LICENSE.txt` and `dotnet-THIRD-PARTY-NOTICES.txt` from the resolved runtime pack. | Keep those files and record the version from host `provenance.txt`. The reviewed 10.0.12 packs carry MIT notices. Use the terms of the exact redistributed assets, including any platform-specific conditions identified by Microsoft. [Microsoft's .NET licensing notes](https://github.com/dotnet/core/blob/main/license-information.md) |
| Linux | BusyBox and the tailored Debian images include the upstream kernel artifacts, configuration and license files. `debian-stock` uses the Debian binary kernel. | Match the upstream tarball and config for tailored builds. Match the Debian source package and patches for the official i386 kernel and modules. Preserve the kernel's GPLv2 license and syscall note. [Linux kernel licensing rules](https://www.kernel.org/doc/html/latest/process/license-rules.html) |
| BusyBox | The BusyBox archive contains the GPLv2 license and build configuration. | Match the BusyBox source tarball, config and initramfs build scripts to the delivered image. [BusyBox licensing](https://busybox.net/license.html) |
| GNU GRUB | Every BIOS-bootable guest disk includes GRUB code produced from Debian's `grub-pc-bin` modules. The builder's `provenance.txt` gives the package version. | Map those modules to the matching Debian `grub2` source and packaging. Include GRUB in the source and notice review even when it is absent from the guest's installed package list. [GNU GRUB source and license](https://www.gnu.org/software/grub/grub-download.html) |
| Debian userspace | Debian recipe archives carry `installed-packages.txt`, build inputs and the complete guest disk. | Map each binary package and version to its source using the pinned archive metadata. Review the installed copyright files under `/usr/share/doc` and shared license texts under `/usr/share/common-licenses`. Preserve the copyright notices applicable to the shipped files. [Debian package copyright policy](https://www.debian.org/doc/debian-policy/ch-docs.html#copyright-information) · [Debian source package fields](https://www.debian.org/doc/debian-policy/ch-controlfields.html) |

## Public release handoff

1. Tie the exact candidate archives to a Git revision, checksums and provenance. Use the [build guide](Build.md) and guest recipe manifests to identify all inputs.
2. Prepare the source and notices for the exact binaries. For the GPL-covered guest components, include or offer complete corresponding source under the applicable license option. Collect the relevant versions, Debian packaging and patches, build configurations, and scripts used to build and install the distributed components. [GNU GPLv2 terms](https://www.gnu.org/licenses/old-licenses/gpl-2.0.html) · [GNU GPLv3 terms](https://www.gnu.org/licenses/gpl-3.0.en.html)
3. Read back the contents and verify that recipients can obtain the matching material for every covered component, including the GRUB boot code in the disks. Record the source delivery method alongside the archive hashes.

The local binary candidates supply provenance, notices and configuration inputs for this review. The per-package source mapping and complete source delivery set are release work. TAP-Windows6 is installed separately and the host packages contain only SD-x86's integration tooling. Final release approval remains with the owner.
