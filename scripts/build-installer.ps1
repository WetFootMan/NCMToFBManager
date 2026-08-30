# SPDX-License-Identifier: GPL-3.0-only
[CmdletBinding()]
param(
    [string] $ISCCPath = '',
    [switch] $TestBuild
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$installerRoot = Join-Path $repoRoot 'installer'
$buildRoot = Join-Path $installerRoot 'build'
$payloadRoot = Join-Path $buildRoot 'payload'
$dist = Join-Path $repoRoot 'dist'
$betterNcmUrl = 'https://github.com/std-microblock/chromatic/releases/download/1.3.4/BetterNCMII.dll'
$betterNcmSha256 = 'a7c77af418d7940e63faa58ea036fba1f4baad497947109ea52ed78c8e86608f'
$translationUrl = 'https://raw.githubusercontent.com/kira-96/Inno-Setup-Chinese-Simplified-Translation/1ff90acc4ed4aee82b1cda43253243deee3daed4/ChineseSimplified.isl'
$translationSha256 = 'bf0751fa176569c6faa2f6e17ed2734617bef325d5cc06eae030fdd0258ee778'
$vcRedistUrl = 'https://aka.ms/vs/17/release/vc_redist.x64.exe'

if (-not $ISCCPath) {
    $candidates = @(
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
        (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe')
    )
    if (${env:ProgramFiles(x86)}) {
        $candidates += Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'
    }
    $ISCCPath = $candidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
}
if (-not $ISCCPath -or -not (Test-Path -LiteralPath $ISCCPath)) {
    throw 'ISCC.exe was not found. Install Inno Setup 6 or pass -ISCCPath.'
}

$requiredFiles = @(
    (Join-Path $dist 'FiosLivetube-NCMtoFB-0.2.0.plugin'),
    (Join-Path $repoRoot 'betterncm-plugin\main.js'),
    (Join-Path $repoRoot 'betterncm-plugin\manifest.json'),
    (Join-Path $repoRoot 'foobar-component\build\Release\foo_ncm_pcm_bridge.dll')
)
foreach ($file in $requiredFiles) {
    if (-not (Test-Path -LiteralPath $file)) { throw "Required installer payload is missing: $file" }
}

if (Test-Path -LiteralPath $buildRoot) {
    $resolvedBuild = [IO.Path]::GetFullPath($buildRoot)
    $resolvedInstaller = [IO.Path]::GetFullPath($installerRoot).TrimEnd('\') + '\'
    if (-not $resolvedBuild.StartsWith($resolvedInstaller, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to clear build path outside installer directory: $resolvedBuild"
    }
    Remove-Item -LiteralPath $resolvedBuild -Recurse -Force
}
New-Item -ItemType Directory -Path $payloadRoot, $dist -Force | Out-Null

$betterNcmPath = Join-Path $payloadRoot 'BetterNCMII.dll'
Invoke-WebRequest -Uri $betterNcmUrl -OutFile $betterNcmPath
$actualBetterNcmHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $betterNcmPath).Hash.ToLowerInvariant()
if ($actualBetterNcmHash -ne $betterNcmSha256) {
    throw "BetterNCM payload hash mismatch: $actualBetterNcmHash"
}

$translationPath = Join-Path $buildRoot 'ChineseSimplified.isl'
Invoke-WebRequest -Uri $translationUrl -OutFile $translationPath
$actualTranslationHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $translationPath).Hash.ToLowerInvariant()
if ($actualTranslationHash -ne $translationSha256) {
    throw "Inno Setup translation hash mismatch: $actualTranslationHash"
}

$vcRedistCandidates = @()
foreach ($vcRoot in @(
    (Join-Path $env:ProgramFiles 'Microsoft Visual Studio'),
    'C:\Program\VC\Redist\MSVC'
)) {
    if (Test-Path -LiteralPath $vcRoot) {
        $vcRedistCandidates += Get-ChildItem -LiteralPath $vcRoot -Filter 'vc_redist.x64.exe' -File -Recurse -ErrorAction SilentlyContinue
    }
}
$vcRedistSource = $vcRedistCandidates |
    Sort-Object { try { [version]$_.VersionInfo.FileVersion } catch { [version]'0.0' } } -Descending |
    Select-Object -First 1
$vcRedistPath = Join-Path $payloadRoot 'VC_redist.x64.exe'
if ($vcRedistSource) {
    Copy-Item -LiteralPath $vcRedistSource.FullName -Destination $vcRedistPath
} else {
    Invoke-WebRequest -Uri $vcRedistUrl -OutFile $vcRedistPath
}
$vcSignature = Get-AuthenticodeSignature -FilePath $vcRedistPath
if (($vcSignature.Status -ne 'Valid') -or
    ($vcSignature.SignerCertificate.Subject -notmatch '(^|,\s*)O=Microsoft Corporation(,|$)')) {
    throw "Microsoft VC++ Redistributable signature validation failed: $($vcSignature.Status) / $($vcSignature.SignerCertificate.Subject)"
}

Copy-Item -LiteralPath $requiredFiles[0] -Destination $payloadRoot
Copy-Item -LiteralPath $requiredFiles[1] -Destination (Join-Path $payloadRoot 'main.js')
Copy-Item -LiteralPath $requiredFiles[2] -Destination (Join-Path $payloadRoot 'manifest.json')
Copy-Item -LiteralPath $requiredFiles[3] -Destination (Join-Path $payloadRoot 'foo_ncm_pcm_bridge.dll')
[IO.File]::WriteAllText(
    (Join-Path $payloadRoot 'plugin.path.meta'),
    '/plugins\NCMFoobarPCMBridge.plugin',
    [Text.UTF8Encoding]::new($false))

$iss = Join-Path $installerRoot 'FiosLivetube-NCMtoFB.iss'
$arguments = @($iss)
if ($TestBuild) { $arguments = @('/DTEST_BUILD=1') + $arguments }
& $ISCCPath @arguments
if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation failed with exit code $LASTEXITCODE" }

$outputName = if ($TestBuild) {
    'FiosLivetube-NCMtoFB-0.2.0-setup-test.exe'
} else {
    'FiosLivetube-NCMtoFB-0.2.0-setup.exe'
}
$output = Join-Path $dist $outputName
if (-not (Test-Path -LiteralPath $output)) { throw "Expected installer not found: $output" }

$signature = Get-AuthenticodeSignature -FilePath $output
[pscustomobject]@{
    Path = $output
    Length = (Get-Item -LiteralPath $output).Length
    SHA256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $output).Hash.ToLowerInvariant()
    AuthenticodeStatus = $signature.Status
    BundledVCRuntimeVersion = (Get-Item -LiteralPath $vcRedistPath).VersionInfo.FileVersion
    BundledVCRuntimeSHA256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $vcRedistPath).Hash.ToLowerInvariant()
}
