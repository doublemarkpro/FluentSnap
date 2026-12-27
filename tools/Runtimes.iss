{ Microsoft redistributables. Pin the exact binaries whose Authenticode signatures
  were verified at release time. Never execute an unverified "latest" download. }
const
  VCURL = 'https://download.visualstudio.microsoft.com/download/pr/c5d455ba-0384-409f-a5c4-c8faba4b0205/7ACA0477C32519E54D888102ECF02495C8C05F83D61858A73BF75958DDC29835/VC_redist.x64.exe';
  VCHash = '7aca0477c32519e54d888102ecf02495c8c05f83d61858a73bf75958ddc29835';
  VCFile = 'VC_redist.x64.exe';
  VCName = 'Microsoft Visual C++ 运行库 (x64)';
  DesktopURL = 'https://download.microsoft.com/download/91e2a7be-db21-4df0-be3e-56aa8b96af02/5fe82fec-2fb4-4a85-871a-859550d33f4c/windowsdesktop-runtime-10.0.16-win-x64.exe';
  DesktopHash = 'cb64d47d25e65b95d9a33acacabc8742bf432db2cc687e0642765566fc3a3fd3';
  DesktopFile = 'windowsdesktop-runtime-x64.exe';
  AppRuntimeURL = 'https://download.microsoft.com/download/5ac018bb-e41f-46bc-a070-1d2b1672caf6/WindowsAppRuntimeInstall-x64.exe';
  AppRuntimeHash = '868f590fb7c3d714f00de4131b2c2b7108147fe3f52e4c6cb00a343918305f4f';
  AppRuntimeFile = 'WindowsAppRuntimeInstall-x64.exe';
  DesktopName = '.NET 10 桌面运行时 (x64)';
  AppRuntimeName = 'Windows App Runtime 2 (x64)';

var
  Downloads: TDownloadWizardPage;
  Progress: TOutputProgressWizardPage;

procedure InitializeWizard;
begin
  Downloads := CreateDownloadPage('正在下载缺少的运行时', '从 Microsoft 下载，校验通过后自动安装。', nil);
  Downloads.ShowBaseNameInsteadOfUrl := True;
  Progress := CreateOutputProgressPage('正在准备 FluentSnap', '首次安装可能需要几分钟。');
end;

function HasVCRuntime: Boolean;
const
  Key = 'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64';
var
  Installed: Cardinal;
begin
  Result := ((RegQueryDWordValue(HKLM64, Key, 'Installed', Installed) and (Installed = 1)) or
             (RegQueryDWordValue(HKLM32, Key, 'Installed', Installed) and (Installed = 1))) and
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

function InstallRuntime(const Title, FileName, Hash, Args: string; var NeedsRestart: Boolean): string;
var
  Path: string;
  Code: Integer;
begin
  Result := '';
  Path := ExpandConstant('{tmp}\') + FileName;
  Progress.SetText('正在安装 ' + Title, '请在 Windows 提示时允许 Microsoft 安装所需组件。');
  Progress.SetProgress(0, 0);
  Progress.Show;
  try
    { Recheck immediately before launching, including when a retry reuses a download. }
    if CompareText(GetSHA256OfFile(Path), Hash) <> 0 then begin
      Result := Title + ' 文件校验失败，已停止安装。';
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

function EnsureRuntimes(var NeedsRestart: Boolean): string;
var
  NeedVC, NeedDesktop, NeedApp: Boolean;
  Status: Integer;
begin
  Result := '';
  NeedVC := not HasVCRuntime;
  NeedDesktop := not HasDesktopRuntime;
  Status := AppRuntimeStatus;
  Log(Format('Runtime check: VC missing=%d, .NET missing=%d, Windows App Runtime status=%d', [Ord(NeedVC), Ord(NeedDesktop), Status]));
  if (Status <> 0) and (Status <> 10) then begin
    Result := '无法检查 Windows App Runtime。请确认 Windows PowerShell 和 AppX 服务可用后重试。';
    Exit;
  end;
  NeedApp := Status = 10;
  if not NeedVC and not NeedDesktop and not NeedApp then Exit;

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
      if Downloads.AbortedByUser then
        Result := '已取消下载。'
      else
        Result := '无法下载或校验 ' + Downloads.LastBaseNameOrUrl + '。请检查网络后重试。' + #13#10 +
                  GetExceptionMessage;
      Exit;
    end;
  finally
    Downloads.Hide;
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
