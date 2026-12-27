#Requires -Version 7.0
# Compile the small WPF frontend against Windows' own .NET Framework. Both the
# application runtime and the Inno installer itself are unavailable at startup.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Engine,
    [Parameter(Mandatory)][string] $Output,
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string] $Version,
    [Parameter(Mandatory)][ValidateRange(1, [long]::MaxValue)][long] $InstalledBytes,
    [switch] $TestWizard
)
$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
$src = (Resolve-Path "$PSScriptRoot/../installer").Path
$icon = (Resolve-Path "$PSScriptRoot/../src/FluentSnap/Assets/FluentSnap.ico").Path
$metadata = Join-Path ([IO.Path]::GetDirectoryName($Engine)) 'SetupVersion.cs'
if (Test-Path -LiteralPath $metadata) { throw "临时文件已存在 $metadata" }
try {
    [IO.File]::WriteAllText($metadata, @"
using System.Reflection;
[assembly: AssemblyVersion("$Version.0")]
[assembly: AssemblyFileVersion("$Version.0")]
[assembly: AssemblyInformationalVersion("$Version")]
internal static class Product {
    internal const string Version = "$Version";
    internal const long InstalledBytes = $InstalledBytes;
}
"@)
    $flags = @('/nologo','/platform:x64','/optimize+','/codepage:65001','/warnaserror+',"/out:$Output",
        "/lib:$framework\WPF",'/reference:WindowsBase.dll,PresentationFramework.dll,PresentationCore.dll,System.Xaml.dll',
        "/win32icon:$icon","/win32manifest:$src\Wizard.manifest","/resource:$src\Wizard.xaml,Wizard.xaml",
        "/resource:$src\Artwork.xaml,Artwork.xaml","/resource:$Engine,Setup.exe")
    if ($TestWizard) {
        $flags += '/target:exe','/main:WizardTests',"$src\..\tests\Installer\WizardTests.cs"
    } else { $flags += '/target:winexe' }
    & "$framework\csc.exe" @flags $metadata "$src\Wizard.cs" "$src\FolderPicker.cs" "$src\SetupEngine.cs"
    if ($LASTEXITCODE -ne 0) { throw "安装向导编译失败，退出码 $LASTEXITCODE。" }
}
finally { [IO.File]::Delete($metadata) }
