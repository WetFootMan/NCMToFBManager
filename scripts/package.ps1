# SPDX-License-Identifier: GPL-3.0-only
[CmdletBinding()]
param(
    [string] $SdkRoot = '',
    [string] $MSBuildPath = '',
    [string] $ISCCPath = '',
    [switch] $SkipBuild,
    [switch] $SkipInstaller
)

$ErrorActionPreference = 'Stop'
$version = '0.2.2'
$assetStem = 'FiosLivetube-NCMtoFB'
$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$dist = Join-Path $repoRoot 'dist'

if (-not $SkipBuild) {
    $buildArguments = @{ Configuration = 'Release' }
    if ($SdkRoot) { $buildArguments.SdkRoot = $SdkRoot }
    if ($MSBuildPath) { $buildArguments.MSBuildPath = $MSBuildPath }
    & (Join-Path $PSScriptRoot 'build.ps1') @buildArguments
}

$dll = Join-Path $repoRoot 'foobar-component\build\Release\foo_ncm_pcm_bridge.dll'
if (-not (Test-Path -LiteralPath $dll)) { throw "Release DLL not found: $dll" }

if (Test-Path -LiteralPath $dist) {
    Get-ChildItem -LiteralPath $dist -Force | ForEach-Object {
        Remove-Item -LiteralPath $_.FullName -Recurse -Force
    }
} else {
    New-Item -ItemType Directory -Path $dist | Out-Null
}

$stage = Join-Path $dist '_stage'
$foobarStage = Join-Path $stage 'foobar'
$pluginStage = Join-Path $stage 'plugin'
$releaseStage = Join-Path $stage 'release'
$diagnosticStage = Join-Path $releaseStage 'tools'
$sourceStage = Join-Path $stage "$assetStem-$version"
New-Item -ItemType Directory -Path $foobarStage, $pluginStage, $releaseStage, $diagnosticStage, $sourceStage | Out-Null

Copy-Item -LiteralPath $dll -Destination (Join-Path $foobarStage 'foo_ncm_pcm_bridge.dll')
Copy-Item -LiteralPath (Join-Path $repoRoot 'betterncm-plugin\main.js') -Destination $pluginStage
Copy-Item -LiteralPath (Join-Path $repoRoot 'betterncm-plugin\manifest.json') -Destination $pluginStage

$foobarPackage = Join-Path $dist "foo_ncm_pcm_bridge-$version.fb2k-component"
$pluginPackage = Join-Path $dist "$assetStem-$version.plugin"
Compress-Archive -Path (Join-Path $foobarStage '*') -DestinationPath "$foobarPackage.zip"
Move-Item -LiteralPath "$foobarPackage.zip" -Destination $foobarPackage
Compress-Archive -Path (Join-Path $pluginStage '*') -DestinationPath "$pluginPackage.zip"
Move-Item -LiteralPath "$pluginPackage.zip" -Destination $pluginPackage

$releaseFiles = @($foobarPackage, $pluginPackage)
if (-not $SkipInstaller) {
    $installerArguments = @{}
    if ($ISCCPath) { $installerArguments.ISCCPath = $ISCCPath }
    & (Join-Path $PSScriptRoot 'build-installer.ps1') @installerArguments
    $setup = Join-Path $dist "$assetStem-$version-setup.exe"
    if (-not (Test-Path -LiteralPath $setup)) { throw "Installer was not generated: $setup" }
    $releaseFiles += $setup
}

Copy-Item -LiteralPath $releaseFiles -Destination $releaseStage
Copy-Item -LiteralPath (Join-Path $repoRoot 'README.md'), (Join-Path $repoRoot 'LICENSE'), (Join-Path $repoRoot 'THIRD_PARTY_NOTICES.md') -Destination $releaseStage
Copy-Item -LiteralPath `
    (Join-Path $repoRoot 'tools\capture-audio-dropout.cmd'), `
    (Join-Path $repoRoot 'tools\capture-audio-dropout.ps1'), `
    (Join-Path $repoRoot 'tools\FiosAudioDropout.wprp') `
    -Destination $diagnosticStage
Compress-Archive -Path (Join-Path $releaseStage '*') -DestinationPath (Join-Path $dist "$assetStem-$version-release.zip")

$sourceEntries = @(
    '.gitignore', 'CHANGELOG.md', 'CONTRIBUTING.md', 'LICENSE', 'README.md',
    'SECURITY.md', 'THIRD_PARTY_NOTICES.md', 'betterncm-plugin', 'docs', 'installer',
    'foobar-component', 'scripts', 'tools'
)
foreach ($entry in $sourceEntries) {
    Copy-Item -LiteralPath (Join-Path $repoRoot $entry) -Destination $sourceStage -Recurse
}
Get-ChildItem -LiteralPath $sourceStage -Recurse -Directory |
    Where-Object { $_.Name -in @('build', 'x64', '.vs', 'dist') } |
    Sort-Object FullName -Descending |
    ForEach-Object { Remove-Item -LiteralPath $_.FullName -Recurse -Force }
Get-ChildItem -LiteralPath $sourceStage -Recurse -File |
    Where-Object { $_.Extension -in @('.dll', '.lib', '.obj', '.pdb', '.exp', '.zip', '.plugin', '.fb2k-component') } |
    ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force }
Compress-Archive -LiteralPath $sourceStage -DestinationPath (Join-Path $dist "$assetStem-$version-source.zip")

Remove-Item -LiteralPath $stage -Recurse -Force
$checksumPath = Join-Path $dist 'SHA256SUMS.txt'
$checksumLines = Get-ChildItem -LiteralPath $dist -File |
    Where-Object { $_.Name -ne 'SHA256SUMS.txt' } |
    Sort-Object Name |
    ForEach-Object {
        $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $_.FullName).Hash.ToLowerInvariant()
        "$hash  $($_.Name)"
    }
[IO.File]::WriteAllLines($checksumPath, $checksumLines, [Text.UTF8Encoding]::new($false))
Get-ChildItem -LiteralPath $dist -File | Select-Object Name, Length
