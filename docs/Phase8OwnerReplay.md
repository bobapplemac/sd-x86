# Phase 8 clean-host replay

Copy the three archives for your host and `SHA256SUMS` from `artifacts/release`. Compare the manifest with the [recorded candidate hashes](Phase8Qualification.md#candidate-binary-checksums). Start in a directory you own outside any source checkout. The launcher creates an offline BusyBox machine in real-time mode by default.

If the host has no SDK, run the archive replay before installing one. If you already installed the SDK on Linux, record it and use the standalone command below with an empty `PATH`. To build from a Git clone, follow the [source build prerequisites](Build.md#set-up-the-host-sdk).

## Windows x64 without WSL, Docker or TAP

Use an ordinary, unelevated PowerShell session. Record the Windows version and whether `Get-Command dotnet,docker` returns either program. Record the Windows optional-feature state or the system setup that establishes WSL is absent, and confirm the machine has no TAP driver installed.

Verify the three archives before extracting them. Stop if any checksum fails.

```powershell
$checksums = Get-Content -LiteralPath .\SHA256SUMS -ErrorAction Stop
foreach ($name in 'sd-x86-win-x64.zip', 'sd-x86-bios.tar.gz', 'sd-x86-busybox.tar.gz') {
    $hash = (Get-FileHash -LiteralPath $name -ErrorAction Stop).Hash.ToLowerInvariant()
    if ("$hash  $name" -cnotin $checksums) { throw "Missing or mismatched SHA-256 for $name" }
    "$hash  $name"
}
```

```powershell
Expand-Archive -LiteralPath .\sd-x86-win-x64.zip -DestinationPath .\sdx86-check
Set-Location .\sdx86-check
New-Item -ItemType Directory -Path artifacts/bios,artifacts/busybox | Out-Null
tar -xf ..\sd-x86-bios.tar.gz -C artifacts/bios
tar -xf ..\sd-x86-busybox.tar.gz -C artifacts/busybox
.\sd-x86.exe --config-help
.\sd-x86.ps1 create p8clean -Recipe busybox
.\sd-x86.ps1 inspect p8clean
.\sd-x86.exe --config machines/p8clean/machine.conf
```

At the login prompt, use `root` / `turtel`. Run `id` to confirm the shell and `test ! -e /sys/class/net/eth0 && echo OFFLINE` to confirm the machine has no guest Ethernet interface. Run `halt`. After `System halted`, press **Ctrl+]** and record `$LASTEXITCODE`.

If PowerShell blocks the verified launcher, use the process-level options in the [QuickStart troubleshooting guide](QuickStart.md#troubleshooting). If guest login stalls, record the last visible prompt, whether your username echoed and whether Ctrl+] exited the executable. [Corrected BusyBox console evidence](Phase8Qualification.md#corrected-busybox-package-replay)

## Bare-metal Linux x64

Use a regular user account on a supported glibc-based distribution. Record `uname -smr`, `/etc/os-release`, the physical host context and the result of `systemd-detect-virt` if available.

Verify the three archives before extracting them. Stop if any checksum fails.

```sh
(
    set -e
    for archive in sd-x86-linux-x64.tar.gz sd-x86-bios.tar.gz sd-x86-busybox.tar.gz; do
        awk -v name="$archive" '$2 == name' SHA256SUMS | sha256sum --strict --check -
    done
)
```

```sh
mkdir sdx86-check
tar -xf sd-x86-linux-x64.tar.gz -C sdx86-check
cd sdx86-check
mkdir -p artifacts/bios artifacts/busybox
tar -xf ../sd-x86-bios.tar.gz -C artifacts/bios
tar -xf ../sd-x86-busybox.tar.gz -C artifacts/busybox
./sd-x86 --config-help
./sd-x86.sh create p8clean --recipe busybox
./sd-x86.sh inspect p8clean
env -u DOTNET_ROOT -u DOTNET_ROOT_X64 PATH= ./sd-x86 --config machines/p8clean/machine.conf
```

Run the same login, offline check and halt commands as on Windows. Press **Ctrl+]** after `System halted` and record the host exit status with `echo $?`. Record the archive hashes, console outcome and any unexpected error. Retain the disposable machine for a second test or remove its directory after closing the host. Run one real-time guest at a time on the physical host.

## Evidence to return

For each host, record the platform details above, which three archives passed verification, whether `--config-help` printed the reference and `inspect` reported real-time mode and an absent NE2000, and whether the guest printed `OFFLINE` and `System halted`. Include the exit status after Ctrl+]. The [qualification record](Phase8Qualification.md) contains the existing Windows and WSL2 results and the candidate source archive checksum.
