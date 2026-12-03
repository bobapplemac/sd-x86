<#
.SYNOPSIS
Configure and inspect a dedicated TAP-Windows6 adapter for SD-x86.
.DESCRIPTION
Host-only uses static addresses. NAT uses an optional native WinNAT instance.
The script never installs, renames or removes the selected adapter.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('setup', 'status', 'teardown')][string]$Action,
    [Parameter(Mandatory)][ValidatePattern('^[a-z][a-z0-9]{0,9}$')][string]$Name,
    [ValidateSet('host-only', 'bridged', 'nat')][string]$Mode = 'host-only',
    [guid]$TapGuid = [guid]::Empty,
    [guid]$UplinkGuid = [guid]::Empty,
    [switch]$AcknowledgeExposure
)

$ErrorActionPreference = 'Stop'
if ($Action -eq 'setup') {
    if ($Mode -in 'bridged', 'nat' -and !$AcknowledgeExposure) {
        throw 'External exposure requires -AcknowledgeExposure.'
    }
    if ($TapGuid -eq [guid]::Empty) { throw 'Select a dedicated TAP with -TapGuid.' }
    if ($Mode -eq 'bridged') {
        if ($UplinkGuid -in [guid]::Empty, $TapGuid) { throw 'Select a separate physical adapter with -UplinkGuid.' }
    } elseif ($UplinkGuid -ne [guid]::Empty) { throw '-UplinkGuid applies only to bridging.' }
} elseif ($PSBoundParameters.Keys -match '^(Mode|TapGuid|UplinkGuid|AcknowledgeExposure)$') {
    throw 'Status and teardown take the network name only.'
}

$principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if (!$principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this script from an elevated PowerShell window.'
}

$stateRoot = 'HKLM:\SOFTWARE\SD-x86\Networks'
$statePath = Join-Path $stateRoot $Name
$natName = "SD-x86-$Name"
$hostOnlyAddress = '192.0.2.1'
$natAddress = '192.168.247.1'
$natPrefix = '192.168.247.0/24'

function Find-Tap([guid]$Id) {
    $adapters = @(Get-NetAdapter -IncludeHidden | Where-Object { [guid]$_.InterfaceGuid -eq $Id })
    if ($adapters.Count -ne 1 -or $adapters[0].InterfaceDescription -notmatch '^TAP-Windows Adapter V9(?:\s|$)') {
        throw 'The selected adapter is not a TAP-Windows6 adapter.'
    }
    return $adapters[0]
}

function Read-BridgeAdapters {
    $rows = @(netsh bridge show adapter)
    if ($LASTEXITCODE -ne 0) { throw 'Could not inspect Windows Network Bridge membership.' }
    foreach ($row in $rows) {
        if ($row -match '^\s*\d+\s+(?<id>\{[0-9a-f-]{36}\})\s+.*\s+(?<member>Yes|No)\s+(?<eligible>Yes|No)\s+\S+\s*$') {
            [pscustomobject]@{ Id = [guid]$Matches.id; Member = $Matches.member -eq 'Yes'; Eligible = $Matches.eligible -eq 'Yes' }
        }
    }
}

function Read-BridgeIds {
    $rows = @(netsh bridge list)
    if ($LASTEXITCODE -ne 0) { throw 'Could not inspect Windows Network Bridge instances.' }
    foreach ($row in $rows) {
        if ($row -match '^\s*(?<id>\{[0-9a-f-]{36}\})\s') { [guid]$Matches.id }
    }
}

function Assert-IsolatedTap($Adapter) {
    $id = '{' + $Adapter.InterfaceGuid.ToString().Trim('{}') + '}'
    $row = @(Read-BridgeAdapters | Where-Object Id -eq ([guid]$id))
    if ($row.Count -ne 1 -or $row[0].Member) { throw 'Cannot verify that the selected adapter is outside a Windows Network Bridge.' }

    $sharing = New-Object -ComObject HNetCfg.HNetShare
    foreach ($connection in $sharing.EnumEveryConnection) {
        if ($sharing.NetConnectionProps($connection).Guid -eq $id -and
            $sharing.INetSharingConfigurationForINetConnection($connection).SharingEnabled) {
            throw 'The selected TAP participates in Internet Connection Sharing.'
        }
    }

    $interfaces = @(Get-NetIPInterface -InterfaceIndex $Adapter.ifIndex)
    if ($interfaces.Forwarding -contains 'Enabled') { throw 'Disable forwarding on the dedicated TAP before setup.' }
    $routes = Get-NetRoute | Where-Object InterfaceIndex -eq $Adapter.ifIndex
    if ($routes | Where-Object DestinationPrefix -In '0.0.0.0/0', '::/0') { throw 'The selected TAP has a default route.' }
    $globalIPv6 = Get-NetIPAddress -AddressFamily IPv6 | Where-Object {
        $_.InterfaceIndex -eq $Adapter.ifIndex -and $_.IPAddress -notmatch '^fe80:'
    }
    if ($globalIPv6) { throw 'The dedicated adapter has a non-link-local IPv6 address.' }
}

function Find-WiredUplink([guid]$Id) {
    # NDIS physical medium 14 is IEEE 802.3. Native 802.11 and virtual adapters are excluded.
    $adapters = @(Get-NetAdapter -Physical | Where-Object { [guid]$_.InterfaceGuid -eq $Id -and $_.NdisPhysicalMedium -eq 14 })
    if ($adapters.Count -ne 1) { throw 'Select a physical wired Ethernet adapter.' }
    return $adapters[0]
}

function Assert-PreparedUplink($Adapter) {
    if ($Adapter.MediaConnectionState -ne 'Disconnected') { throw 'Unplug the dedicated wired uplink during bridge setup or teardown.' }
    $interfaces = @(Get-NetIPInterface -InterfaceIndex $Adapter.ifIndex -AddressFamily IPv4)
    if ($interfaces.Count -ne 1 -or $interfaces[0].Dhcp -ne 'Disabled') { throw 'Disable DHCP on the dedicated physical adapter before setup.' }
    if (Get-NetIPAddress | Where-Object { $_.InterfaceIndex -eq $Adapter.ifIndex -and $_.IPAddress -notmatch '^fe80:' }) {
        throw 'The dedicated physical adapter already has a host address.'
    }
}

function Find-BridgeAdapter([guid]$Id) {
    $bridge = @(Get-NetAdapter -IncludeHidden | Where-Object { [guid]$_.InterfaceGuid -eq $Id -and !$_.HardwareInterface })
    if ($bridge.Count -ne 1) { throw 'Could not identify the new virtual bridge adapter for disabling host IP bindings.' }
    return $bridge[0]
}

function Assert-OwnedBridge($Configuration) {
    $ids = @(Read-BridgeIds)
    if ($ids.Count -ne 1 -or $ids[0] -ne [guid]$Configuration.BridgeGuid) { throw 'Windows Network Bridge ownership has changed.' }
    $members = @(Read-BridgeAdapters | Where-Object Member)
    if ($members.Count -ne 2 -or [guid]$Configuration.TapGuid -notin $members.Id -or
        [guid]$Configuration.UplinkGuid -notin $members.Id) { throw 'Bridge membership no longer matches the recorded adapters.' }
}

function Assert-LayerTwoBridge([guid]$Id) {
    $bridgeAdapter = Find-BridgeAdapter $Id
    if (Get-NetAdapterBinding -Name $bridgeAdapter.Name | Where-Object { $_.Enabled -and $_.ComponentID -in 'ms_tcpip', 'ms_tcpip6' }) {
        throw 'The bridge still has host IP bindings. Leave the lab cable unplugged.'
    }
}

function Convert-IPv4ToNumber([string]$Address) {
    $bytes = [IPAddress]::Parse($Address).GetAddressBytes()
    return $bytes[0] * 16777216L + $bytes[1] * 65536L + $bytes[2] * 256L + $bytes[3]
}

function Assert-SubnetAvailable([string]$Prefix, [int]$SelectedIndex) {
    $network, $length = $Prefix.Split('/')
    foreach ($route in Get-NetRoute -AddressFamily IPv4) {
        if ($route.InterfaceIndex -eq $SelectedIndex -or $route.DestinationPrefix -eq '0.0.0.0/0') { continue }
        $other, $otherLength = $route.DestinationPrefix.Split('/')
        $range = [math]::Pow(2, 32 - [math]::Min([int]$length, [int]$otherLength))
        if ([math]::Floor((Convert-IPv4ToNumber $network) / $range) -eq [math]::Floor((Convert-IPv4ToNumber $other) / $range)) {
            throw "Subnet overlaps route $($route.DestinationPrefix) on interface $($route.InterfaceIndex)."
        }
    }
}

function Show-Network($Configuration, $Adapter) {
    "Mode: $($Configuration.Mode)"
    "Adapter: $($Adapter.Name)"
    if ($Configuration.Mode -eq 'bridged') {
        "Bridge GUID: $($Configuration.BridgeGuid)"
        "Physical uplink GUID: $($Configuration.UplinkGuid)"
        'Guest addressing: LAN DHCP or approved static address. Connect the dedicated lab cable after setup.'
    } else {
        "Host address: $($Configuration.Address)/$($Configuration.PrefixLength)"
        if ($Configuration.Mode -eq 'host-only') { 'Guest address: 192.0.2.2/30 (no gateway)' }
        else { "Guest address: $($Configuration.GuestAddress)/$($Configuration.PrefixLength) (gateway $($Configuration.Address))" }
    }
    "Emulator option: --network tap-windows:$($Configuration.TapGuid)"
}

function Read-Configuration {
    if (Test-Path $statePath) {
        (Get-ItemPropertyValue -Path $statePath -Name Configuration) | ConvertFrom-Json
    }
}

function Save-Configuration($Configuration) {
    New-Item -Path $statePath -Force | Out-Null
    Set-ItemProperty -Path $statePath -Name Configuration -Value ($Configuration | ConvertTo-Json -Compress)
}

function Set-UpBridge($Tap) {
    $physical = Find-WiredUplink $UplinkGuid
    Assert-PreparedUplink $physical
    Assert-IsolatedTap $physical
    if (Get-NetIPAddress | Where-Object { $_.InterfaceIndex -eq $Tap.ifIndex -and $_.IPAddress -notmatch '^fe80:' }) {
        throw 'Remove host IP addresses from the dedicated TAP or select a separate TAP before bridging.'
    }
    if (@(Read-BridgeIds).Count -ne 0 -or @(Read-BridgeAdapters | Where-Object Member).Count -ne 0) {
        throw 'The Windows bridge configuration already has a bridge. Existing bridges are left intact.'
    }
    $eligible = @(Read-BridgeAdapters | Where-Object Eligible)
    if ($TapGuid -notin $eligible.Id -or $UplinkGuid -notin $eligible.Id) { throw 'Windows does not report both adapters as bridgeable.' }

    netsh bridge create "adapter=$($Tap.ifIndex)" "adapter=$($physical.ifIndex)"
    if ($LASTEXITCODE -ne 0) { throw 'Windows did not create the bridge.' }
    $ids = @(Read-BridgeIds)
    if ($ids.Count -ne 1) { throw 'Could not establish bridge ownership. Leave the physical cable unplugged and inspect netsh bridge list.' }
    $configuration = @{ Mode = 'bridged'; TapGuid = $TapGuid.ToString(); UplinkGuid = $UplinkGuid.ToString(); BridgeGuid = $ids[0].ToString() }
    Assert-OwnedBridge $configuration
    try {
        $bridgeAdapter = Find-BridgeAdapter $ids[0]
        foreach ($binding in 'ms_tcpip', 'ms_tcpip6') {
            Disable-NetAdapterBinding -Name $bridgeAdapter.Name -ComponentID $binding -Confirm:$false | Out-Null
        }
        Assert-LayerTwoBridge $ids[0]
        Save-Configuration $configuration
    } catch {
        Assert-OwnedBridge $configuration
        netsh bridge destroy "bridge=$($ids[0].ToString('B'))"
        if ($LASTEXITCODE -ne 0) { throw 'Bridge rollback failed. Leave the physical cable unplugged and inspect netsh bridge list.' }
        if (Test-Path $statePath) { Remove-Item -LiteralPath $statePath }
        throw
    }
    Show-Network $configuration $Tap
}

$mutex = [Threading.Mutex]::new($false, 'Global\SD-x86-Network-Configuration')
try {
    try { $locked = $mutex.WaitOne([TimeSpan]::FromSeconds(20)) }
    catch [Threading.AbandonedMutexException] { $locked = $true }
    if (!$locked) { throw 'Another SD-x86 network operation is active.' }

    $configuration = Read-Configuration
    if ($configuration) {
        if ($Action -eq 'setup' -and ($Mode -ne $configuration.Mode -or $TapGuid -ne [guid]$configuration.TapGuid)) {
            throw 'This name has different settings. Tear it down before changing settings.'
        }
        $adapter = Find-Tap $configuration.TapGuid
        if ($configuration.Mode -eq 'bridged') {
            if ($Action -eq 'setup' -and $UplinkGuid -ne [guid]$configuration.UplinkGuid) { throw 'The recorded bridge uses a different uplink.' }
            Assert-OwnedBridge $configuration
            if ($Action -eq 'teardown') {
                $physical = Find-WiredUplink $configuration.UplinkGuid
                Assert-PreparedUplink $physical
                if ($adapter.MediaConnectionState -eq 'Connected') { throw 'Close the emulator before tearing down the bridge.' }
                netsh bridge destroy "bridge=$(([guid]$configuration.BridgeGuid).ToString('B'))"
                if ($LASTEXITCODE -ne 0) { throw 'Windows did not remove the owned bridge.' }
                Remove-Item -LiteralPath $statePath
                "Removed SD-x86 network $Name."
            } else {
                Assert-LayerTwoBridge $configuration.BridgeGuid
                Show-Network $configuration $adapter
            }
            return
        }
        $addresses = @(Get-NetIPAddress -InterfaceIndex $adapter.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue)
        $address = $addresses | Where-Object IPAddress -eq $configuration.Address
        if ($address -and $address.PrefixLength -ne $configuration.PrefixLength) { throw 'The recorded address has been changed.' }
        if ($configuration.Mode -eq 'nat') {
            $nat = Get-NetNat | Where-Object Name -eq $natName
            if ($nat -and $nat.InternalIPInterfaceAddressPrefix -ne $configuration.NatPrefix) { throw 'The recorded WinNAT instance has been changed.' }
        }
        if ($Action -eq 'teardown') {
            if ($adapter.MediaConnectionState -eq 'Connected') { throw 'Close the emulator before tearing down this TAP.' }
            if ($configuration.Mode -eq 'nat' -and $nat) { Remove-NetNat -Name $natName -Confirm:$false }
            if ($configuration.OwnsAddress -and $address) { $address | Remove-NetIPAddress -Confirm:$false }
            Remove-Item -LiteralPath $statePath
            "Removed SD-x86 network $Name."
        } else {
            Assert-IsolatedTap $adapter
            if (!$address -or ($configuration.Mode -eq 'nat' -and !$nat)) { throw 'The recorded network is incomplete. Tear it down before setup.' }
            Show-Network $configuration $adapter
        }
        return
    }

    if ($Action -ne 'setup') { "No SD-x86 network named $Name."; return }
    if (Test-Path $stateRoot) {
        foreach ($key in Get-ChildItem $stateRoot) {
            $existing = (Get-ItemPropertyValue -LiteralPath $key.PSPath -Name Configuration) | ConvertFrom-Json
            if ([guid]$existing.TapGuid -eq $TapGuid) { throw "The selected TAP already belongs to SD-x86 network $($key.PSChildName)." }
        }
    }
    $adapter = Find-Tap $TapGuid
    if ($adapter.MediaConnectionState -eq 'Connected') { throw 'Close the emulator before configuring this TAP.' }
    Assert-IsolatedTap $adapter
    if ($Mode -eq 'bridged') { Set-UpBridge $adapter; return }
    $ipv4 = Get-NetIPInterface -InterfaceIndex $adapter.ifIndex -AddressFamily IPv4
    if ($ipv4.Dhcp -ne 'Disabled') { throw 'Disable DHCP on the dedicated TAP before setup. The script preserves the adapter DHCP setting.' }

    $addresses = @(Get-NetIPAddress -InterfaceIndex $adapter.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue)
    $usesHostOnlySubnet = $Mode -eq 'host-only' -or ($addresses.Count -eq 1 -and
        $addresses[0].IPAddress -eq $hostOnlyAddress -and $addresses[0].PrefixLength -eq 30)
    if ($usesHostOnlySubnet) { $address = $hostOnlyAddress; $guestAddress = '192.0.2.2'; $length = 30; $prefix = '192.0.2.0/30' }
    else { $address = $natAddress; $guestAddress = '192.168.247.2'; $length = 24; $prefix = $natPrefix }
    if ($addresses.Count -gt 1 -or ($addresses.Count -eq 1 -and
        ($addresses[0].IPAddress -ne $address -or $addresses[0].PrefixLength -ne $length))) {
        throw 'The dedicated TAP already has a different IPv4 configuration.'
    }
    Assert-SubnetAvailable $prefix $adapter.ifIndex
    if ($Mode -eq 'nat') {
        if (@(Get-NetNat).Count) { throw 'An existing WinNAT instance is present. Keep it and use host-only or a separate host.' }
        if ((Get-Command Get-HnsNetwork -ErrorAction SilentlyContinue) -and
            (Get-HnsNetwork | Where-Object Type -In 'NAT', 'ICS')) {
            throw 'Windows Host Networking Service already manages a NAT or ICS network. Use host-only or a separate host.'
        }
    }

    $createdAddress = $false
    $createdNat = $false
    try {
        if (!$addresses.Count) {
            New-NetIPAddress -InterfaceIndex $adapter.ifIndex -IPAddress $address -PrefixLength $length -PolicyStore ActiveStore | Out-Null
            $createdAddress = $true
        }
        if ($Mode -eq 'nat') {
            New-NetNat -Name $natName -InternalIPInterfaceAddressPrefix $prefix | Out-Null
            $createdNat = $true
        }
        $configuration = @{
            Mode = $Mode; TapGuid = $TapGuid.ToString(); Address = $address
            GuestAddress = $guestAddress; PrefixLength = $length; NatPrefix = $prefix; OwnsAddress = $createdAddress
        }
        Save-Configuration $configuration
    } catch {
        if ($createdNat) { Remove-NetNat -Name $natName -Confirm:$false }
        if ($createdAddress) { Remove-NetIPAddress -InterfaceIndex $adapter.ifIndex -IPAddress $address -Confirm:$false }
        if (Test-Path $statePath) { Remove-Item -LiteralPath $statePath }
        throw
    }
    Show-Network $configuration $adapter
} finally {
    if ($locked) { $mutex.ReleaseMutex() }
    $mutex.Dispose()
}
