#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Richtet diesen PC als Ratio Console ein: Konto, Wächter als Shell, Autologon und Freigaben.
.DESCRIPTION
    Einmal als Administrator ausführen. Das Skript lässt sich gefahrlos wiederholen; was schon eingerichtet ist,
    bleibt, wie es ist. Protokoll: %ProgramData%\RatioConsole\setup.log. Rückgängig: undo-console.ps1.
.PARAMETER UserName
    Name des Standardkontos, in dem die Konsole läuft.
.PARAMETER PublishDir
    Ordner mit RatioConsole.exe und RatioConsole.Watchdog.exe (Ausgabe von build.bat). Standard: Ordner dieses Skripts.
    Das Skript selbst startet nur aus einem Ordner, den allein Administratoren ändern dürfen.
.PARAMETER SkipAutologon
    Keine automatische Anmeldung einrichten.
.EXAMPLE
    .\setup-console.ps1
.EXAMPLE
    .\setup-console.ps1 -SkipAutologon -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [ValidatePattern('^[A-Za-z0-9._-]{1,20}$')]
    [string]$UserName = 'Konsole',
    [string]$PublishDir = $PSScriptRoot,
    [switch]$SkipAutologon
)

$ErrorActionPreference = 'Stop'

$StepCount = 14
$MinimumBuild = 26200
$PhoneKeyboardPort = 47800
$FirewallRuleName = 'Ratio Console Handy-Tastatur'
$HiveMount = 'RatioKonsole'
$AutologonUrl = 'https://live.sysinternals.com/Autologon64.exe'
$RequiredFiles = @('RatioConsole.exe', 'RatioConsole.Watchdog.exe')
$UsersGroupSid = 'S-1-5-32-545'
$AdministratorsGroupSid = 'S-1-5-32-544'
$TrustedInstallerSid = 'S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464'
$SystemSid = 'S-1-5-18'
# Schreiben, Anlegen, Löschen, Rechte oder Besitz ändern, auch als generisches Recht: genug, um eine Datei zu ersetzen.
$WriteRightsMask = 0x500D0046
$InheritOnlyFlag = 2
# Was das Setup an gemeinsamen Einstellungen ändert, merkt es sich hier, damit undo-console.ps1 nur das zurücknimmt.
$StateKey = 'HKLM:\SOFTWARE\RatioConsole'
$GuidPattern = '[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}'
$PowerSettings = @(
    @{ State = 'StandbyTimeoutAc'; Group = 'SUB_SLEEP'; Setting = 'STANDBYIDLE' },
    @{ State = 'MonitorTimeoutAc'; Group = 'SUB_VIDEO'; Setting = 'VIDEOIDLE' }
)
$MaxLipSyncDelayMs = 2000
$MaxSettingsBytes = 1MB
$AdminOnlyFiles = @('*.ps1', 'Autologon64.exe')
$UpdateLeftoverSuffixes = @('.old', '.new', '.unconfirmed', '.incomplete')
$script:Password = $null

function Write-Step([int]$Number, [string]$Text) {
    Write-Host ('[{0,2}/{1}] {2}' -f $Number, $StepCount, $Text)
}

function Get-ProgramFiles {
    # Auch aus einer 32-Bit-PowerShell den echten Programmordner nehmen.
    if ($env:ProgramW6432) { return $env:ProgramW6432 }
    return $env:ProgramFiles
}

function Set-RegistryValue([string]$Key, [string]$Name, $Value, [string]$Type) {
    if (-not (Test-Path -Path $Key)) { New-Item -Path $Key -Force | Out-Null }
    New-ItemProperty -Path $Key -Name $Name -Value $Value -PropertyType $Type -Force | Out-Null
}

function Get-SetupState([string]$Name) {
    if (-not (Test-Path -Path $StateKey)) { return $null }
    return (Get-ItemProperty -Path $StateKey -Name $Name -ErrorAction SilentlyContinue).$Name
}

# Nur der Zustand vor der ersten Einrichtung zählt; ein zweiter Lauf würde sonst die eigenen Werte als Original merken.
function Save-SetupStateOnce([string]$Name, $Value, [string]$Type) {
    if ($null -ne (Get-SetupState $Name)) { return }
    Set-RegistryValue $StateKey $Name $Value $Type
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

function Read-NewPassword {
    $first = Read-Host -AsSecureString "Neues Passwort für $UserName"
    $second = Read-Host -AsSecureString 'Passwort wiederholen'
    if ($first.Length -eq 0) { throw 'Ein leeres Passwort geht nicht: Autologon und Profil brauchen eines.' }
    if ((ConvertTo-PlainText $first) -cne (ConvertTo-PlainText $second)) { throw 'Die beiden Passwörter sind verschieden.' }
    $script:Password = $first
    return $first
}

function Get-ConsolePassword {
    if ($null -eq $script:Password) {
        $script:Password = Read-Host -AsSecureString "Passwort von $UserName"
        if ($script:Password.Length -eq 0) { throw 'Ein leeres Passwort geht nicht: Autologon und Profil brauchen eines.' }
    }
    return $script:Password
}

function ConvertTo-PlainText([Security.SecureString]$Secure) {
    $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($Secure)
    try { return [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
}

# Startet kurz cmd.exe als Konsolen-Konto: legt das Profil an und prüft dabei das Passwort.
function Invoke-AsConsoleUser {
    $credential = New-Object System.Management.Automation.PSCredential ("$env:COMPUTERNAME\$UserName", (Get-ConsolePassword))
    $cmd = Join-Path $env:SystemRoot 'System32\cmd.exe'
    Start-Process -FilePath $cmd -ArgumentList '/c', 'exit' -Credential $credential -LoadUserProfile `
        -WorkingDirectory $env:SystemRoot -WindowStyle Hidden -Wait
}

function Get-ProfilePath([string]$Sid) {
    $userProfile = Get-CimInstance -ClassName Win32_UserProfile -Filter "SID = '$Sid'"
    if ($null -eq $userProfile) { return $null }
    return $userProfile.LocalPath
}

function Test-IsAdministrator($User) {
    try {
        $admins = @(Get-LocalGroupMember -SID $AdministratorsGroupSid)
        return [bool]($admins | Where-Object { $_.SID -eq $User.SID })
    }
    catch {
        # Get-LocalGroupMember scheitert an verwaisten Einträgen in der Gruppe; dann bleibt nur der Hinweis.
        Write-Warning "Mitglieder der Administratoren nicht lesbar: $($_.Exception.Message)"
        return $false
    }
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

function Assert-MicrosoftSigned([string]$Path) {
    $signature = Get-AuthenticodeSignature -FilePath $Path
    $subject = ''
    if ($signature.SignerCertificate) { $subject = $signature.SignerCertificate.Subject }
    if ($signature.Status -ne 'Valid' -or $subject -notlike '*Microsoft Corporation*') {
        throw "$Path ist nicht gültig von Microsoft signiert ($($signature.Status)); Autologon wird nicht ausgeführt."
    }
}

function Test-WindowsBuild {
    $build = [int](Get-CimInstance -ClassName Win32_OperatingSystem).BuildNumber
    if ($build -lt $MinimumBuild) {
        Write-Step 1 "Windows-Build $build ist älter als 25H2 ($MinimumBuild); getestet ist die Konsole nur ab 25H2."
        return
    }
    Write-Step 1 "Windows-Build $build passt."
}

function Initialize-ConsoleAccount {
    $user = Get-LocalUser -Name $UserName -ErrorAction SilentlyContinue
    if ($null -ne $user) {
        if (Test-IsAdministrator $user) {
            throw "$UserName ist Administrator. Die Konsole läuft nur in einem Standardkonto: erst aus der Gruppe Administratoren nehmen."
        }
        Write-Step 2 "Konto $UserName gibt es schon (Standardbenutzer)."
        return $user
    }
    if (-not $PSCmdlet.ShouldProcess($UserName, 'Standardkonto anlegen')) { return $null }
    $user = New-LocalUser -Name $UserName -Password (Read-NewPassword) -FullName 'Ratio Console' `
        -Description 'Konto der Ratio Console' -PasswordNeverExpires -AccountNeverExpires
    Add-LocalGroupMember -SID $UsersGroupSid -Member $user
    Write-Step 2 "Konto $UserName als Standardbenutzer angelegt."
    return $user
}

function Initialize-ConsoleProfile([string]$Sid) {
    $path = Get-ProfilePath $Sid
    if ($path) {
        Write-Step 3 "Profil von $UserName liegt in $path."
        return $path
    }
    if (-not $PSCmdlet.ShouldProcess($UserName, 'Profil anlegen')) { return $null }
    Invoke-AsConsoleUser
    $path = Get-ProfilePath $Sid
    if (-not $path) { throw "Windows hat für $UserName kein Profil angelegt." }
    Write-Step 3 "Profil von $UserName angelegt: $path."
    return $path
}

function Install-ConsoleFiles([string]$Sid, [string]$ProfilePath) {
    $source = (Resolve-Path -Path $PublishDir).ProviderPath
    foreach ($name in $RequiredFiles) {
        if (-not (Test-Path -Path (Join-Path $source $name))) { throw "$name fehlt in $source. Erst build.bat ausführen." }
    }
    $target = Join-Path $ProfilePath 'AppData\Local\Programs\RatioConsole'
    if ($source.TrimEnd('\') -eq $target.TrimEnd('\')) {
        Write-Step 4 "Dateien liegen schon in $target."
        return $target
    }
    if (-not $PSCmdlet.ShouldProcess($target, 'Dateien kopieren und Schreibrecht geben')) { return $target }
    New-Item -ItemType Directory -Path $target -Force | Out-Null
    & robocopy.exe $source $target /MIR /XF @AdminOnlyFiles /R:2 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null
    # robocopy meldet Erfolg mit Codes unter 8.
    if ($LASTEXITCODE -ge 8) { throw "Kopieren nach $target fehlgeschlagen (robocopy $LASTEXITCODE). Läuft die Konsole noch?" }
    & icacls.exe $target /grant "*${Sid}:(OI)(CI)M" /T /Q | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Schreibrecht für $UserName nicht gesetzt (icacls $LASTEXITCODE)." }
    Remove-StaleInstallFiles $target
    Write-Step 4 "Dateien liegen in $target; $UserName darf sie für Updates ändern, Setup-Skripte liegen dort nicht."
    return $target
}

function Remove-StaleInstallFiles([string]$Target) {
    # Frühere Fassungen kopierten die Skripte mit; robocopy lässt ausgeschlossene Dateien im Ziel stehen.
    foreach ($pattern in $AdminOnlyFiles) {
        Get-ChildItem -LiteralPath $Target -Filter $pattern -File | Remove-Item -Force
    }
    # Nach dem vollständigen Kopieren sind Reste eines abgebrochenen Updates samt Vermerken des Wächters überflüssig.
    foreach ($suffix in $UpdateLeftoverSuffixes) {
        $leftover = $Target + $suffix
        if (Test-Path -LiteralPath $leftover) { Remove-Item -LiteralPath $leftover -Recurse -Force }
    }
}

function Set-ConsoleUserRegistry([string]$Sid, [string]$ProfilePath, [string]$Target) {
    $watchdog = Join-Path $Target 'RatioConsole.Watchdog.exe'
    if (-not $PSCmdlet.ShouldProcess("Registry von $UserName", 'Shell, Benachrichtigungen, Spielmodus und Hintergrundaufnahme setzen')) { return }
    $root = Mount-UserHive $Sid $ProfilePath
    try {
        Set-RegistryValue "$root\Software\Microsoft\Windows NT\CurrentVersion\Winlogon" 'Shell' "`"$watchdog`"" 'String'
        Set-RegistryValue "$root\Software\Microsoft\Windows\CurrentVersion\PushNotifications" 'ToastEnabled' 0 'DWord'
        Set-RegistryValue "$root\Software\Microsoft\GameBar" 'AutoGameModeEnabled' 1 'DWord'
        # Clip in der Konsole drückt Win+Alt+G; die Game Bar speichert nur, wenn sie im Hintergrund mitschneidet.
        Set-RegistryValue "$root\Software\Microsoft\Windows\CurrentVersion\GameDVR" 'AppCaptureEnabled' 1 'DWord'
        Set-RegistryValue "$root\Software\Microsoft\Windows\CurrentVersion\GameDVR" 'HistoricalCaptureEnabled' 1 'DWord'
    }
    finally {
        Dismount-UserHive $root
    }
    Write-Step 5 'Shell des Kontos ist der Wächter, Benachrichtigungen sind aus, Spielmodus und Hintergrundaufnahme sind an.'
}

function New-ConsoleShortcut([string]$ProfilePath, [string]$Target) {
    $desktop = Join-Path $ProfilePath 'Desktop'
    $link = Join-Path $desktop 'Ratio Console.lnk'
    if (-not $PSCmdlet.ShouldProcess($link, 'Verknüpfung anlegen')) { return }
    New-Item -ItemType Directory -Path $desktop -Force | Out-Null
    $shell = New-Object -ComObject WScript.Shell
    try {
        $shortcut = $shell.CreateShortcut($link)
        $shortcut.TargetPath = Join-Path $Target 'RatioConsole.exe'
        $shortcut.WorkingDirectory = $Target
        $shortcut.Description = 'Zurück zur Ratio Console'
        $shortcut.Save()
    }
    finally {
        [void][Runtime.InteropServices.Marshal]::ReleaseComObject($shell)
    }
    Write-Step 6 "Verknüpfung Ratio Console liegt auf dem Desktop von $UserName (für den Desktop-Modus)."
}

function Get-AutologonTool([string]$Folder) {
    $local = Join-Path $PSScriptRoot 'Autologon64.exe'
    if (Test-Path -LiteralPath $local) {
        if (Test-WritableByOthers $local) { throw "$local dürfen auch andere Konten ändern; Autologon wird nicht ausgeführt." }
        return $local
    }
    $file = Join-Path $Folder 'Autologon64.exe'
    # Der Fortschrittsbalken macht Downloads in Windows PowerShell 5.1 sehr langsam.
    $ProgressPreference = 'SilentlyContinue'
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -Uri $AutologonUrl -OutFile $file -UseBasicParsing
    return $file
}

function Enable-ConsoleAutologon {
    if ($SkipAutologon) {
        Write-Step 7 'Autologon übersprungen (-SkipAutologon).'
        return
    }
    if (-not $PSCmdlet.ShouldProcess($UserName, 'Autologon einrichten')) { return }
    # Prüft das Passwort, bevor Autologon ein falsches speichert.
    Invoke-AsConsoleUser
    $folder = Join-Path $env:TEMP ('ratio-autologon-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $folder | Out-Null
    $plain = $null
    try {
        $autologon = Get-AutologonTool $folder
        Assert-MicrosoftSigned $autologon
        $plain = ConvertTo-PlainText (Get-ConsolePassword)
        if ($plain.Contains('"')) { throw 'Autologon: Das Passwort darf kein Anführungszeichen enthalten.' }
        # Windows PowerShell setzt ein Argument mit Leerzeichen in Anführungszeichen, ohne den Backslash davor zu
        # verdoppeln; Autologon läse das Ende dann als Anführungszeichen und bekäme ein falsches Passwort.
        if ($plain -match '\s' -and $plain.EndsWith('\')) { throw 'Autologon: Ein Passwort mit Leerzeichen darf nicht auf \ enden.' }
        $arguments = @($UserName, $env:COMPUTERNAME, $plain, '/accepteula')
        # Out-Null wartet, bis das Fensterprogramm Autologon fertig ist.
        & $autologon @arguments | Out-Null
    }
    finally {
        $plain = $null
        Remove-Item -Path $folder -Recurse -Force -ErrorAction SilentlyContinue
    }
    $winlogon = Get-ItemProperty -Path 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon'
    if ($winlogon.AutoAdminLogon -ne '1' -or $winlogon.DefaultUserName -ne $UserName) { throw 'Autologon wurde nicht eingetragen.' }
    Write-Step 7 "Autologon für $UserName eingerichtet; das Passwort liegt verschlüsselt als LSA-Geheimnis."
}

function Enable-PhoneKeyboardAccess {
    $url = "http://+:$PhoneKeyboardPort/"
    $reservations = (& netsh.exe http show urlacl "url=$url") -join "`n"
    if ($reservations -notmatch [regex]::Escape($url) -and $PSCmdlet.ShouldProcess($url, 'URL-Freigabe anlegen')) {
        & netsh.exe http add urlacl "url=$url" "user=$env:COMPUTERNAME\$UserName" | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "URL-Freigabe für $url nicht angelegt (netsh $LASTEXITCODE)." }
    }
    $rule = Get-NetFirewallRule -DisplayName $FirewallRuleName -ErrorAction SilentlyContinue
    if ($null -eq $rule -and $PSCmdlet.ShouldProcess($FirewallRuleName, 'Firewall-Regel anlegen')) {
        New-NetFirewallRule -DisplayName $FirewallRuleName -Direction Inbound -Protocol TCP -LocalPort $PhoneKeyboardPort `
            -RemoteAddress LocalSubnet -Profile Private -Action Allow | Out-Null
    }
    Write-Step 8 "Handy-Tastatur: Port $PhoneKeyboardPort für $UserName frei, nur aus dem lokalen Netz im privaten Profil."
}

function Get-EqualizerApoConfig {
    $path = $null
    $key = 'HKLM:\SOFTWARE\EqualizerAPO'
    if (Test-Path -Path $key) { $path = (Get-ItemProperty -Path $key).ConfigPath }
    if (-not $path) { $path = Join-Path (Get-ProgramFiles) 'EqualizerAPO\config' }
    if (Test-Path -Path $path) { return $path }
    return $null
}

# Aus den Einstellungen der Konsole zählt nur diese eine Zahl; die Datei gehört dem Konto und wird sonst nicht ausgewertet.
function Get-LipSyncDelay([string]$ProfilePath) {
    $settings = Join-Path $ProfilePath 'AppData\Local\RatioConsole\settings.json'
    if (-not (Test-Path -LiteralPath $settings -PathType Leaf)) { return $null }
    if ((Get-Item -LiteralPath $settings).Length -gt $MaxSettingsBytes) { return $null }
    if ([IO.File]::ReadAllText($settings) -notmatch '"lipSyncDelayMs"\s*:\s*(\d{1,4})\b') { return $null }
    return [Math]::Min([int]$Matches[1], $MaxLipSyncDelayMs)
}

# Equalizer APO führt jede Zeile der eingebundenen Datei im Audiodienst aus, auch das Laden von Plugins. Deshalb schreibt
# nur dieses Skript die Datei, mit einer geprüften Zahl aus den Einstellungen der Konsole; das Konto darf sie nicht ändern.
function Register-EqualizerApoInclude([string]$Sid, [string]$ProfilePath) {
    $config = Get-EqualizerApoConfig
    if (-not $config) {
        Write-Step 9 'Equalizer APO ist nicht installiert; die Lippensynchron-Verzögerung entfällt.'
        return
    }
    $delayFile = Join-Path $config 'ratio-console.txt'
    $mainFile = Join-Path $config 'config.txt'
    $include = 'Include: ratio-console.txt'
    if (-not $PSCmdlet.ShouldProcess($delayFile, 'Verzögerung eintragen und einbinden')) { return }
    # Immer neu schreiben: Frühere Fassungen gaben dem Konto Schreibrecht, der alte Inhalt ist also nicht vertrauenswürdig.
    $delay = [int](Get-LipSyncDelay $ProfilePath)
    [IO.File]::WriteAllText($delayFile, "Delay: $delay ms`r`n")
    & icacls.exe $delayFile /remove:g "*$Sid" /Q | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Schreibrecht von $UserName auf $delayFile nicht entfernt (icacls $LASTEXITCODE)." }
    $lines = @()
    if (Test-Path -Path $mainFile) { $lines = @([IO.File]::ReadAllLines($mainFile)) }
    if (-not ($lines | Where-Object { $_.Trim() -eq $include })) { [IO.File]::AppendAllText($mainFile, "`r`n$include`r`n") }
    if (Test-WritableByOthers $config) {
        Write-Warning "$config dürfen auch Standardkonten ändern; jedes Konto kann damit Plugins in den Audiodienst laden. Das kommt von Equalizer APO, nicht von diesem Skript."
    }
    Write-Step 9 "Equalizer APO bindet $delayFile ein. Eine neue Verzögerung aus der Konsole übernimmt erst der nächste Lauf dieses Skripts."
}

function Disable-BluetoothPowerSaving {
    $devices = @(Get-PnpDevice -Class Bluetooth -PresentOnly -ErrorAction SilentlyContinue)
    $settings = @(Get-CimInstance -Namespace root\wmi -ClassName MSPower_DeviceEnable -ErrorAction SilentlyContinue)
    $changed = @()
    foreach ($device in $devices) {
        $matching = $settings | Where-Object { $_.Enable -and $_.InstanceName.StartsWith($device.InstanceId, [StringComparison]::OrdinalIgnoreCase) }
        foreach ($setting in @($matching)) {
            if (-not $PSCmdlet.ShouldProcess($device.FriendlyName, 'Energiesparen abschalten')) { continue }
            Set-CimInstance -InputObject $setting -Property @{ Enable = $false }
            $changed += $setting.InstanceName
        }
    }
    if ($PSCmdlet.ShouldProcess($StateKey, 'Umgestellte Bluetooth-Geräte vermerken')) {
        $known = @(@(Get-SetupState 'BluetoothPowerDevices') + $changed | Where-Object { $_ } | Select-Object -Unique)
        if ($known.Count -gt 0) { Set-RegistryValue $StateKey 'BluetoothPowerDevices' ([string[]]$known) 'MultiString' }
        # Auch ohne Gerät gilt die Liste als gemerkt: undo-console.ps1 schaltet dann nichts ein, was jemand anders abschaltete.
        Set-RegistryValue $StateKey 'BluetoothRecorded' 1 'DWord'
    }
    Write-Step 10 "Bluetooth: Windows darf $($changed.Count) Gerät(e) nicht mehr zum Energiesparen abschalten."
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

# powercfg beschriftet in der Sprache von Windows; die letzten beiden Hex-Zahlen sind aber immer Netz- und Akkubetrieb.
function Get-AcPowerValue([string]$Scheme, [string]$Group, [string]$Setting) {
    $text = (Invoke-PowerCfg @('/query', $Scheme, $Group, $Setting)) -join "`n"
    $values = @([regex]::Matches($text, '0x[0-9a-fA-F]+') | ForEach-Object { $_.Value })
    if ($values.Count -lt 2) { throw "Energieeinstellung $Setting nicht lesbar." }
    return [Convert]::ToUInt32($values[$values.Count - 2].Substring(2), 16).ToString()
}

# Windows zählt Controller nicht als Eingabe und schaltete sonst mitten in der Bedienung ab. Ohne Ruhezustand muss auch
# kein Bluetooth-Controller den PC wecken, was er nicht kann; den Bildschirm schaltet die Konsole selbst aus.
function Set-ConsolePowerPlan {
    if (-not $PSCmdlet.ShouldProcess('Energieplan im Netzbetrieb', 'Ruhezustand und Bildschirm-aus von Windows abschalten')) { return }
    $scheme = Get-ActivePowerScheme
    Save-SetupStateOnce 'PowerScheme' $scheme 'String'
    foreach ($setting in $PowerSettings) {
        Save-SetupStateOnce $setting.State (Get-AcPowerValue $scheme $setting.Group $setting.Setting) 'String'
        Invoke-PowerCfg @('/setacvalueindex', $scheme, $setting.Group, $setting.Setting, '0') | Out-Null
    }
    Invoke-PowerCfg @('/setactive', $scheme) | Out-Null
    Write-Step 11 'Im Netzbetrieb schläft der PC nicht mehr ein, und den Bildschirm schaltet nur noch die Konsole ab.'
}

function Set-UpdateActiveHours {
    $key = 'HKLM:\SOFTWARE\Microsoft\WindowsUpdate\UX\Settings'
    if (-not $PSCmdlet.ShouldProcess($key, 'Nutzungszeit 17 bis 24 Uhr setzen')) { return }
    Set-RegistryValue $key 'ActiveHoursStart' 17 'DWord'
    Set-RegistryValue $key 'ActiveHoursEnd' 0 'DWord'
    Set-RegistryValue $key 'SmartActiveHoursState' 0 'DWord'
    Write-Step 12 'Windows Update startet zwischen 17 und 24 Uhr nicht neu.'
}

function Enable-RatioVpnBackground {
    $vpn = Join-Path (Get-ProgramFiles) 'Ratio VPN\RatioVPN.exe'
    if (-not (Test-Path -Path $vpn)) {
        Write-Step 13 'Ratio VPN fehlt: installieren und dieses Skript erneut starten (oder RatioVPN.exe --hintergrund-einrichten als Administrator).'
        return
    }
    if (-not $PSCmdlet.ShouldProcess($vpn, 'Hintergrundmodus einrichten')) { return }
    $process = Start-Process -FilePath $vpn -ArgumentList '--hintergrund-einrichten' -Wait -PassThru
    if ($process.ExitCode -ne 0) {
        Write-Step 13 "Ratio VPN Hintergrundmodus: Fehler $($process.ExitCode), Details im Protokoll von Ratio VPN."
        return
    }
    Write-Step 13 'Ratio VPN läuft ab dem nächsten Systemstart im Hintergrund, Ratio Console ist erlaubt.'
}

function Show-Checklist {
    Write-Step 14 'Fertig. Noch von Hand erledigen:'
    Write-Host '  - Steam: Steam Input für Switch-Pro-Controller einschalten; die Guide-Taste darf Steam nicht nach vorn holen.'
    Write-Host "  - Im Konto $UserName über den Desktop-Modus jeden Launcher (Epic, EA app, Ubisoft Connect, Battle.net, Riot) einmal öffnen und anmelden."
    Write-Host '  - Adminabfragen (UAC) erscheinen auf dem sicheren Desktop: dafür eine echte Tastatur bereithalten.'
    Write-Host '  - Ton: Ausgabegerät auf 48 kHz stellen (Sound, Eigenschaften, Erweitert).'
    Write-Host '  - Freestyle: den Bildmodus mit niedriger Latenz wählen.'
    Write-Host '  - Lippensynchronität messen, in der Konsole unter Einstellungen, Ton eintragen und dieses Skript erneut ausführen.'
    Write-Host '  - Netzwerk als privat einstufen, sonst erreicht das Handy die Tastatur nicht.'
    Write-Host '  - Neu starten: danach meldet sich das Konto an und die Konsole startet.'
}

$logFolder = Join-Path $env:ProgramData 'RatioConsole'
New-Item -ItemType Directory -Path $logFolder -Force -WhatIf:$false | Out-Null
Start-Transcript -Path (Join-Path $logFolder 'setup.log') -Append -WhatIf:$false | Out-Null
try {
    Assert-AdminOnlyLocation
    Test-WindowsBuild
    $user = Initialize-ConsoleAccount
    if ($null -eq $user) {
        Write-Host 'Ohne Konto enden die Schritte hier (-WhatIf).'
        return
    }
    $sid = $user.SID.Value
    $profilePath = Initialize-ConsoleProfile $sid
    if ($null -eq $profilePath) {
        Write-Host 'Ohne Profil enden die Schritte hier (-WhatIf).'
        return
    }
    $target = Install-ConsoleFiles $sid $profilePath
    Set-ConsoleUserRegistry $sid $profilePath $target
    New-ConsoleShortcut $profilePath $target
    Enable-ConsoleAutologon
    Enable-PhoneKeyboardAccess
    Register-EqualizerApoInclude $sid $profilePath
    Disable-BluetoothPowerSaving
    Set-ConsolePowerPlan
    Set-UpdateActiveHours
    Enable-RatioVpnBackground
    Show-Checklist
}
finally {
    $script:Password = $null
    Stop-Transcript | Out-Null
}
