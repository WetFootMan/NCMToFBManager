# SPDX-License-Identifier: GPL-3.0-only
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release',
    [string] $SdkRoot = '',
    [string] $MSBuildPath = ''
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

$project = Join-Path $repoRoot 'foobar-component\foo_ncm_pcm_bridge.vcxproj'
& $MSBuildPath $project /m /t:Rebuild "/p:Configuration=$Configuration" /p:Platform=x64 /p:PlatformToolset=v142 "/p:FoobarSdkRoot=$SdkRoot" /verbosity:minimal
if ($LASTEXITCODE -ne 0) { throw "MSBuild failed with exit code $LASTEXITCODE" }

$dll = Join-Path $repoRoot "foobar-component\build\$Configuration\foo_ncm_pcm_bridge.dll"
if (-not (Test-Path -LiteralPath $dll)) { throw "Expected build output not found: $dll" }
Write-Host "Built: $dll"
