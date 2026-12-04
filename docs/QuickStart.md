# Run SD-x86

## Unpack and boot

Extract the host archive into a directory you own. It contains the standalone `sd-x86.exe` and native launcher `sd-x86.ps1` on Windows, or `sd-x86` and `sd-x86.sh` on Linux. Extract the BIOS archive into `artifacts/bios/` and a guest archive into `artifacts/RECIPE/` under that directory. For example, the Debian recipe disk should be `artifacts/debian/disk.img`.

| Recipe | Creates |
|---|---|
| `busybox` | A small Linux shell with a RAM filesystem. |
| `debian-stock` | Debian 12 with the official i386 kernel and a persistent filesystem. |
| `debian` | Debian 12 with a kernel tailored to SD-x86. A good first choice. |
| `debian-fast` | Debian 12 with reduced kernel hardening for offline or isolated trusted labs. |

```powershell
.\sd-x86.ps1 create mypc -Recipe debian
.\sd-x86.ps1 start mypc
```

```sh
./sd-x86.sh create mypc --recipe debian
./sd-x86.sh start mypc
```

At the serial prompt, log in with user `root` and password `turtel`. The password remains invisible while typing. A new machine defaults to **offline**, **real time** and **256 MiB** of RAM. Give Debian time to reach its login prompt on a slower host. Run one real-time guest at a time on the workstation, including across Windows and WSL2.

## Reopen, inspect or move a machine

Run `start mypc` again to open the same disk, or `inspect mypc` to see the saved hardware configuration. Creation refuses to reuse an existing machine name, and the emulator opens the writable disk exclusively.

Each new machine has its own `machines/mypc/machine.conf`, `bios.bin` and `disk.img`. The file records memory, clock, boot media and Ethernet settings, including its MAC. The writable disk holds the guest's files and any SSH keys. Back up the entire machine directory after shutdown. You can move that directory together with a compatible standalone executable and boot without the original recipe, BIOS archive or pristine disk.

```powershell
.\sd-x86.exe --config machines/mypc/machine.conf
```

```sh
./sd-x86 --config machines/mypc/machine.conf
```

Offline launch uses the executable and the configured boot files. It needs no SDK, companion shell, container or network driver. On Linux use a supported glibc distribution. Run `./sd-x86 --config-help` or `.\sd-x86.exe --config-help` for the full file reference, also shipped as [`machine.example.conf`](machine.example.conf). The [machine configuration guide](MachineConfiguration.md) covers direct Linux boot, temporary overrides and migration of an older machine. Build and cleanup commands preserve `machines/`. To retire a machine, halt it, close its emulator, inspect the reported disk path and deliberately remove that machine's directory.

## Shut down and exit

Run `systemctl halt` in Debian or `halt` in BusyBox. Wait for `System halted`, then press **Ctrl+]** to close the host console and release the disk. The CPU can execute `HLT` while waiting for an interrupt during normal operation. Closing the host early is equivalent to an abrupt stop for the guest filesystem.

## Optional networking

An offline machine has no NE2000 by default. For a temporary boot with an NE2000 and no host link, pass `-Network disconnected` to the PowerShell launcher or `--network disconnected` to the Bash launcher. The saved MAC stays the same.

Use the [networking guide](Networking.md) to prepare a dedicated host TAP and configure guest addresses. Set the attachment in `[ethernet]` in `machine.conf` to connect on each launch, or use a temporary network override. The guest credentials are public and Telnet is unencrypted. `debian-fast` has reduced kernel hardening and is intended for offline or isolated trusted operation. Use real time for a Debian disk's first boot with Ethernet so it can generate its own SSH host key.

## Troubleshooting

- A missing template during creation usually means that an archive was extracted one level too high or too low. Check the reported path. Existing machines use the boot files recorded in `machine.conf`.
- If a disk is in use, shut down its guest and exit the other emulator before retrying.
- If a saved TAP is unavailable, check the Linux namespace or Windows adapter GUID. To start offline once, pass `--network none` on Bash or `-Network none` on PowerShell. The saved attachment stays in the file.
- If a legacy machine needs migration, stop it and run the launcher's `migrate NAME` command while the BIOS archive is available.
- If PowerShell blocks the downloaded launcher, verify the archive against `SHA256SUMS`, then use `Unblock-File -LiteralPath .\sd-x86.ps1` for the verified script. If permitted by local policy, `Set-ExecutionPolicy -Scope Process RemoteSigned` applies only to that PowerShell process. [PowerShell execution policies](https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.core/about/about_execution_policies)
