#Requires -Version 7.0
<#
.SYNOPSIS
Run the Inno runtime preparation flow in isolation. No product installation,
system runtime changes, registry writes or external downloads.
.EXAMPLE
pwsh -File tools/Test-Setup.ps1 -IsccPath artifacts/qa/inno-6.7.4/compiler/ISCC.exe
#>
[CmdletBinding()]
param([string] $IsccPath)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not $IsccPath) {
    $IsccPath = Join-Path $PSScriptRoot '../artifacts/qa/inno-6.7.4/compiler/ISCC.exe'
    if (-not [IO.File]::Exists($IsccPath)) {
        $IsccPath = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Inno Setup 6/ISCC.exe'
    }
}
$compiler = (Resolve-Path -LiteralPath $IsccPath).ProviderPath
$csc = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$root = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$name = 'FluentSnap.Setup.QA.' + [guid]::NewGuid().ToString('N')
$work = Join-Path $root $name
$listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
$payloads = @{}
$commands = [ordered]@{
    VC = '/install /quiet /norestart'
    Desktop = '/install /quiet /norestart'
    AppRuntime = '--quiet'
}

function New-TestHarness {
    $stub = Join-Path $work 'Stub.cs'
    [IO.File]::WriteAllText($stub, @'
using System;
using System.IO;
class Stub {
    static int Main(string[] args) {
#if VC
        const string name = "VC";
#elif Desktop
        const string name = "Desktop";
#else
        const string name = "AppRuntime";
#endif
        string folder = Environment.GetEnvironmentVariable("FLUENTSNAP_SETUP_QA");
        File.AppendAllText(Path.Combine(folder, "calls"), name + ":" + String.Join(" ", args) + "\n");
        string state = Path.Combine(folder, name);
        if (File.Exists(state + ".fail")) return 123;
        if (File.Exists(state + ".cancel")) return 1602;
        if (File.Exists(state + ".restart")) return 3010;
        if (!File.Exists(state + ".stale")) File.WriteAllText(state + ".ready", "");
        return 0;
    }
}
'@)

    $pascal = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'Runtimes.iss') -Raw
    foreach ($kind in $commands.Keys) {
        $exe = Join-Path $work "$kind.exe"
        & $csc /nologo /target:exe "/define:$kind" "/out:$exe" $stub
        if ($LASTEXITCODE -ne 0) { throw "Could not build $kind stub" }
        $payloads[$kind] = [IO.File]::ReadAllBytes($exe)
        $url = "http://127.0.0.1:$($listener.LocalEndpoint.Port)/$kind.exe"
        $hash = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash
        foreach ($item in @{ URL = $url; Hash = $hash }.GetEnumerator()) {
            $key = $kind + $item.Key
            $pattern = "(?m)^\s*$key\s*=\s*'[^']*';"
            if ([regex]::Matches($pascal, $pattern).Count -ne 1) { throw "Unrecognized constant $key" }
            $pascal = $pascal -replace $pattern, "  $key = '$($item.Value)';"
        }
    }

    $probes = @{
        HasVCRuntime = "  Result := FileExists(GetEnv('FLUENTSNAP_SETUP_QA') + '\VC.ready');"
        HasDesktopRuntime = "  Result := FileExists(GetEnv('FLUENTSNAP_SETUP_QA') + '\Desktop.ready');"
        AppRuntimeStatus = @'
  if FileExists(GetEnv('FLUENTSNAP_SETUP_QA') + '\AppRuntime.error') then Result := 11
  else if FileExists(GetEnv('FLUENTSNAP_SETUP_QA') + '\AppRuntime.ready') then Result := 0
  else Result := 10;
'@
    }
    foreach ($probe in $probes.Keys) {
        $pattern = "(?ms)^(function $probe\s*:\s*\w+;).*?^end;"
        if ([regex]::Matches($pascal, $pattern).Count -ne 1) { throw "Unrecognized probe $probe" }
        $pascal = $pascal -replace $pattern, ('$1' + [Environment]::NewLine + 'begin' +
            [Environment]::NewLine + $probes[$probe] + [Environment]::NewLine + 'end;')
    }
    # A changed production script must fail closed instead of fetching an unmocked dependency.
    if ($pascal -match 'https?://(?!127\.0\.0\.1:)|Get-AppxPackage|RegQuery|ShellExec|#include' -or
        [regex]::Matches($pascal, 'Downloads\.Add\(').Count -ne $payloads.Count) {
        throw 'Unexpected dependency code. Check that every probe and URL is isolated.'
    }
    $utf8 = [Text.UTF8Encoding]::new($true)
    [IO.File]::WriteAllText((Join-Path $work 'Runtimes.iss'), $pascal, $utf8)
    $scriptFile = Join-Path $work 'Harness.iss'
    [IO.File]::WriteAllText($scriptFile, @'
[Setup]
AppName=FluentSnap Runtime QA
AppVersion=1
OutputDir=.
OutputBaseFilename=Harness
CreateAppDir=no
Uninstallable=no
CreateUninstallRegKey=no
PrivilegesRequired=lowest
CloseApplications=no
RestartApplications=no
DisableWelcomePage=yes
DisableReadyPage=yes
DisableFinishedPage=yes

[Code]
#include "Runtimes.iss"

function InitializeSetup: Boolean;
begin
  Result := WizardSilent and (GetEnv('FLUENTSNAP_SETUP_QA') <> '');
end;

function PrepareToInstall(var NeedsRestart: Boolean): string;
begin
  Result := EnsureRuntimes(NeedsRestart);
  if Result <> '' then Log('QA failure: ' + Result);
end;

procedure CurStepChanged(Step: TSetupStep);
begin
  if Step = ssPostInstall then SaveStringToFile(GetEnv('FLUENTSNAP_SETUP_QA') + '\complete', 'ok', False);
end;
'@, $utf8)
    & $compiler /Q $scriptFile
    if ($LASTEXITCODE -ne 0) { throw 'Could not compile the Inno Setup test harness' }
}

# A private loopback socket needs no HTTP.sys registration or administrator rights.
function Send-TestResponse([string] $Corrupt) {
    $client = $listener.AcceptTcpClient()
    try {
        $client.ReceiveTimeout = $client.SendTimeout = 5000
        $stream = $client.GetStream()
        $reader = [IO.StreamReader]::new($stream, [Text.Encoding]::ASCII)
        $line = $reader.ReadLine()
        if ($line -notmatch '^(GET|HEAD) /(\w+)\.exe HTTP/1\.[01]$' -or !$payloads.ContainsKey($Matches[2])) {
            throw "Unexpected request $line"
        }
        $method, $kind = $Matches[1], $Matches[2]
        while ($reader.ReadLine()) { }
        $bytes = $payloads[$kind]
        if ($kind -eq $Corrupt) {
            $bytes = $bytes.Clone()
            $bytes[-1] = $bytes[-1] -bxor 1
        }
        $header = @('HTTP/1.1 200 OK', 'Content-Type: application/octet-stream',
            "Content-Length: $($bytes.Length)", 'Connection: close', '', '') -join [Environment]::NewLine
        $headerBytes = [Text.Encoding]::ASCII.GetBytes($header)
        $stream.Write($headerBytes, 0, $headerBytes.Length)
        if ($method -eq 'GET') {
            $stream.Write($bytes, 0, $bytes.Length)
            $kind
        }
    }
    finally { $client.Dispose() }
}

function Test-RuntimeCase([string] $Case, [string[]] $State, [string[]] $Requests, [string[]] $Calls,
                          [string] $Failure = '', [string] $Corrupt = '') {
    $dir = Join-Path $work $Case
    [void][IO.Directory]::CreateDirectory($dir)
    foreach ($marker in $State) { [IO.File]::WriteAllText((Join-Path $dir $marker), '') }
    $log = Join-Path $dir 'inno.log'
    $start = [Diagnostics.ProcessStartInfo]::new((Join-Path $work 'Harness.exe'))
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.WindowStyle = 'Hidden'
    $start.WorkingDirectory = $dir
    $start.Environment['FLUENTSNAP_SETUP_QA'] = $dir
    foreach ($arg in '/SP-', '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=$log") {
        $start.ArgumentList.Add($arg)
    }
    $downloads = @()
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $process = [Diagnostics.Process]::Start($start)
    try {
        while (!$process.WaitForExit(20)) {
            if ($clock.Elapsed.TotalSeconds -gt 45) { throw "$Case timed out" }
            if ($listener.Pending()) { $downloads += @(Send-TestResponse $Corrupt) }
        }
        $exitCode = $process.ExitCode
    }
    finally {
        if (!$process.HasExited) { $process.Kill($true); $process.WaitForExit() }
        $process.Dispose()
    }
    $finished = [IO.File]::Exists((Join-Path $dir 'complete'))
    $callsLog = Join-Path $dir 'calls'
    $actual = if ([IO.File]::Exists($callsLog)) { [IO.File]::ReadAllLines($callsLog) }
    $expected = foreach ($kind in $Calls) { $kind + ':' + $commands[$kind] }
    $trace = Get-Content -LiteralPath $log -Raw
    if (($exitCode -eq 0) -ne (!$Failure) -or $finished -ne (!$Failure) -or
        ($Failure -and $trace -notmatch "QA failure: .*$Failure") -or
        ($downloads -join ',') -cne ($Requests -join ',') -or ($actual -join ',') -cne ($expected -join ',')) {
        throw "$Case failed (exit $exitCode, complete $finished, downloads $downloads, calls $actual). $trace"
    }
    Write-Output "PASS $Case"
}

try {
    [void][IO.Directory]::CreateDirectory($work)
    $listener.Start()
    New-TestHarness
    $kinds = @($commands.Keys)
    for ($mask = 0; $mask -lt (1 -shl $kinds.Count); $mask++) {
        $ready = @()
        $missing = @()
        for ($i = 0; $i -lt $kinds.Count; $i++) {
            if ($mask -band (1 -shl $i)) { $missing += $kinds[$i] }
            else { $ready += ($kinds[$i] + '.ready') }
        }
        $case = if ($mask) { 'Missing-' + ($missing -join '-') } else { 'Present' }
        Test-RuntimeCase $case $ready $missing $missing
    }
    for ($i = 0; $i -lt $kinds.Count; $i++) {
        $kind = $kinds[$i]
        $prefix = $kinds[0..$i]
        # A corrupt final download must also prevent execution of every earlier valid file.
        Test-RuntimeCase "$kind-Hash" @() $prefix @() '校验' $kind
        Test-RuntimeCase "$kind-Exit" "$kind.fail" $kinds $prefix '123'
        Test-RuntimeCase "$kind-Recheck" "$kind.stale" $kinds $prefix '仍'
    }
    Test-RuntimeCase DetectionError 'AppRuntime.error' @() @() '无法检查'
    Test-RuntimeCase AdminCancelled 'VC.cancel' $kinds 'VC' '取消'
    Test-RuntimeCase RestartNeeded 'Desktop.restart' $kinds @('VC', 'Desktop') '重启'
}
finally {
    $listener.Stop()
    if ([IO.Directory]::Exists($work)) {
        $resolved = (Resolve-Path -LiteralPath $work).ProviderPath
        if ($resolved -ne [IO.Path]::Combine($root, $name) -or
            ([IO.File]::GetAttributes($resolved) -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Unexpected temporary directory $resolved"
        }
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
