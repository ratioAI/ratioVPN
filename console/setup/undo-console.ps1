#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Macht die Einrichtung durch setup-console.ps1 rückgängig.
.DESCRIPTION
    Entfernt Shell-Wert, Autologon, URL-Freigabe, Firewall-Regel, die Einbindung in Equalizer APO und den
    Hintergrundmodus von Ratio VPN und stellt Energieplan und Bluetooth-Energiesparen so her, wie das Setup sie vorfand.
    Das Konto bleibt, außer mit -KontoLoeschen. Andere Konten fasst das Skript nicht an.
    Protokoll: %ProgramData%\RatioConsole\setup.log.
.PARAMETER UserName
    Name des Kontos, das setup-console.ps1 eingerichtet hat.
.PARAMETER KontoLoeschen
    Löscht zusätzlich das Konto samt Profil (und damit die installierten Dateien).
.EXAMPLE
    .\undo-console.ps1
.EXAMPLE
    .\undo-console.ps1 -KontoLoeschen
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [ValidatePattern('^[A-Za-z0-9._-]{1,20}$')]
    [string]$UserName = 'Konsole',
    [switch]$KontoLoeschen
)

$ErrorActionPreference = 'Stop'

$StepCount = 10
$PhoneKeyboardPort = 47800
$FirewallRuleName = 'Ratio Console Handy-Tastatur'
$HiveMount = 'RatioKonsole'
$WinlogonKey = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon'
$Include = 'Include: ratio-console.txt'
$AdministratorsGroupSid = 'S-1-5-32-544'
$TrustedInstallerSid = 'S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464'
$SystemSid = 'S-1-5-18'
# Schreiben, Anlegen, Löschen, Rechte oder Besitz ändern, auch als generisches Recht: genug, um eine Datei zu ersetzen.
$WriteRightsMask = 0x500D0046
$InheritOnlyFlag = 2
# Hier hat setup-console.ps1 vermerkt, was es an gemeinsamen Einstellungen vorfand und änderte.
$StateKey = 'HKLM:\SOFTWARE\RatioConsole'
$GuidPattern = '[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}'
$PowerSettings = @(
    @{ State = 'StandbyTimeoutAc'; Group = 'SUB_SLEEP'; Setting = 'STANDBYIDLE' },
    @{ State = 'MonitorTimeoutAc'; Group = 'SUB_VIDEO'; Setting = 'VIDEOIDLE' }
)

function Write-Step([int]$Number, [string]$Text) {
    Write-Host ('[{0,2}/{1}] {2}' -f $Number, $StepCount, $Text)
}

# Dürfen andere Konten als SYSTEM, Administratoren, TrustedInstaller und der Aufrufer hier schreiben?
function Test-WritableByOthers([string]$Path) {
    $self = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $trusted = @($SystemSid, $AdministratorsGroupSid, $TrustedInstallerSid, $self)
    $rules = (Get-Acl -LiteralPath $Path).GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier])
    foreach ($rule in $rules) {
        if ($rule.AccessControlType -ne 'Allow') { continue }
        if (([int]$rule.PropagationFlags -band $InheritOnlyFlag) -ne 0) { continue }
        if (([int]$rule.FileSystemRights -band $WriteRightsMask) -eq 0) { continue }
        if ($trusted -notcontains $rule.IdentityReference.Value) { return $true }
    }
    return $false
}

# Wer das Skript oder seinen Ordner ändern darf, liefe beim nächsten Start als Administrator mit.
function Assert-AdminOnlyLocation {
    foreach ($path in @($PSScriptRoot, $PSCommandPath)) {
        if (-not (Test-WritableByOthers $path)) { continue }
        throw "$path dürfen auch andere Konten ändern. Das Skript nur aus einem Ordner starten, den allein Administratoren ändern dürfen (etwa dem eigenen publish-Ordner), nie aus dem Programmordner der Konsole."
    }
}

function Get-SetupState([string]$Name) {
    if (-not (Test-Path -Path $StateKey)) { return $null }
    return (Get-ItemProperty -Path $StateKey -Name $Name -ErrorAction SilentlyContinue).$Name
}

function Get-ProgramFiles {
    # Auch aus einer 32-Bit-PowerShell den echten Programmordner nehmen.
    if ($env:ProgramW6432) { return $env:ProgramW6432 }
    return $env:ProgramFiles
}

function Get-ProfilePath([string]$Sid) {
    $userProfile = Get-CimInstance -ClassName Win32_UserProfile -Filter "SID = '$Sid'"
    if ($null -eq $userProfile) { return $null }
    return $userProfile.LocalPath
}

# Ist das Konto angemeldet, liegt seine Registry schon unter HKU\<SID>; sonst wird NTUSER.DAT geladen.
function Mount-UserHive([string]$Sid, [string]$ProfilePath) {
    $loaded = "Registry::HKEY_USERS\$Sid"
    if (Test-Path -Path $loaded) { return $loaded }
    & reg.exe load "HKU\$HiveMount" (Join-Path $ProfilePath 'NTUSER.DAT') | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Registry von $UserName nicht ladbar (reg load $LASTEXITCODE)." }
    return "Registry::HKEY_USERS\$HiveMount"
}

function Dismount-UserHive([string]$Root) {
    if ($Root -ne "Registry::HKEY_USERS\$HiveMount") { return }
    # PowerShell hält Schlüssel offen, bis der Garbage Collector sie freigibt; sonst scheitert das Entladen.
    [gc]::Collect()
    [gc]::WaitForPendingFinalizers()
    & reg.exe unload "HKU\$HiveMount" | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Warning "Registry von $UserName bleibt geladen; nach einem Neustart ist sie frei." }
}

function Remove-RegistryValue([string]$Key, [string]$Name) {
    if (-not (Test-Path -Path $Key)) { return }
    Remove-ItemProperty -Path $Key -Name $Name -ErrorAction SilentlyContinue
}

# Autologon legt das Passwort als LSA-Geheimnis DefaultPassword ab; LsaStorePrivateData mit null löscht es.
function Remove-AutologonSecret {
    if (-not ('RatioConsoleLsa' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

public static class RatioConsoleLsa
{
    private const uint PolicyCreateSecret = 0x20;
    private const int ErrorFileNotFound = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct LsaUnicodeString
    {
        public ushort Length;
        public ushort MaximumLength;
        public IntPtr Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LsaObjectAttributes
    {
        public int Length;
        public IntPtr RootDirectory;
        public IntPtr ObjectName;
        public uint Attributes;
        public IntPtr SecurityDescriptor;
        public IntPtr SecurityQualityOfService;
    }

    [DllImport("advapi32.dll")]
    private static extern uint LsaOpenPolicy(IntPtr systemName, ref LsaObjectAttributes attributes, uint access, out IntPtr policy);

    [DllImport("advapi32.dll")]
    private static extern uint LsaStorePrivateData(IntPtr policy, ref LsaUnicodeString keyName, IntPtr privateData);

    [DllImport("advapi32.dll")]
    private static extern uint LsaClose(IntPtr policy);

    [DllImport("advapi32.dll")]
    private static extern int LsaNtStatusToWinError(uint status);

    public static int RemoveSecret(string name)
    {
        var attributes = new LsaObjectAttributes();
        attributes.Length = Marshal.SizeOf(typeof(LsaObjectAttributes));
        IntPtr policy;
        uint status = LsaOpenPolicy(IntPtr.Zero, ref attributes, PolicyCreateSecret, out policy);
        if (status != 0) return LsaNtStatusToWinError(status);
        IntPtr buffer = Marshal.StringToHGlobalUni(name);
        try
        {
            var key = new LsaUnicodeString();
            key.Buffer = buffer;
            key.Length = (ushort)(name.Length * 2);
            key.MaximumLength = (ushort)((name.Length + 1) * 2);
            int error = LsaNtStatusToWinError(LsaStorePrivateData(policy, ref key, IntPtr.Zero));
            return error == ErrorFileNotFound ? 0 : error;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
            LsaClose(policy);
        }
    }
}
'@
    }
    $result = [RatioConsoleLsa]::RemoveSecret('DefaultPassword')
    if ($result -ne 0) { throw "Gespeichertes Autologon-Passwort nicht gelöscht (Fehler $result)." }
}

function Reset-ConsoleUserRegistry($User) {
    $profilePath = Get-ProfilePath $User.SID.Value
    if (-not $profilePath) {
        Write-Step 1 "$UserName hat kein Profil; Shell-Wert und Verknüpfung gibt es nicht."
        return
    }
    if (-not $PSCmdlet.ShouldProcess("Registry von $UserName", 'Shell-Wert, Benachrichtigungs-Sperre, Hintergrundaufnahme und Verknüpfung entfernen')) { return }
    $root = Mount-UserHive $User.SID.Value $profilePath
    try {
        Remove-RegistryValue "$root\Software\Microsoft\Windows NT\CurrentVersion\Winlogon" 'Shell'
        Remove-RegistryValue "$root\Software\Microsoft\Windows\CurrentVersion\PushNotifications" 'ToastEnabled'
        Remove-RegistryValue "$root\Software\Microsoft\Windows\CurrentVersion\GameDVR" 'AppCaptureEnabled'
        Remove-RegistryValue "$root\Software\Microsoft\Windows\CurrentVersion\GameDVR" 'HistoricalCaptureEnabled'
    }
    finally {
        Dismount-UserHive $root
    }
    Remove-Item -Path (Join-Path $profilePath 'Desktop\Ratio Console.lnk') -ErrorAction SilentlyContinue
    Write-Step 1 "$UserName startet wieder mit dem normalen Desktop; Benachrichtigungen und Hintergrundaufnahme wie Standard, der Spielmodus bleibt an."
}

function Disable-ConsoleAutologon {
    $winlogon = Get-ItemProperty -Path $WinlogonKey
    if ($winlogon.DefaultUserName -ne $UserName) {
        Write-Step 2 "Autologon gehört nicht zu $UserName und bleibt, wie es ist."
        return
    }
    if (-not $PSCmdlet.ShouldProcess($UserName, 'Autologon ausschalten')) { return }
    Set-ItemProperty -Path $WinlogonKey -Name 'AutoAdminLogon' -Value '0'
    Remove-RegistryValue $WinlogonKey 'DefaultPassword'
    Remove-AutologonSecret
    Write-Step 2 "Autologon für $UserName ist aus, das gespeicherte Passwort gelöscht."
}

# netsh beschriftet in der Sprache von Windows; Kontoname und SID stehen aber wörtlich in der Ausgabe.
function Test-OwnReservation([string]$Text, $User) {
    if ($Text -match ('(?im)\s' + [regex]::Escape("$env:COMPUTERNAME\$UserName") + '\s*$')) { return $true }
    return ($null -ne $User) -and ($Text -match ([regex]::Escape($User.SID.Value) + '(?![-\d])'))
}

function Remove-PhoneKeyboardAccess($User) {
    $url = "http://+:$PhoneKeyboardPort/"
    $reservations = (& netsh.exe http show urlacl "url=$url") -join "`n"
    $isReserved = $reservations -match [regex]::Escape($url)
    if ($isReserved -and -not (Test-OwnReservation $reservations $User)) {
        Write-Warning "Die URL-Freigabe für $url gehört einem anderen Konto und bleibt."
    }
    elseif ($isReserved -and $PSCmdlet.ShouldProcess($url, 'URL-Freigabe löschen')) {
        & netsh.exe http delete urlacl "url=$url" | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "URL-Freigabe für $url nicht gelöscht (netsh $LASTEXITCODE)." }
    }
    $rule = Get-NetFirewallRule -DisplayName $FirewallRuleName -ErrorAction SilentlyContinue
    if ($null -ne $rule -and $PSCmdlet.ShouldProcess($FirewallRuleName, 'Firewall-Regel löschen')) {
        $rule | Remove-NetFirewallRule
    }
    Write-Step 3 "Handy-Tastatur: URL-Freigabe von $UserName und Firewall-Regel für Port $PhoneKeyboardPort sind entfernt."
}

function Get-EqualizerApoConfig {
    $path = $null
    $key = 'HKLM:\SOFTWARE\EqualizerAPO'
    if (Test-Path -Path $key) { $path = (Get-ItemProperty -Path $key).ConfigPath }
    if (-not $path) { $path = Join-Path (Get-ProgramFiles) 'EqualizerAPO\config' }
    if (Test-Path -Path $path) { return $path }
    return $null
}

function Unregister-EqualizerApoInclude {
    $config = Get-EqualizerApoConfig
    if (-not $config) {
        Write-Step 4 'Equalizer APO ist nicht installiert.'
        return
    }
    $mainFile = Join-Path $config 'config.txt'
    if (-not $PSCmdlet.ShouldProcess($mainFile, 'Einbindung der Konsole entfernen')) { return }
    if (Test-Path -Path $mainFile) {
        $kept = @([IO.File]::ReadAllLines($mainFile) | Where-Object { $_.Trim() -ne $Include })
        [IO.File]::WriteAllLines($mainFile, [string[]]$kept)
    }
    Remove-Item -Path (Join-Path $config 'ratio-console.txt') -ErrorAction SilentlyContinue
    Write-Step 4 'Equalizer APO bindet die Verzögerung der Konsole nicht mehr ein.'
}

# Ohne Vermerk stammt die Einrichtung von einer älteren Fassung, die nichts gemerkt hat; dann wie früher alle Geräte.
function Get-RecordedBluetoothDevices {
    if ($null -eq (Get-SetupState 'BluetoothRecorded')) { return $null }
    return ,([string[]]@(Get-SetupState 'BluetoothPowerDevices' | Where-Object { $_ }))
}

function Enable-BluetoothPowerSaving {
    $devices = @(Get-PnpDevice -Class Bluetooth -PresentOnly -ErrorAction SilentlyContinue)
    $settings = @(Get-CimInstance -Namespace root\wmi -ClassName MSPower_DeviceEnable -ErrorAction SilentlyContinue)
    $recorded = Get-RecordedBluetoothDevices
    $changed = 0
    foreach ($device in $devices) {
        $matching = $settings | Where-Object {
            -not $_.Enable -and $_.InstanceName.StartsWith($device.InstanceId, [StringComparison]::OrdinalIgnoreCase) -and
            ($null -eq $recorded -or $recorded -contains $_.InstanceName)
        }
        foreach ($setting in @($matching)) {
            if (-not $PSCmdlet.ShouldProcess($device.FriendlyName, 'Energiesparen wieder erlauben')) { continue }
            Set-CimInstance -InputObject $setting -Property @{ Enable = $true }
            $changed++
        }
    }
    Write-Step 5 "Bluetooth: Windows darf $changed Gerät(e) wieder zum Energiesparen abschalten (Standard)."
}

function Invoke-PowerCfg([string[]]$Arguments) {
    $output = & powercfg.exe @Arguments
    if ($LASTEXITCODE -ne 0) { throw "powercfg $($Arguments -join ' ') fehlgeschlagen ($LASTEXITCODE)." }
    return $output
}

function Get-ActivePowerScheme {
    $text = (Invoke-PowerCfg @('/getactivescheme')) -join "`n"
    if ($text -notmatch $GuidPattern) { throw 'Aktiver Energieplan nicht lesbar.' }
    return $Matches[0]
}

function Restore-PowerPlan {
    $scheme = "$(Get-SetupState 'PowerScheme')"
    if ($scheme -notmatch "^$GuidPattern$") {
        Write-Step 6 'Energieplan: Das Setup hat nichts vermerkt; er bleibt, wie er ist.'
        return
    }
    if (-not $PSCmdlet.ShouldProcess($scheme, 'Ruhezustand und Bildschirm-aus im Netzbetrieb zurückstellen')) { return }
    foreach ($setting in $PowerSettings) {
        $value = "$(Get-SetupState $setting.State)"
        if ($value -notmatch '^\d{1,10}$') { continue }
        Invoke-PowerCfg @('/setacvalueindex', $scheme, $setting.Group, $setting.Setting, $value) | Out-Null
    }
    # Erst setactive übernimmt geänderte Werte in den laufenden Plan; einen anderen aktiven Plan lässt das Skript in Ruhe.
    if ((Get-ActivePowerScheme) -eq $scheme) { Invoke-PowerCfg @('/setactive', $scheme) | Out-Null }
    Write-Step 6 'Energieplan: Ruhezustand und Bildschirm-aus im Netzbetrieb wie vor der Einrichtung.'
}

function Disable-RatioVpnBackground {
    $vpn = Join-Path (Get-ProgramFiles) 'Ratio VPN\RatioVPN.exe'
    if (-not (Test-Path -Path $vpn)) {
        Write-Step 7 'Ratio VPN ist nicht installiert.'
        return
    }
    if (-not $PSCmdlet.ShouldProcess($vpn, 'Hintergrundmodus entfernen')) { return }
    $process = Start-Process -FilePath $vpn -ArgumentList '--hintergrund-entfernen' -Wait -PassThru
    if ($process.ExitCode -ne 0) {
        Write-Step 7 "Ratio VPN Hintergrundmodus: Fehler $($process.ExitCode), Details im Protokoll von Ratio VPN."
        return
    }
    Write-Step 7 'Ratio VPN läuft nicht mehr im Hintergrund; Einstellungen liegen wieder im Benutzerprofil.'
}

function Show-ActiveHoursNote {
    Write-Step 8 'Die Nutzungszeit von Windows Update (17 bis 24 Uhr) bleibt; ändern unter Einstellungen, Windows Update.'
}

function Remove-ConsoleAccount($User) {
    if (-not $KontoLoeschen) {
        $target = '%LocalAppData%\Programs\RatioConsole'
        Write-Step 9 "Konto $UserName bleibt; die Konsole liegt weiter in dessen $target."
        return
    }
    if ($User.SID.Value -eq [Security.Principal.WindowsIdentity]::GetCurrent().User.Value) {
        throw "$UserName ist das Konto, in dem dieses Skript läuft, und wird nicht gelöscht."
    }
    $userProfile = Get-CimInstance -ClassName Win32_UserProfile -Filter "SID = '$($User.SID.Value)'"
    if ($null -ne $userProfile -and $userProfile.Loaded) { throw "$UserName ist angemeldet: erst abmelden, dann erneut starten." }
    if (-not $PSCmdlet.ShouldProcess($UserName, 'Konto und Profil löschen')) { return }
    if ($null -ne $userProfile) { Remove-CimInstance -InputObject $userProfile }
    Remove-LocalUser -SID $User.SID
    Write-Step 9 "Konto $UserName und sein Profil sind gelöscht."
}

$logFolder = Join-Path $env:ProgramData 'RatioConsole'
New-Item -ItemType Directory -Path $logFolder -Force -WhatIf:$false | Out-Null
Start-Transcript -Path (Join-Path $logFolder 'setup.log') -Append -WhatIf:$false | Out-Null
try {
    Assert-AdminOnlyLocation
    $user = Get-LocalUser -Name $UserName -ErrorAction SilentlyContinue
    if ($null -ne $user) { Reset-ConsoleUserRegistry $user }
    else { Write-Step 1 "Konto $UserName gibt es nicht; Shell-Wert und Verknüpfung entfallen." }
    Disable-ConsoleAutologon
    Remove-PhoneKeyboardAccess $user
    Unregister-EqualizerApoInclude
    Enable-BluetoothPowerSaving
    Restore-PowerPlan
    Disable-RatioVpnBackground
    Show-ActiveHoursNote
    if ($null -ne $user) { Remove-ConsoleAccount $user }
    else { Write-Step 9 "Konto $UserName gibt es nicht." }
    if ((Test-Path -Path $StateKey) -and $PSCmdlet.ShouldProcess($StateKey, 'Vermerke des Setups löschen')) { Remove-Item -Path $StateKey -Recurse }
    Write-Step 10 'Fertig. Nach einem Neustart meldet sich Windows wieder normal an.'
}
finally {
    Stop-Transcript | Out-Null
}
