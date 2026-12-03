# Run SD-x86

## Unpack and boot

Extract the host archive into a directory you own. It contains `sd-x86.exe` and `sd-x86.ps1` on Windows, or `sd-x86` and `sd-x86.sh` on Linux. Extract the BIOS archive into `artifacts/bios/` under that directory. Extract a guest archive into `artifacts/PROFILE/`, with `PROFILE` matching its name. For example, the Debian image should be `artifacts/debian/disk.img`, alongside its manifest. Keep these extracted files as templates. The launcher makes a separate writable disk for each named machine.

| Profile | Use |
|---|---|
| `busybox` | A small RAM-based Linux shell. Changes inside the guest disappear at shutdown. |
| `debian-stock` | Debian 12 with the official i386 kernel and a persistent filesystem. |
| `debian` | Debian 12 with a kernel tailored to SD-x86. A good first choice. |
| `debian-fast` | Debian 12 with reduced kernel hardening for offline or isolated trusted labs. |

Use the following commands from the host archive directory. Linux needs Bash, coreutils and the shared system libraries expected by the published glibc executable. Windows uses PowerShell. Offline launch requires only the host package, BIOS and guest files.

```powershell
# Windows PowerShell
.\sd-x86.ps1 create mypc -Profile debian
.\sd-x86.ps1 start mypc
```

```sh
# Bash on Linux
./sd-x86.sh create mypc --profile debian
./sd-x86.sh start mypc
```

At the guest login prompt, use `root` and the educational password `turtel`. It is normal for the password to remain invisible while typing. A new machine defaults to **offline**, **real-time** execution and **256 MiB** of RAM. Give Debian time to reach its login prompt on a slower host. Run one real-time guest at a time per workstation, including across Windows and WSL2.

## Reopen or inspect a machine

Run `start mypc` again to reopen the same disk. Run `inspect mypc` to see its profile, saved memory and clock, disk path and MAC if assigned. Creation uses a new name and refuses to replace an existing machine. The emulator opens its writable image exclusively to prevent a second cooperating instance from opening the same disk.

Each machine directory under `machines/` contains `disk.img`, `machine.conf` and, after a real-time start with a NIC, `machine.mac`. For example, `machine.conf` contains:

```text
profile=debian
memory=256
clock=realtime
```

Set memory and clock when creating the machine, or override them for one boot with `start mypc -Memory 512 -Clock deterministic` in PowerShell and `start mypc --memory 512 --clock deterministic` in Bash. Back up the whole machine directory after shutdown so the disk, settings and MAC travel together. The Debian disk holds its SSH host keys. Keep the machine's profile aligned with its disk. Create another machine from the pristine image for a separate identity.

Build, packaging and cleanup commands leave `machines/` in place. The launchers provide creation, inspection and start commands. To retire a machine, shut it down, close its emulator, inspect the reported disk path, and remove that machine's directory manually when it is no longer needed.

## Shut down and exit

Run `systemctl halt` in Debian or `halt` in BusyBox. Wait for the guest to finish its shutdown and report `System halted`. If the host console stays open, press **Ctrl+]** to exit it and release the disk. A running guest can use the CPU's `HLT` instruction while waiting for an interrupt, so ordinary HLT does not close the host console. Closing the host before the guest finishes is equivalent to an abrupt stop for the guest filesystem.

## Optional networking

`start` leaves the machine offline unless you select a network mode. Use `-Network disconnected` or `--network disconnected` to make an NE2000 visible without a host link. Attached modes use links prepared by the [native network tools](Networking.md). Keep `debian-fast` offline or on an isolated trusted-lab link. Telnet and the published credentials are for lab use. Bridged and NAT launches require the launcher acknowledgement flag as well as the setup tool's separate acknowledgement.

Create the link separately, then use `-Network host-only -Link lab1` in PowerShell or `--network host-only --link lab1` in Bash. For example, after the Linux host-only setup, run:

```sh
sudo ip netns exec sdx86-lab1 runuser -u "$(id -un)" -- \
  bash ./sd-x86.sh start mypc --network host-only --link lab1
```

On Windows, start from ordinary PowerShell after privileged link setup has completed:

```powershell
.\sd-x86.ps1 start mypc -Network host-only -Link lab1
```

Set the guest's IP address as described in [Networking.md](Networking.md). Use real time for the first network-enabled Debian boot so it can generate its own Ed25519 SSH host key. Later boots reuse the key and the saved MAC. Stop the guest before tearing down its host link.

## Troubleshooting

- A missing executable, BIOS or profile disk usually means an archive was extracted one level too high or too low. Check the path in the launcher's message.
- If a disk is already in use, exit the other emulator after its guest has shut down, then retry the same machine.
- If a deterministic NIC start has no MAC yet, start with that NIC in real time once. An ordinary offline start needs no MAC file.
- If PowerShell blocks the downloaded launcher, verify the archive against the supplied `SHA256SUMS`. Then use `Unblock-File -LiteralPath .\sd-x86.ps1` for that verified script. If needed and permitted by local policy, `Set-ExecutionPolicy -Scope Process RemoteSigned` applies only to the current PowerShell session. [PowerShell execution policies](https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.core/about/about_execution_policies)
- For launch options, run `./sd-x86.sh --help` or `.\sd-x86.ps1 -Help`. If Bash reports permission denied on an extracted script, use `bash ./sd-x86.sh` or restore its executable bit.
