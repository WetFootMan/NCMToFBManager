# SPDX-License-Identifier: GPL-3.0-only
[CmdletBinding()]
param(
    [string] $Version = '0.2.3',
    [string] $SdkRoot = '',
    [string] $MSBuildPath = '',
    [string] $Proxy = '',
    [switch] $SkipCppBuild,
    [switch] $SkipGuiBuild,
    [switch] $KeepSelfSigned,
    [string] $CertSubject = '',
    [string] $TimestampUrl = '',
    [switch] $SkipSourceZip,
    [switch] $SkipSelftest,
    [switch] $SkipClean
)

$ErrorActionPreference = 'Stop'
$assetStem = 'FiosLivetube-NCMtoFB'
$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$dist = Join-Path $repoRoot 'dist'
$cacheDir = Join-Path $repoRoot 'deps\payload-cache'
$legacyBetterNcm = Join-Path $dist 'gui-payload\BetterNCMII.dll'
$cachedBetterNcm = Join-Path $cacheDir 'BetterNCMII.dll'
$betterNcmSha = 'a7c77af418d7940e63faa58ea036fba1f4baad497947109ea52ed78c8e86608f'

function Get-FileSha256([string] $Path) {
    return (Get-FileHash -Algorithm SHA256 -LiteralPath $Path).Hash.ToLowerInvariant()
}

# 1. Preserve verified BetterNCMII.dll before cleaning dist\
if ((-not (Test-Path -LiteralPath $cachedBetterNcm)) -and (Test-Path -LiteralPath $legacyBetterNcm)) {
    if ((Get-FileSha256 $legacyBetterNcm) -eq $betterNcmSha) {
        New-Item -ItemType Directory -Force -Path $cacheDir | Out-Null
        Copy-Item -LiteralPath $legacyBetterNcm -Destination $cachedBetterNcm -Force
        Write-Host 'Preserved BetterNCMII.dll into deps\payload-cache'
    }
}

# 2. Build C++ component unless skipped
if (-not $SkipCppBuild) {
    $buildArgs = @{ Configuration = 'Release' }
    if (-not [string]::IsNullOrWhiteSpace($SdkRoot)) { $buildArgs.SdkRoot = $SdkRoot }
    if (-not [string]::IsNullOrWhiteSpace($MSBuildPath)) { $buildArgs.MSBuildPath = $MSBuildPath }
    & (Join-Path $PSScriptRoot 'build.ps1') @buildArgs
}

$dll = Join-Path $repoRoot 'foobar-component\build\Release\foo_ncm_pcm_bridge.dll'
if (-not (Test-Path -LiteralPath $dll)) {
    throw "Release DLL not found: $dll"
}
$dllSha = Get-FileSha256 $dll

# 3. Clean stale files in dist\
if (-not (Test-Path -LiteralPath $dist)) {
    New-Item -ItemType Directory -Path $dist | Out-Null
}
elseif (-not $SkipClean) {
    $running = Get-Process -Name 'NcmToFBManager' -ErrorAction SilentlyContinue | Where-Object {
        try {
            $_.Path -and ($_.Path -ieq (Join-Path $dist 'NcmToFBManager.exe'))
        }
        catch {
            $true
        }
    }
    if ($running) {
        throw 'dist\NcmToFBManager.exe is currently running. Close it first before packaging a clean release.'
    }

    Get-ChildItem -LiteralPath $dist -Force | ForEach-Object {
        Remove-Item -LiteralPath $_.FullName -Recurse -Force
    }
}

# 4. Build single-file GUI manager EXE
$outExe = Join-Path $dist 'NcmToFBManager.exe'
if (-not $SkipGuiBuild) {
    $guiArgs = @{}
    if (-not [string]::IsNullOrWhiteSpace($Proxy)) { $guiArgs.Proxy = $Proxy }
    if (-not [string]::IsNullOrWhiteSpace($CertSubject)) {
        $guiArgs.CertSubject = $CertSubject
        if (-not [string]::IsNullOrWhiteSpace($TimestampUrl)) { $guiArgs.TimestampUrl = $TimestampUrl }
    }
    elseif ($KeepSelfSigned) {
        if (-not [string]::IsNullOrWhiteSpace($TimestampUrl)) { $guiArgs.TimestampUrl = $TimestampUrl }
    }
    else {
        $guiArgs.SkipSign = $true
    }
    & (Join-Path $PSScriptRoot 'build-gui.ps1') @guiArgs
}
if (-not (Test-Path -LiteralPath $outExe)) {
    throw "Expected GUI executable not found: $outExe"
}

# 5. Run built-in selftests
function Invoke-GuiSelftest([string] $ExePath, [string[]] $ArgList) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $ExePath
    $psi.Arguments = ($ArgList | ForEach-Object {
        if ($_ -match '\s|"') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ }
    }) -join ' '
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $proc = [System.Diagnostics.Process]::Start($psi)
    if (-not $proc.WaitForExit(20000)) {
        try { $proc.Kill() } catch { }
        throw ('Selftest timed out: ' + $psi.Arguments)
    }
    return $proc.ExitCode
}

if (-not $SkipSelftest) {
    $tempRoot = Join-Path $repoRoot ('deps\_pkg_selftest_' + [Guid]::NewGuid().ToString('N'))
    $selftestReport = Join-Path $tempRoot 'selftest.txt'
    $deployDir = Join-Path $tempRoot 'deploy-sandbox'
    $deployReport = Join-Path $tempRoot 'selftest-deploy.txt'
    New-Item -ItemType Directory -Force -Path $tempRoot, $deployDir | Out-Null
    try {
        $code1 = Invoke-GuiSelftest $outExe @('--selftest', $selftestReport)
        if ($code1 -ne 0) { throw "--selftest failed with exit code $code1" }
        $reportText = Get-Content -LiteralPath $selftestReport -Raw -Encoding UTF8
        if ($reportText -notmatch ("EmbeddedComponentDllSha=" + [Regex]::Escape($dllSha))) {
            throw "EmbeddedComponentDllSha mismatch in --selftest report.`nExpected: $dllSha`nReport:`n$reportText"
        }

        $code2 = Invoke-GuiSelftest $outExe @('--selftest-deploy', $deployDir, $deployReport)
        if ($code2 -ne 0) { throw "--selftest-deploy failed with exit code $code2" }
        $deployText = Get-Content -LiteralPath $deployReport -Raw -Encoding UTF8
        if ($deployText -notmatch 'RESULT=PASS') {
            throw "--selftest-deploy did not report RESULT=PASS.`nReport:`n$deployText"
        }
        Write-Host ('Selftest passed (EmbeddedComponentDllSha=' + $dllSha + ')')
    }
    finally {
        Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}

# 6. Create clean user release ZIP
$stage = Join-Path ([IO.Path]::GetTempPath()) ('NcmToFB-package-stage-' + [Guid]::NewGuid().ToString('N'))
$releaseStage = Join-Path $stage 'release'
$sourceStage = Join-Path $stage "$assetStem-$Version"
New-Item -ItemType Directory -Force -Path $releaseStage, $sourceStage | Out-Null

try {
    $guideSrc = Join-Path $repoRoot 'docs\使用说明.txt'
    $licenseSrc = Join-Path $repoRoot 'LICENSE'
    $noticesSrc = Join-Path $repoRoot 'THIRD_PARTY_NOTICES.md'
    foreach ($req in @($guideSrc, $licenseSrc, $noticesSrc)) {
        if (-not (Test-Path -LiteralPath $req)) { throw "Required release file missing: $req" }
    }

    Copy-Item -LiteralPath $outExe -Destination (Join-Path $releaseStage 'NcmToFBManager.exe') -Force
    $guideContent = [IO.File]::ReadAllText($guideSrc, [Text.UTF8Encoding]::new($false))
    [IO.File]::WriteAllText((Join-Path $releaseStage '使用说明.txt'), $guideContent, [Text.UTF8Encoding]::new($true))
    Copy-Item -LiteralPath $licenseSrc -Destination (Join-Path $releaseStage 'LICENSE') -Force
    Copy-Item -LiteralPath $noticesSrc -Destination (Join-Path $releaseStage 'THIRD_PARTY_NOTICES.md') -Force

    $releaseZip = Join-Path $dist "NcmToFBManager-$Version-win-x64.zip"
    if (Test-Path -LiteralPath $releaseZip) { Remove-Item -LiteralPath $releaseZip -Force }
    Compress-Archive -Path (Join-Path $releaseStage '*') -DestinationPath $releaseZip

    # 7. Create GPL-3.0 compliant source archive
    if (-not $SkipSourceZip) {
        $sourceEntries = @(
            '.gitignore',
            'CHANGELOG.md',
            'CONTRIBUTING.md',
            'LICENSE',
            'README.md',
            'SECURITY.md',
            'THIRD_PARTY_NOTICES.md',
            'betterncm-plugin',
            'docs',
            'foobar-component',
            'gui',
            'installer',
            'scripts',
            'tools'
        )
        foreach ($entry in $sourceEntries) {
            $srcPath = Join-Path $repoRoot $entry
            if (Test-Path -LiteralPath $srcPath) {
                Copy-Item -LiteralPath $srcPath -Destination $sourceStage -Recurse -Force
            }
        }
        Get-ChildItem -LiteralPath $sourceStage -Recurse -Directory |
            Where-Object { $_.Name -in @('build', 'x64', '.vs', 'dist') } |
            Sort-Object FullName -Descending |
            ForEach-Object { Remove-Item -LiteralPath $_.FullName -Recurse -Force }
        Get-ChildItem -LiteralPath $sourceStage -Recurse -File |
            Where-Object { $_.Extension -in @('.dll', '.exe', '.lib', '.obj', '.pdb', '.exp', '.zip', '.plugin', '.fb2k-component') } |
            ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force }

        $sourceZip = Join-Path $dist "$assetStem-$Version-source.zip"
        if (Test-Path -LiteralPath $sourceZip) { Remove-Item -LiteralPath $sourceZip -Force }
        Compress-Archive -Path $sourceStage -DestinationPath $sourceZip
    }
}
finally {
    Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
}

# 8. Write fresh SHA256SUMS.txt
$checksumPath = Join-Path $dist 'SHA256SUMS.txt'
$releaseArtifacts = Get-ChildItem -LiteralPath $dist -File |
    Where-Object { $_.Name -ne 'SHA256SUMS.txt' } |
    Sort-Object Name

$checksumLines = $releaseArtifacts | ForEach-Object {
    $hash = Get-FileSha256 $_.FullName
    "$hash  $($_.Name)"
}
[IO.File]::WriteAllLines($checksumPath, $checksumLines, [Text.UTF8Encoding]::new($false))

# 9. Summary output
Write-Host ''
Write-Host '=== Release Package Summary ==='
Get-ChildItem -LiteralPath $dist -File | Sort-Object Name | ForEach-Object {
    [pscustomobject]@{
        Name   = $_.Name
        Bytes  = $_.Length
        SHA256 = (Get-FileSha256 $_.FullName)
    }
} | Format-Table -AutoSize
