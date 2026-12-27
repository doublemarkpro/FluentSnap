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
VersionInfoDescription=FluentSnap 安装程序
OutputBaseFilename=FluentSnap-Setup-x64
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
ReadyLabel1=即将安装 [name]。安装程序将从 Microsoft 下载并安装缺少的运行时，已有组件将直接复用。Windows 可能会请求管理员授权。
SetupAppRunningError=%1 正在运行。%n%n请先保存需要保留的截图和贴图，然后右键单击托盘图标，选择「退出 FluentSnap」。退出后点击「确定」继续安装。
UninstallAppRunningError=%1 正在运行。%n%n请先保存需要保留的截图和贴图，然后右键单击托盘图标，选择「退出 FluentSnap」。退出后点击「确定」继续卸载。

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; Flags: unchecked
Name: "startup"; Description: "开机自启动（登录后静默收至托盘）"; Flags: unchecked; Check: not AlreadyStartsHere

[Files]
Source: "{#Catalog}"; Flags: dontcopy
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "\FluentSnap.*"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#SourceDir}\FluentSnap.*"; DestDir: "{app}"; Flags: ignoreversion; Check: not UseBundled
Source: "{#BundledDir}\FluentSnap.*"; DestDir: "{app}"; Flags: ignoreversion; Check: UseBundled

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
var
  Bundled: Boolean;
#include "Runtimes.iss"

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

function UseBundled: Boolean;
begin
  Result := Bundled;
end;

{ Only older self-contained installations have these files. Don't mix app hosts
  or re-download runtimes that are already present and match our build. }
function CheckBundled(const Folder: string): string;
var
  List: TArrayOfString;
  Index: Integer;
  Path, FileName: string;
begin
  Result := '本目录的自带运行时与当前版本不匹配。请在原程序中选择「检查更新」，或选择空目录安装。';
  Path := ExpandConstant('{tmp}\bundled-runtime.txt');
  if not FileExists(Path) then ExtractTemporaryFile('bundled-runtime.txt');
  if not LoadStringsFromFile(Path, List) or (GetArrayLength(List) = 0) then Exit;
  for Index := 0 to GetArrayLength(List) - 1 do begin
    FileName := Folder + Copy(List[Index], 66, MaxInt);
    if not FileExists(FileName) or
       (CompareText(GetSHA256OfFile(FileName), Copy(List[Index], 1, 64)) <> 0) then begin
      Log('Cannot reuse bundled file: ' + FileName);
      Exit;
    end;
  end;
  Log('Reusing verified application-local runtime files.');
  Result := '';
end;

function CheckDestination: string;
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
end;

function PrepareToInstall(var NeedsRestart: Boolean): string;
var
  Folder: string;
begin
  Result := CheckDestination;
  if Result <> '' then Exit;
  Folder := AddBackslash(ExpandConstant('{app}'));
  Bundled := FileExists(Folder + 'coreclr.dll') or FileExists(Folder + 'hostfxr.dll') or
             FileExists(Folder + 'hostpolicy.dll') or FileExists(Folder + 'Microsoft.WindowsAppRuntime.dll') or
             FileExists(Folder + 'Microsoft.UI.Xaml.dll');
  try
    if Bundled then Result := CheckBundled(Folder)
    else Result := EnsureRuntimes(NeedsRestart);
  except
    Result := '无法准备运行组件。' + GetExceptionMessage;
  end;
  { A user can reopen the app during a long download. }
  if Result = '' then Result := CheckDestination;
  if Result <> '' then Log(Result);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  { Another portable copy may have taken over this preference since installation. }
  if (CurUninstallStep = usPostUninstall) and AlreadyStartsHere then
    RegDeleteValue(HKCU, StartupKey, 'FluentSnap');
end;
