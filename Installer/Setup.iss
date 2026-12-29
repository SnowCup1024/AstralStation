#ifndef FileListPath
  #error FileListPath is required
#endif
#ifndef OutputPath
  #error OutputPath is required
#endif
#ifndef DisplayVersion
  #error DisplayVersion is required
#endif
#ifndef FileVersion
  #error FileVersion is required
#endif
#ifndef AppIcon
  #error AppIcon is required
#endif

[Setup]
AppId=AstralStation
AppName=星间驿站
AppVersion={#DisplayVersion}
AppVerName=星间驿站 {#DisplayVersion}
VersionInfoVersion={#FileVersion}
VersionInfoTextVersion={#DisplayVersion}
VersionInfoProductTextVersion={#DisplayVersion}
DefaultDirName={code:InitialDirectory}
UsePreviousAppDir=no
DisableDirPage=no
DisableWelcomePage=yes
DisableReadyPage=yes
DirExistsWarning=no
DisableProgramGroupPage=yes
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog
UsePreviousPrivileges=yes
SetupLogging=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
AllowRootDirectory=no
AllowUNCPath=no
AppendDefaultDirName=no
OutputDir={#OutputPath}
OutputBaseFilename=AstralStation-{#Tag}-Setup
SetupIconFile={#AppIcon}
UninstallDisplayIcon={app}\AstralStation.exe
UninstallDisplayName=星间驿站
WizardStyle=modern
WizardImageFile=..\Src\Desktop\Assets\App.png
WizardSmallImageFile=..\Src\Desktop\Assets\App.png
WizardSizePercent=100,100
Compression=lzma2/normal
SolidCompression=yes
LZMADictionarySize=65536
CloseApplications=no
RestartApplications=no
AppMutex=Local\AstralStation.SteamLaunch.4732690
SetupMutex=Local\AstralStation.Setup

[LangOptions]
DialogFontSize=10

[Messages]
WizardSelectDir=安装星间驿站
SelectDirDesc={#DisplayVersion}    ·    游戏启动管理与运行时间记录
DiskSpaceMBLabel=所需空间  [mb] MB
DiskSpaceGBLabel=所需空间  [gb] GB
SelectDirLabel3=安装位置
SelectDirBrowseLabel=
WizardPreparing=正在准备安装
PreparingDesc=星间驿站 {#DisplayVersion}
InstallingDesc=星间驿站 {#DisplayVersion}
FinishedHeadingLabel=安装完成
FinishedLabel=星间驿站 {#DisplayVersion}
FinishedLabelNoIcons=星间驿站 {#DisplayVersion}

[Languages]
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

#include FileListPath

[Registry]
Root: HKA; Subkey: "Software\AstralStation"; ValueType: string; ValueName: "InstallDir"; ValueData: "{app}"; Flags: uninsdeletevalue uninsdeletekeyifempty
Root: HKA; Subkey: "Software\AstralStation"; ValueType: string; ValueName: "InstallVersion"; ValueData: "{#FileVersion}"; Flags: uninsdeletevalue

[Icons]
Name: "{autoprograms}\星间驿站\星间驿站"; Filename: "{app}\AstralStation.exe"
Name: "{autoprograms}\星间驿站\卸载星间驿站"; Filename: "{uninstallexe}"; Parameters: "/SILENT /ASKDATA"

[Run]
Filename: "{app}\AstralStation.exe"; Description: "启动星间驿站"; Flags: postinstall nowait skipifsilent runasoriginaluser; Check: OfferLaunch
Filename: "{app}\AstralStation.exe"; Description: "启动星间驿站"; Flags: postinstall nowait skipifsilent runasoriginaluser unchecked; Check: OfferOptionalLaunch

[Code]
const
  ProductKey = 'Software\AstralStation';
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\AstralStation_is1';
var
  PreviousDirectory: String;
  Maintenance: TWizardPage;
  AvailableSpace, ProgressPercent: TNewStaticText;
  EntryHeight: Integer;
  RemoveButton: TNewButton;
  WasRunning, LeavingSetup: Boolean;
  DeleteUserData, InteractiveRemoval: Boolean;
  ClosingProcesses: array of THandle;
  CloseRequestFailed, SaveFailed: Boolean;
  InstallMode, PreviousVersion: String;
  CheckedFiles, ChangedFiles, StoppedMonitors: TStringList;

function OfferLaunch: Boolean;
begin
  Result := (PreviousDirectory = '') or WasRunning;
end;

function OfferOptionalLaunch: Boolean;
begin
  Result := not OfferLaunch;
end;

function NeedsFile(Relative, Expected: String): Boolean;
var
  Filename: String;
begin
  Filename := ExpandConstant('{app}\') + Relative;
  if CheckedFiles.IndexOf(Filename) >= 0 then begin
    Result := ChangedFiles.IndexOf(Filename) >= 0;
    Exit;
  end;
  Result := True;
  if FileExists(Filename) then
    try
      Result := CompareText(GetSHA256OfFile(Filename), Expected) <> 0;
    except
      Log('Unable to compare file; let the installer repair it: ' + Filename);
    end;
  CheckedFiles.Add(Filename);
  if Result then begin ChangedFiles.Add(Filename); Log('Install changed or missing file: ' + Relative); end
  else Log('Keep identical file: ' + Relative);
end;

function GetFileAttributes(Name: String): LongWord;
  external 'GetFileAttributesW@kernel32.dll stdcall';
function EnumWindows(Callback, Param: NativeInt): BOOL;
  external 'EnumWindows@user32.dll stdcall';
function GetProp(Window: HWND; Name: String): THandle;
  external 'GetPropW@user32.dll stdcall';
function GetWindowThreadProcessId(Window: HWND; var ProcessId: Cardinal): Cardinal;
  external 'GetWindowThreadProcessId@user32.dll stdcall';
function OpenProcess(Access: Cardinal; Inherit: BOOL; ProcessId: Cardinal): THandle;
  external 'OpenProcess@kernel32.dll stdcall';
function QueryFullProcessImageName(Process: THandle; Flags: Cardinal; Path: String; var Size: Cardinal): BOOL;
  external 'QueryFullProcessImageNameW@kernel32.dll stdcall';
function WaitForSingleObject(Handle: THandle; Milliseconds: Cardinal): Cardinal;
  external 'WaitForSingleObject@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): BOOL;
  external 'CloseHandle@kernel32.dll stdcall';

function GetShellWindow: HWND;
  external 'GetShellWindow@user32.dll stdcall';
function CurrentProcessHandle: THandle;
  external 'GetCurrentProcess@kernel32.dll stdcall';
function OpenProcessToken(Process: THandle; Access: Cardinal; var Token: THandle): BOOL;
  external 'OpenProcessToken@advapi32.dll stdcall';
function ReadProfile(Token: THandle; Buffer: String; var Size: Cardinal): BOOL;
  external 'GetUserProfileDirectoryW@userenv.dll stdcall';

function ProfileFor(Process: THandle): String;
var
  Token: THandle;
  Size: Cardinal;
begin
  Result := '';
  if not OpenProcessToken(Process, $0008, Token) then Exit;
  try
    Size := 32768;
    SetLength(Result, Size);
    if ReadProfile(Token, Result, Size) then begin
      if Size < 2 then begin Result := ''; Exit; end;
      if Result[Size] = #0 then Size := Size - 1;
      SetLength(Result, Size);
    end else Result := '';
  finally
    CloseHandle(Token);
  end;
end;

{ Elevation can use another account. Never offer its data for deletion. }
function SameDesktopUser: Boolean;
var
  ProcessId: Cardinal;
  Process: THandle;
  Profile: String;
begin
  Result := False;
  if GetWindowThreadProcessId(GetShellWindow, ProcessId) = 0 then Exit;
  Process := OpenProcess($1000, False, ProcessId);
  if Process = 0 then Exit;
  try
    Profile := ProfileFor(Process);
    Result := (Profile <> '') and (CompareText(Profile, ProfileFor(CurrentProcessHandle)) = 0);
  finally
    CloseHandle(Process);
  end;
end;

function RequestWindowExit(Window: HWND; Param: NativeInt): BOOL;
var
  ProcessId, Size: Cardinal;
  Process: THandle;
  Path: String;
  Count: Integer;
begin
  Result := True;
  if GetProp(Window, 'AstralStation.UpgradeProtocol') = 0 then Exit;
  GetWindowThreadProcessId(Window, ProcessId);
  Process := OpenProcess($1000 or $100000, False, ProcessId);
  if Process = 0 then Exit;
  Size := 32768;
  SetLength(Path, Size);
  if QueryFullProcessImageName(Process, 0, Path, Size) then begin
    SetLength(Path, Size);
    if CompareText(Path, ExpandConstant('{app}\AstralStation.exe')) = 0 then begin
      { The existing upgrade protocol saves running tasks and bypasses close-to-tray. }
      WasRunning := True;
      if not PostMessage(Window, RegisterWindowMessage('AstralStation.Upgrade'), 0, 0) then
        CloseRequestFailed := True;
      Count := GetArrayLength(ClosingProcesses);
      SetArrayLength(ClosingProcesses, Count + 1);
      ClosingProcesses[Count] := Process;
      Exit;
    end;
  end;
  CloseHandle(Process);
end;

function TrustedHelper: String;
var
  Candidate: String;
begin
  Result := '';
  Candidate := ExpandConstant('{app}\AstralStation.Monitor.exe');
  try
    if FileExists(Candidate) and (CompareText(GetSHA256OfFile(Candidate), '{#MonitorDigest}') = 0) then begin
      Result := Candidate;
      Exit;
    end;
  except
    Log('Monitor unavailable during removal.');
  end;
  Candidate := ExpandConstant('{app}\AstralStation.exe');
  try
    if FileExists(Candidate) and (CompareText(GetSHA256OfFile(Candidate), '{#AppDigest}') = 0) then
      Result := Candidate;
  except
    Log('Desktop unavailable during removal.');
  end;
end;

function TryPrepare(Uninstalling: Boolean): String;
var
  I, Code: Integer;
  Command: String;
  Output: TExecOutput;
begin
  Result := '';
  if CheckForMutexes('Local\AstralStation.SteamLaunch.4732690') then begin
    Result := 'Steam 等待进程仍在运行，请结束游戏或等待当前启动等待结束后重试。';
    Exit;
  end;
  CloseRequestFailed := False;
  SetArrayLength(ClosingProcesses, 0);
  try
    if not EnumWindows(CreateCallback(@RequestWindowExit), 0) then CloseRequestFailed := True;
    for I := 0 to GetArrayLength(ClosingProcesses) - 1 do
      if WaitForSingleObject(ClosingProcesses[I], 10000) <> 0 then CloseRequestFailed := True;
  finally
    for I := 0 to GetArrayLength(ClosingProcesses) - 1 do CloseHandle(ClosingProcesses[I]);
    SetArrayLength(ClosingProcesses, 0);
  end;
  if CloseRequestFailed then begin
    Result := '星间驿站尚未退出。请处理程序内的弹窗或记录保存错误，然后重试。';
    Exit;
  end;
  if Uninstalling then begin
    Command := TrustedHelper;
    if Command = '' then Exit;
  end else begin
    if PreviousDirectory = '' then Exit;
    Command := ExpandConstant('{tmp}\Prepare.exe');
    if not FileExists(Command) then ExtractTemporaryFile('Prepare.exe');
  end;
  if not ExecAndCaptureOutput(Command, '--installer-prepare', ExpandConstant('{app}'),
    SW_HIDE, ewWaitUntilTerminated, Code, Output) then begin
    Result := '无法启动退出助手。' + SysErrorMessage(Code);
    Exit;
  end;
  Log(Format('AstralStation: prepare exit=%d', [Code]));
  for I := 0 to GetArrayLength(Output.StdErr) - 1 do Log(Output.StdErr[I]);
  if not Uninstalling then
    for I := 0 to GetArrayLength(Output.StdOut) - 1 do
      if (Pos('|', Output.StdOut[I]) = 65) and (ExtractFileDrive(Copy(Output.StdOut[I], 66, MaxInt)) <> '') and
        (Pos('"', Output.StdOut[I]) = 0) and
        (StoppedMonitors.IndexOf(Output.StdOut[I]) < 0) then StoppedMonitors.Add(Output.StdOut[I]);
  case Code of
    0: Result := '';
    10: Result := 'Steam 计时仍在进行，请稍后重试。';
    11: Result := '星间驿站仍在运行，请先处理程序中的弹窗。';
    12: Result := '无法访问或确认后台进程。请使用启动后台监测的 Windows 账户重试。';
    13: Result := '后台监测未响应，请稍候再试。';
    14: Result := '后台仍在保存记录，请稍后重试。';
    15: begin
      SaveFailed := True;
      Result := '后台退出时未能保存记录，请检查数据目录权限后重新运行。';
    end;
  else
    Result := Format('退出助手运行失败（%d）。', [Code]);
  end;
end;

function PrepareApplication(Uninstalling: Boolean): String;
begin
  repeat
    if SaveFailed then begin Result := '请检查后台记录后重新运行。'; Exit; end;
    Result := TryPrepare(Uninstalling);
    if Result = '' then Exit;
    Log(Result);
    if SaveFailed then Exit;
    if Uninstalling then begin
      if not InteractiveRemoval then Exit;
    end else if WizardSilent then Exit;
  until MsgBox(Result, mbError, MB_RETRYCANCEL) <> IDRETRY;
end;

function SameDirectory(Left, Right: String): Boolean;
begin
  Result := (Left <> '') and (Right <> '') and
    (CompareText(RemoveBackslashUnlessRoot(ExpandFileName(Left)), RemoveBackslashUnlessRoot(ExpandFileName(Right))) = 0);
end;

function HasPayload(Directory: String): Boolean;
var
  Base: String;
begin
  Base := AddBackslash(Directory);
  Result := (Directory <> '') and DirExists(Directory) and
    (FileExists(Base + 'AstralStation.exe') or FileExists(Base + 'AstralStation.Monitor.exe') or
     FileExists(Base + 'unins000.exe') or FileExists(Base + 'unins000.dat'));
end;

function RegisteredDirectory(Hive: Integer): String;
var
  Directory: String;
begin
  Result := '';
  if not RegQueryStringValue(Hive, UninstallKey, 'InstallLocation', Directory) or
     not HasPayload(Directory) then begin
    if not RegQueryStringValue(Hive, ProductKey, 'InstallDir', Directory) or
       not HasPayload(Directory) then Exit;
  end;
  Result := RemoveBackslashUnlessRoot(ExpandFileName(Directory));
end;

function InitialDirectory(Param: String): String;
begin
  Result := PreviousDirectory;
  if Result = '' then Result := ExpandConstant('{commonpf64}\AstralStation');
end;

procedure DetectInstallMode(Directory: String);
var
  Registered, Numeric, Exe: String;
  Installed, Current: Int64;
  Comparison: Integer;
begin
  InstallMode := '全新安装';
  PreviousVersion := '';
  if Directory = '' then Exit;
  if not SameDirectory(Directory, PreviousDirectory) then Exit;
  if RegQueryStringValue(HKA, UninstallKey, 'InstallLocation', Registered) and SameDirectory(Directory, Registered) then
    RegQueryStringValue(HKA, UninstallKey, 'DisplayVersion', PreviousVersion);
  if RegQueryStringValue(HKA, ProductKey, 'InstallDir', Registered) and SameDirectory(Directory, Registered) then
    RegQueryStringValue(HKA, ProductKey, 'InstallVersion', Numeric);

  Exe := AddBackslash(Directory) + 'AstralStation.exe';
  InstallMode := '修复安装';
  StrToVersion('{#FileVersion}', Current);
  if (PreviousVersion = '') and ((Numeric = 'Release') or (Numeric = '10.8')) then
    PreviousVersion := 'Alpha ' + Numeric;

  { Never downgrade a newer registered or actual binary. }
  if StrToVersion(Numeric, Installed) and (ComparePackedVersion(Installed, Current) > 0) then begin
    if PreviousVersion = '' then PreviousVersion := Numeric;
    InstallMode := '禁止降级';
    Exit;
  end;
  if not GetPackedVersion(Exe, Installed) then begin
    if Pos('Alpha ', PreviousVersion) = 1 then begin InstallMode := '更新'; Exit; end;
    if not StrToVersion(Numeric, Installed) then begin
      Numeric := PreviousVersion;
      if Pos('v', Numeric) = 1 then Delete(Numeric, 1, 1);
      StringChangeEx(Numeric, ' Beta ', '.', True);
      if not StrToVersion(Numeric, Installed) then begin
        if PreviousVersion <> '{#DisplayVersion}' then InstallMode := '版本未知';
        Exit;
      end;
    end;
  end;
  if PreviousVersion = '' then PreviousVersion := VersionToStr(Installed);
  Comparison := ComparePackedVersion(Installed, Current);
  if Comparison < 0 then InstallMode := '更新'
  else if Comparison > 0 then InstallMode := '禁止降级';
end;

function InitializeSetup: Boolean;
var
  OtherDirectory, Mode: String;
begin
  Result := False;
  if WizardSilent then Exit;

  { Inno selects the existing AppId's scope before it initializes this script.
    Do not launch another copy of Setup from the loader's temporary context. }
  PreviousDirectory := RegisteredDirectory(HKA);
  if IsAdminInstallMode then begin
    OtherDirectory := RegisteredDirectory(HKCU);
    Mode := '/CURRENTUSER';
  end else begin
    OtherDirectory := RegisteredDirectory(HKLM);
    Mode := '/ALLUSERS';
  end;
  Log(Format('AstralStation: admin=%d; selected="%s"; other="%s"', [Ord(IsAdminInstallMode), PreviousDirectory, OtherDirectory]));
  { A missing uninstall entry may leave only the product key. Never create
    a duplicate installation or write a machine install as the current user. }
  if (OtherDirectory <> '') and ((PreviousDirectory = '') or
    (not IsAdminInstallMode and SameDirectory(PreviousDirectory, OtherDirectory))) then begin
    MsgBox('检测到已有安装：' + OtherDirectory + #13#10 +
      '请使用 ' + Mode + ' 参数重新运行安装包。', mbInformation, MB_OK);
    Exit;
  end;
  Result := True;
end;

function GetDriveType(Root: String): Integer;
  external 'GetDriveTypeW@kernel32.dll stdcall';

procedure DirectoryChanged(Sender: TObject);
var
  Path, Parent: String;
  Free, Total: Int64;
begin
  CheckedFiles.Clear; ChangedFiles.Clear;
  if WizardForm.CurPageID <> wpSelectDir then Exit;
  Path := Trim(WizardForm.DirEdit.Text);
  WizardForm.NextButton.Enabled := Path <> '';
  AvailableSpace.Caption := '';
  if (Copy(Path, 2, 2) <> ':\') or (GetDriveType(Copy(Path, 1, 3)) <> 3) then Exit;
  Path := RemoveBackslashUnlessRoot(Path);
  while not DirExists(Path) do begin
    Parent := ExtractFileDir(Path);
    if (Parent = Path) or (Length(Parent) < 3) then Exit;
    Path := Parent;
  end;
  if GetSpaceOnDisk64(AddBackslash(Path), Free, Total) then begin
    if Free >= 1073741824 then
      AvailableSpace.Caption := Format('可用空间  %.1f GB', [Free / 1073741824.0])
    else AvailableSpace.Caption := Format('可用空间  %d MB', [Free div 1048576]);
  end;
end;

procedure SizeWizard(ContentHeight: Integer);
begin
  with WizardForm do begin
    Constraints.MinHeight := 0;
    ClientHeight := ClientHeight - InnerNotebook.Height + ContentHeight;
    Constraints.MinHeight := Height;
  end;
end;

procedure LayoutHeader(Logo: TBitmapImage; Title, Description: TNewStaticText; Panel: TPanel);
var
  Inset, Side, TextLeft: Integer;
begin
  Inset := ScaleX(22);
  Side := ScaleY(42);
  Logo.Anchors := [akLeft, akTop];
  Logo.SetBounds(Inset, (Panel.Height - Side) div 2, Side, Side);
  Logo.Stretch := True;
  TextLeft := Inset + Side + ScaleX(14);
  Title.Font.Size := 14;
  Title.SetBounds(TextLeft, (Panel.Height - ScaleY(44)) div 2,
    Panel.Width - TextLeft - Inset, ScaleY(25));
  Description.SetBounds(TextLeft, Title.Top + Title.Height, Title.Width, ScaleY(19));
end;

procedure LayoutWizard;
var
  Inset: Integer;
begin
  with WizardForm do begin
    BorderStyle := bsSizeable;
    Constraints.MinWidth := 0;
    ClientWidth := ScaleX(460);
    Constraints.MinWidth := Width;
    Inset := ScaleX(22);
    InnerNotebook.Left := Inset;
    InnerNotebook.Width := InnerPage.ClientWidth - 2 * Inset;
    LayoutHeader(WizardSmallBitmapImage, PageNameLabel, PageDescriptionLabel, MainPanel);
    SelectDirBitmapImage.Visible := False;
    SelectDirBrowseLabel.Visible := False;
    SelectDirLabel.SetBounds(0, ScaleY(5), InnerNotebook.Width, ScaleY(20));
    SelectDirLabel.Font.Style := [fsBold];
    DirBrowseButton.SetBounds(InnerNotebook.Width - ScaleX(76), ScaleY(30), ScaleX(76), ScaleY(26));
    DirEdit.SetBounds(0, DirBrowseButton.Top + (DirBrowseButton.Height - DirEdit.Height) div 2,
      DirBrowseButton.Left - ScaleX(8), DirEdit.Height);
    DiskSpaceLabel.Anchors := [akLeft, akTop];
    DiskSpaceLabel.SetBounds(0, DirBrowseButton.Top + DirBrowseButton.Height + ScaleY(12),
      InnerNotebook.Width div 2, ScaleY(20));
    AvailableSpace := TNewStaticText.Create(WizardForm);
    AvailableSpace.Parent := SelectDirPage;
    AvailableSpace.AutoSize := False;
    AvailableSpace.Alignment := taRightJustify;
    AvailableSpace.SetBounds(DiskSpaceLabel.Width, DiskSpaceLabel.Top, DiskSpaceLabel.Width, DiskSpaceLabel.Height);
    AvailableSpace.Anchors := [akTop, akRight];
    SizeWizard(DiskSpaceLabel.Top + DiskSpaceLabel.Height + ScaleY(12));
  end;
end;

function NewInstallDirectory: String;
begin
  if (GetDriveType('D:\') = 3) and DirExists('D:\') then
    Result := 'D:\AstralStation'
  else Result := ExpandConstant('{commonpf64}\AstralStation');
end;

function RegisteredUninstaller: String;
var
  Command, FileName, Base: String;
begin
  Result := '';
  if not RegQueryStringValue(HKA, UninstallKey, 'UninstallString', Command) then Exit;
  if Pos('" /SILENT /ASKDATA', Command) > 0 then
    Command := Copy(Command, 1, Pos('" /SILENT /ASKDATA', Command));
  FileName := RemoveQuotes(Command);
  Base := ExtractFileName(FileName);
  if not SameDirectory(ExtractFileDir(FileName), PreviousDirectory) or
     (Length(Base) <> 12) or (CompareText(Copy(Base, 1, 5), 'unins') <> 0) or
     (StrToIntDef(Copy(Base, 6, 3), -1) < 0) or (CompareText(ExtractFileExt(Base), '.exe') <> 0) then Exit;
  if FileExists(FileName) and FileExists(ChangeFileExt(FileName, '.dat')) then Result := FileName;
end;

procedure StartRemoval(Sender: TObject);
var
  FileName, Params, Command: String;
  Code: Integer;
begin
  FileName := RegisteredUninstaller;
  if FileName = '' then begin
    MsgBox('卸载记录缺失，请先更新或修复。', mbError, MB_OK);
    Exit;
  end;
  Params := '';
  if RegQueryStringValue(HKA, UninstallKey, 'UninstallString', Command) and
    (Pos('" /SILENT /ASKDATA', Command) > 0) then Params := '/SILENT /ASKDATA';
  if not Exec(FileName, Params, ExpandConstant('{tmp}'), SW_SHOW, ewNoWait, Code) then begin
    MsgBox(SysErrorMessage(Code), mbError, MB_OK);
    Exit;
  end;
  LeavingSetup := True;
  WizardForm.Close;
end;

procedure CancelButtonClick(CurPageID: Integer; var Cancel, Confirm: Boolean);
begin
  if LeavingSetup or (CurPageID = wpSelectDir) or (CurPageID = Maintenance.ID) then
    Confirm := False;
end;

procedure CreateMaintenance;
var
  Heading, Versions, Hint: String;
  Location, Note: TNewStaticText;
  InstalledPath: TNewEdit;
  Bottom: Integer;
begin
  Heading := '维护星间驿站';
  Versions := '{#DisplayVersion}';
  Hint := '修复缺失或损坏的程序文件，保留个人数据。';
  if InstallMode = '更新' then begin
    Heading := '更新星间驿站';
    Versions := PreviousVersion + '    →    {#DisplayVersion}';
    Hint := '';
  end else if InstallMode = '禁止降级' then begin
    Heading := '已安装更高版本';
    Versions := '当前 ' + PreviousVersion + '    ·    安装包 {#DisplayVersion}';
    Hint := '无法降级。请使用与当前版本相同或更新的安装包。';
  end else if InstallMode = '版本未知' then begin
    Heading := '无法确认已安装版本';
    Versions := '安装包 {#DisplayVersion}';
    Hint := '无法核对版本，已停止安装。请检查上述目录中的程序文件和安装信息。';
  end;
  Maintenance := CreateCustomPage(wpSelectDir, Heading, Versions);
  if PreviousDirectory = '' then Exit;

  Location := TNewStaticText.Create(Maintenance);
  Location.Parent := Maintenance.Surface;
  Location.Font.Style := [fsBold];
  Location.Caption := '安装位置';
  Location.Top := ScaleY(5);
  InstalledPath := TNewEdit.Create(Maintenance);
  InstalledPath.Parent := Maintenance.Surface;
  InstalledPath.SetBounds(0, Location.Top + Location.Height + ScaleY(8),
    Maintenance.SurfaceWidth, WizardForm.DirEdit.Height);
  InstalledPath.Anchors := [akLeft, akTop, akRight];
  InstalledPath.ReadOnly := True;
  InstalledPath.Text := PreviousDirectory;
  Location.FocusControl := InstalledPath;
  Bottom := InstalledPath.Top + InstalledPath.Height;
  if Hint <> '' then begin
    Note := TNewStaticText.Create(Maintenance);
    Note.Parent := Maintenance.Surface;
    Note.AutoSize := False;
    Note.WordWrap := True;
    Note.SetBounds(0, Bottom + ScaleY(12), Maintenance.SurfaceWidth, ScaleY(18));
    Note.Anchors := [akLeft, akTop, akRight];
    Note.Caption := Hint;
    WizardForm.AdjustLabelHeight(Note);
    Bottom := Note.Top + Note.Height;
  end;
  SizeWizard(Bottom + ScaleY(18));
end;

procedure InitializeWizard;
begin
  StoppedMonitors := TStringList.Create;
  CheckedFiles := TStringList.Create; CheckedFiles.Sorted := True;
  ChangedFiles := TStringList.Create; ChangedFiles.Sorted := True;
  DetectInstallMode(PreviousDirectory);
  Log(Format('AstralStation: mode=%s; previous=%s; target={#FileVersion}', [InstallMode, PreviousVersion]));
  LayoutWizard;
  CreateMaintenance;
  EntryHeight := WizardForm.InnerNotebook.Height;
  ProgressPercent := TNewStaticText.Create(WizardForm);
  ProgressPercent.Parent := WizardForm.InstallingPage;
  ProgressPercent.AutoSize := False;
  ProgressPercent.Alignment := taRightJustify;
  ProgressPercent.Anchors := [akTop, akRight];
  if PreviousDirectory = '' then WizardForm.DirEdit.Text := NewInstallDirectory
  else WizardForm.DirEdit.Text := PreviousDirectory;
  WizardForm.DirEdit.OnChange := @DirectoryChanged;
  RemoveButton := TNewButton.Create(WizardForm);
  RemoveButton.Parent := WizardForm.NextButton.Parent;
  RemoveButton.SetBounds(ScaleX(22), WizardForm.NextButton.Top,
    WizardForm.NextButton.Width, WizardForm.NextButton.Height);
  RemoveButton.Anchors := [akLeft, akBottom];
  RemoveButton.Caption := '卸载(&U)';
  RemoveButton.OnClick := @StartRemoval;
  RemoveButton.Visible := False;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := ((PageID = wpSelectDir) and (PreviousDirectory <> '')) or
    ((PageID = Maintenance.ID) and (PreviousDirectory = ''));
end;

function ActionName: String;
begin
  if InstallMode = '修复安装' then Result := '修复'
  else if InstallMode = '更新' then Result := '更新'
  else Result := '安装';
end;

procedure CurInstallProgressChanged(CurProgress, MaxProgress: Integer);
begin
  if MaxProgress > 0 then
    ProgressPercent.Caption := IntToStr((Int64(CurProgress) * 100) div MaxProgress) + '%';
end;

procedure LayoutProgress;
begin
  with WizardForm do begin
    PageNameLabel.Caption := '正在' + ActionName + '星间驿站';
    PageDescriptionLabel.Caption := '{#DisplayVersion}';
    StatusLabel.SetBounds(0, ScaleY(4), InnerNotebook.Width - ScaleX(62), ScaleY(20));
    ProgressPercent.SetBounds(StatusLabel.Width, StatusLabel.Top, ScaleX(62), StatusLabel.Height);
    ProgressGauge.SetBounds(0, StatusLabel.Top + StatusLabel.Height + ScaleY(6),
      InnerNotebook.Width, ScaleY(12));
    FilenameLabel.Top := ProgressGauge.Top + ProgressGauge.Height + ScaleY(9);
    SizeWizard(FilenameLabel.Top + FilenameLabel.Height + ScaleY(16));
  end;
end;

procedure LayoutFinished;
var
  Inset, Side, TextLeft, TextWidth, Bottom: Integer;
begin
  with WizardForm do begin
    Inset := ScaleX(22);
    Side := ScaleY(46);
    TextLeft := Inset + Side + ScaleX(14);
    TextWidth := FinishedPage.ClientWidth - TextLeft - Inset;
    WizardBitmapImage2.Anchors := [akLeft, akTop];
    WizardBitmapImage2.Stretch := True;
    WizardBitmapImage2.SetBounds(Inset, ScaleY(18), Side, Side);
    FinishedHeadingLabel.Caption := ActionName + '完成';
    FinishedHeadingLabel.Font.Size := 14;
    FinishedHeadingLabel.SetBounds(TextLeft, ScaleY(18), TextWidth, ScaleY(25));
    FinishedLabel.SetBounds(TextLeft, FinishedHeadingLabel.Top + FinishedHeadingLabel.Height,
      TextWidth, ScaleY(20));
    AdjustLabelHeight(FinishedLabel);
    Bottom := FinishedLabel.Top + FinishedLabel.Height + ScaleY(14);
    if YesRadio.Visible or NoRadio.Visible then begin
      YesRadio.SetBounds(TextLeft, Bottom, TextWidth, ScaleY(22));
      NoRadio.SetBounds(TextLeft, Bottom + ScaleY(26), TextWidth, ScaleY(22));
      Bottom := NoRadio.Top + NoRadio.Height;
    end else if RunList.Visible then begin
      RunList.Anchors := [akLeft, akTop, akRight];
      RunList.SetBounds(TextLeft, Bottom, TextWidth, ScaleY(32));
      Bottom := RunList.Top + RunList.Height;
    end;
    Constraints.MinHeight := 0;
    ClientHeight := ClientHeight - FinishedPage.ClientHeight + Bottom + ScaleY(18);
    Constraints.MinHeight := Height;
  end;
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  RemoveButton.Visible := False;
  if CurPageID = wpSelectDir then begin
    DirectoryChanged(nil);
    WizardForm.NextButton.Caption := '安装(&I)';
  end;
  if CurPageID = Maintenance.ID then begin
    WizardForm.BackButton.Visible := False;
    if (InstallMode = '禁止降级') or (InstallMode = '版本未知') then begin
      WizardForm.NextButton.Visible := False;
      WizardForm.CancelButton.Caption := '关闭';
    end else begin
      RemoveButton.Visible := InstallMode = '修复安装';
      if InstallMode = '更新' then WizardForm.NextButton.Caption := '更新(&I)'
      else WizardForm.NextButton.Caption := '修复(&R)';
    end;
  end;
  if (CurPageID = wpSelectDir) or (CurPageID = Maintenance.ID) then SizeWizard(EntryHeight);
  if CurPageID = wpPreparing then begin
    SizeWizard(ScaleY(144));
    WizardForm.PageNameLabel.Caption := '正在准备' + ActionName;
  end;
  if CurPageID = wpInstalling then LayoutProgress;
  if CurPageID = wpFinished then LayoutFinished;
end;

function InsideOrEqual(Path, Root: String): Boolean;
begin
  Path := AddBackslash(ExpandFileName(Path));
  Root := AddBackslash(ExpandFileName(Root));
  Result := CompareText(Copy(Path, 1, Length(Root)), Root) = 0;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Selected: String;
begin
  Result := True;
  if (CurPageID <> wpSelectDir) and (CurPageID <> Maintenance.ID) then Exit;
  Selected := Trim(WizardForm.DirEdit.Text);
  if Selected = '' then begin
    MsgBox('请手动选择安装目录。', mbError, MB_OK);
    Result := False;
  end else if InsideOrEqual(Selected, ExpandConstant('{localappdata}\AstralStation')) or
    InsideOrEqual(ExpandConstant('{localappdata}\AstralStation'), Selected) then begin
    MsgBox('安装目录不能覆盖本地数据目录或其上级目录，请选择单独的程序文件夹。', mbError, MB_OK);
    Result := False;
  end else if (PreviousDirectory <> '') and
    (CompareText(RemoveBackslashUnlessRoot(ExpandFileName(Selected)),
      RemoveBackslashUnlessRoot(ExpandFileName(PreviousDirectory))) <> 0) then begin
    MsgBox('更新请使用已有安装目录。若要更换位置，请先卸载并保留数据，再重新安装。', mbInformation, MB_OK);
    Result := False;
  end;
  if Result then begin
    DetectInstallMode(Selected);
    if InstallMode = '版本未知' then begin
      MsgBox('无法确认已安装版本，请先核对安装信息。', mbError, MB_OK);
      Result := False;
    end else if (PreviousDirectory = '') and
      (FileExists(AddBackslash(Selected) + 'AstralStation.exe') or
       FileExists(AddBackslash(Selected) + 'AstralStation.Monitor.exe') or
       FileExists(AddBackslash(Selected) + 'unins000.exe')) then begin
      MsgBox('目录中已有未登记的同名程序，请选择其他目录。', mbError, MB_OK);
      Result := False;
    end else if InstallMode = '禁止降级' then begin
      MsgBox('已安装 ' + PreviousVersion + '，不能使用旧版安装器覆盖新版。', mbError, MB_OK);
      Result := False;
    end;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  LegacyDirectory: String;
begin
  Result := '';
  DetectInstallMode(ExpandConstant('{app}'));
  if InstallMode = '版本未知' then begin Result := '无法确认已安装版本。'; Exit; end;
  if InstallMode = '禁止降级' then begin Result := '检测到更新版本，已停止安装以避免降级。'; Exit; end;
  if SameDesktopUser and RegQueryStringValue(HKCU,
    'Software\Microsoft\Windows\CurrentVersion\Uninstall\SnowCup1024.AstralStation',
    'InstallLocation', LegacyDirectory) and
    FileExists(AddBackslash(LegacyDirectory) + 'current\AstralStation.exe') then begin
    Result := '请先卸载旧版一键安装程序，并保留数据，然后再安装此版本。';
    Exit;
  end;
  if (PreviousDirectory <> '') and
    (not SameDirectory(PreviousDirectory, ExpandConstant('{app}')) or
     not SameDirectory(PreviousDirectory, RegisteredDirectory(HKA))) then begin
    Result := '原安装位置已更改，请重新打开安装包。';
    Exit;
  end;
  if (PreviousDirectory = '') and HasPayload(ExpandConstant('{app}')) then begin
    Result := '目录中已有未登记的程序，请选择其他目录。';
    Exit;
  end;
  Result := PrepareApplication(False);
  if (Result = '') and CheckForMutexes('Local\AstralStation.SteamLaunch.4732690') then
    Result := 'Steam 计时仍在进行，请稍后重试。';
  { Recheck after the application has completed its shutdown/handoff. }
  CheckedFiles.Clear; ChangedFiles.Clear;
end;

function ChooseUninstallData: Boolean;
var
  Form: TSetupForm;
  Heading, Version: TNewStaticText;
  Keep, Purge: TNewRadioButton;
  ConfirmButton, CancelButton: TNewButton;
  DataPath: String;
begin
  Result := False;
  DataPath := ExpandConstant('{localappdata}\AstralStation');
  Form := CreateCustomForm(380, 200, False, False);
  try
    Form.Caption := '星间驿站';
    Form.ClientWidth := ScaleX(380);
    Heading := TNewStaticText.Create(Form);
    Heading.Parent := Form;
    Heading.Font.Size := 14;
    Heading.Font.Style := [fsBold];
    Heading.Caption := '卸载星间驿站';
    Heading.Left := ScaleX(22);
    Heading.Top := ScaleY(14);
    Version := TNewStaticText.Create(Form);
    Version.Parent := Form;
    Version.Caption := '{#DisplayVersion}';
    Version.Left := Heading.Left;
    Version.Top := Heading.Top + Heading.Height + ScaleY(4);
    Keep := TNewRadioButton.Create(Form);
    Keep.Parent := Form;
    Keep.SetBounds(Heading.Left, Version.Top + Version.Height + ScaleY(14), Form.ClientWidth - 2 * Heading.Left, ScaleY(22));
    Keep.Caption := '仅卸载程序，保留本地数据';
    Purge := TNewRadioButton.Create(Form);
    Purge.Parent := Form;
    Purge.SetBounds(Keep.Left, Keep.Top + Keep.Height + ScaleY(6), Keep.Width, Keep.Height);
    Purge.Caption := '卸载程序并删除本地数据';
    Purge.Visible := SameDesktopUser and DirExists(DataPath);
    Keep.Checked := True;
    CancelButton := TNewButton.Create(Form);
    CancelButton.Parent := Form;
    CancelButton.SetBounds(Form.ClientWidth - Heading.Left - ScaleX(76), 0, ScaleX(76), ScaleY(26));
    CancelButton.Caption := '取消';
    CancelButton.ModalResult := mrCancel;
    CancelButton.Cancel := True;
    CancelButton.Default := True;
    ConfirmButton := TNewButton.Create(Form);
    ConfirmButton.Parent := Form;
    ConfirmButton.SetBounds(CancelButton.Left - CancelButton.Width - ScaleX(8), 0, CancelButton.Width, CancelButton.Height);
    ConfirmButton.Caption := '卸载';
    ConfirmButton.ModalResult := mrOk;
    if Purge.Visible then CancelButton.Top := Purge.Top + Purge.Height + ScaleY(14)
    else CancelButton.Top := Keep.Top + Keep.Height + ScaleY(14);
    ConfirmButton.Top := CancelButton.Top;
    Form.ClientHeight := CancelButton.Top + CancelButton.Height + ScaleY(14);
    repeat
      Keep.Checked := True;
      Form.ActiveControl := CancelButton;
      if Form.ShowModal <> mrOk then Exit;
      if not Purge.Visible or not Purge.Checked then begin Result := True; Exit; end;
      DeleteUserData := TaskDialogMsgBox('永久删除星间驿站的本地数据？',
        '任务、设置、运行历史、脚本及备份将被永久删除。' + #13#10#13#10 + DataPath,
        mbConfirmation, MB_YESNO or MB_DEFBUTTON2, ['永久删除', '取消'], 0) = IDYES;
    until DeleteUserData;
    Result := True;
  finally
    Form.Free;
  end;
end;

function CurrentPid: Cardinal;
  external 'GetCurrentProcessId@kernel32.dll stdcall';

function InitializeUninstall: Boolean;
var
  I, Code: Integer;
  Helper, Arguments: String;
begin
  Result := True;
  DeleteUserData := False;
  InteractiveRemoval := False;
  if not UninstallSilent then begin
    Helper := TrustedHelper;
    { With both executables damaged, retain Inno's single native keep-data confirmation. }
    if Helper = '' then Exit;
    Arguments := '--uninstall-dialog ' + IntToStr(CurrentPid) + ' "' +
      ExtractFileName(ExpandConstant('{uninstallexe}')) + '"';
    if Exec(Helper, Arguments, ExpandConstant('{app}'), SW_HIDE, ewNoWait, Code) then Result := False;
    Exit;
  end;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), '/ASKDATA') = 0 then InteractiveRemoval := True;
  if InteractiveRemoval then Result := ChooseUninstallData;
end;

procedure InitializeUninstallProgressForm;
begin
  with UninstallProgressForm do begin
    Constraints.MinWidth := 0;
    Constraints.MinHeight := 0;
    ClientWidth := ScaleX(460);
    LayoutHeader(WizardSmallBitmapImage, PageNameLabel, PageDescriptionLabel, MainPanel);
    PageNameLabel.Caption := '正在卸载星间驿站';
    PageDescriptionLabel.Caption := '{#DisplayVersion}';
    InnerNotebook.Left := ScaleX(22);
    InnerNotebook.Width := InnerPage.ClientWidth - 2 * InnerNotebook.Left;
    StatusLabel.Top := ScaleY(6);
    ProgressBar.Top := StatusLabel.Top + StatusLabel.Height + ScaleY(10);
    ProgressBar.Height := ScaleY(12);
    ClientHeight := ClientHeight - InnerNotebook.Height + ProgressBar.Top + ProgressBar.Height + ScaleY(20);
  end;
end;

function ContainsLink(const Root: String): Boolean;
var
  Entry: TFindRec;
  Child: String;
begin
  Result := (GetFileAttributes(Root) and $400) <> 0;
  if Result then Exit;
  if FindFirst(AddBackslash(Root) + '*', Entry) then
    try
      repeat
        if (Entry.Name <> '.') and (Entry.Name <> '..') then begin
          Child := AddBackslash(Root) + Entry.Name;
          if (Entry.Attributes and $400) <> 0 then Result := True
          else if (Entry.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then Result := ContainsLink(Child);
          if Result then Exit;
        end;
      until not FindNext(Entry);
    finally FindClose(Entry); end;
end;

function SafeAlphaPath(Path: String): Boolean;
var
  Root, Parent: String;
begin
  Result := False;
  Root := RemoveBackslashUnlessRoot(ExpandConstant('{app}'));
  while True do begin
    if (GetFileAttributes(Path) and $400) <> 0 then Exit;
    if CompareText(Path, Root) = 0 then begin Result := True; Exit; end;
    Parent := ExtractFileDir(Path);
    if Parent = Path then Exit;
    Path := Parent;
  end;
end;

procedure RemoveAlphaFile(Name, Digest: String);
var
  Path: String;
begin
  Path := ExpandConstant('{app}\') + Name;
  if not FileExists(Path) or not SafeAlphaPath(Path) then Exit;
  try
    if Digest <> '' then
      if CompareText(GetSHA256OfFile(Path), Digest) <> 0 then Exit;
    if not DeleteFile(Path) then Log('Kept occupied file: ' + Name);
  except
    Log('Kept unverified file: ' + Name);
  end;
end;

procedure RemoveAlphaDirectory(Name: String);
var
  Path: String;
begin
  Path := ExpandConstant('{app}\') + Name;
  if DirExists(Path) and SafeAlphaPath(Path) then RemoveDir(Path);
end;

procedure UpdateMonitorLogin;
var
  Names: TArrayOfString;
  I: Integer;
  OldPrefix, NewPrefix, Value, Key: String;
begin
  Key := 'Software\Microsoft\Windows\CurrentVersion\Run';
  OldPrefix := ExpandConstant('"{app}\Monitor\AstralStation.Monitor.exe" --data-dir ');
  NewPrefix := ExpandConstant('"{app}\AstralStation.Monitor.exe" --data-dir ');
  if not RegGetValueNames(HKCU, Key, Names) then Exit;
  for I := 0 to GetArrayLength(Names) - 1 do
    if (Pos('AstralStation.Monitor-', Names[I]) = 1) and
       RegQueryStringValue(HKCU, Key, Names[I], Value) and
       (CompareText(Copy(Value, 1, Length(OldPrefix)), OldPrefix) = 0) then
      if not RegWriteStringValue(HKCU, Key, Names[I], NewPrefix + Copy(Value, Length(OldPrefix)+1, Length(Value))) then
        Log('Could not update monitor startup registration.');
end;

function MatchesMonitor(Path, Digest: String): Boolean;
begin
  Result := FileExists(Path) and SafeAlphaPath(Path) and
    (CompareText(GetSHA256OfFile(Path), Digest) = 0);
end;

procedure ResumeMonitoring(Rollback: Boolean);
var
  I, Code: Integer;
  ProgramPath, Digest, DataRoot: String;
begin
  if (StoppedMonitors.Count = 0) or not SameDesktopUser then Exit;
  for I := 0 to StoppedMonitors.Count - 1 do begin
    try
      DataRoot := Copy(StoppedMonitors[I], 66, MaxInt);
      ProgramPath := ExpandConstant('{app}\AstralStation.Monitor.exe');
      Digest := '{#MonitorDigest}';
      if Rollback then Digest := Copy(StoppedMonitors[I], 1, 64);
      if not MatchesMonitor(ProgramPath, Digest) then begin
        ProgramPath := ExpandConstant('{app}\Monitor\AstralStation.Monitor.exe');
        if not Rollback or not MatchesMonitor(ProgramPath, Digest) then begin
          Log('Monitor restart skipped: image missing or changed.');
          Continue;
        end;
      end;
      if not ExecAsOriginalUser(ProgramPath, '--data-dir "' + DataRoot + '"',
        ExtractFileDir(ProgramPath), SW_HIDE, ewNoWait, Code) then begin
        Log('Monitor restart: ' + SysErrorMessage(Code));
        if not WizardSilent then MsgBox('无法恢复后台监测。' + SysErrorMessage(Code), mbError, MB_OK);
      end;
    except
      Log('Monitor restart: ' + GetExceptionMessage);
    end;
  end;
  StoppedMonitors.Clear;
end;

procedure DeinitializeSetup;
begin
  if StoppedMonitors <> nil then begin
    ResumeMonitoring(True);
    StoppedMonitors.Free;
  end;
  if CheckedFiles <> nil then CheckedFiles.Free;
  if ChangedFiles <> nil then ChangedFiles.Free;
end;

procedure NotifyShell(Event, Flags: Cardinal; Path: String; Unused: NativeInt);
  external 'SHChangeNotify@shell32.dll stdcall';

procedure RefreshInstalledIcons;
begin
  { SHCNE_UPDATEITEM, SHCNF_PATHW. Leave the system icon cache intact. }
  NotifyShell($2000, 5, ExpandConstant('{app}\AstralStation.exe'), 0);
  NotifyShell($2000, 5, ExpandConstant('{app}\AstralStation.Monitor.exe'), 0);
  NotifyShell($2000, 5, ExpandConstant('{uninstallexe}'), 0);
  NotifyShell($2000, 5, ExpandConstant('{autoprograms}\星间驿站\星间驿站.lnk'), 0);
  NotifyShell($2000, 5, ExpandConstant('{autoprograms}\星间驿站\卸载星间驿站.lnk'), 0);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssDone then
    RegWriteStringValue(HKA, UninstallKey, 'UninstallString', ExpandConstant('"{uninstallexe}" /SILENT /ASKDATA'));
  if CurStep <> ssPostInstall then Exit;
  RefreshInstalledIcons;
  if PreviousDirectory = '' then Exit;
  { These Alpha files also survived upgrades to early Beta builds. }
  RemoveAlphaFile('Microsoft.UI.pri', '2c52b19dbb0ccc2702883938fb2c1221b303046e4eab20c5f7859062da457a5d');
  RemoveAlphaFile('Microsoft.UI.Xaml.Controls.pri', '304f09338fd6dc69edd6d0225896a4b50edc57d712e3528e148a795bb5a20e07');
  RemoveAlphaFile('Microsoft.Web.WebView2.Core.Projection.dll', 'c0036e5306aa9758b6ce0c1b2da2aea9ac58ce2c2b328c52d15b22b720aeadf7');
  RemoveAlphaFile('Microsoft.WindowsAppRuntime.pri', '0ec8d17e6ce296ba51aa539f8f3fc1b93b8bb53c20c82ba440f07e5cd1ce081e');
  if SameDesktopUser then UpdateMonitorLogin;
  ResumeMonitoring(False);
  if (Pos('Alpha ', PreviousVersion) = 1) or (PreviousVersion = '10.8') or
     (PreviousVersion = 'Release') then begin
#include "AlphaFiles.iss"
  end else if (PreviousVersion = 'v2.0 Beta 1.4') then begin
    RemoveAlphaFile('Monitor\AstralStation.Monitor.exe', '');
    RemoveAlphaDirectory('Monitor');
  end;
end;

procedure RemoveLoginEntries;
var
  Key, Value, Target: String;
  Names: TArrayOfString;
  I: Integer;
begin
  Key := 'Software\Microsoft\Windows\CurrentVersion\Run';
  if not RegGetValueNames(HKCU, Key, Names) then Exit;
  for I := 0 to GetArrayLength(Names) - 1 do begin
    if Pos('AstralStation.Monitor-', Names[I]) = 1 then Target := 'AstralStation.Monitor.exe'
    else if Pos('AstralStation-', Names[I]) = 1 then Target := 'AstralStation.exe'
    else Continue;
    Target := '"' + ExpandConstant('{app}\') + Target + '" --data-dir ';
    if RegQueryStringValue(HKCU, Key, Names[I], Value) and
       (CompareText(Copy(Value, 1, Length(Target)), Target) = 0) then
      RegDeleteValue(HKCU, Key, Names[I]);
  end;
end;

function LooksLikeDate(Name: String; Monthly: Boolean): Boolean;
var
  I: Integer;
begin
  Result := False;
  if Monthly then begin
    if Length(Name) <> 7 then Exit;
  end else if Length(Name) <> 10 then Exit;
  for I := 1 to Length(Name) do begin
    if (I = 5) or (I = 8) then begin
      if Name[I] <> '-' then Exit;
    end else if (Name[I] < '0') or (Name[I] > '9') then Exit;
  end;
  Result := True;
end;

function OwnedFolder(Child: String): Boolean;
begin
  Child := Lowercase(Child);
  Result := (Child = 'launch') or (Child = 'launch\launch') or
    (Child = 'launch\settings') or (Child = 'launch\runtime') or (Child = 'launch\logs') or
    (Child = 'launch\monitor') or (Child = 'launch\monitor\history') or
    (Child = 'launch\history') or (Child = 'launch\history\launch') or
    (Child = 'launch\history\monitor') or (Child = 'steamlaunch') or (Child = 'steamlaunch\4732690') or
    ((ExtractFileDir(Child) = 'launch\monitor\history') and LooksLikeDate(ExtractFileName(Child), False));
end;

function OwnedData(Relative: String): Boolean;
var
  Folder, Name: String;
  I: Integer;
begin
  Relative := Lowercase(Relative);
  if ExtractFileExt(Relative) = '.bak' then Relative := ChangeFileExt(Relative, '');
  Folder := ExtractFileDir(Relative);
  Name := ExtractFileName(Relative);
  Result := False;
  if Folder = 'launch' then
    Result := (Name = 'config.json') or (Name = 'state.json') or (Name = 'settings.json') or
      (Name = 'handoff.json') or (Name = '.layout-v2') or (Name = 'runtime.log') or
      (Name = 'runtime.previous.log') or (Name = 'crash.log') or (Name = 'startup-error.log')
  else if Folder = 'launch\launch' then Result := (Name = 'tasks.json') or (Name = 'state.json')
  else if Folder = 'launch\settings' then Result := (Name = 'application.json') or (Name = 'monitoring.json')
  else if Folder = 'launch\runtime' then Result := (Name = 'active.json') or (Name = 'handoff.json')
  else if Folder = 'launch\monitor' then Result := (Name = 'config.json') or (Name = 'active.json')
  else if Folder = 'launch\logs' then Result := (Name = 'runtime.log') or (Name = 'runtime.previous.log') or
    (Name = 'crash.log') or (Name = 'startup-error.log')
  else if Folder = 'steamlaunch\4732690' then
    Result := (Name = 'launch.ps1') or (Name = 'config.json') or (Name = 'original.json') or
      (Name = 'attach-request.json') or (Name = 'bridge-error.json')
  else if ExtractFileExt(Name) = '.json' then begin
    if Folder = 'launch\history' then Result := LooksLikeDate(ChangeFileExt(Name, ''), False)
    else if (Folder = 'launch\history\launch') or (Folder = 'launch\history\monitor') then
      Result := LooksLikeDate(ChangeFileExt(Name, ''), True)
    else if (ExtractFileDir(Folder) = 'launch\monitor\history') and (Length(Name) = 37) then begin
      for I := 1 to 32 do
        if Pos(Copy(Name, I, 1), '0123456789abcdef') = 0 then Exit;
      Result := True;
    end;
  end;
end;

procedure RemoveData(Root, Relative: String);
var
  Entry: TFindRec;
  Child, Directory: String;
begin
  Directory := Root + Relative;
  if (GetFileAttributes(Directory) and $400) <> 0 then Exit;
  if FindFirst(AddBackslash(Directory) + '*', Entry) then
    try
      repeat
        if (Entry.Name = '.') or (Entry.Name = '..') or ((Entry.Attributes and $400) <> 0) then Continue;
        Child := Relative + Entry.Name;
        if (Entry.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then begin
          if OwnedFolder(Child) then RemoveData(Root, Child + '\');
        end else if OwnedData(Child) then DeleteFile(Root + Child);
      until not FindNext(Entry);
    finally
      FindClose(Entry);
    end;
  RemoveDir(RemoveBackslashUnlessRoot(Directory));
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDirectory, Error: String;
begin
  if CurUninstallStep = usUninstall then begin
    if InteractiveRemoval then UninstallProgressForm.StatusLabel.Caption := '正在等待星间驿站退出…';
    Error := PrepareApplication(True);
    if InteractiveRemoval then UninstallProgressForm.StatusLabel.Caption := '正在移除程序文件…';
    if Error <> '' then RaiseException(Error);
  end;
  if (CurUninstallStep = usDone) and InteractiveRemoval then
    MsgBox('星间驿站已卸载。', mbInformation, MB_OK);
  if (CurUninstallStep <> usPostUninstall) or not SameDesktopUser then Exit;
  RemoveLoginEntries;
  if not DeleteUserData then Exit;
  DataDirectory := ExpandConstant('{localappdata}\AstralStation');
  if not DirExists(DataDirectory) then Exit;
  if ContainsLink(DataDirectory) then begin
    MsgBox('数据目录含有符号链接，已保留数据，请手动处理。', mbInformation, MB_OK);
    Exit;
  end;
  RemoveData(AddBackslash(DataDirectory), '');
  if DirExists(DataDirectory) then
    MsgBox('已保留无法确认归属或正在使用的文件。', mbInformation, MB_OK);
end;
