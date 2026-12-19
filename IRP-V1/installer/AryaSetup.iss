
#define MyAppVersion GetEnv("ARYA_VERSION")
#define SourceDir "..\\..\\package"
#define IsDeltaBuild "no"
#define BaseVersion ""
[Setup]
AppId={{A4F5B6E1-5D8C-4D30-9A2C-4A7A20261217}}
AppName=Arya Contractor Management
AppVersion={#MyAppVersion}
AppPublisher=Arya
DefaultDirName={autopf}\AryaContractorManagement
DefaultGroupName=Arya
OutputDir=.
OutputBaseFilename=Arya-Setup-Windows-x64-v{#MyAppVersion}
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
PrivilegesRequired=admin
WizardStyle=modern
SetupIconFile=..\assets\arya.ico
UninstallDisplayIcon={app}\AryaContractorManagement.exe
DisableProgramGroupPage=yes
CloseApplications=force
RestartApplications=no
SetupLogging=yes
Uninstallable=yes
Compression=lzma2/ultra64
SolidCompression=yes
[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"
[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
[Icons]
Name: "{group}\Arya"; Filename: "{app}\AryaContractorManagement.exe"; Check: not IsExtractOnly
Name: "{autodesktop}\Arya"; Filename: "{app}\AryaContractorManagement.exe"; Tasks: desktopicon; Check: not IsExtractOnly
[Run]
Filename: "{app}\Prerequisites\MicrosoftEdgeWebView2RuntimeInstallerX64.exe"; Parameters: "/silent /install"; StatusMsg: "در حال نصب پیش‌نیاز نمایش رابط برنامه..."; Check: not IsExtractOnly; Flags: runhidden waituntilterminated
Filename: "{app}\AryaContractorManagement.exe"; Description: "Launch Arya"; Parameters: "{code:GetLaunchParameters}"; Check: ShouldLaunchApp; Flags: nowait runasoriginaluser
[Registry]
Root: HKLM64; Subkey: "Software\Arya\ContractorManagement"; ValueType: string; ValueName: "Version"; ValueData: "{#MyAppVersion}"; Flags: uninsdeletevalue; Check: not IsExtractOnly
Root: HKLM64; Subkey: "Software\Arya\ContractorManagement"; ValueType: string; ValueName: "InstallLocation"; ValueData: "{app}"; Flags: uninsdeletevalue; Check: not IsExtractOnly
[Code]
var
  InstallBackupReady: Boolean;
  InstallCompleted: Boolean;
  BackupDirectory: String;
  Root, RollbackDir, TempDir, OldDir, PreviousVersion: String;

function InitializeSetup(): Boolean;
var
  InstalledVersion: String;
begin
  Result := True;
  if '{#IsDeltaBuild}' = 'yes' then
  begin
    InstalledVersion := '';
    if not RegQueryStringValue(HKLM64, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{A4F5B6E1-5D8C-4D30-9A2C-4A7A20261217}_is1', 'DisplayVersion', InstalledVersion) then
      RegQueryStringValue(HKLM, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{A4F5B6E1-5D8C-4D30-9A2C-4A7A20261217}_is1', 'DisplayVersion', InstalledVersion);
    if InstalledVersion <> '{#BaseVersion}' then
    begin
      MsgBox('This delta installer requires version {#BaseVersion}. Detected: ' + InstalledVersion + '. Please install the full setup package instead.', mbError, MB_OK);
      Result := False;
    end;
  end;
end;

procedure CopyDirectoryRecursive(SourceDir, DestDir: String);
var
  FindRec: TFindRec;
  SourcePath, DestPath: String;
begin
  if not ForceDirectories(DestDir) then
    RaiseException('Cannot create backup directory: ' + DestDir);
  if FindFirst(AddBackslash(SourceDir) + '*', FindRec) then
  try
    repeat
      if (FindRec.Name <> '.') and (FindRec.Name <> '..') then
      begin
        SourcePath := AddBackslash(SourceDir) + FindRec.Name;
        DestPath := AddBackslash(DestDir) + FindRec.Name;
        if (FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
          CopyDirectoryRecursive(SourcePath, DestPath)
        else if not FileCopy(SourcePath, DestPath, False) then
          RaiseException('Cannot back up file: ' + SourcePath);
      end;
    until not FindNext(FindRec);
  finally
    FindClose(FindRec);
  end;
end;

procedure CreatePreUpdateBackup();
begin
  if not DirExists(ExpandConstant('{app}')) then
    exit;

  Root := ExpandConstant('{localappdata}\AryaContractorManagement\Updates');
  if not ForceDirectories(Root) then
    RaiseException('Cannot create update backup directory.');

  RollbackDir := AddBackslash(Root) + 'PreviousStable';
  BackupDirectory := RollbackDir;
  TempDir := RollbackDir + '.new-' + GetDateTimeString('yyyymmddhhnnss', '-', ':');
  OldDir := RollbackDir + '.old';
  if DirExists(TempDir) then
    DelTree(TempDir, True, True, True);
  if not ForceDirectories(TempDir) then
    RaiseException('Cannot create temporary rollback directory.');

  CopyDirectoryRecursive(ExpandConstant('{app}'), TempDir);
  if DirExists(OldDir) then
    DelTree(OldDir, True, True, True);
  if DirExists(RollbackDir) then
    if not RenameFile(RollbackDir, OldDir) then
      RaiseException('Cannot rotate the previous rollback snapshot.');
  if not RenameFile(TempDir, RollbackDir) then
  begin
    if DirExists(OldDir) then RenameFile(OldDir, RollbackDir);
    RaiseException('Cannot activate the new rollback snapshot.');
  end;
  if DirExists(OldDir) then
    DelTree(OldDir, True, True, True);

  PreviousVersion := 'unknown';
  if not RegQueryStringValue(HKLM64, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{A4F5B6E1-5D8C-4D30-9A2C-4A7A20261217}_is1', 'DisplayVersion', PreviousVersion) then
    RegQueryStringValue(HKLM64, 'Software\Arya\ContractorManagement', 'Version', PreviousVersion);
  if not SaveStringToFile(AddBackslash(Root) + 'PreviousStable.version', PreviousVersion, False) then
    RaiseException('Cannot save the previous version number.');

  InstallBackupReady := True;
end;

function IsExtractOnly(): Boolean;
begin
  Result := Pos('/EXTRACTONLY', Uppercase(GetCmdTail)) > 0;
end;

function ShouldLaunchApp(): Boolean;
begin
  Result := not IsExtractOnly();
end;

function GetLaunchParameters(Param: String): String;
begin
  if Pos('/LANMODE', Uppercase(GetCmdTail)) > 0 then
    Result := '--lan'
  else
    Result := '';
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
  Params: String;
begin
  if (CurStep = ssInstall) and not IsExtractOnly() then
    CreatePreUpdateBackup();
  if (CurStep = ssPostInstall) and not IsExtractOnly() then
  begin
    Params := '-NoProfile -ExecutionPolicy Bypass -File "' +
      ExpandConstant('{app}\Install-LocalPostgreSQL.ps1') +
      '" -InstallerPath "' +
      ExpandConstant('{app}\Prerequisites\postgresql-18.4-1-windows-x64.exe') + '"';
    if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
      Params, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
      RaiseException('اجرای نصب PostgreSQL امکان‌پذیر نشد.');
    if ResultCode <> 0 then
      RaiseException('راه‌اندازی PostgreSQL ناموفق بود. کد خطا: ' + IntToStr(ResultCode));
  end;
  if CurStep = ssPostInstall then
    InstallCompleted := True;
end;

procedure DeinitializeSetup();
var
  ResultCode: Integer;
  RestoreSucceeded: Boolean;
begin
  ResultCode := -1;
  if InstallBackupReady and not InstallCompleted then
  begin
    RestoreSucceeded := Exec(
      ExpandConstant('{sys}\robocopy.exe'),
      '"' + BackupDirectory + '" "' + ExpandConstant('{app}') + '" /MIR /R:2 /W:1',
      '', SW_HIDE, ewWaitUntilTerminated, ResultCode) and (ResultCode <= 7);

    if RestoreSucceeded then
    begin
      if FileExists(ExpandConstant('{app}\AryaContractorManagement.exe')) then
        Exec(ExpandConstant('{app}\AryaContractorManagement.exe'), '',
          ExpandConstant('{app}'), SW_SHOWNORMAL, ewNoWait, ResultCode);
    end
    else
      SaveStringToFile(
        ExpandConstant('{localappdata}\AryaContractorManagement\Updates\installer-recovery-error.log'),
        'Automatic file rollback failed. Robocopy exit code: ' + IntToStr(ResultCode), False);
  end;
end;
