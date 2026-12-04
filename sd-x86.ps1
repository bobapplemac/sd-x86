[CmdletBinding()]
param(
    [Parameter(Position=0)][ValidateSet('create', 'inspect', 'migrate', 'start')][string]$Action,
    [Parameter(Position=1)][string]$Name,
    [ValidateSet('busybox', 'debian-stock', 'debian', 'debian-fast')][string]$Profile,
    [string]$Memory,
    [string]$Clock,
    [string]$Network,
    [string]$Steps,
    [switch]$AcknowledgeExposure,
    [switch]$Help
)

$ErrorActionPreference = 'Stop'
if ($Help -or !$Action) {
    @'
Usage:
  .\sd-x86.ps1 create NAME -Profile PROFILE [-Memory MIB] [-Clock MODE]
  .\sd-x86.ps1 inspect NAME
  .\sd-x86.ps1 migrate NAME
  .\sd-x86.ps1 start NAME [-Memory MIB] [-Clock MODE] [-Steps N]
      [-Network none|disconnected|tap-windows:GUID] [-AcknowledgeExposure]

Image recipes: busybox, debian-stock, debian, debian-fast.
New machines are offline with 256 MiB and a real-time clock.
Start uses machine.conf. Prepare TAP links separately with tools/network-windows.ps1.
'@
    return
}

if ($Name -cnotmatch '^[a-z][a-z0-9-]{0,31}$') {
    throw 'Use a machine name of 1 to 32 lowercase letters, digits or hyphens, starting with a letter.'
}
if ($Name -cmatch '^(con|prn|aux|nul|com[1-9]|lpt[1-9])$') { throw 'Choose a name that is usable on both Windows and Linux.' }
if ($Action -ne 'create' -and $PSBoundParameters.ContainsKey('Profile')) { throw '-Profile applies only to create.' }
if ($Action -ne 'start' -and ($PSBoundParameters.Keys -match '^(Network|Steps|AcknowledgeExposure)$')) {
    throw 'Network, steps and exposure acknowledgement apply only to start.'
}
if ($Action -in 'inspect', 'migrate' -and ($PSBoundParameters.Keys -match '^(Memory|Clock)$')) {
    throw 'Memory and clock overrides apply only to create and start.'
}

$machines = Join-Path $PSScriptRoot 'machines'
$machine = Join-Path $machines $Name
$config = Join-Path $machine 'machine.conf'
$bios = Join-Path $PSScriptRoot 'artifacts/bios/sd-x86-bios.bin'
foreach ($path in $machines, $machine, $config) {
    $entry = Get-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue
    if ($entry -and ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Use a regular machine path without a reparse point: $path"
    }
}
$emulator = Join-Path $PSScriptRoot 'sd-x86.exe'
if (!(Test-Path -LiteralPath $emulator -PathType Leaf)) { $emulator = Join-Path $PSScriptRoot 'artifacts/win-x64/sd-x86.exe' }
if (!(Test-Path -LiteralPath $emulator -PathType Leaf)) { throw 'Missing executable. Extract the Windows host archive or publish the Windows executable.' }

switch ($Action) {
    create {
        if (!$Profile) { throw 'Choose an image recipe with -Profile.' }
        $template = Join-Path $PSScriptRoot "artifacts/$($Profile.ToLowerInvariant())/disk.img"
        $arguments = @('--create-machine', $machine, '--bios', $bios, '--disk', $template)
    }
    inspect { $arguments = @('--inspect-config', $config) }
    migrate { $arguments = @('--migrate-config', $config, '--bios', $bios) }
    start { $arguments = @('--config', $config) }
}
if ($PSBoundParameters.ContainsKey('Memory')) { $arguments += @('--memory', $Memory) }
if ($PSBoundParameters.ContainsKey('Clock')) { $arguments += @('--clock', $Clock.ToLowerInvariant()) }
if ($PSBoundParameters.ContainsKey('Network')) { $arguments += @('--network', $Network) }
if ($PSBoundParameters.ContainsKey('Steps')) { $arguments += @('--steps', $Steps) }
if ($AcknowledgeExposure) { $arguments += '--acknowledge-exposure' }
& $emulator @arguments
exit $LASTEXITCODE
