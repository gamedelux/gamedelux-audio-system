; Installer für GameDeLux Audio System (GAS), Inno Setup.
; Gebaut von scripts\build-installer.ps1 – der setzt Stage (bereitgestellte Dateien) und DriverSigned.
;
; Inhalt: Mischpult (App), Audio-Host, Engine-CLI, GAS-OBS-Plugin, optional VB-CABLE (wird von der
; offiziellen VB-Audio-Seite geladen, nicht mitgeliefert) und die virtuellen GDL-Audiogeräte (Treiber).
; Der Treiber wird nur installiert, wenn Windows ihn laden kann:
;   DriverSigned=1  von Microsoft signiert (Attestation)  -> auf jedem Windows 11
;   DriverSigned=0  nur testsigniert                       -> nur bei eingeschaltetem Testmodus (Test-VM)

#ifndef Stage
  #error Stage nicht gesetzt – bitte über scripts\build-installer.ps1 bauen
#endif
#ifndef DriverSigned
  #define DriverSigned "0"
#endif
; Eigene virtuelle Geräte nur, wenn das Treiberpaket gebaut wurde (sonst, z. B. im CI-Build, ohne Treiber)
#define WithDriver FileExists(AddBackslash(Stage) + "driver\gdlvad.sys")
#ifndef OutputDir
  #define OutputDir "..\..\artifacts"
#endif

#define AppName "GameDeLux Audio System"
#define AppExe "GdlAudioStudio.exe"

[Setup]
AppId={{6F0C2D1E-6B5E-4C1A-9F3D-2D7A8B4E5C10}
AppName={#AppName}
AppVersion=2.0.0
AppVerName={#AppName}
AppPublisher=GAMEDELUX
AppCopyright=Copyright (C) 2026 Shaduckster (GAMEDELUX) – GPL-3.0-or-later
InfoBeforeFile=..\..\LICENSE.md
DefaultDirName={autopf}\GameDeLux Audio System
DefaultGroupName=GameDeLux Audio System
DisableProgramGroupPage=yes
OutputDir={#OutputDir}
OutputBaseFilename=GameDeLux-Audio-System-Setup
Compression=lzma2/max
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
PrivilegesRequired=admin
WizardStyle=modern
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
CloseApplications=force
RestartApplications=no
ShowLanguageDialog=no

[Languages]
Name: "de"; MessagesFile: "compiler:Languages\German.isl"

[Messages]
de.FinishedLabel=GameDeLux Audio System ist installiert.%n%nOBS: Quelle hinzufügen ▸ „GAS Audio (GameDeLux Audio System)“ und den Ausgang wählen (Stream, VOD, AUX …).%nDiscord & Co.: als Mikrofon „CABLE Output (VB-Audio Virtual Cable)“ wählen – GAS legt Chat Mic automatisch darauf.%n%nVB-CABLE ist Donationware von VB-Audio (vb-cable.com).

[Types]
Name: "full"; Description: "Vollständig (empfohlen)"
Name: "app"; Description: "Nur Mischpult"
Name: "custom"; Description: "Benutzerdefiniert"; Flags: iscustom

[Components]
Name: "app"; Description: "GameDeLux Audio System (Mischpult und Audio-Host)"; Types: full app custom; Flags: fixed
Name: "obsplugin"; Description: "GAS-Plugin für OBS (Stream, VOD, AUX direkt als Audioquelle, ohne Treiber)"; Types: full custom
Name: "vbcable"; Description: "Chat Mic für Discord & Co.: VB-CABLE von VB-Audio (kostenlose Donationware, vb-cable.com) – wird heruntergeladen"; Types: full custom; Check: VbCableOffered
#if WithDriver
Name: "driver"; Description: "Virtuelle Audiogeräte (GDL Game, Chat, Music, Stream …)"; Types: full; Check: DriverUsable
#endif

[Tasks]
Name: "desktopicon"; Description: "Verknüpfung auf dem Desktop"; Flags: unchecked
Name: "autostart"; Description: "Beim Anmelden automatisch starten"; Flags: unchecked

[Files]
Source: "{#Stage}\app\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: app
Source: "{#Stage}\bin\gdl-host.exe"; DestDir: "{app}"; Flags: ignoreversion; Components: app
Source: "{#Stage}\bin\gdl-engine-cli.exe"; DestDir: "{app}"; Flags: ignoreversion; Components: app
Source: "{#Stage}\LICENSES\*"; DestDir: "{app}\LICENSES"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: app
#if WithDriver
Source: "{#Stage}\driver\*"; DestDir: "{app}\driver"; Flags: ignoreversion; Components: driver
#endif
#if WithDriver
Source: "{#Stage}\bin\gdl-devsetup.exe"; DestDir: "{app}\driver"; Flags: ignoreversion; Components: driver
#endif
; OBS ab 33: C:\ProgramData\obs-studio\plugins\<name>\<name>.dll, ältere OBS: ...\bin\64bit\<name>.dll
Source: "{#Stage}\obs\gas-obs.dll"; DestDir: "{commonappdata}\obs-studio\plugins\gas-obs"; Flags: ignoreversion; Components: obsplugin; Check: not ObsLegacyLayout
Source: "{#Stage}\obs\gas-obs.dll"; DestDir: "{commonappdata}\obs-studio\plugins\gas-obs\bin\64bit"; Flags: ignoreversion; Components: obsplugin; Check: ObsLegacyLayout

[Dirs]
Name: "{commonappdata}\obs-studio\plugins\gas-obs\data"; Components: obsplugin; Flags: uninsalwaysuninstall

[Icons]
Name: "{autoprograms}\GameDeLux Audio System"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\GameDeLux Audio System"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon
Name: "{userstartup}\GameDeLux Audio System"; Filename: "{app}\{#AppExe}"; Tasks: autostart

[InstallDelete]
; Verknüpfungen aus der Zeit als "GDL Audio Studio" (gleiche AppId, daher Update)
Type: files; Name: "{autoprograms}\GDL Audio Studio.lnk"
Type: files; Name: "{autodesktop}\GDL Audio Studio.lnk"
Type: files; Name: "{userstartup}\GDL Audio Studio.lnk"
; GAS-OBS-Plugin: nur eine Ordnerstruktur, sonst lädt OBS es doppelt
Type: files; Name: "{commonappdata}\obs-studio\plugins\gas-obs\gas-obs.dll"; Check: ObsLegacyLayout
Type: filesandordirs; Name: "{commonappdata}\obs-studio\plugins\gas-obs\bin"; Check: not ObsLegacyLayout

[Run]
#if WithDriver
Filename: "{app}\driver\gdl-devsetup.exe"; Parameters: "install ""{app}\driver\gdlvad.inf"""; StatusMsg: "Virtuelle Audiogeräte werden eingerichtet …"; Flags: runhidden waituntilterminated; Components: driver
#endif
Filename: "{app}\{#AppExe}"; Description: "GameDeLux Audio System starten"; Flags: nowait postinstall skipifsilent
; Update aus der App heraus (/RESTARTAPP=1): GAS danach wieder starten – als normaler Benutzer, nicht als Admin
Filename: "{app}\{#AppExe}"; Flags: nowait runasoriginaluser; Check: RestartAfterUpdate

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/f /im gdl-host.exe"; Flags: runhidden; RunOnceId: "StopHost"
#if WithDriver
Filename: "{app}\driver\gdl-devsetup.exe"; Parameters: "remove"; Flags: runhidden waituntilterminated; RunOnceId: "RemoveDriver"; Components: driver
#endif

[Code]
const
  VbCableUrl = 'https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack46.zip';

var
  DownloadPage: TDownloadWizardPage;
  VbCableDone, VbCableChecked, VbCablePresent: Boolean;

function PowerShell(const Command: String; var Code: Integer): Boolean;
begin
  Result := Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -ExecutionPolicy Bypass -Command "' + Command + '"', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

// VB-CABLE schon da? (Gerät "VB-Audio Virtual Cable")
// Inno ruft Check-Funktionen oft auf: nur einmal nachsehen.
function VbCableInstalled(): Boolean;
var
  Code: Integer;
begin
  if VbCableChecked then
  begin
    Result := VbCablePresent;
    Exit;
  end;
  VbCableChecked := True;
  Result := PowerShell('if (Get-CimInstance Win32_SoundDevice | Where-Object { $_.Name -like ''VB-Audio Virtual Cable*'' }) { exit 0 } else { exit 1 }', Code)
    and (Code = 0);
  VbCablePresent := Result;
end;

// Nur im sichtbaren Setup anbieten: stille Updates (aus GAS, update-pc) installieren nie einen Treiber.
function VbCableOffered(): Boolean;
begin
  Result := not WizardSilent() and not VbCableInstalled();
end;

// OBS vor Version 33 kennt nur ...\bin\64bit; ohne OBS die neue Struktur (OBS wird später installiert).
function ObsLegacyLayout(): Boolean;
var
  Dir, Ver: String;
  Major: Integer;
begin
  Result := False;
  if not RegQueryStringValue(HKLM, 'SOFTWARE\OBS Studio', '', Dir) then Exit;
  if not GetVersionNumbersString(AddBackslash(Dir) + 'bin\64bit\obs64.exe', Ver) then Exit;
  Major := StrToIntDef(Copy(Ver, 1, Pos('.', Ver) - 1), 0);
  Result := (Major > 0) and (Major < 33);
end;

procedure InitializeWizard();
begin
  DownloadPage := CreateDownloadPage('VB-CABLE herunterladen', 'VB-CABLE wird von der offiziellen VB-Audio-Seite geladen …', nil);
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID = wpReady) and WizardIsComponentSelected('vbcable') then
  begin
    DownloadPage.Clear;
    DownloadPage.Add(VbCableUrl, 'vbcable.zip', '');
    DownloadPage.Show;
    try
      try
        DownloadPage.Download;
      except
        if not DownloadPage.AbortedByUser then
          SuppressibleMsgBox('VB-CABLE konnte nicht geladen werden (' + GetExceptionMessage + '). GAS wird trotzdem ' +
            'installiert; VB-CABLE gibt es kostenlos auf vb-cable.com.', mbInformation, MB_OK, IDOK);
      end;
    finally
      DownloadPage.Hide;
    end;
  end;
end;

// Entpacken, Signatur von VB-Audio prüfen und das offizielle Setup starten (Windows fragt nach dem Treiber).
procedure InstallVbCable();
var
  Zip, Dir, Exe: String;
  Code: Integer;
begin
  Zip := ExpandConstant('{tmp}\vbcable.zip');
  if not FileExists(Zip) then Exit;
  Dir := ExpandConstant('{tmp}\vbcable');
  WizardForm.StatusLabel.Caption := 'VB-CABLE wird eingerichtet (Windows fragt eventuell nach dem Treiber) …';
  if not PowerShell('Expand-Archive -LiteralPath ''' + Zip + ''' -DestinationPath ''' + Dir + ''' -Force', Code) or (Code <> 0) then
  begin
    Log('VB-CABLE: Entpacken fehlgeschlagen');
    Exit;
  end;
  Exe := Dir + '\VBCABLE_Setup_x64.exe';
  if not PowerShell('$s = Get-AuthenticodeSignature -LiteralPath ''' + Exe + '''; ' +
      'if ($s.Status -eq ''Valid'' -and $s.SignerCertificate.Subject -match ''Burel|VB-Audio'') { exit 0 } else { exit 1 }', Code)
     or (Code <> 0) then
  begin
    SuppressibleMsgBox('VB-CABLE wurde nicht installiert: die digitale Signatur von VB-Audio ließ sich nicht bestätigen.',
      mbError, MB_OK, IDOK);
    Exit;
  end;
  if Exec(Exe, '-i -h', Dir, SW_SHOW, ewWaitUntilTerminated, Code) then
  begin
    Log('VB-CABLE-Setup beendet, Code ' + IntToStr(Code));
    VbCableDone := True;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and WizardIsComponentSelected('vbcable') then InstallVbCable();
end;

// VB-Audio empfiehlt nach der Treiberinstallation einen Neustart.
function NeedRestart(): Boolean;
begin
  Result := VbCableDone;
end;

// Windows lädt nur von Microsoft signierte Treiber – außer im Testmodus (bcdedit /set testsigning on).
function TestSigningOn(): Boolean;
var
  Options: String;
begin
  Result := RegQueryStringValue(HKLM, 'SYSTEM\CurrentControlSet\Control', 'SystemStartOptions', Options)
    and (Pos('TESTSIGNING', Uppercase(Options)) > 0);
end;

function DriverUsable(): Boolean;
begin
  Result := ('{#DriverSigned}' = '1') or TestSigningOn();
end;

// GAS braucht keinen eigenen Treiber: Programme greift es direkt ab, OBS bekommt das Plugin, Discord VB-CABLE.
// Die eigenen virtuellen Geräte (Komponente "driver") erscheinen nur im Testmodus (Test-VM).
function InitializeSetup(): Boolean;
begin
  Result := True;
end;

function RestartAfterUpdate(): Boolean;
begin
  Result := WizardSilent() and (ExpandConstant('{param:RESTARTAPP|0}') = '1');
end;

// Vor dem Kopieren: GAS sauber beenden lassen und den Audio-Host stoppen, sonst ist gdl-host.exe gesperrt
// ("Zugriff verweigert"). Eine laufende Aufnahme rettet der Host beim nächsten Start (Absturzsicherung).
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
       '-NoProfile -Command "try { [Threading.EventWaitHandle]::OpenExisting(''Local\GdlAudioStudio.Exit'').Set() | Out-Null } catch {}"',
       '', SW_HIDE, ewWaitUntilTerminated, Code);
  Sleep(3000);
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/f /im GdlAudioStudio.exe', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/f /im gdl-host.exe', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Sleep(1000);
  Result := '';
end;
