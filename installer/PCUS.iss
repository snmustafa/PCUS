; PCUS - PC Control Center installer (Inno Setup 6.5+ / 7.x)
; Built by build.bat:  ISCC.exe /DMyAppVersion=x.y.z installer\PCUS.iss  ->  dist\PCUS-Setup.exe
;
; What it does:
;  - installs PCUS.exe to C:\Program Files\PCUS (PCUS needs administrator rights for sensors anyway)
;  - adds PCUS to "Apps & features" / Control Panel > Programs and Features, with an uninstaller
;  - creates Start menu and (optionally) desktop shortcuts
;  - closes a running PCUS before installing or uninstalling
;  - on the last page "Finish" opens the developer's GitHub page (not in silent mode)

#ifndef MyAppVersion
  #define MyAppVersion "0.0.0"
#endif
#define MyAppName "PCUS"
#define MyAppLongName "PCUS - PC Control Center"
#define MyAppPublisher "snmustafa"
#define MyAppURL "https://github.com/snmustafa/PCUS"
#define MyGitHubPage "https://github.com/snmustafa"
#define MyAppExe "PCUS.exe"

[Setup]
AppId={{8C1F4E2A-5B1E-4C7D-9A3F-50C0517E5001}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppLongName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyGitHubPage}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases/latest
AppCopyright=MIT License
VersionInfoVersion={#MyAppVersion}
VersionInfoDescription={#MyAppLongName} Setup
DefaultDirName={autopf}\PCUS
DefaultGroupName=PCUS
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir=..\dist
OutputBaseFilename=PCUS-Setup
SetupIconFile=..\src\PCUS\Assets\pcus.ico
UninstallDisplayIcon={app}\{#MyAppExe}
UninstallDisplayName={#MyAppLongName}
WizardStyle=modern
WizardImageFile=wizard-large-164.bmp,wizard-large-202.bmp,wizard-large-246.bmp,wizard-large-328.bmp
WizardSmallImageFile=wizard-small-55.bmp,wizard-small-64.bmp,wizard-small-83.bmp,wizard-small-110.bmp
WizardImageStretch=no
Compression=lzma2/ultra64
SolidCompression=yes
CloseApplications=force
RestartApplications=no
ShowLanguageDialog=auto

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"

[CustomMessages]
english.LaunchPcus=Start PCUS
turkish.LaunchPcus=PCUS'u başlat
english.OpenGitHubNote=When you click Finish, the developer's GitHub page opens in your browser.
turkish.OpenGitHubNote=Bitir'e tıkladığınızda geliştiricinin GitHub sayfası tarayıcınızda açılır.
english.RemoveSettings=Also delete PCUS settings and logs (%APPDATA%\PCUS)?
turkish.RemoveSettings=PCUS ayarları ve kayıt dosyaları da silinsin mi (%APPDATA%\PCUS)?

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "..\dist\{#MyAppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\PCUS"; Filename: "{app}\{#MyAppExe}"; Comment: "{#MyAppLongName}"
Name: "{autodesktop}\PCUS"; Filename: "{app}\{#MyAppExe}"; Comment: "{#MyAppLongName}"; Tasks: desktopicon

[Run]
; PCUS.exe requires administrator rights (sensors). Post-install entries run as the non-elevated user by default,
; which fails with error 740, so start it from the already elevated setup instead.
Filename: "{app}\{#MyAppExe}"; Description: "{cm:LaunchPcus}"; Flags: nowait postinstall skipifsilent runascurrentuser

[UninstallRun]
; Stop PCUS and remove its "Start with Windows" task before the files are deleted
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM {#MyAppExe}"; Flags: runhidden waituntilterminated; RunOnceId: "KillPcus"
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN ""PCUS"" /F"; Flags: runhidden waituntilterminated; RunOnceId: "DelTask"

[UninstallDelete]
Type: dirifempty; Name: "{app}"

[Code]
procedure StopRunningPcus();
var
  ResultCode: Integer;
begin
  { PCUS lives in the tray, so it is usually running; a running exe can't be replaced }
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#MyAppExe}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(500);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopRunningPcus();
  Result := '';
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = wpFinished then
    WizardForm.FinishedLabel.Caption := WizardForm.FinishedLabel.Caption + #13#10#13#10 + CustomMessage('OpenGitHubNote');
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ErrorCode: Integer;
begin
  { ssDone: the user clicked Finish on the last page }
  if (CurStep = ssDone) and (not WizardSilent) then
    ShellExecAsOriginalUser('open', '{#MyGitHubPage}', '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usPostUninstall) and (not UninstallSilent) then
    if MsgBox(CustomMessage('RemoveSettings'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      DelTree(ExpandConstant('{userappdata}\PCUS'), True, True, True);
end;
