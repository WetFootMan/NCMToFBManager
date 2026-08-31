# SPDX-License-Identifier: GPL-3.0-only
[CmdletBinding()]
param(
    [string] $NcmExe = 'C:\Program Files\NetEase\CloudMusic\cloudmusic.exe',
    [string] $FoobarExe = 'C:\Program Files\foobar2000\foobar2000.exe',
    [switch] $KeepWorkspace
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$setup = Join-Path $repoRoot 'dist\FiosLivetube-NCMtoFB-0.2.2-setup-test.exe'
$testUninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{082F780B-5CD9-4E18-9031-37751275985F}_is1'

function Assert-True([bool] $Condition, [string] $Message) {
    if (-not $Condition) { throw $Message }
}

function Assert-SafeTestRoot([string] $Path) {
    $resolved = [IO.Path]::GetFullPath($Path)
    $temp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') + '\'
    if ((-not $resolved.StartsWith($temp, [StringComparison]::OrdinalIgnoreCase)) -or
        (-not ([IO.Path]::GetFileName($resolved)).StartsWith('FiosLivetubeInstallerTest-', [StringComparison]::Ordinal))) {
        throw "Refusing to remove unsafe test path: $resolved"
    }
}

Assert-True (Test-Path -LiteralPath $setup) "Test installer is missing: $setup"
Assert-True (Test-Path -LiteralPath $NcmExe) "NCM executable is missing: $NcmExe"
Assert-True (Test-Path -LiteralPath $FoobarExe) "foobar2000 executable is missing: $FoobarExe"
Assert-True (-not (Test-Path -LiteralPath $testUninstallKey)) 'A test-build uninstall entry already exists.'

$root = Join-Path ([IO.Path]::GetTempPath()) ('FiosLivetubeInstallerTest-' + [guid]::NewGuid().ToString('N'))
Assert-SafeTestRoot $root
New-Item -ItemType Directory -Path $root | Out-Null

try {
    $wrongNcm = Join-Path $root 'wrong-ncm'
    $wrongFoobar = Join-Path $root 'wrong-foobar'
    $wrongProfile = Join-Path $root 'wrong-profile'
    $wrongBetter = Join-Path $root 'wrong-betterncm'
    $wrongApp = Join-Path $root 'wrong-app'
    New-Item -ItemType Directory -Path $wrongNcm, $wrongFoobar, $wrongProfile, $wrongBetter | Out-Null
    Copy-Item -LiteralPath (Join-Path $env:WINDIR 'System32\notepad.exe') -Destination (Join-Path $wrongNcm 'cloudmusic.exe')
    Copy-Item -LiteralPath $FoobarExe -Destination (Join-Path $wrongFoobar 'foobar2000.exe')
    $wrongLog = Join-Path $root 'wrong-version.log'
    $wrongArgs = @(
        '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/ALLOWTESTMODE=1',
        "/NCMPath=$wrongNcm", "/FoobarPath=$wrongFoobar", "/FoobarProfilePath=$wrongProfile",
        "/BetterNCMDataPath=$wrongBetter", "/DIR=$wrongApp", "/LOG=$wrongLog"
    )
    $wrong = Start-Process -FilePath $setup -ArgumentList $wrongArgs -Wait -PassThru
    Assert-True ($wrong.ExitCode -ne 0) 'Wrong NCM version was not rejected.'
    Assert-True (-not (Test-Path -LiteralPath $wrongApp)) 'Wrong-version install wrote the application directory.'

    $lockedNcm = Join-Path $root 'locked-ncm'
    $lockedFoobar = Join-Path $root 'locked-foobar'
    $lockedProfile = Join-Path $root 'locked-profile'
    $lockedBetter = Join-Path $root 'locked-betterncm'
    $lockedApp = Join-Path $root 'locked-app'
    $lockedRuntime = Join-Path $lockedBetter 'plugins_runtime\NCMFoobarPCMBridge'
    $lockedComponentDir = Join-Path $lockedProfile 'user-components-x64\foo_ncm_pcm_bridge'
    New-Item -ItemType Directory -Path $lockedNcm, $lockedFoobar, $lockedComponentDir, (Join-Path $lockedBetter 'plugins'), $lockedRuntime | Out-Null
    Copy-Item -LiteralPath $NcmExe -Destination (Join-Path $lockedNcm 'cloudmusic.exe')
    Copy-Item -LiteralPath $FoobarExe -Destination (Join-Path $lockedFoobar 'foobar2000.exe')
    $lockedLoader = Join-Path $lockedNcm 'msimg32.dll'
    $lockedPlugin = Join-Path $lockedBetter 'plugins\NCMFoobarPCMBridge.plugin'
    $lockedComponent = Join-Path $lockedComponentDir 'foo_ncm_pcm_bridge.dll'
    [IO.File]::WriteAllText($lockedLoader, 'locked-test-loader', [Text.UTF8Encoding]::new($false))
    [IO.File]::WriteAllText($lockedPlugin, 'locked-test-plugin', [Text.UTF8Encoding]::new($false))
    [IO.File]::WriteAllText($lockedComponent, 'locked-test-component', [Text.UTF8Encoding]::new($false))
    $lockedLog = Join-Path $root 'locked-deployment.log'
    $lockedArgs = @(
        '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/NOCLOSEAPPLICATIONS', '/ALLOWTESTMODE=1',
        "/NCMPath=$lockedNcm", "/FoobarPath=$lockedFoobar", "/FoobarProfilePath=$lockedProfile",
        "/BetterNCMDataPath=$lockedBetter", "/DIR=$lockedApp", "/LOG=$lockedLog"
    )
    $lockStream = $null
    try {
        $lockStream = [IO.File]::Open($lockedComponent, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
        $lockedInstall = Start-Process -FilePath $setup -ArgumentList $lockedArgs -Wait -PassThru
    } finally {
        if ($null -ne $lockStream) { $lockStream.Dispose() }
    }
    Assert-True ($lockedInstall.ExitCode -ne 0) 'A locked component did not fail the installation.'
    Assert-True (-not (Test-Path -LiteralPath $testUninstallKey)) 'Failed deployment registered a Windows uninstall entry.'
    Assert-True ((Get-Content -Raw -LiteralPath $lockedLoader) -eq 'locked-test-loader') 'Failed deployment did not restore the original BetterNCM loader.'
    Assert-True ((Get-Content -Raw -LiteralPath $lockedPlugin) -eq 'locked-test-plugin') 'Failed deployment did not restore the original plugin package.'
    Assert-True ((Get-Content -Raw -LiteralPath $lockedComponent) -eq 'locked-test-component') 'Failed deployment changed the locked component.'
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $lockedRuntime 'main.js'))) 'Failed deployment left the plugin runtime behind.'
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $lockedRuntime 'manifest.json'))) 'Failed deployment left the plugin manifest behind.'
    $lockedState = Join-Path $lockedApp 'install-state.ini'
    if (Test-Path -LiteralPath $lockedState) {
        Assert-True (-not (Select-String -LiteralPath $lockedState -SimpleMatch 'Completed=1' -Quiet)) 'Failed deployment was marked complete.'
    }

    $unsupportedLog = Join-Path $root 'unsupported-consent.log'
    $unsupportedArgs = @(
        '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/ALLOWTESTMODE=1', '/ALLOWUNSUPPORTED=1',
        "/NCMPath=$wrongNcm", "/FoobarPath=$wrongFoobar", "/FoobarProfilePath=$wrongProfile",
        "/BetterNCMDataPath=$wrongBetter", "/DIR=$wrongApp", "/LOG=$unsupportedLog"
    )
    $unsupportedInstall = Start-Process -FilePath $setup -ArgumentList $unsupportedArgs -Wait -PassThru
    Assert-True ($unsupportedInstall.ExitCode -eq 0) "Explicit unsupported-version install failed with exit code $($unsupportedInstall.ExitCode)."
    Assert-True (Test-Path -LiteralPath (Join-Path $wrongApp 'install-state.ini')) 'Explicit unsupported-version install did not deploy.'
    $unsupportedUninstall = Start-Process -FilePath (Join-Path $wrongApp 'unins000.exe') -ArgumentList @(
        '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART'
    ) -Wait -PassThru
    Start-Sleep -Milliseconds 700
    Assert-True ($unsupportedUninstall.ExitCode -eq 0) 'Explicit unsupported-version test uninstall failed.'
    Assert-True (-not (Test-Path -LiteralPath $wrongApp)) 'Explicit unsupported-version test install was not removed.'

    $ncm = Join-Path $root 'ncm'
    $foobar = Join-Path $root 'foobar'
    $profile = Join-Path $root 'profile'
    $better = Join-Path $root 'betterncm'
    $app = Join-Path $root 'app'
    $runtime = Join-Path $better 'plugins_runtime\NCMFoobarPCMBridge'
    New-Item -ItemType Directory -Path $ncm, $foobar, $profile, (Join-Path $better 'plugins'), $runtime | Out-Null
    Copy-Item -LiteralPath $NcmExe -Destination (Join-Path $ncm 'cloudmusic.exe')
    Copy-Item -LiteralPath $FoobarExe -Destination (Join-Path $foobar 'foobar2000.exe')
    [IO.File]::WriteAllText((Join-Path $ncm 'msimg32.dll'), 'legacy-loader', [Text.UTF8Encoding]::new($false))
    [IO.File]::WriteAllText((Join-Path $better 'plugins\NCMFoobarPCMBridge.plugin'), 'legacy-plugin', [Text.UTF8Encoding]::new($false))
    Copy-Item -LiteralPath (Join-Path $repoRoot 'installer\build\payload\main.js') -Destination (Join-Path $runtime 'main.js')

    $installLog = Join-Path $root 'install.log'
    $installArgs = @(
        '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/ALLOWTESTMODE=1',
        "/NCMPath=$ncm", "/FoobarPath=$foobar", "/FoobarProfilePath=$profile",
        "/BetterNCMDataPath=$better", "/DIR=$app", "/LOG=$installLog"
    )
    $install = Start-Process -FilePath $setup -ArgumentList $installArgs -Wait -PassThru
    Assert-True ($install.ExitCode -eq 0) "Test install failed with exit code $($install.ExitCode)."
    Assert-True (Test-Path -LiteralPath $testUninstallKey) 'Windows uninstall entry was not registered.'
    Assert-True (Select-String -LiteralPath (Join-Path $app 'install-state.ini') -SimpleMatch 'Completed=1' -Quiet) 'Ownership manifest is incomplete.'
    Assert-True (Test-Path -LiteralPath (Join-Path $app 'tools\capture-audio-dropout.cmd')) 'Diagnostic command launcher was not installed.'
    Assert-True (Test-Path -LiteralPath (Join-Path $app 'tools\capture-audio-dropout.ps1')) 'Diagnostic capture script was not installed.'
    Assert-True (Test-Path -LiteralPath (Join-Path $app 'tools\FiosAudioDropout.wprp')) 'Diagnostic WPR profile was not installed.'

    $installedState = Join-Path $app 'install-state.ini'
    $installedComponent = Join-Path $profile 'user-components-x64\foo_ncm_pcm_bridge\foo_ncm_pcm_bridge.dll'
    $managedFiles = @(
        (Join-Path $ncm 'msimg32.dll'),
        (Join-Path $better 'plugins\NCMFoobarPCMBridge.plugin'),
        (Join-Path $runtime 'main.js'),
        (Join-Path $runtime 'manifest.json'),
        (Join-Path $runtime '.plugin.path.meta'),
        $installedComponent
    )
    $beforeUpgradeStateHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $installedState).Hash
    $beforeUpgradeHashes = @{}
    foreach ($managedFile in $managedFiles) {
        Assert-True (Test-Path -LiteralPath $managedFile) "Managed file missing before upgrade rollback test: $managedFile"
        $beforeUpgradeHashes[$managedFile] = (Get-FileHash -Algorithm SHA256 -LiteralPath $managedFile).Hash
    }
    $beforeUpgradeBackupHashes = @{}
    $backupRoot = Join-Path $app 'backups'
    if (Test-Path -LiteralPath $backupRoot) {
        foreach ($backupFile in Get-ChildItem -LiteralPath $backupRoot -File) {
            $beforeUpgradeBackupHashes[$backupFile.Name] = (Get-FileHash -Algorithm SHA256 -LiteralPath $backupFile.FullName).Hash
        }
    }

    $upgradeFailureLog = Join-Path $root 'upgrade-failure.log'
    $upgradeFailureArgs = @(
        '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/ALLOWTESTMODE=1', '/FAILDEPLOYAFTER=5',
        "/NCMPath=$ncm", "/FoobarPath=$foobar", "/FoobarProfilePath=$profile",
        "/BetterNCMDataPath=$better", "/DIR=$app", "/LOG=$upgradeFailureLog"
    )
    $upgradeFailure = Start-Process -FilePath $setup -ArgumentList $upgradeFailureArgs -Wait -PassThru
    Assert-True ($upgradeFailure.ExitCode -ne 0) 'Injected partial deployment did not fail the upgrade.'
    Assert-True (Select-String -LiteralPath $upgradeFailureLog -SimpleMatch 'Injected test failure after external file 5.' -Quiet) 'Upgrade test did not reach the injected partial-deployment failure.'
    Assert-True (Test-Path -LiteralPath $testUninstallKey) 'Failed upgrade removed the previous Windows uninstall entry.'
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $app 'upgrade-rollback'))) 'Successful transaction rollback left its temporary snapshot behind.'
    Assert-True ((Get-FileHash -Algorithm SHA256 -LiteralPath $installedState).Hash -eq $beforeUpgradeStateHash) 'Failed upgrade did not restore the previous ownership manifest.'
    foreach ($managedFile in $managedFiles) {
        Assert-True (Test-Path -LiteralPath $managedFile) "Failed upgrade removed the previous managed file: $managedFile"
        Assert-True ((Get-FileHash -Algorithm SHA256 -LiteralPath $managedFile).Hash -eq $beforeUpgradeHashes[$managedFile]) "Failed upgrade changed the previous managed file: $managedFile"
    }
    $afterUpgradeBackupFiles = if (Test-Path -LiteralPath $backupRoot) { @(Get-ChildItem -LiteralPath $backupRoot -File) } else { @() }
    Assert-True ($afterUpgradeBackupFiles.Count -eq $beforeUpgradeBackupHashes.Count) 'Failed upgrade changed the number of previous backups.'
    foreach ($backupFile in $afterUpgradeBackupFiles) {
        Assert-True ($beforeUpgradeBackupHashes.ContainsKey($backupFile.Name)) "Failed upgrade left an unknown backup: $($backupFile.Name)"
        Assert-True ((Get-FileHash -Algorithm SHA256 -LiteralPath $backupFile.FullName).Hash -eq $beforeUpgradeBackupHashes[$backupFile.Name]) "Failed upgrade changed the previous backup: $($backupFile.Name)"
    }

    $uninstallLog = Join-Path $root 'uninstall.log'
    $uninstall = Start-Process -FilePath (Join-Path $app 'unins000.exe') -ArgumentList @(
        '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=$uninstallLog"
    ) -Wait -PassThru
    Start-Sleep -Milliseconds 700
    Assert-True ($uninstall.ExitCode -eq 0) "Test uninstall failed with exit code $($uninstall.ExitCode)."
    Assert-True (-not (Test-Path -LiteralPath $testUninstallKey)) 'Windows uninstall entry remains after uninstall.'
    Assert-True ((Get-Content -Raw -LiteralPath (Join-Path $ncm 'msimg32.dll')) -eq 'legacy-loader') 'Original shared BetterNCM loader was not restored.'
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $better 'plugins\NCMFoobarPCMBridge.plugin'))) 'Adopted old plugin package remains.'
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $runtime 'main.js'))) 'Adopted project runtime file remains.'
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $runtime 'manifest.json'))) 'Installer-created plugin manifest remains.'
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $profile 'user-components-x64\foo_ncm_pcm_bridge\foo_ncm_pcm_bridge.dll'))) 'Installer-created component remains.'
    Assert-True (-not (Test-Path -LiteralPath $app)) 'Application directory remains after complete uninstall.'

    [pscustomobject]@{
        WrongVersionRejected = $true
        LockedDeploymentFailedAndRolledBack = $true
        WrongVersionCanContinueWithExplicitConsent = $true
        CompatibleInstallSucceeded = $true
        FailedUpgradePreservedPreviousInstall = $true
        WindowsUninstallRegistration = $true
        OriginalFilesRestored = $true
        CreatedFilesRemoved = $true
        Workspace = if ($KeepWorkspace) { $root } else { 'cleaned after successful test' }
    }
} finally {
    if (-not $KeepWorkspace -and (Test-Path -LiteralPath $root)) {
        Assert-SafeTestRoot $root
        Remove-Item -LiteralPath $root -Recurse -Force
    }
}
