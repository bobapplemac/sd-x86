[CmdletBinding()]
param(
    [Parameter(Position=0)][ValidateSet('create', 'inspect', 'start')][string]$Action,
    [Parameter(Position=1)][string]$Name,
    [ValidateSet('busybox', 'debian-stock', 'debian', 'debian-fast')][string]$Profile,
    [ValidateRange(1, 2047)][int]$Memory,
    [ValidateSet('realtime', 'deterministic')][string]$Clock,
    [ValidateSet('none', 'disconnected', 'host-only', 'bridged', 'nat')][string]$Network = 'none',
    [string]$Link,
    [switch]$AcknowledgeExposure,
    [switch]$Help
)

$ErrorActionPreference = 'Stop'
if ($Help -or !$Action) {
    @'
Usage:
  .\sd-x86.ps1 create NAME -Profile PROFILE [-Memory MIB] [-Clock realtime|deterministic]
  .\sd-x86.ps1 inspect NAME
  .\sd-x86.ps1 start NAME [-Memory MIB] [-Clock realtime|deterministic]
      [-Network none|disconnected|host-only|bridged|nat] [-Link NAME] [-AcknowledgeExposure]

Profiles: busybox, debian-stock, debian, debian-fast.
New machines default to 256 MiB and real time. Starts default to offline.
Network links are prepared separately with tools/network-windows.ps1.
'@
    return
}

if ($Name -cnotmatch '^[a-z][a-z0-9-]{0,31}$') {
    throw 'Use a machine name of 1 to 32 lowercase letters, digits or hyphens, starting with a letter.'
}
if ($Name -cmatch '^(con|prn|aux|nul|com[1-9]|lpt[1-9])$') { throw 'Choose a name that is usable on both Windows and Linux.' }

if ($Action -ne 'create' -and $PSBoundParameters.ContainsKey('Profile')) { throw '-Profile applies only to create.' }
if ($Action -ne 'start' -and ($PSBoundParameters.Keys -match '^(Network|Link|AcknowledgeExposure)$')) {
    throw 'Networking options apply only to start.'
}
if ($Action -eq 'inspect' -and ($PSBoundParameters.Keys -match '^(Memory|Clock)$')) {
    throw 'Inspect takes a machine name only.'
}
if ($Network -in 'none', 'disconnected') {
    if ($Link -or $AcknowledgeExposure) { throw 'A link and exposure acknowledgement apply only to attached networking.' }
} else {
    if ($Link -cnotmatch '^[a-z][a-z0-9]{0,9}$') { throw 'Give the prepared Phase 5 network name with -Link.' }
    if ($Network -in 'bridged', 'nat' -and !$AcknowledgeExposure) { throw 'External exposure requires -AcknowledgeExposure.' }
}

function Assert-RegularPath([string]$Path) {
    $entry = Get-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
    if ($entry -and ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Use a regular machine path without a reparse point: $Path"
    }
}

$root = $PSScriptRoot
$machines = Join-Path $root 'machines'
$machine = Join-Path $machines $Name
$config = Join-Path $machine 'machine.conf'
$disk = Join-Path $machine 'disk.img'
$mac = Join-Path $machine 'machine.mac'
Assert-RegularPath $machines
Assert-RegularPath $machine

if ($Action -eq 'create') {
    if (!$Profile) { throw 'Choose a profile with -Profile.' }
    $Profile = $Profile.ToLowerInvariant()
    if (!$Memory) { $Memory = 256 }
    if (!$Clock) { $Clock = 'realtime' }
    $template = Join-Path $root "artifacts/$Profile/disk.img"
    if (!(Test-Path -LiteralPath $template -PathType Leaf)) { throw "Missing profile disk: $template. Extract the profile archive into artifacts/$Profile/." }
    $null = [IO.Directory]::CreateDirectory($machines)
    if (Test-Path -LiteralPath $machine) { throw "Cannot create $machine. Choose a new name." }
    $temporary = Join-Path $machines ('.creating-' + [guid]::NewGuid().ToString('N'))
    $null = [IO.Directory]::CreateDirectory($temporary)
    $stagedDisk = Join-Path $temporary 'disk.img'
    $stagedConfig = Join-Path $temporary 'machine.conf'
    try {
        [IO.File]::Copy($template, $stagedDisk)
        (Get-Item -LiteralPath $stagedDisk).IsReadOnly = $false
        [IO.File]::WriteAllText($stagedConfig, "profile=$Profile`nmemory=$Memory`nclock=$($Clock.ToLowerInvariant())`n", [Text.Encoding]::ASCII)
        # Moving the complete directory refuses an existing machine even if another creator just won the name.
        [IO.Directory]::Move($temporary, $machine)
    } catch {
        $nameTaken = Test-Path -LiteralPath $machine
        foreach ($entry in $stagedDisk, $stagedConfig) {
            if (Test-Path -LiteralPath $entry -PathType Leaf) { Remove-Item -LiteralPath $entry -Force }
        }
        [IO.Directory]::Delete($temporary)
        if ($nameTaken) { throw "Cannot create $machine. Choose a new name." }
        throw
    }
    "Created $machine"
    return
}

foreach ($path in $config, $disk, $mac) { Assert-RegularPath $path }
if (!(Test-Path -LiteralPath $config -PathType Leaf) -or !(Test-Path -LiteralPath $disk -PathType Leaf)) {
    throw "Incomplete or missing machine: $machine. Use create with a new name."
}
$settings = @([IO.File]::ReadAllLines($config))
if ($settings.Count -ne 3 -or $settings[0] -cnotmatch '^profile=(busybox|debian-stock|debian|debian-fast)$' -or
    $settings[1] -cnotmatch '^memory=[1-9][0-9]{0,3}$' -or [int]$settings[1].Substring(7) -gt 2047 -or
    $settings[2] -cnotmatch '^clock=(realtime|deterministic)$') {
    throw "Expected valid profile, memory and clock lines in $config."
}
$savedProfile = $settings[0].Substring(8)
$savedMemory = [int]$settings[1].Substring(7)
$savedClock = $settings[2].Substring(6)
$hasMac = Test-Path -LiteralPath $mac -PathType Leaf

if ($Action -eq 'inspect') {
    "Machine: $Name"
    "Profile: $savedProfile"
    "Memory: $savedMemory MiB"
    "Clock: $savedClock"
    "Disk: $disk"
    if ($hasMac) { "MAC: $(([IO.File]::ReadAllText($mac)).Trim())" }
    else { 'MAC: assigned on the first real-time start with a NIC' }
    return
}

if (!$Memory) { $Memory = $savedMemory }
if (!$Clock) { $Clock = $savedClock }
$Network = $Network.ToLowerInvariant()
$Clock = $Clock.ToLowerInvariant()
if ($savedProfile -eq 'debian-fast' -and $Network -in 'bridged', 'nat') {
    Write-Warning 'debian-fast has reduced hardening and is intended for offline or isolated trusted-lab use.'
}
$backend = $Network
if ($Link) {
    $state = "HKLM:\SOFTWARE\SD-x86\Networks\$Link"
    if (!(Test-Path -LiteralPath $state)) { throw 'The prepared network was not found. See Networking.md for setup.' }
    $configuration = Get-ItemPropertyValue -LiteralPath $state -Name Configuration | ConvertFrom-Json
    if ($configuration.Mode -ne $Network -or !$configuration.TapGuid) { throw 'The prepared network mode does not match -Network.' }
    $backend = "tap-windows:$([guid]$configuration.TapGuid)"
}

$emulator = Join-Path $root 'sd-x86.exe'
if (!(Test-Path -LiteralPath $emulator -PathType Leaf)) { $emulator = Join-Path $root 'artifacts/win-x64/sd-x86.exe' }
if (!(Test-Path -LiteralPath $emulator -PathType Leaf)) { throw 'Missing executable. Extract the Windows host archive or publish the Windows executable.' }
$bios = Join-Path $root 'artifacts/bios/sd-x86-bios.bin'
if (!(Test-Path -LiteralPath $bios -PathType Leaf)) { throw 'Missing BIOS. Extract the BIOS archive into artifacts/bios/.' }
$arguments = @('--bios', $bios, '--disk', $disk, '--memory', "${Memory}M", '--clock', $Clock, '--network', $backend)
if ($Network -ne 'none') {
    if ($Clock -eq 'deterministic' -and !$hasMac) { throw 'Start with a NIC in real time once to assign this machine its MAC.' }
    $arguments += @('--mac-file', $mac)
}
"Starting $Name ($Clock, $Network). After guest shutdown, use Ctrl+] to leave the host console."
& $emulator @arguments
exit $LASTEXITCODE
