[CmdletBinding()]
param([Parameter(Mandatory)][guid]$TapGuid)

$ErrorActionPreference = 'Stop'
$principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if (!$principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run the Windows host-only replay from elevated PowerShell.'
}

$adapters = @(Get-NetAdapter -IncludeHidden | Where-Object { [guid]$_.InterfaceGuid -eq $TapGuid })
if ($adapters.Count -ne 1) { throw 'Select one dedicated lab TAP by GUID.' }
$index = $adapters[0].ifIndex

function Assert-ExistingAddress {
    $addresses = @(Get-NetIPAddress -InterfaceIndex $index -AddressFamily IPv4)
    if ($addresses.Count -ne 1 -or $addresses[0].IPAddress -ne '192.0.2.1' -or $addresses[0].PrefixLength -ne 30) {
        throw 'The adoption replay requires the dedicated TAP to already have exactly 192.0.2.1/30.'
    }
}

Assert-ExistingAddress
$networkTool = Join-Path $PSScriptRoot '../tools/network-windows.ps1'
$name = 'p5' + [guid]::NewGuid().ToString('N').Substring(0, 8)
$statePath = "HKLM:\SOFTWARE\SD-x86\Networks\$name"
if (Test-Path -LiteralPath $statePath) { throw 'The generated test name already exists.' }

try {
    & $networkTool setup $name -Mode host-only -TapGuid $TapGuid
    $saved = Get-ItemPropertyValue -LiteralPath $statePath -Name Configuration
    $configuration = $saved | ConvertFrom-Json
    if ([guid]$configuration.TapGuid -ne $TapGuid -or $configuration.Mode -ne 'host-only' -or
        $configuration.Address -ne '192.0.2.1' -or $configuration.PrefixLength -ne 30 -or
        $configuration.OwnsAddress -ne $false) {
        throw 'Setup saved an unexpected machine registry record for the existing TAP.'
    }

    & $networkTool setup $name -Mode host-only -TapGuid $TapGuid
    & $networkTool status $name
    if ((Get-ItemPropertyValue -LiteralPath $statePath -Name Configuration) -ne $saved) {
        throw 'Repeated setup or status changed the saved configuration.'
    }

    & $networkTool teardown $name
    & $networkTool teardown $name
    if (Test-Path -LiteralPath $statePath) { throw 'The test registry record remains after teardown.' }
    Assert-ExistingAddress
    'PASS Windows machine-registry replay preserved the dedicated TAP address.'
} finally {
    if (Test-Path -LiteralPath $statePath) { & $networkTool teardown $name }
}
