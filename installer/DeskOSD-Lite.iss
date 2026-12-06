#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif

#ifndef PublishDir
  #define PublishDir "..\publish-setup"
#endif

[Setup]
AppId={{D4F8E2A1-7B3C-4E91-9A62-8C5F1E2B3D4A}
AppName=DeskOSD-Lite
AppVersion={#MyAppVersion}
AppPublisher=overflowd
AppPublisherURL=https://github.com/overflowd/DeskOSD-Lite
AppSupportURL=https://github.com/overflowd/DeskOSD-Lite/issues
AppUpdatesURL=https://github.com/overflowd/DeskOSD-Lite/releases
DefaultDirName={autopf}\DeskOSD-Lite
DefaultGroupName=DeskOSD-Lite
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\dist
OutputBaseFilename=DeskOSD-Lite-{#MyAppVersion}-Setup
SetupIconFile=..\src\DeskOSD.Lite.App\Assets\deskosd-lite.ico
UninstallDisplayIcon={app}\DeskOSD-Lite.exe
UninstallDisplayName=DeskOSD-Lite
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
AppMutex=Local\DeskOSD_Lite_SingleInstance_Mutex_v1
CloseApplications=force
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "autostart"; Description: "Start DeskOSD-Lite automatically when Windows starts"; GroupDescription: "Additional options:"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\DeskOSD-Lite"; Filename: "{app}\DeskOSD-Lite.exe"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "DeskOSD-Lite"; ValueData: """{app}\DeskOSD-Lite.exe"""; Flags: uninsdeletevalue; Tasks: autostart; Check: not WizardSilent
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "DeskOSD-Lite"; Flags: deletevalue uninsdeletevalue; Tasks: not autostart; Check: not WizardSilent

[Run]
Filename: "{app}\DeskOSD-Lite.exe"; Description: "Launch DeskOSD-Lite"; Flags: nowait postinstall skipifsilent

[Code]
procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
begin
  if (CurStep = ssPostInstall) and WizardSilent then
  begin
    ExecAsOriginalUser(ExpandConstant('{app}\DeskOSD-Lite.exe'), '', '', SW_SHOWNORMAL, ewNoWait, ResultCode);
  end;
end;
