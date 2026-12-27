; Installer für Ratio VPN (Inno Setup 6).
; Bauen:  iscc /DAppVersion=3.1.0 /DSourceDir=..\publish installer\RatioVPN.iss
; SourceDir = Ausgabe von "dotnet publish" (self-contained, win-x64). Ergebnis: dist\RatioVPN-Setup-<Version>.exe

#ifndef AppVersion
  #define AppVersion "3.1.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\publish"
#endif
; Adresse der Spendenseite (aus ProjectLinks.SupportUrl, vom Workflow übergeben). Leer = Kästchen entfällt.
#ifndef SupportUrl
  #define SupportUrl ""
#endif

[Setup]
AppId={{8E0F6B0C-6C0B-4B7E-9C5E-3B6F2A7D1E30}
AppName=Ratio VPN
AppVersion={#AppVersion}
AppVerName=Ratio VPN {#AppVersion}
AppPublisher=ratioAI
AppPublisherURL=https://github.com/ratioAI/ratioVPN
AppSupportURL=https://github.com/ratioAI/ratioVPN/issues
AppUpdatesURL=https://github.com/ratioAI/ratioVPN/releases
DefaultDirName={autopf}\Ratio VPN
DefaultGroupName=Ratio VPN
DisableProgramGroupPage=yes
LicenseFile=..\LICENSE
OutputDir=..\dist
OutputBaseFilename=RatioVPN-Setup-{#AppVersion}
SetupIconFile=..\src\RatioVPN.App\Assets\ratio.ico
UninstallDisplayIcon={app}\RatioVPN.exe
UninstallDisplayName=Ratio VPN
Compression=lzma2/max
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
; Windows 10 22H2 oder neuer
MinVersion=10.0.19045
WizardStyle=modern
CloseApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "german"; MessagesFile: "compiler:Languages\German.isl"

[CustomMessages]
english.Autostart=Start Ratio VPN with Windows (minimized, no UAC prompt)
german.Autostart=Ratio VPN mit Windows starten (minimiert, ohne UAC-Abfrage)
english.OpenSupport=Open the Ko-fi page (support Ratio VPN voluntarily)
german.OpenSupport=Ko-fi-Seite öffnen (Ratio VPN freiwillig unterstützen)
english.RemoveData=Also delete your settings and imported connections?%n%n%1%n%nChoose "No" if you want to install Ratio VPN again later.
german.RemoveData=Auch deine Einstellungen und importierten Verbindungen löschen?%n%n%1%n%nWähle „Nein“, wenn du Ratio VPN später wieder installieren möchtest.

[Tasks]
Name: "autostart"; Description: "{cm:Autostart}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; Excludes: "\WinDivert64.sys"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
; Ein geladener Treiber sperrt seine Datei: gleicher Inhalt bleibt liegen, sonst notfalls Austausch beim Neustart.
Source: "{#SourceDir}\WinDivert64.sys"; DestDir: "{app}"; Flags: replacesameversion restartreplace

[Icons]
Name: "{group}\Ratio VPN"; Filename: "{app}\RatioVPN.exe"
Name: "{group}\{cm:UninstallProgram,Ratio VPN}"; Filename: "{uninstallexe}"

[Run]
Filename: "{app}\RatioVPN.exe"; Parameters: "--autostart=on"; Tasks: autostart; Flags: runhidden waituntilterminated
Filename: "{app}\RatioVPN.exe"; Description: "{cm:LaunchProgram,Ratio VPN}"; Flags: postinstall shellexec nowait skipifsilent
#if SupportUrl != ""
Filename: "{#SupportUrl}"; Description: "{cm:OpenSupport}"; Flags: postinstall shellexec nowait skipifsilent unchecked
#endif

[Code]
function OpenEvent(dwDesiredAccess: DWORD; bInheritHandle: BOOL; lpName: String): THandle;
  external 'OpenEventW@kernel32.dll stdcall';
function SetEvent(hEvent: THandle): BOOL;
  external 'SetEvent@kernel32.dll stdcall';
function CloseHandle(hObject: THandle): BOOL;
  external 'CloseHandle@kernel32.dll stdcall';

{ Laufendes Ratio VPN sauber beenden (gleiches Signal wie beim Umstieg auf eine neue Version); notfalls hart. }
procedure StopApp;
var
  h: THandle;
  i, rc: Integer;
begin
  h := OpenEvent($0002, False, 'Global\RatioVPN_Exit');
  if h <> 0 then
  begin
    SetEvent(h);
    CloseHandle(h);
  end;
  for i := 1 to 50 do
  begin
    if not CheckForMutexes('Global\RatioVPN_SingleInstance') then Exit;
    Sleep(200);
  end;
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM RatioVPN.exe', '', SW_HIDE, ewWaitUntilTerminated, rc);
  Sleep(500);
end;

const
  ERROR_SERVICE_DOES_NOT_EXIST = 1060;
  ERROR_SERVICE_NOT_ACTIVE = 1062;

{ WinDivert bleibt nach dem Ende der App geladen. Nur den Treiber aus unserem Ordner anhalten, nicht den eines anderen Programms. }
procedure StopDriver;
var
  driverPath: String;
  i, rc: Integer;
begin
  if not RegQueryStringValue(HKLM, 'SYSTEM\CurrentControlSet\Services\WinDivert', 'ImagePath', driverPath) then Exit;
  if Pos(Lowercase(ExpandConstant('{app}\')), Lowercase(driverPath)) = 0 then Exit;
  for i := 1 to 25 do
  begin
    if not Exec(ExpandConstant('{sys}\sc.exe'), 'stop WinDivert', '', SW_HIDE, ewWaitUntilTerminated, rc) then Exit;
    if (rc = ERROR_SERVICE_DOES_NOT_EXIST) or (rc = ERROR_SERVICE_NOT_ACTIVE) then Exit;
    Sleep(200);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopApp;
  StopDriver;
  Result := '';
end;

var
  Installed: Boolean;

{ Hintergrund für Jarvis wieder starten (gibt es die Aufgabe nicht, scheitert der Aufruf folgenlos). }
procedure StartBackground;
var
  rc: Integer;
begin
  Exec(ExpandConstant('{sys}\schtasks.exe'), '/Run /TN "Ratio VPN Hintergrund"', '', SW_HIDE, ewWaitUntilTerminated, rc);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    Installed := True;
    StartBackground;
  end;
end;

{ Abgebrochen, etwa ein Update aus Ratio VPN heraus: Die Oberfläche hat sich schon beendet, also übernimmt der Hintergrund.
  Läuft Ratio VPN noch (Installer von Hand gestartet), bleibt es dabei. }
procedure DeinitializeSetup;
begin
  if not Installed and not CheckForMutexes('Global\RatioVPN_SingleInstance') then StartBackground;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  rc: Integer;
  dataDir, machineDir, paths: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    StopApp;
    { Autostart, Hintergrund-Aufgabe und WinDivert-Dienst entfernen (Fehler sind in Ordnung: gab es dann nicht) }
    Exec(ExpandConstant('{sys}\schtasks.exe'), '/Delete /TN "Ratio VPN" /F', '', SW_HIDE, ewWaitUntilTerminated, rc);
    Exec(ExpandConstant('{sys}\schtasks.exe'), '/Delete /TN "Ratio VPN Hintergrund" /F', '', SW_HIDE, ewWaitUntilTerminated, rc);
    Exec(ExpandConstant('{sys}\sc.exe'), 'stop WinDivert', '', SW_HIDE, ewWaitUntilTerminated, rc);
    Exec(ExpandConstant('{sys}\sc.exe'), 'delete WinDivert', '', SW_HIDE, ewWaitUntilTerminated, rc);
  end;
  if CurUninstallStep = usPostUninstall then
  begin
    { Benutzerprofil und, falls der Hintergrundmodus eingerichtet war, die Maschinen-Einstellungen }
    dataDir := ExpandConstant('{userappdata}\RatioVPN');
    machineDir := ExpandConstant('{commonappdata}\RatioVPN');
    paths := '';
    if DirExists(dataDir) then paths := dataDir;
    if DirExists(machineDir) then
    begin
      if paths <> '' then paths := paths + #13#10;
      paths := paths + machineDir;
    end;
    if (paths <> '') and not UninstallSilent then
      if MsgBox(FmtMessage(CustomMessage('RemoveData'), [paths]), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      begin
        DelTree(dataDir, True, True, True);
        DelTree(machineDir, True, True, True);
      end;
  end;
end;
