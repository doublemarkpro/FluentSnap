#Requires -Version 7.0
<#
.SYNOPSIS
生成一个安装程序、轻量版和便携版更新包、文件级差分包、签名更新清单和本地 SHA256SUMS.txt。只生成本地文件，不上传。
.EXAMPLE
pwsh -File tools/Publish.ps1 -Version 0.8.0 -OutputDirectory artifacts/release-0.8 -SigningKeyPath $env:FLUENTSNAP_KEY -PreviousDirectory artifacts/release-0.7 -PreviousVersion 0.7.0
.DESCRIPTION
密钥须为仓库外的 ECDSA P-256 PKCS#8 PEM，公钥须与 ReleaseKey.cs 一致。
默认在常用安装目录查找 Inno Setup 6。可用 -IsccPath 指定 ISCC.exe，或用 -SkipSetup 跳过安装包。
上版目录须来自可信的历史发行包。优先用已签名清单，其次用官方完整 ZIP。
只有解压目录时，仅比较当前版本仍需的文件，不推断任何旧文件可以删除。
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string] $Version,
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string] $OutputDirectory,
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string] $SigningKeyPath,
    [string] $PreviousDirectory,
    [string] $PreviousVersion,
    [string] $IsccPath,
    [switch] $SkipSetup
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src/FluentSnap/FluentSnap.csproj'
$keySource = Join-Path $root 'src/FluentSnap/Updates/ReleaseKey.cs'
$guide = Join-Path $PSScriptRoot '快速上手.txt'
$setupScript = Join-Path $PSScriptRoot 'Setup.iss'
$setupName = 'FluentSnap-Setup-x64.exe'
$sha256 = [System.Security.Cryptography.HashAlgorithmName]::SHA256

function Assert-ReleaseVersion([string] $Value) {
    if ($Value -notmatch '^(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})$' -or
        ($Value.Split('.') | Where-Object { [int]$_ -gt 65534 })) {
        throw '请使用三段数字版本号，例如 0.5.0。'
    }
}

function Resolve-InnoCompiler([string] $Path) {
    if ($Path) {
        $compiler = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
        if ([IO.File]::Exists($compiler) -and [IO.Path]::GetFileName($compiler) -eq 'ISCC.exe') {
            return $compiler
        }
        throw "请用 -IsccPath 指定现有的 Inno Setup 6 编译器 ISCC.exe。当前路径为 $Path"
    }
    foreach ($parent in ${env:ProgramFiles(x86)}, $env:ProgramFiles, "$env:LOCALAPPDATA\Programs") {
        if (-not $parent) { continue }
        $compiler = Join-Path $parent 'Inno Setup 6\ISCC.exe'
        if ([IO.File]::Exists($compiler)) { return $compiler }
    }
    throw '找不到 Inno Setup 6。请先安装，或用 -IsccPath 指定 ISCC.exe。仅生成常规发行包时可用 -SkipSetup。'
}

function New-ReleaseSetup([string] $Compiler, [string] $Directory, [string] $Release, [object[]] $Packages) {
    $source = Join-Path $Directory 'FluentSnap-lite-x64'
    $bundled = Join-Path $Directory 'FluentSnap-win-x64'
    # Reuse an existing offline installation only when every runtime-only file
    # matches this release. Setup embeds two builds of FluentSnap.*, not two runtimes.
    $shared = @{}
    $bytes = 0L
    foreach ($file in $Packages[0].files) {
        $shared[$file.name] = $file.sha256
        $bytes += $file.size
    }
    $inventory = foreach ($file in $Packages[1].files) {
        if ($shared.ContainsKey($file.name)) {
            if ($shared[$file.name] -ne $file.sha256 -and $file.name -notmatch '^FluentSnap\.[^/]+$') {
                throw "两种版本共用的文件内容不同 $($file.name)"
            }
            $shared.Remove($file.name)
        } else {
            "$($file.sha256) $($file.name.Replace('/', '\'))"
        }
    }
    if ($shared.Count -or !$inventory -or !(Test-Path -LiteralPath "$bundled/coreclr.dll") -or
        (Test-Path -LiteralPath "$source/coreclr.dll")) { throw '轻量版或便携版的运行时文件异常。' }
    $catalog = Join-Path $root 'artifacts/tool-cache/bundled-runtime.txt'
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($catalog))
    [IO.File]::WriteAllLines($catalog, [string[]]$inventory, [Text.UTF8Encoding]::new($true))
    # The Simplified Chinese translation is shipped separately from the Inno 6 compiler.
    $messages = Join-Path $root 'artifacts/tool-cache/ChineseSimplified-6.7.4.isl'
    if (-not [IO.File]::Exists($messages)) {
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($messages))
        Invoke-WebRequest -Uri 'https://raw.githubusercontent.com/jrsoftware/issrc/is-6_7_4/Files/Languages/Unofficial/ChineseSimplified.isl' -OutFile $messages
    }
    if ((Get-FileHash -LiteralPath $messages -Algorithm SHA256).Hash -ne '7D544B9BB1D142CFA11F2E5D3CC8ABE2E55F8E066C5124E3772675AA236E1278') {
        throw '安装向导语言文件校验失败。'
    }
    $output = Join-Path $Directory $setupName
    $work = [IO.Directory]::CreateDirectory((Join-Path $Directory ('setup-' + [guid]::NewGuid().ToString('N'))))
    $engine = Join-Path $work.FullName $setupName
    try {
        & $Compiler '/Q' "/DAppVersion=$Release" "/DSourceDir=$source" "/DBundledDir=$bundled" "/DCatalog=$catalog" "/DChineseMessages=$messages" "/O$($work.FullName)" $setupScript | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "安装包编译失败，退出码 $LASTEXITCODE。" }
        & "$PSScriptRoot/Build-Wizard.ps1" -Engine $engine -Output $output -Version $Release -InstalledBytes $bytes
    }
    finally {
        [IO.File]::Delete($engine)
        $work.Delete()
    }
    if (-not [IO.File]::Exists($output) -or [IO.FileInfo]::new($output).Length -eq 0) {
        throw "未生成有效的 $setupName。"
    }
    $info = [Diagnostics.FileVersionInfo]::GetVersionInfo($output)
    # Verify the final single-file wizard before writing release checksums.
    $actual = if ($info.ProductVersion) { $info.ProductVersion.Trim() } else { $info.FileVersion.Trim() }
    if ($actual -notin $Release, "$Release.0") {
        throw "安装程序版本应为 $Release，实际为「$actual」。"
    }
}

function Write-ReleaseChecksums([string] $Directory, [object[]] $Packages, [bool] $IncludeSetup) {
    $names = @(
        foreach ($package in $Packages) {
            $package.full.name
            if ($package.delta) { $package.delta.name }
        }
        if ($IncludeSetup) { $setupName }
        'updates.json'
        'updates.sig'
    )
    $lines = foreach ($name in $names | Sort-Object) {
        $entry = Get-ReleaseEntry (Join-Path $Directory $name) $name
        "$($entry.sha256)  $name"
    }
    $path = Join-Path $Directory 'SHA256SUMS.txt'
    [IO.File]::WriteAllText($path, ($lines -join "`n") + "`n", [Text.UTF8Encoding]::new($false))
}

function Get-ReleaseSigner([string] $Path, [string] $PublicSource) {
    # The C# bridge supports PowerShell 7 versions whose binder cannot call ReadOnlySpan APIs.
    if (-not ('FluentSnap.Packaging.PemReader' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Security.Cryptography;

namespace FluentSnap.Packaging
{
    public static class PemReader
    {
        public static ECDsa Read(string pem)
        {
            const string begin = "-----BEGIN PRIVATE KEY-----";
            const string end = "-----END PRIVATE KEY-----";
            pem = pem.Trim();
            if (!pem.StartsWith(begin, StringComparison.Ordinal) || !pem.EndsWith(end, StringComparison.Ordinal))
                throw new CryptographicException("Expected one PKCS#8 PRIVATE KEY PEM.");
            var bytes = Convert.FromBase64String(pem.Substring(begin.Length, pem.Length - begin.Length - end.Length));
            var key = ECDsa.Create();
            try
            {
                key.ImportPkcs8PrivateKey(bytes, out int read);
                if (read != bytes.Length || key.ExportParameters(false).Curve.Oid.Value != "1.2.840.10045.3.1.7")
                    throw new CryptographicException("Expected a P-256 key.");
                return key;
            }
            catch { key.Dispose(); throw; }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
    }
}
'@
    }

    $match = [regex]::Match([IO.File]::ReadAllText($PublicSource),
        '\bconst\s+string\s+SubjectPublicKey\s*=\s*"([A-Za-z0-9+/=]+)"\s*;')
    if (-not $match.Success) { throw 'ReleaseKey.cs 中未找到应用的 SPKI 公钥。' }
    try { $signer = [FluentSnap.Packaging.PemReader]::Read([IO.File]::ReadAllText($Path)) }
    catch { throw '读取签名密钥失败。请检查路径、PKCS#8 PEM 格式与 P-256 曲线。' }
    if ([Convert]::ToBase64String($signer.ExportSubjectPublicKeyInfo()) -cne $match.Groups[1].Value) {
        $signer.Dispose()
        throw '签名密钥与应用内的发布公钥不匹配，已停止。'
    }
    return $signer
}

function Get-ReleaseEntry([string] $FilePath, [string] $Name) {
    $file = Get-Item -LiteralPath $FilePath -Force
    if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "发布内容含链接，请检查 $Name" }
    [ordered]@{
        name = $Name
        size = [long]$file.Length
        sha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $FilePath).Hash
    }
}

function Get-ReleaseInventory([string] $Directory) {
    foreach ($file in Get-ChildItem -LiteralPath $Directory -Force -Recurse -File | Sort-Object FullName) {
        $name = [IO.Path]::GetRelativePath($Directory, $file.FullName).Replace('\', '/')
        Get-ReleaseEntry $file.FullName $name
    }
}

function New-ReleaseArchive([string] $Path, [string] $Directory, [object[]] $Files, [string] $Prefix) {
    $zip = [IO.Compression.ZipFile]::Open($Path, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($entry in $Files) {
            $source = Join-Path $Directory $entry.name
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $zip, $source, ($Prefix + $entry.name), [IO.Compression.CompressionLevel]::Optimal)
        }
    }
    finally { $zip.Dispose() }
    Get-ReleaseEntry $Path ([IO.Path]::GetFileName($Path))
}

function Get-HistoricalFiles([string] $Directory, [string] $Id, [string] $From, [object[]] $Files,
                             [System.Security.Cryptography.ECDsa] $Signer) {
    $manifestPath = Join-Path $Directory 'updates.json'
    $signaturePath = Join-Path $Directory 'updates.sig'
    $archivePath = Join-Path $Directory "$Id.zip"
    $folder = Join-Path $Directory $Id
    if ([IO.File]::Exists($manifestPath) -or [IO.File]::Exists($signaturePath)) {
        $bytes = [IO.File]::ReadAllBytes($manifestPath)
        $sig = [IO.File]::ReadAllBytes($signaturePath)
        if ($sig.Length -ne 64 -or -not $Signer.VerifyData($bytes, $sig, $sha256)) {
            throw '上版更新清单验签失败。'
        }
        $manifest = [Text.Encoding]::UTF8.GetString($bytes) | ConvertFrom-Json
        $package = @($manifest.packages | Where-Object { $_.id -ceq $Id })
        if ($manifest.schema -ne 1 -or $manifest.version -cne $From -or $package.Count -ne 1) {
            throw "上版清单无效，未找到版本 $From 的 $Id。"
        }
        foreach ($item in $package[0].files) {
            [ordered]@{ name = [string]$item.name; size = [long]$item.size; sha256 = [string]$item.sha256 }
        }
    }
    elseif ([IO.File]::Exists($archivePath)) {
        # No extraction and no scan of an installation that could contain screenshots or settings.
        $zip = [IO.Compression.ZipFile]::OpenRead($archivePath)
        try {
            $metadata = $zip.GetEntry("$Id/FluentSnap.deps.json")
            if ($null -eq $metadata) { throw "上版压缩包中缺少 $Id/FluentSnap.deps.json。" }
            $reader = [IO.StreamReader]::new($metadata.Open())
            try { $deps = $reader.ReadToEnd() | ConvertFrom-Json }
            finally { $reader.Dispose() }
            if ($deps.libraries.PSObject.Properties.Name -cnotcontains "FluentSnap/$From") {
                throw "$Id.zip 不是指定的上版 $From。"
            }
            foreach ($item in $zip.Entries) {
                if (-not $item.Name) { continue }
                if (-not $item.FullName.StartsWith("$Id/", [StringComparison]::Ordinal)) {
                    throw "$Id.zip 顶层目录不正确。"
                }
                $stream = $item.Open()
                try { $hash = (Get-FileHash -Algorithm SHA256 -InputStream $stream).Hash }
                finally { $stream.Dispose() }
                [ordered]@{ name = $item.FullName.Substring($Id.Length + 1); size = [long]$item.Length; sha256 = $hash }
            }
        }
        finally { $zip.Dispose() }
    }
    else {
        $exe = Join-Path $folder 'FluentSnap.exe'
        if (-not [IO.File]::Exists($exe) -or [Diagnostics.FileVersionInfo]::GetVersionInfo($exe).ProductVersion.Split('+')[0] -cne $From) {
            throw "上版目录应包含 $Id/FluentSnap.exe 且版本为 $From。"
        }
        Write-Warning "$Id 只有解压目录，无法验证旧版独有文件的归属，删除列表留空。"
        foreach ($file in $Files) {
            $old = Join-Path $folder $file.name
            if ([IO.File]::Exists($old)) { Get-ReleaseEntry $old $file.name }
        }
    }
}

function New-ReleaseDelta([string] $Directory, [string] $Id, [object[]] $Files, [string] $From,
                          [object[]] $PreviousFiles) {
    $old = [Collections.Generic.Dictionary[string,object]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($entry in $PreviousFiles) {
        $name = $entry.name
        if (-not $name -or $name -match '[\\:*?"<>|\x00-\x1f]|(^|/)(\.{0,2})(/|$)|[ .](/|$)' -or
            $entry.sha256 -notmatch '^[0-9a-f]{64}$' -or $entry.size -lt 0 -or $old.ContainsKey($name)) {
            throw "$Id 的上版文件列表不符合要求。"
        }
        $old.Add($name, $entry)
    }
    if (-not $old.ContainsKey('FluentSnap.exe')) { throw "$Id 的上版文件列表中没有 FluentSnap.exe。" }
    $changed = @(foreach ($entry in $Files) {
        if (-not $old.ContainsKey($entry.name) -or $old[$entry.name].sha256 -ne $entry.sha256) { $entry }
        [void]$old.Remove($entry.name)
    })
    $patch = New-ReleaseArchive (Join-Path $Directory "$Id-from-$From.zip") (Join-Path $Directory $Id) $changed ''
    [ordered]@{
        from = $From; name = $patch.name; size = $patch.size; sha256 = $patch.sha256
        removed = @($old.Values | Sort-Object name)
    }
}

function Write-ReleaseManifest([string] $Directory, [string] $Release, [object[]] $Packages,
                               [System.Security.Cryptography.ECDsa] $Signer) {
    $manifest = [ordered]@{ schema = 1; version = $Release; packages = $Packages }
    $bytes = [Text.UTF8Encoding]::new($false).GetBytes(($manifest | ConvertTo-Json -Depth 10 -Compress))
    # .NET ECDsa.SignData uses IEEE P1363 fixed-width r || s by default.
    $signature = $Signer.SignData($bytes, $sha256)
    if ($signature.Length -ne 64 -or -not $Signer.VerifyData($bytes, $signature, $sha256)) {
        throw '签名校验未通过。'
    }
    [IO.File]::WriteAllBytes((Join-Path $Directory 'updates.json'), $bytes)
    [IO.File]::WriteAllBytes((Join-Path $Directory 'updates.sig'), $signature)
}

Assert-ReleaseVersion $Version
if ([bool]$PreviousDirectory -ne [bool]$PreviousVersion) {
    throw '请同时提供 PreviousDirectory 和 PreviousVersion，或同时省略以只生成完整包。'
}
if ($PreviousDirectory) {
    Assert-ReleaseVersion $PreviousVersion
    if ([version]$PreviousVersion -ge [version]$Version) { throw '上版版本号必须小于当前版本号。' }
    $PreviousDirectory = (Resolve-Path -LiteralPath $PreviousDirectory).ProviderPath
}

$out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if ([IO.File]::Exists($out) -or ([IO.Directory]::Exists($out) -and (Get-ChildItem -LiteralPath $out -Force | Select-Object -First 1))) {
    throw '输出位置必须为新目录或空目录，避免混入其他版本的文件。'
}
if (-not $SkipSetup) {
    $iscc = Resolve-InnoCompiler $IsccPath
    if (-not [IO.File]::Exists($setupScript)) { throw "未找到安装脚本 $setupScript。" }
}
$keyFile = (Resolve-Path -LiteralPath $SigningKeyPath).ProviderPath
if ($keyFile.StartsWith($root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw '请将发布私钥保存在仓库以外。'
}

$signingKey = Get-ReleaseSigner $keyFile $keySource
try {
    [void][IO.Directory]::CreateDirectory($out)
    $packages = foreach ($flavor in 'lite', 'win') {
        $id = "FluentSnap-$flavor-x64"
        $folder = Join-Path $out $id
        $selfContained = if ($flavor -eq 'lite') { 'false' } else { 'true' }
        $arguments = @('publish', $project, '-c', 'Release', '-r', 'win-x64', '--self-contained', $selfContained,
            "-p:WindowsAppSDKSelfContained=$selfContained", "-p:Version=$Version", '-p:DebugType=None',
            '-o', $folder, '--nologo')
        & dotnet @arguments | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "$id 发布失败，退出码 $LASTEXITCODE。" }
        foreach ($required in 'FluentSnap.exe', 'FluentSnap.dll', 'FluentSnap.pri', 'App.xbf', 'MainWindow.xbf', 'Assets/FluentSnap.ico') {
            if (-not [IO.File]::Exists((Join-Path $folder $required))) { throw "$id 缺少 $required。" }
        }
        $exe = Join-Path $folder 'FluentSnap.exe'
        if ([Diagnostics.FileVersionInfo]::GetVersionInfo($exe).ProductVersion.Split('+')[0] -cne $Version) {
            throw "$id 生成的应用版本号不正确。"
        }
        [IO.File]::Copy($guide, (Join-Path $folder '快速上手.txt'))
        $files = @(Get-ReleaseInventory $folder)
        $full = New-ReleaseArchive (Join-Path $out "$id.zip") $folder $files "$id/"
        $delta = $null
        if ($PreviousDirectory) {
            $previous = @(Get-HistoricalFiles $PreviousDirectory $id $PreviousVersion $files $signingKey)
            $delta = New-ReleaseDelta $out $id $files $PreviousVersion $previous
        }
        [ordered]@{ id = $id; full = $full; files = $files; delta = $delta }
    }
    Write-ReleaseManifest $out $Version $packages $signingKey
}
finally { $signingKey.Dispose() }

if (-not $SkipSetup) { New-ReleaseSetup $iscc $out $Version $packages }
Write-ReleaseChecksums $out $packages (-not $SkipSetup)
Write-Host "FluentSnap $Version 的发行文件、签名清单和 SHA256SUMS.txt 已生成到 $out"
