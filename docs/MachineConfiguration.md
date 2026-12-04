# Machine configuration

Launch a machine with `sd-x86 --config PATH`. On Windows use `sd-x86.exe`. Use `--inspect-config PATH` to see the resolved boot paths and Ethernet settings. The executable reads the file directly. A package's native launcher can find the file by machine name.

Run `sd-x86 --config-help` to print the complete commented reference and exit. It requires only the standalone executable and its normal system libraries. The same reference is shipped as [`machine.example.conf`](machine.example.conf). Maintainers regenerate it with `make config-reference`.

## BIOS boot

`create` copies the BIOS ROM and a pristine guest disk into the machine directory and writes `machine.conf`. The recipe is used during creation. The directory contains everything that machine needs to boot with the standalone executable.

```ini
[machine]
memory=256
clock=realtime

[boot]
method=bios
rom=bios.bin
disk=disk.img

[ethernet]
present=false
mac=02:00:00:00:00:01
connected=false
```

`memory` is installed RAM in MiB. `clock` is `realtime` or `deterministic`. Relative paths are interpreted from the directory containing `machine.conf`, even when launched from another directory. Paths may contain spaces and are entered without quotes in the file. Use UTF-8, one `key=value` per line, and lowercase section names, keys and enumerated values. Blank lines and full-line `#` or `;` comments are accepted. Each section and key may appear once. Unknown keys and incompatible combinations are errors.

## Direct Linux boot

For direct boot, select a Linux `bzImage` compatible with the 32-bit boot protocol. For a working example, copy `bzImage` and `initramfs.cpio.gz` from the BusyBox archive into the machine directory. Replace the `[boot]` section with the following settings.

```ini
[boot]
method=linux
kernel=bzImage
initramfs=initramfs.cpio.gz
command-line=console=ttyS0,115200 loglevel=4 panic=-1
```

`initramfs` is optional. Omit `command-line` to use `console=ttyS0,115200`. The direct-boot method uses the kernel and optional initramfs in place of the BIOS ROM and ATA disk. BusyBox uses a RAM filesystem.

## Ethernet

| Virtual hardware | Configuration |
|---|---|
| No controller | `present=false`, `connected=false`. An optional MAC reserves an identity for future installation. |
| NE2000 with no external cable | `present=true`, `connected=false`, with a locally administered unicast `mac`. |
| NE2000 with a host connection | `present=true`, `connected=true`, with `mac`, `backend` and `interface`. |

For a Linux connection, use `backend=tap` and `interface=sxlab1` with the interface from your host setup. For a Windows connection, use `backend=tap-windows` and put the adapter GUID in `interface`. Omit `backend` and `interface` for offline and disconnected machines. The cable setting controls frame exchange with the host; it adds no guest-visible link-status register. The native tools [prepare the host link](Networking.md). Addresses, routes and DNS inside the guest remain guest settings.

An enabled, connected NE2000 opens its selected TAP on each launch. Check where the TAP leads when first configuring the machine and after changes to the host topology. The public guest credentials and unencrypted Telnet are for trusted labs. The `debian-fast` image has reduced kernel hardening and is intended for offline or isolated trusted operation. Use a distinct MAC on each machine that shares a network segment. Creation generates a MAC even if the controller is absent.

## Temporary overrides

With `--config PATH`, you can pass `--memory MIB`, `--clock MODE`, `--network none`, `--network disconnected`, or `--network tap:INTERFACE` on Linux and `--network tap-windows:GUID` on Windows. Connecting or installing a NIC for a configured machine requires its saved MAC. The overrides leave the file unchanged. `--steps N` can bound a diagnostic run.

## Migrate a Phase 6 machine

Halt the guest and exit the emulator. Back up its directory. Run `./sd-x86.sh migrate NAME` on Linux or `.\sd-x86.ps1 migrate NAME` on Windows with the original BIOS available under `artifacts/bios/`. To select a specific ROM, use the executable directly.

```sh
./sd-x86 --migrate-config machines/NAME/machine.conf --bios /path/to/sd-x86-bios.bin
```

Migration keeps the disk in place, copies the ROM, and transfers the saved memory, clock, and MAC. An offline legacy machine without a MAC receives one. The disk retains any guest SSH identity. `machine.conf.phase6` preserves the original settings. An existing `machine.mac` remains as an old record and the new configuration ignores it. Legacy Ethernet was selected at each launch, so migrated machines start with the controller absent. Edit `[ethernet]` or use a per-run override to reconnect the same identity.
