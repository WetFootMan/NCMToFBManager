# SPDX-License-Identifier: GPL-3.0-only
[CmdletBinding()]
param(
    [string] $Proxy = '',
    [switch] $SkipSign,
    [string] $CertSubject = 'CN=Wetfootman',
    [string] $TimestampUrl = ''
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$dist = Join-Path $repoRoot 'dist'
$cacheDir = Join-Path $repoRoot 'deps\payload-cache'
$legacyPayloadDir = Join-Path $dist 'gui-payload'
$guiDir = Join-Path $repoRoot 'gui\NcmToFBManager'
New-Item -ItemType Directory -Force -Path $cacheDir, $dist | Out-Null

$betterNcmAsset = @{
    Name = 'BetterNCMII.dll'
    Url  = 'https://github.com/std-microblock/chromatic/releases/download/1.3.4/BetterNCMII.dll'
    Sha  = 'a7c77af418d7940e63faa58ea036fba1f4baad497947109ea52ed78c8e86608f'
}

function Get-FileSha256([string] $Path) {
    return (Get-FileHash -Algorithm SHA256 -LiteralPath $Path).Hash.ToLowerInvariant()
}

function Ensure-BetterNcm($Asset) {
    $path = Join-Path $cacheDir $Asset.Name
    if (Test-Path -LiteralPath $path) {
        $existing = Get-FileSha256 $path
        if ($existing -eq $Asset.Sha) {
            Write-Host ('verified ' + $Asset.Name + ' (cached)')
            return $path
        }
        Write-Host ('hash mismatch on cached ' + $Asset.Name + ', refreshing')
    }

    $legacyPath = Join-Path $legacyPayloadDir $Asset.Name
    if (Test-Path -LiteralPath $legacyPath) {
        $legacySha = Get-FileSha256 $legacyPath
        if ($legacySha -eq $Asset.Sha) {
            Copy-Item -LiteralPath $legacyPath -Destination $path -Force
            Write-Host ('migrated verified ' + $Asset.Name + ' to deps\payload-cache')
            return $path
        }
    }

    $tmp = $path + '.download'
    if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Force }
    $iwrArgs = @{
        Uri             = $Asset.Url
        OutFile         = $tmp
        UseBasicParsing = $true
        Headers         = @{ 'User-Agent' = 'Mozilla/5.0' }
        TimeoutSec      = 180
    }
    if ($Proxy) { $iwrArgs.Proxy = $Proxy }
    Invoke-WebRequest @iwrArgs
    $actual = Get-FileSha256 $tmp
    if ($actual -ne $Asset.Sha) {
        Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
        throw ('SHA-256 mismatch for ' + $Asset.Name + ': expected ' + $Asset.Sha + ', got ' + $actual)
    }
    Move-Item -LiteralPath $tmp -Destination $path -Force
    Write-Host ('downloaded and verified ' + $Asset.Name)
    return $path
}

$betterNcmPath = Ensure-BetterNcm $betterNcmAsset

$localBridgeDll = Join-Path $repoRoot 'foobar-component\build\Release\foo_ncm_pcm_bridge.dll'
if (-not (Test-Path -LiteralPath $localBridgeDll)) {
    throw "Locally built foo_ncm_pcm_bridge.dll not found: $localBridgeDll`nRun scripts\build.ps1 first."
}
Write-Host ('using locally built foo_ncm_pcm_bridge.dll (' + (Get-FileSha256 $localBridgeDll) + ')')

$mainJsPath = Join-Path $repoRoot 'betterncm-plugin\main.js'
$manifestPath = Join-Path $repoRoot 'betterncm-plugin\manifest.json'
if (-not (Test-Path -LiteralPath $mainJsPath)) { throw "Plugin main.js not found: $mainJsPath" }
if (-not (Test-Path -LiteralPath $manifestPath)) { throw "Plugin manifest.json not found: $manifestPath" }

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$csc = @(
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'),
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe')
) | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $csc) { throw 'csc.exe was not found. This build needs the .NET Framework 4.x compiler shipped with Windows.' }

$stage = Join-Path ([IO.Path]::GetTempPath()) 'NcmToFBManager-build'
if (Test-Path -LiteralPath $stage) {
    $resolvedStage = [IO.Path]::GetFullPath($stage)
    $tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
    if (-not $resolvedStage.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase)) {
        throw ('Refusing to clear unexpected staging path: ' + $resolvedStage)
    }
    Remove-Item -LiteralPath $stage -Recurse -Force
}
New-Item -ItemType Directory -Path $stage -Force | Out-Null

$sources = @(
    'Program.cs',
    'AssemblyInfo.cs',
    'Payloads.cs',
    'BridgeService.cs',
    'MainForm.cs',
    'AudioSessions.cs',
    'FoobarControlClient.cs',
    'VolumeKnobControl.cs',
    'ThemeControls.cs'
)
foreach ($name in ($sources + @('app.manifest', 'app.ico'))) {
    Copy-Item -LiteralPath (Join-Path $guiDir $name) -Destination (Join-Path $stage $name) -Force
}

Copy-Item -LiteralPath $betterNcmPath -Destination (Join-Path $stage 'betterncm.dll') -Force
Copy-Item -LiteralPath $localBridgeDll -Destination (Join-Path $stage 'bridge.dll') -Force
Copy-Item -LiteralPath $mainJsPath -Destination (Join-Path $stage 'main.js') -Force
Copy-Item -LiteralPath $manifestPath -Destination (Join-Path $stage 'manifest.json') -Force

$stagePluginZip = Join-Path $stage 'plugin.zip'
if (Test-Path -LiteralPath $stagePluginZip) { Remove-Item -LiteralPath $stagePluginZip -Force }
$zipArchive = [IO.Compression.ZipFile]::Open($stagePluginZip, [IO.Compression.ZipArchiveMode]::Create)
try {
    [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zipArchive, $mainJsPath, 'main.js', [IO.Compression.CompressionLevel]::Optimal) | Out-Null
    [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zipArchive, $manifestPath, 'manifest.json', [IO.Compression.CompressionLevel]::Optimal) | Out-Null
}
finally {
    $zipArchive.Dispose()
}

Copy-Item -LiteralPath (Join-Path $repoRoot 'tools\capture-audio-dropout.ps1') -Destination (Join-Path $stage 'capture.ps1') -Force
Copy-Item -LiteralPath (Join-Path $repoRoot 'tools\capture-audio-dropout.cmd') -Destination (Join-Path $stage 'capture.cmd') -Force
Copy-Item -LiteralPath (Join-Path $repoRoot 'tools\FiosAudioDropout.wprp') -Destination (Join-Path $stage 'dropout.wprp') -Force

$cscArgs = @(
    '/nologo',
    '/target:winexe',
    '/platform:x64',
    '/optimize+',
    '/codepage:65001',
    '/utf8output',
    '/win32manifest:app.manifest',
    '/win32icon:app.ico',
    '/out:NcmToFBManager.exe',
    '/r:System.dll',
    '/r:System.Core.dll',
    '/r:System.Drawing.dll',
    '/r:System.Windows.Forms.dll',
    '/r:System.IO.Compression.dll',
    '/r:System.IO.Compression.FileSystem.dll',
    '/resource:betterncm.dll,payload.betterncm.dll',
    '/resource:bridge.dll,payload.bridge.dll',
    '/resource:plugin.zip,payload.plugin.zip',
    '/resource:main.js,payload.main.js',
    '/resource:manifest.json,payload.manifest.json',
    '/resource:capture.ps1,tools.capture.ps1',
    '/resource:capture.cmd,tools.capture.cmd',
    '/resource:dropout.wprp,tools.wprp'
)
foreach ($s in $sources) { $cscArgs += $s }

Push-Location $stage
try {
    & $csc @cscArgs
    if ($LASTEXITCODE -ne 0) { throw ('csc failed with exit code ' + $LASTEXITCODE) }
}
finally {
    Pop-Location
}

$built = Join-Path $stage 'NcmToFBManager.exe'
if (-not (Test-Path -LiteralPath $built)) { throw 'Expected build output missing: NcmToFBManager.exe' }
$outExe = Join-Path $dist 'NcmToFBManager.exe'

Get-ChildItem -LiteralPath $dist -Filter 'NcmToFBManager.exe.old*' -File -ErrorAction SilentlyContinue | ForEach-Object {
    try { Remove-Item -LiteralPath $_.FullName -Force -ErrorAction SilentlyContinue } catch { }
}

try {
    Copy-Item -LiteralPath $built -Destination $outExe -Force
}
catch {
    if (Test-Path -LiteralPath $outExe) {
        $backupOld = $outExe + '.old.' + [DateTime]::Now.ToString('yyyyMMddHHmmss')
        Move-Item -LiteralPath $outExe -Destination $backupOld -Force
        Copy-Item -LiteralPath $built -Destination $outExe -Force
        Write-Host ('Replaced running exe safely (moved previous binary to ' + (Split-Path -Leaf $backupOld) + ')')
    }
    else {
        throw
    }
}

if ($SkipSign) {
    Write-Host 'Signed: skipped (-SkipSign)'
}
else {
    $signCert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert -ErrorAction SilentlyContinue |
        Where-Object { $_.Subject -eq $CertSubject -and $_.HasPrivateKey } |
        Sort-Object NotAfter -Descending |
        Select-Object -First 1
    if ($signCert) {
        $signArgs = @{
            LiteralPath   = $outExe
            Certificate   = $signCert
            HashAlgorithm = 'SHA256'
        }
        if (-not [string]::IsNullOrWhiteSpace($TimestampUrl)) {
            $signArgs.TimestampServer = $TimestampUrl
        }
        $sigResult = Set-AuthenticodeSignature @signArgs
        Write-Host ('Signed: ' + $sigResult.Status + ' (' + $sigResult.StatusMessage + ')')
    }
    else {
        Write-Host ("Signed: skipped (no matching code-signing certificate for '" + $CertSubject + "' in Cert:\CurrentUser\My)")
    }
}

try { Unblock-File -LiteralPath $outExe -ErrorAction SilentlyContinue } catch { }
Write-Host ''
Write-Host ('Built: ' + $outExe)
Write-Host ('Size:  ' + (Get-Item -LiteralPath $outExe).Length + ' bytes')
Write-Host ('SHA256: ' + (Get-FileHash -Algorithm SHA256 -LiteralPath $outExe).Hash.ToLowerInvariant())
