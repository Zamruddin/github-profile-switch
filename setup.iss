; Builds the installer: run build-setup.ps1
; The version comes from the app, so the two can never disagree and cause endless updates
#define Version GetVersionNumbersString("GitHubProfileSwitch.exe")
#ifdef Test
  ; Separate names, so test-setup.ps1 never touches a real install or a running copy
  #define Name "GitHub Profile Switch TEST"
  #define Exe "GhSwitchSetupTest.exe"
  #define RunValue "GhSwitchSetupTest"
  #define Out ".tools\test"
#else
  #define Name "GitHub Profile Switch"
  #define Exe "GitHubProfileSwitch.exe"
  #define RunValue "GitHubProfileSwitch"
  #define Out "dist"
#endif

[Setup]
AppId={#RunValue}
AppName={#Name}
AppVersion={#Version}
AppVerName={#Name}
DefaultDirName={autopf}\{#Name}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
WizardStyle=modern
SetupIconFile=src\app.ico
UninstallDisplayIcon={app}\{#Exe}
OutputDir={#Out}
OutputBaseFilename={#Name} Setup
; CurStepChanged closes the app instead
CloseApplications=no

[Tasks]
Name: git; Description: "Install Git (required, not found on this PC)"; GroupDescription: "Needed by the app:"; Check: Missing('git.exe')
Name: gh; Description: "Install GitHub CLI (required, not found on this PC)"; GroupDescription: "Needed by the app:"; Check: Missing('gh.exe')
Name: startup; Description: "Open at startup"; GroupDescription: "Options:"
Name: desktop; Description: "Add a desktop shortcut"; GroupDescription: "Options:"

[Files]
Source: "GitHubProfileSwitch.exe"; DestDir: "{app}"; DestName: "{#Exe}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#Name}"; Filename: "{app}\{#Exe}"
Name: "{autodesktop}\{#Name}"; Filename: "{app}\{#Exe}"; Tasks: desktop

[Registry]
; Same value as the app's own "Open at startup" checkbox
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#RunValue}"; ValueData: """{app}\{#Exe}"" --tray"; Tasks: startup
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "{#RunValue}"; Flags: uninsdeletevalue dontcreatekey

[Run]
Filename: "{localappdata}\Microsoft\WindowsApps\winget.exe"; Parameters: "install --id Git.Git -e --source winget --accept-source-agreements --accept-package-agreements"; StatusMsg: "Installing Git..."; Tasks: git
Filename: "{localappdata}\Microsoft\WindowsApps\winget.exe"; Parameters: "install --id GitHub.cli -e --source winget --accept-source-agreements --accept-package-agreements"; StatusMsg: "Installing GitHub CLI..."; Tasks: gh
; Started through Explorer because Setup's own PATH does not include tools installed a moment ago
Filename: "{win}\explorer.exe"; Parameters: """{app}\{#Exe}"""; Description: "Open {#Name}"; Flags: postinstall nowait skipifsilent
; The app updates itself with a silent install, then expects to be opened again
Filename: "{app}\{#Exe}"; Flags: nowait skipifnotsilent; Check: Relaunch

[UninstallRun]
; Otherwise linked folders would keep their profile after the app is gone
Filename: "{app}\{#Exe}"; Parameters: "--unlink-folders"; RunOnceId: "UnlinkFolders"

[Code]
function Relaunch: Boolean;
begin
  Result := ExpandConstant('{param:relaunch|0}') = '1';
end;

function Missing(Tool: String): Boolean;
begin
  Result := FileSearch(Tool, GetEnv('PATH')) = '';
end;

procedure StopApp;
var
  Code: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#Exe}', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Sleep(500);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then StopApp;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then StopApp;
end;
