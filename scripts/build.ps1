# SPDX-License-Identifier: GPL-3.0-only
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release',
    [string] $SdkRoot = '',
    [string] $MSBuildPath = '',
    [string] $PlatformToolset = ''
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path

if ([string]::IsNullOrWhiteSpace($SdkRoot)) {
    $SdkRoot = Join-Path $repoRoot 'deps\foobar2000-sdk'
}
if (-not (Test-Path -LiteralPath (Join-Path $SdkRoot 'foobar2000\SDK\foobar2000.h'))) {
    throw "foobar2000 SDK not found at: $SdkRoot"
}
$SdkRoot = (Resolve-Path -LiteralPath $SdkRoot).Path

if ([string]::IsNullOrWhiteSpace($MSBuildPath)) {
    $vswhereCandidates = @()
    if (${env:ProgramFiles(x86)}) {
        $vswhereCandidates += Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    }
    if ($env:ProgramFiles) {
        $vswhereCandidates += Join-Path $env:ProgramFiles 'Microsoft Visual Studio\Installer\vswhere.exe'
    }

    foreach ($vswhere in ($vswhereCandidates | Where-Object { Test-Path -LiteralPath $_ })) {
        $found = & $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
        if ($found) {
            $MSBuildPath = $found
            break
        }
    }
    if ([string]::IsNullOrWhiteSpace($MSBuildPath)) {
        $command = Get-Command msbuild.exe -ErrorAction SilentlyContinue
        if ($command) { $MSBuildPath = $command.Source }
    }
}
if ([string]::IsNullOrWhiteSpace($MSBuildPath) -or -not (Test-Path -LiteralPath $MSBuildPath)) {
    throw 'MSBuild was not found. Install Visual Studio 2022 Desktop development with C++ or pass -MSBuildPath.'
}

if ([string]::IsNullOrWhiteSpace($PlatformToolset)) {
    $msbuildBinDir = Split-Path -Parent $MSBuildPath
    $vsRoot = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $msbuildBinDir))
    if ((Split-Path -Leaf $msbuildBinDir) -eq 'amd64') {
        $vsRoot = Split-Path -Parent $vsRoot
    }
    $v142Props = Join-Path $vsRoot 'MSBuild\Microsoft\VC\v160\Platforms\x64\PlatformToolsets\v142\Toolset.props'
    $v143Props = Join-Path $vsRoot 'MSBuild\Microsoft\VC\v170\Platforms\x64\PlatformToolsets\v143\Toolset.props'
    if (Test-Path -LiteralPath $v142Props) {
        $PlatformToolset = 'v142'
    }
    elseif (Test-Path -LiteralPath $v143Props) {
        $PlatformToolset = 'v143'
    }
    else {
        $PlatformToolset = 'v142'
    }
}

$project = Join-Path $repoRoot 'foobar-component\foo_ncm_pcm_bridge.vcxproj'
$compatProps = Join-Path $repoRoot 'foobar-component\compat-crt.props'
& $MSBuildPath $project /m /t:Rebuild "/p:Configuration=$Configuration" /p:Platform=x64 "/p:PlatformToolset=$PlatformToolset" /p:WindowsTargetPlatformVersion=10.0 "/p:FoobarSdkRoot=$SdkRoot" "/p:ForceImportAfterCppProps=$compatProps" /verbosity:minimal
if ($LASTEXITCODE -ne 0) { throw "MSBuild failed with exit code $LASTEXITCODE" }

$dll = Join-Path $repoRoot "foobar-component\build\$Configuration\foo_ncm_pcm_bridge.dll"
if (-not (Test-Path -LiteralPath $dll)) { throw "Expected build output not found: $dll" }
Write-Host "Built: $dll"
