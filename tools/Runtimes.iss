{ Microsoft redistributables. Pin the exact binaries whose Authenticode signatures
  were verified at release time. Never execute an unverified "latest" download. }
const
  VCURL = 'https://download.visualstudio.microsoft.com/download/pr/c5d455ba-0384-409f-a5c4-c8faba4b0205/7ACA0477C32519E54D888102ECF02495C8C05F83D61858A73BF75958DDC29835/VC_redist.x64.exe';
  VCHash = '7aca0477c32519e54d888102ecf02495c8c05f83d61858a73bf75958ddc29835';
  VCFile = 'VC_redist.x64.exe';
  VCName = 'Microsoft Visual C++ 运行库 (x64)';
  VCKey = 'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64';
  DesktopURL = 'https://download.microsoft.com/download/91e2a7be-db21-4df0-be3e-56aa8b96af02/5fe82fec-2fb4-4a85-871a-859550d33f4c/windowsdesktop-runtime-10.0.16-win-x64.exe';
  DesktopHash = 'cb64d47d25e65b95d9a33acacabc8742bf432db2cc687e0642765566fc3a3fd3';
  DesktopFile = 'windowsdesktop-runtime-x64.exe';
  AppRuntimeURL = 'https://download.microsoft.com/download/5ac018bb-e41f-46bc-a070-1d2b1672caf6/WindowsAppRuntimeInstall-x64.exe';
  AppRuntimeHash = '868f590fb7c3d714f00de4131b2c2b7108147fe3f52e4c6cb00a343918305f4f';
  AppRuntimeFile = 'WindowsAppRuntimeInstall-x64.exe';
  DesktopName = '.NET 10 桌面运行时 (x64)';
  AppRuntimeName = 'Windows App Runtime 2 (x64)';
  Cancelled = '已取消下载。';

var
  Downloads: TDownloadWizardPage;
  Progress: TOutputProgressWizardPage;
  LastPercent: Integer;
  WizardInstall: Boolean;
  LastDownload: string;
  LastReceived: Int64;

function MoveFileEx(Existing, Destination: string; Flags: Cardinal): Boolean;
  external 'MoveFileExW@kernel32.dll stdcall';

{ The WPF parent owns this private directory. Replace the state atomically
  so polling never sees a partial message. Plain silent installs use no IPC. }
procedure ReportState(const State: string);
var
  Path: string;
  Attempt: Integer;
begin
  if not WizardInstall and (GetEnv('FLUENTSNAP_WIZARD') <> 'probe') then Exit;
  Path := ExpandConstant('{src}\wizard.state');
  if SaveStringToFile(Path + '.tmp', UTF8Encode(State), False) then
    for Attempt := 1 to 3 do begin
      if MoveFileEx(Path + '.tmp', Path, 1) then Exit;
      Sleep(10);
    end;
  Log('Cannot publish setup progress.');
end;

procedure ReportFailure(Message: string);
begin
  if Message = Cancelled then
    ReportState('cancel')
  else begin
    StringChangeEx(Message, #13#10, ' ', True);
    StringChangeEx(Message, #13, ' ', True);
    StringChangeEx(Message, #10, ' ', True);
    StringChangeEx(Message, '|', ' ', True);
    ReportState('error|' + Message);
  end;
end;

function CancelRequested: Boolean;
begin
  Result := WizardInstall and FileExists(ExpandConstant('{src}\wizard.cancel'));
end;

function DownloadProgress(const Url, BaseName: string; const Received, Total: Int64): Boolean;
begin
  Result := not CancelRequested;
  { Bound IPC writes during large downloads. Still allow cancellation at every callback. }
  if Result and WizardInstall and ((BaseName <> LastDownload) or
      (Received - LastReceived >= 262144) or (Received = Total)) then begin
    LastDownload := BaseName;
    LastReceived := Received;
    ReportState('download|' + BaseName + '|' + IntToStr(Received) + '|' + IntToStr(Total));
  end;
end;

procedure CurInstallProgressChanged(CurProgress, MaxProgress: Integer);
var
  Percent: Integer;
begin
  if not WizardInstall or (MaxProgress <= 0) then Exit;
  Percent := (Int64(CurProgress) * 100) div MaxProgress;
  if Percent = LastPercent then Exit;
  LastPercent := Percent;
  ReportState('copy|' + IntToStr(Percent));
end;

procedure InitializeWizard;
begin
  WizardInstall := GetEnv('FLUENTSNAP_WIZARD') = 'install';
  LastPercent := -1;
  Downloads := CreateDownloadPage('正在下载缺少的运行时', '从 Microsoft 下载，校验通过后自动安装。', @DownloadProgress);
  Downloads.ShowBaseNameInsteadOfUrl := True;
  Progress := CreateOutputProgressPage('正在准备 FluentSnap', '首次安装可能需要几分钟。');
end;

function HasVCRuntime: Boolean;
var
  Installed: Cardinal;
begin
  Result := ((RegQueryDWordValue(HKLM64, VCKey, 'Installed', Installed) and (Installed = 1)) or
             (RegQueryDWordValue(HKLM32, VCKey, 'Installed', Installed) and (Installed = 1))) and
            FileExists(ExpandConstant('{sys}\vcruntime140.dll')) and
            FileExists(ExpandConstant('{sys}\vcruntime140_1.dll')) and
            FileExists(ExpandConstant('{sys}\msvcp140_atomic_wait.dll')) and
            FileExists(ExpandConstant('{sys}\msvcp140.dll'));
end;

{ The registry can contain patches that have been removed. Check the actual runtime files. }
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
  { The shared host may come from a newer .NET installation. }
  Desktop := LatestPatch(Root, 'Microsoft.WindowsDesktop.App', 'System.Windows.Forms.dll');
  Result := FileExists(AddBackslash(Root) + 'dotnet.exe') and (Desktop >= 0) and
    (LatestPatch(Root, 'Microsoft.NETCore.App', 'coreclr.dll') >= Desktop);
end;

{ Only a healthy, registered x64 framework with this package family is usable.
  Distinguish a failed query from a missing package. }
function AppRuntimeStatus: Integer;
var
  Command: string;
begin
  Command := '-NoLogo -NoProfile -NonInteractive -Command "try { ' +
    '$env:PSModulePath = $PSHOME + ''\Modules''; ' +
    '$runtime = Get-AppxPackage -Name Microsoft.WindowsAppRuntime.2 -PackageTypeFilter Framework -ErrorAction Stop | ' +
    'Where-Object { $_.PackageFamilyName -eq ''Microsoft.WindowsAppRuntime.2_8wekyb3d8bbwe'' -and ' +
    '$_.Architecture -eq ''X64'' -and $_.Status -eq ''Ok'' -and [version]$_.Version -ge [version]''2.7.0.0'' }; ' +
    'if ($runtime) { exit 0 }; exit 10 } catch { exit 11 }"';
  if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), Command,
              '', SW_HIDE, ewWaitUntilTerminated, Result) then Result := 11;
end;

{ The same probe drives the preview and the final pre-installation check. }
function MissingRuntimes(var Missing: Integer): string;
var
  Status: Integer;
begin
  Result := '';
  Missing := 0;
  if not HasVCRuntime then Missing := Missing or 1;
  if not HasDesktopRuntime then Missing := Missing or 2;
  Status := AppRuntimeStatus;
  Log(Format('Runtime check: VC missing=%d, .NET missing=%d, Windows App Runtime status=%d', [
      Missing and 1, (Missing and 2) div 2, Status]));
  if Status = 10 then Missing := Missing or 4
  else if Status <> 0 then
    Result := '无法检查 Windows App Runtime。请确认 Windows PowerShell 和 AppX 服务可用后重试。';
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

function CheckRuntimes(const Folder: string; var Bundled: Boolean; var Missing: Integer): string;
begin
  Missing := 0;
  Bundled := FileExists(Folder + 'coreclr.dll') or FileExists(Folder + 'hostfxr.dll') or
             FileExists(Folder + 'hostpolicy.dll') or FileExists(Folder + 'Microsoft.WindowsAppRuntime.dll') or
             FileExists(Folder + 'Microsoft.UI.Xaml.dll');
  if Bundled then Result := CheckBundled(Folder)
  else Result := MissingRuntimes(Missing);
end;

{ InitializeSetup returns False after this read-only check, before AppMutex
  and before Inno creates or changes the installation directory. }
procedure ProbeRuntimes;
var
  Folder, Failure: string;
  Bundled: Boolean;
  Missing: Integer;
begin
  try
    Folder := ExpandConstant('{param:DIR|}');
    if Folder = '' then Failure := '请指定安装目录。'
    else Failure := CheckRuntimes(AddBackslash(Folder), Bundled, Missing);
    if Failure = '' then ReportState('ready|' + IntToStr(Missing))
    else ReportFailure(Failure);
  except
    ReportFailure('无法检查运行组件。' + GetExceptionMessage);
  end;
end;

function InstallRuntime(const Title, FileName, Hash, Args: string; var NeedsRestart: Boolean): string;
var
  Path: string;
  Code: Integer;
begin
  Result := '';
  Path := ExpandConstant('{tmp}\') + FileName;
  ReportState('runtime|' + Title);
  Progress.SetText('正在安装 ' + Title, '请在 Windows 提示时允许 Microsoft 安装所需组件。');
  Progress.SetProgress(0, 0);
  Progress.Show;
  try
    { Recheck immediately before launching, including when a retry reuses a download. }
    if CompareText(GetSHA256OfFile(Path), Hash) <> 0 then begin
      Result := Title + ' 文件校验失败，已停止安装。';
      Exit;
    end;
    if CancelRequested then begin
      Result := Cancelled;
      Exit;
    end;
    if not Exec(Path, Args, ExpandConstant('{tmp}'), SW_HIDE, ewWaitUntilTerminated, Code) then
      Result := '无法启动 ' + Title + '。' + SysErrorMessage(Code)
    else begin
      Log(Title + ' exit code ' + IntToStr(Code));
      if Code = 3010 then begin
        NeedsRestart := True;
        Result := Title + ' 需要重启 Windows。请保存工作，重启后重新运行安装包。';
      end else if (Code = 1223) or (Code = 1602) then
        Result := '安装已取消。请重试并允许安装 ' + Title + '。'
      else if Code <> 0 then
        Result := Title + ' 安装未成功，返回码 ' + IntToStr(Code) + '。请检查安装权限后重试。';
    end;
  finally
    Progress.Hide;
  end;
end;

function EnsureRuntimes(Missing: Integer; var NeedsRestart: Boolean): string;
var
  NeedVC, NeedDesktop, NeedApp: Boolean;
  Approved: Integer;
begin
  Result := '';
  if Missing = 0 then Exit;
  if WizardInstall then begin
    Approved := StrToIntDef(GetEnv('FLUENTSNAP_APPROVED'), -1);
    if (Approved < 0) or (Approved > 7) or ((Missing and Approved) <> Missing) then begin
      Result := '所需运行库已变化，请返回并重新检查。';
      Exit;
    end;
  end;
  if CancelRequested then begin
    Result := Cancelled;
    Exit;
  end;
  NeedVC := (Missing and 1) <> 0;
  NeedDesktop := (Missing and 2) <> 0;
  NeedApp := (Missing and 4) <> 0;

  { Finish verifying every requested download before changing the machine. }
  Downloads.Clear;
  if NeedVC then Downloads.Add(VCURL, VCFile, VCHash);
  if NeedDesktop then Downloads.Add(DesktopURL, DesktopFile, DesktopHash);
  if NeedApp then Downloads.Add(AppRuntimeURL, AppRuntimeFile, AppRuntimeHash);
  Downloads.Show;
  try
    try
      Downloads.Download;
    except
      if Downloads.AbortedByUser or CancelRequested then
        Result := Cancelled
      else
        Result := '无法下载或校验 ' + Downloads.LastBaseNameOrUrl + '。请检查网络后重试。' + #13#10 +
                  GetExceptionMessage;
      Exit;
    end;
  finally
    Downloads.Hide;
  end;
  if CancelRequested then begin
    Result := Cancelled;
    Exit;
  end;

  if NeedVC then begin
    Result := InstallRuntime(VCName, VCFile, VCHash, '/install /quiet /norestart', NeedsRestart);
    if Result <> '' then Exit;
    if not HasVCRuntime then begin
      Result := '安装后仍未检测到 ' + VCName + '。请重启 Windows 后重试。';
      Exit;
    end;
  end;
  if NeedDesktop then begin
    Result := InstallRuntime(DesktopName, DesktopFile, DesktopHash, '/install /quiet /norestart', NeedsRestart);
    if Result <> '' then Exit;
    if not HasDesktopRuntime then begin
      Result := '安装后仍未检测到 ' + DesktopName + '。请重启 Windows 后重试。';
      Exit;
    end;
  end;
  if NeedApp then begin
    Result := InstallRuntime(AppRuntimeName, AppRuntimeFile, AppRuntimeHash, '--quiet', NeedsRestart);
    if Result <> '' then Exit;
    if AppRuntimeStatus <> 0 then
      Result := '当前用户仍无法使用 ' + AppRuntimeName + '。请检查系统应用安装权限后重试。';
  end;
end;
