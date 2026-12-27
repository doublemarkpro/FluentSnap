; Build through Publish.ps1 so the runtime and signed update payload match.
#define AppName "FluentSnap"
#define AppExe "FluentSnap.exe"
#define Site "https://github.com/doublemarkpro/FluentSnap"

[Setup]
AppId=FluentSnap
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=doublemarkpro
AppPublisherURL={#Site}
AppSupportURL={#Site}/issues
AppUpdatesURL={#Site}/releases/latest
VersionInfoVersion={#AppVersion}.0
VersionInfoProductVersion={#AppVersion}
VersionInfoCompany=doublemarkpro
#ifdef LiteSetup
VersionInfoDescription=FluentSnap 轻量安装程序
OutputBaseFilename=FluentSnap-Setup-x64
#else
VersionInfoDescription=FluentSnap 离线安装程序
OutputBaseFilename=FluentSnap-Setup-Offline-x64
#endif
DefaultDirName={localappdata}\Programs\FluentSnap
DefaultGroupName=FluentSnap
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName=FluentSnap
SetupIconFile={#SourceDir}\Assets\FluentSnap.ico
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
AppMutex=Local\FluentSnap.4ADFF253.Running
SetupMutex=Local\FluentSnap.4ADFF253.Setup
CloseApplications=no
RestartApplications=no
UsePreviousTasks=no
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
ChangesAssociations=no

[Languages]
Name: "zhCN"; MessagesFile: "{#ChineseMessages}"

[Messages]
SetupAppRunningError=%1 正在运行。%n%n请先保存需要保留的截图和贴图，然后右键单击托盘图标，选择「退出 FluentSnap」。退出后点击「确定」继续安装。
UninstallAppRunningError=%1 正在运行。%n%n请先保存需要保留的截图和贴图，然后右键单击托盘图标，选择「退出 FluentSnap」。退出后点击「确定」继续卸载。

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; Flags: unchecked
Name: "startup"; Description: "开机自启动（登录后静默收至托盘）"; Flags: unchecked; Check: not AlreadyStartsHere

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\FluentSnap"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"
Name: "{userdesktop}\FluentSnap"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "FluentSnap"; ValueData: """{app}\{#AppExe}"" --startup"; Tasks: startup

[Run]
Filename: "{app}\{#AppExe}"; Description: "启动 FluentSnap"; Flags: nowait postinstall skipifsilent

[Code]
const
  StartupKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
#ifdef LiteSetup
  OfflineURL = '{#Site}/releases/download/v{#AppVersion}/FluentSnap-Setup-Offline-x64.exe';
#endif

function OpenEvent(Access: Cardinal; Inherit: Boolean; Name: string): THandle;
  external 'OpenEventW@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): Boolean;
  external 'CloseHandle@kernel32.dll stdcall';

function AlreadyStartsHere: Boolean;
var
  Command: string;
begin
  Result := RegQueryStringValue(HKCU, StartupKey, 'FluentSnap', Command) and
    (CompareText(Command, ExpandConstant('"{app}\{#AppExe}" --startup')) = 0);
end;

#ifdef LiteSetup
{ The sharedfx registry can retain removed patches. Inspect the x64 host's actual files. }
function LatestPatch(const Root, Framework, Payload: string): Integer;
var
  Search: TFindRec;
  Base: string;
  Patch: Integer;
begin
  Result := -1;
  Base := AddBackslash(Root) + 'shared\' + Framework + '\';
  if FindFirst(Base + '10.0.*', Search) then
  try
    repeat
      Patch := StrToIntDef(Copy(Search.Name, 6, 10), -1);
      if (Patch > Result) and (Search.Name = '10.0.' + IntToStr(Patch)) and
         FileExists(Base + Search.Name + '\' + Payload) then
        Result := Patch;
    until not FindNext(Search);
  finally
    FindClose(Search);
  end;
end;

function HasDesktopRuntime: Boolean;
var
  Root: string;
  Desktop: Integer;
begin
  if not RegQueryStringValue(HKLM32, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64', 'InstallLocation', Root) or
     (Root = '') then begin
    Root := ExpandConstant('{commonpf64}\dotnet');
    if IsArm64 then Root := Root + '\x64';
  end;
  Desktop := LatestPatch(Root, 'Microsoft.WindowsDesktop.App', 'System.Windows.Forms.dll');
  Result := FileExists(AddBackslash(Root) + 'dotnet.exe') and (Desktop >= 0) and
    (LatestPatch(Root, 'Microsoft.NETCore.App', 'coreclr.dll') >= Desktop);
end;

function LiteProblem: string;
var
  Folder, Command: string;
  Code: Integer;
begin
  Result := '';
  Folder := AddBackslash(ExpandConstant('{app}'));
  if FileExists(Folder + 'coreclr.dll') or FileExists(Folder + 'hostfxr.dll') or
     FileExists(Folder + 'hostpolicy.dll') or FileExists(Folder + 'Microsoft.WindowsAppRuntime.dll') or
     FileExists(Folder + 'Microsoft.UI.Xaml.dll') then begin
    Result := '安装目录已有自带运行时的版本。请用离线安装包原地升级，避免混用两种版本。';
    Exit;
  end;
  if not HasDesktopRuntime then begin
    Result := '未检测到完整的 .NET 10 桌面运行时（x64）。';
    Exit;
  end;
  { Query the current user's registered framework. The CBS and x86 variants cannot serve this app. }
  Command := '-NoLogo -NoProfile -NonInteractive -Command "try { ' +
    '$env:PSModulePath = $PSHOME + ''\Modules''; ' +
    '$runtime = Get-AppxPackage -Name Microsoft.WindowsAppRuntime.2 -PackageTypeFilter Framework -ErrorAction Stop | ' +
    'Where-Object { $_.PackageFamilyName -eq ''Microsoft.WindowsAppRuntime.2_8wekyb3d8bbwe'' -and ' +
    '$_.Architecture -eq ''X64'' -and $_.Status -eq ''Ok'' -and [version]$_.Version -ge [version]''2.7.0.0'' }; ' +
    'if ($runtime) { exit 0 }; exit 10 } catch { exit 11 }"';
  if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), Command, '',
              SW_HIDE, ewWaitUntilTerminated, Code) then
    Result := '无法启动 Windows PowerShell 检测运行时。' + SysErrorMessage(Code)
  else if Code = 10 then
    Result := '当前用户缺少 Windows App Runtime 2.7 或更高的 2.x 版本（x64）。'
  else if Code <> 0 then
    Result := '无法检测 Windows App Runtime，检查程序返回 ' + IntToStr(Code) + '。';
end;

function OfferOffline(const Reason: string): string;
var
  ErrorCode: Integer;
begin
  Result := Reason + #13#10 + '请改用 FluentSnap v{#AppVersion} 离线安装包。';
  Log(Result + ' ' + OfflineURL);
  if WizardSilent then Exit;
  if TaskDialogMsgBox('请使用 FluentSnap 离线安装包', Reason + #13#10#13#10 +
     '离线包已包含运行时。下载后请关闭当前安装程序，再运行离线安装包。',
     mbInformation, MB_YESNO, ['在浏览器中下载离线包', '返回'], IDNO) = IDYES then begin
    if ShellExecAsOriginalUser('open', OfflineURL, '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode) then
      Result := '已请求浏览器下载离线包。请关闭当前安装程序，再运行 FluentSnap-Setup-Offline-x64.exe。'
    else
      Result := '无法打开浏览器，请复制以下地址下载离线包。' + #13#10 + OfflineURL;
  end;
end;
#endif

function PrepareToInstall(var NeedsRestart: Boolean): string;
var
  OldInstance: THandle;
  OldVersion, NewVersion: Int64;
  Exe: string;
begin
  Result := '';
  { Versions through 0.5.0 only had an activation event. Don't wake or terminate them. }
  OldInstance := OpenEvent($100000, False, 'Local\FluentSnap.4ADFF253.Activate');
  if OldInstance <> 0 then begin
    CloseHandle(OldInstance);
    Result := '请先保存截图和贴图，再右键单击托盘中的 FluentSnap 图标，选择「退出 FluentSnap」后继续安装。';
    Exit;
  end;
  Exe := ExpandConstant('{app}\{#AppExe}');
  if GetPackedVersion(Exe, OldVersion) and StrToVersion('{#AppVersion}', NewVersion) and
    (ComparePackedVersion(OldVersion, NewVersion) > 0) then
    Result := '此目录已安装更高版本的 FluentSnap，请使用最新的安装包。'
  else if WizardIsTaskSelected('startup') and (Length(Exe) + Length('"" --startup') > 260) then
    Result := '自启动命令超过 Windows 的长度限制，请使用较短的安装目录。';
#ifdef LiteSetup
  if Result = '' then begin
    Result := LiteProblem;
    if Result <> '' then Result := OfferOffline(Result);
  end;
#endif
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  { Another portable copy may have taken over this preference since installation. }
  if (CurUninstallStep = usPostUninstall) and AlreadyStartsHere then
    RegDeleteValue(HKCU, StartupKey, 'FluentSnap');
end;
