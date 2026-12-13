; Inno Setup script for 学びタイム. Build with build-installer.ps1.
#ifndef MyAppVersion
  #define MyAppVersion "0.2.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\artifacts\publish"
#endif

#define MyAppName "学びタイム"
#define MyAppExeName "ManabiTime.exe"

[Setup]
AppId={{6F1C8A52-3D4B-4C1E-9A7F-2B5D8E0C4A91}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher=manabi-time
DefaultDirName={autopf}\ManabiTime
DisableProgramGroupPage=yes
DefaultGroupName={#MyAppName}
; Per-user install: no administrator rights needed.
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\artifacts\installer
OutputBaseFilename=ManabiTime-Setup-{#MyAppVersion}
SetupIconFile=..\src\ManabiTime\Assets\ManabiTime.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
; The app ignores window-close requests while resident, so it is stopped in [Code] instead.
CloseApplications=no
SetupMutex=Local\ManabiTime.Setup

[Languages]
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl"

[Tasks]
Name: "autostart"; Description: "Windowsにサインインしたときに学びタイムを自動で起動する（おすすめ）"
Name: "desktopicon"; Description: "デスクトップにアイコンを作成する"; Flags: unchecked

[Files]
Source: "{#PublishDir}\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\reading-themes.json"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Check: not IsAutomaticUpdate
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon; Check: not IsAutomaticUpdate

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "ManabiTime"; ValueData: """{app}\{#MyAppExeName}"""; Flags: uninsdeletevalue; Tasks: autostart; Check: not IsAutomaticUpdate
; Reinstalling without the task removes a previously registered autostart entry.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "ManabiTime"; Flags: deletevalue; Tasks: not autostart; Check: not IsAutomaticUpdate

[Run]
Filename: "{app}\{#MyAppExeName}"; Parameters: "--from-setup"; Description: "学びタイムを起動する"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Settings (time, problem type, count and the hashed parent PIN) live only on this device.
Type: filesandordirs; Name: "{localappdata}\ManabiTime"

[Code]
const
  AppMutex = 'Local\ManabiTime.SingleInstance';
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{6F1C8A52-3D4B-4C1E-9A7F-2B5D8E0C4A91}_is1';

var
  RelaunchAfterUpdate, UpdateCompleted: Boolean;

function OpenProcess(DesiredAccess: Cardinal; InheritHandle: Boolean; ProcessId: Cardinal): THandle;
  external 'OpenProcess@kernel32.dll stdcall';
function OpenEvent(DesiredAccess: Cardinal; InheritHandle: Boolean; Name: String): THandle;
  external 'OpenEventW@kernel32.dll stdcall';
function SetEvent(Handle: THandle): Boolean;
  external 'SetEvent@kernel32.dll stdcall';
function WaitForSingleObject(Handle: THandle; Milliseconds: Cardinal): Cardinal;
  external 'WaitForSingleObject@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): Boolean;
  external 'CloseHandle@kernel32.dll stdcall';

function IsAutomaticUpdate(): Boolean;
begin
  Result := ExpandConstant('{param:UPDATEFROMPID|}') <> '';
end;

function SignalReady(): Boolean;
var
  Name: String;
  ReadyHandle: THandle;
begin
  Result := False;
  Name := ExpandConstant('{param:UPDATEREADY|}');
  if Pos('Local\ManabiTime.UpdateReady.', Name) <> 1 then
    Exit;
  ReadyHandle := OpenEvent($0002, False, Name); { EVENT_MODIFY_STATE }
  if ReadyHandle = 0 then
    Exit;
  try
    Result := SetEvent(ReadyHandle);
  finally
    CloseHandle(ReadyHandle);
  end;
end;

function WaitForPreviousProcess(ProcessId: Integer): Boolean;
var
  ProcessHandle: THandle;
begin
  ProcessHandle := OpenProcess($00100000, False, ProcessId); { SYNCHRONIZE }
  if ProcessHandle = 0 then
  begin
    Result := DLLGetLastError = 87; { ERROR_INVALID_PARAMETER: process no longer exists }
    Exit;
  end;
  try
    Result := WaitForSingleObject(ProcessHandle, 10000) = 0;
  finally
    CloseHandle(ProcessHandle);
  end;
end;

procedure StopRunningApp();
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#MyAppExeName}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(500);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ProcessId: Integer;
  InstalledDir: String;
begin
  Result := '';
  if not IsAutomaticUpdate() then
  begin
    StopRunningApp();
    Exit;
  end;

  ProcessId := StrToIntDef(ExpandConstant('{param:UPDATEFROMPID|}'), 0);
  if not WizardSilent() or (ProcessId <= 0) or
     not RegQueryStringValue(HKCU, UninstallKey, 'Inno Setup: App Path', InstalledDir) or
     (CompareText(RemoveBackslashUnlessRoot(InstalledDir), RemoveBackslashUnlessRoot(ExpandConstant('{app}'))) <> 0) or
     not FileExists(ExpandConstant('{app}\{#MyAppExeName}')) then
  begin
    Result := '自動更新のインストール先を確認できませんでした。';
    Exit;
  end;
  if not SignalReady() then
  begin
    Result := '学びタイムに自動更新を引き継げませんでした。';
    Exit;
  end;
  if not WaitForPreviousProcess(ProcessId) or CheckForMutexes(AppMutex) then
  begin
    Result := '実行中の学びタイムが終了しなかったため、自動更新を中止しました。';
    Exit;
  end;
  RelaunchAfterUpdate := True;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssDone then
    UpdateCompleted := True;
end;

procedure DeinitializeSetup();
var
  Args: String;
  ResultCode: Integer;
begin
  if not RelaunchAfterUpdate then
    Exit;
  if UpdateCompleted then
    Args := '--after-update'
  else
    Args := '--update-failed';
  if not Exec(ExpandConstant('{app}\{#MyAppExeName}'), Args, ExpandConstant('{app}'),
              SW_SHOWNORMAL, ewNoWait, ResultCode) then
    Log('Could not relaunch ManabiTime after the automatic update: ' + IntToStr(ResultCode));
end;

function InitializeUninstall(): Boolean;
begin
  StopRunningApp();
  Result := True;
end;
