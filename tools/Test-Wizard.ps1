#Requires -Version 7.0
# Exercise the real WPF controls and render high DPI previews without opening windows.
[CmdletBinding()]
param(
    [string] $OutputDirectory = "$PSScriptRoot/../artifacts/qa/wizard-previews",
    [string] $Payload
)
$ErrorActionPreference = 'Stop'
$work = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
if ($Payload) {
    $source = Get-Item -LiteralPath (Join-Path $Payload 'FluentSnap.exe')
    $version = $source.VersionInfo.ProductVersion.Split('+')[0]
    $bytes = (Get-ChildItem -LiteralPath $Payload -File -Recurse | Measure-Object Length -Sum).Sum
}
else {
    # Allow a clean source checkout to run UI tests without a signing key or release files.
    $project = [xml](Get-Content -Raw -LiteralPath "$PSScriptRoot/../src/FluentSnap/FluentSnap.csproj")
    $version = $project.Project.PropertyGroup.Version
    $bytes = 36.5MB
}
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$fake = Join-Path $work 'ProbeStub.exe'
$test = Join-Path $work 'WizardTests.exe'
$stub = Join-Path $work 'ProbeStub.cs'
[IO.File]::WriteAllText($stub, @'
using System;
using System.IO;
class ProbeStub {
    static int Main(string[] args) {
        if (Environment.GetEnvironmentVariable("FLUENTSNAP_WIZARD") != "probe" ||
            !Array.Exists(args, a => a.StartsWith("/DIR=") && a.EndsWith("安装 测试"))) return 2;
        File.WriteAllText("wizard.state", "ready|7");
        return 1;
    }
}
'@)
& $compiler /nologo /codepage:65001 "/out:$fake" $stub
if ($LASTEXITCODE) { throw 'Cannot build probe stub' }
& "$PSScriptRoot/Build-Wizard.ps1" -Engine $fake -Output $test -Version $version -InstalledBytes $bytes -TestWizard
& $test $work
if ($LASTEXITCODE) { throw 'Wizard tests failed' }
Write-Host "Previews saved in $work"
