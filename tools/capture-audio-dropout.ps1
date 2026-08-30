# SPDX-License-Identifier: GPL-3.0-only
[CmdletBinding()]
param(
    [ValidateSet('Capture', 'Stop', 'Status')]
    [string] $Action = 'Capture',
    [ValidateRange(0, 300)]
    [int] $AutoStopSeconds = 0
)

$ErrorActionPreference = 'Stop'
$diagnosticsRoot = Join-Path $env:LOCALAPPDATA 'FiosLivetube-NCMtoFB\diagnostics'
$capturesRoot = Join-Path $diagnosticsRoot 'captures'
$markerPath = Join-Path $diagnosticsRoot 'capture.active'
$statePath = Join-Path $diagnosticsRoot 'capture-state.json'
$bridgeLogPath = Join-Path $diagnosticsRoot 'bridge-events.jsonl'
$wprProfilePath = Join-Path $PSScriptRoot 'FiosAudioDropout.wprp'

trap {
    $message = ($_ | Out-String).Trim()
    try {
        New-Item -ItemType Directory -Path $diagnosticsRoot -Force | Out-Null
        [IO.File]::WriteAllText(
            (Join-Path $diagnosticsRoot 'last-error.txt'),
            $message + "`r`n",
            [Text.UTF8Encoding]::new($false))
    } catch {}
    Write-Host "`n断音抓取器启动失败：" -ForegroundColor Red
    Write-Host $message
    [void] (Read-Host '按 Enter 关闭')
    exit 1
}

function Test-IsAdministrator {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [Security.Principal.WindowsPrincipal]::new($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Restart-Elevated {
    # Use the inbox Windows PowerShell host for elevation. A pwsh.exe found in
    # an application-private runtime may not be visible on the elevated PATH.
    $hostExe = Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $arguments = @(
        '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File',
        ('"{0}"' -f $PSCommandPath), '-Action', $Action,
        '-AutoStopSeconds', $AutoStopSeconds
    )
    Start-Process -FilePath $hostExe -ArgumentList $arguments -Verb RunAs | Out-Null
}

function Invoke-Wpr {
    param([Parameter(Mandatory)][string[]] $Arguments)
    $text = (& "$env:WINDIR\System32\wpr.exe" @Arguments 2>&1 | Out-String).Trim()
    [pscustomobject]@{ ExitCode = $LASTEXITCODE; Text = $text }
}

function Get-WprState {
    $result = Invoke-Wpr -Arguments @('-status')
    $notRecording = $result.Text -match '(?i)not\s+recording|未.*记录|没有.*记录|未在.*录制|没有.*录制'
    [pscustomobject]@{
        ExitCode = $result.ExitCode
        Text = $result.Text
        IsRecording = -not $notRecording
    }
}

function Write-Utf8NoBom {
    param(
        [Parameter(Mandatory)][string] $Path,
        [Parameter(Mandatory)][AllowEmptyString()][string] $Text
    )
    [IO.File]::WriteAllText($Path, $Text, [Text.UTF8Encoding]::new($false))
}

function Save-Json {
    param([Parameter(Mandatory)][string] $Path, [Parameter(Mandatory)] $Value)
    Write-Utf8NoBom -Path $Path -Text (ConvertTo-Json -InputObject $Value -Depth 8)
}

function Read-CaptureState {
    if (-not (Test-Path -LiteralPath $statePath)) { return $null }
    try {
        Get-Content -LiteralPath $statePath -Raw | ConvertFrom-Json
    } catch {
        throw "诊断状态文件已损坏，未执行可能影响其他 WPR 会话的操作：$statePath"
    }
}

function Get-ExecutableSnapshot {
    $items = @()
    foreach ($name in @('foobar2000', 'cloudmusic')) {
        foreach ($process in @(Get-Process -Name $name -ErrorAction SilentlyContinue)) {
            $path = $null
            $version = $null
            try { $path = $process.Path } catch {}
            if ($path -and (Test-Path -LiteralPath $path)) {
                try { $version = (Get-Item -LiteralPath $path).VersionInfo.FileVersion } catch {}
            }
            $items += [ordered]@{
                name = $process.ProcessName
                pid = $process.Id
                path = $path
                file_version = $version
                start_time_utc = try { $process.StartTime.ToUniversalTime().ToString('o') } catch { $null }
            }
        }
    }
    return $items
}

function Save-EnvironmentSnapshot {
    param([Parameter(Mandatory)][string] $CaptureDirectory)
    $windows = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion'
    $services = foreach ($name in @('Audiosrv', 'AudioEndpointBuilder', 'MMCSS')) {
        $service = Get-Service -Name $name -ErrorAction SilentlyContinue
        if ($service) {
            [ordered]@{ name = $service.Name; status = $service.Status.ToString(); start_type = $service.StartType.ToString() }
        }
    }
    $soundDevices = @(Get-CimInstance Win32_SoundDevice -ErrorAction SilentlyContinue |
        Select-Object Name, Manufacturer, Status, PNPDeviceID)
    $mediaDrivers = @(Get-CimInstance Win32_PnPSignedDriver -ErrorAction SilentlyContinue |
        Where-Object DeviceClass -eq 'MEDIA' |
        Select-Object DeviceName, Manufacturer, DriverProviderName, DriverVersion,
            DriverDate, InfName, DeviceID)

    $snapshot = [ordered]@{
        captured_utc = [DateTime]::UtcNow.ToString('o')
        computer_name = $env:COMPUTERNAME
        os = [ordered]@{
            product_name = $windows.ProductName
            display_version = $windows.DisplayVersion
            current_build = $windows.CurrentBuild
            ubr = $windows.UBR
        }
        processes = @(Get-ExecutableSnapshot)
        audio_services = @($services)
        sound_devices = $soundDevices
        media_drivers = $mediaDrivers
    }
    Save-Json -Path (Join-Path $CaptureDirectory 'environment.json') -Value $snapshot
}

function Copy-BridgeLogTail {
    param(
        [Parameter(Mandatory)][string] $Destination,
        [long] $Offset = 0
    )
    if (-not (Test-Path -LiteralPath $bridgeLogPath)) {
        Write-Utf8NoBom -Path $Destination -Text ''
        return
    }
    $input = [IO.File]::Open($bridgeLogPath, [IO.FileMode]::Open,
        [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete)
    try {
        if ($Offset -lt 0 -or $Offset -gt $input.Length) { $Offset = 0 }
        [void] $input.Seek($Offset, [IO.SeekOrigin]::Begin)
        $output = [IO.File]::Open($Destination, [IO.FileMode]::Create,
            [IO.FileAccess]::Write, [IO.FileShare]::Read)
        try { $input.CopyTo($output) } finally { $output.Dispose() }
    } finally {
        $input.Dispose()
    }
}

function Save-RelevantEvents {
    param(
        [Parameter(Mandatory)][string] $CaptureDirectory,
        [Parameter(Mandatory)][DateTime] $StartUtc,
        [Parameter(Mandatory)][DateTime] $EndUtc
    )
    $events = @()
    foreach ($logName in @('System', 'Application')) {
        try {
            $events += Get-WinEvent -FilterHashtable @{
                LogName = $logName
                StartTime = $StartUtc.ToLocalTime()
                EndTime = $EndUtc.ToLocalTime()
            } -ErrorAction Stop | Where-Object {
                $_.Level -le 3 -or
                $_.ProviderName -match '(?i)audio|mmcss|wasapi|pnp|driver|foobar|cloudmusic'
            } | Select-Object @{n='time_utc';e={$_.TimeCreated.ToUniversalTime().ToString('o')}},
                LogName, Id, LevelDisplayName, ProviderName, Message
        } catch {
            $events += [pscustomobject]@{
                time_utc = [DateTime]::UtcNow.ToString('o')
                LogName = $logName
                Id = -1
                LevelDisplayName = 'CaptureError'
                ProviderName = 'FiosLivetube diagnostic tool'
                Message = $_.Exception.Message
            }
        }
    }
    Save-Json -Path (Join-Path $CaptureDirectory 'windows-events.json') -Value @($events)
}

function Save-TimelineExcerpt {
    param(
        [Parameter(Mandatory)][string] $CaptureDirectory,
        [Parameter(Mandatory)] $DropoutMarker
    )
    $path = Join-Path $CaptureDirectory 'bridge-events.jsonl'
    $events = @()
    if (Test-Path -LiteralPath $path) {
        foreach ($line in Get-Content -LiteralPath $path -ErrorAction SilentlyContinue) {
            if ([string]::IsNullOrWhiteSpace($line)) { continue }
            try {
                $event = $line | ConvertFrom-Json
                $frequency = if ($event.qpc_frequency) {
                    [double] $event.qpc_frequency
                } else {
                    [double] $DropoutMarker.qpc_frequency
                }
                if ($frequency -le 0) { continue }
                $deltaMs = ([double] $event.qpc - [double] $DropoutMarker.qpc) * 1000.0 / $frequency
                if ($deltaMs -ge -15000 -and $deltaMs -le 3000) {
                    $event | Add-Member -NotePropertyName delta_from_report_ms `
                        -NotePropertyValue ([Math]::Round($deltaMs, 3)) -Force
                    $events += $event
                }
            } catch {}
        }
    }
    $events = @($events | Sort-Object qpc)
    Save-Json -Path (Join-Path $CaptureDirectory 'timeline-near-dropout.json') -Value $events

    $lines = [Collections.Generic.List[string]]::new()
    $lines.Add('FiosLivetube 0.2.2 quick dropout summary')
    $lines.Add(('Reported UTC: {0}' -f $DropoutMarker.utc))
    foreach ($category in @('decoder', 'foobar-output')) {
        $window = $events | Where-Object {
            $_.category -eq $category -and $_.event -eq 'audio_window' -and
            [Math]::Abs([double] $_.delta_from_report_ms) -le 2500
        } | Sort-Object @{e={[Math]::Abs([double] $_.delta_from_report_ms)}} | Select-Object -First 1
        if ($window) {
            $lines.Add(('{0}: delta={1} ms, wall={2} ms, audio={3} ms, max-gap={4} ms, ' +
                'gap-excess={5} ms, peak={6}, rms={7}, near-zero={8}') -f
                $category, $window.delta_from_report_ms, $window.wall_ms, $window.audio_ms,
                $window.max_callback_gap_ms, $window.max_callback_gap_excess_ms,
                $window.peak, $window.rms, $window.near_zero_fraction)
        } else {
            $lines.Add("${category}: no audio_window within 2.5 seconds of the report")
        }
    }
    $controlEvents = @($events | Where-Object {
        $_.category -in @('bridge', 'foobar', 'audio-session') -and
        [double] $_.delta_from_report_ms -ge -5000
    })
    $lines.Add(('Control/session events in the preceding 5 seconds: {0}' -f $controlEvents.Count))
    foreach ($event in $controlEvents) {
        $lines.Add(('  {0} ms  {1}/{2}' -f $event.delta_from_report_ms,
            $event.category, $event.event))
    }
    Write-Utf8NoBom -Path (Join-Path $CaptureDirectory 'quick-summary.txt') `
        -Text (($lines -join "`r`n") + "`r`n")
}

function New-DiagnosticArchive {
    param([Parameter(Mandatory)][string] $CaptureDirectory)
    $archive = "$CaptureDirectory.zip"
    if (Test-Path -LiteralPath $archive) { Remove-Item -LiteralPath $archive -Force }
    Compress-Archive -Path (Join-Path $CaptureDirectory '*') -DestinationPath $archive -CompressionLevel Optimal
    return $archive
}

function Complete-Capture {
    param(
        [Parameter(Mandatory)] $State,
        [switch] $ReportedDropout
    )
    $captureDirectory = [string] $State.capture_directory
    if (-not (Test-Path -LiteralPath $captureDirectory)) {
        throw "诊断目录不存在，拒绝停止未知的 WPR 会话：$captureDirectory"
    }

    $endUtc = [DateTime]::UtcNow
    $marker = [ordered]@{
        kind = if ($ReportedDropout) { 'user_reported_dropout' } else { 'manual_recovery_stop' }
        utc = $endUtc.ToString('o')
        qpc = [Diagnostics.Stopwatch]::GetTimestamp()
        qpc_frequency = [Diagnostics.Stopwatch]::Frequency
    }
    Save-Json -Path (Join-Path $captureDirectory 'reported-dropout.json') -Value $marker

    $etlPath = Join-Path $captureDirectory 'audio-glitch.etl'
    $stop = Invoke-Wpr -Arguments @(
        '-stop', $etlPath,
        'FiosLivetube NCM to foobar2000 audible dropout capture',
        '-skipPdbGen', '-compress'
    )
    Write-Utf8NoBom -Path (Join-Path $captureDirectory 'wpr-stop.txt') -Text $stop.Text

    if (Test-Path -LiteralPath $markerPath) { Remove-Item -LiteralPath $markerPath -Force }
    Start-Sleep -Milliseconds 700
    Copy-BridgeLogTail -Destination (Join-Path $captureDirectory 'bridge-events.jsonl') `
        -Offset ([long] $State.bridge_log_offset)
    Save-TimelineExcerpt -CaptureDirectory $captureDirectory -DropoutMarker ([pscustomobject] $marker)
    Save-RelevantEvents -CaptureDirectory $captureDirectory `
        -StartUtc ([DateTime]::Parse([string] $State.start_utc).ToUniversalTime()) `
        -EndUtc $endUtc

    $files = foreach ($file in Get-ChildItem -LiteralPath $captureDirectory -File) {
        [ordered]@{
            name = $file.Name
            bytes = $file.Length
            sha256 = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        }
    }
    $manifest = [ordered]@{
        schema = 1
        capture_id = $State.capture_id
        start_utc = $State.start_utc
        reported_utc = $endUtc.ToString('o')
        wpr_stop_exit_code = $stop.ExitCode
        contains_audio_payload = $false
        contains_source_urls = $false
        files = @($files)
    }
    Save-Json -Path (Join-Path $captureDirectory 'manifest.json') -Value $manifest

    if ($stop.ExitCode -eq 0) {
        if (Test-Path -LiteralPath $statePath) { Remove-Item -LiteralPath $statePath -Force }
    } else {
        Write-Warning "WPR 停止返回代码 $($stop.ExitCode)。状态文件被保留，避免误判其他 WPR 会话。"
    }

    try {
        $archive = New-DiagnosticArchive -CaptureDirectory $captureDirectory
        Write-Host "`n诊断包已生成：" -ForegroundColor Green
        Write-Host $archive -ForegroundColor Cyan
    } catch {
        Write-Warning "压缩失败，未压缩的诊断目录仍然完整：$captureDirectory"
        Write-Warning $_.Exception.Message
    }
}

if ($Action -in @('Capture', 'Stop') -and -not (Test-IsAdministrator)) {
    Write-Host '需要管理员权限启动 Windows 音频 ETW，正在请求 UAC…'
    Restart-Elevated
    return
}

New-Item -ItemType Directory -Path $diagnosticsRoot, $capturesRoot -Force | Out-Null

if ($Action -eq 'Status') {
    $state = Read-CaptureState
    if (Test-IsAdministrator) {
        $wpr = Get-WprState
    } else {
        $wpr = [pscustomobject]@{
            IsRecording = if ($state) { [bool] $state.wpr_started } else { $null }
            Text = '非管理员进程不能可靠查看提升权限的 WPR 会话；此处优先显示本工具的所有权状态。'
        }
    }
    [pscustomobject]@{
        ToolOwnsCapture = $null -ne $state
        CaptureId = if ($state) { $state.capture_id } else { $null }
        CaptureDirectory = if ($state) { $state.capture_directory } else { $null }
        MarkerPresent = Test-Path -LiteralPath $markerPath
        WprIsRecording = $wpr.IsRecording
        WprStatus = $wpr.Text
    } | Format-List
    return
}

if ($Action -eq 'Stop') {
    $state = Read-CaptureState
    if (-not $state) {
        throw '没有由本工具启动的诊断会话；为避免停止其他程序的 WPR，会话未作改动。'
    }
    Complete-Capture -State $state
    return
}

if (Read-CaptureState) {
    throw "已有本工具的诊断会话。请先运行 -Action Stop，或检查：$statePath"
}
$lastErrorPath = Join-Path $diagnosticsRoot 'last-error.txt'
if (Test-Path -LiteralPath $lastErrorPath) { Remove-Item -LiteralPath $lastErrorPath -Force }
$wpr = Get-WprState
if ($wpr.IsRecording) {
    throw "检测到已有 WPR 会话。为避免破坏其他跟踪，本工具拒绝启动。`n$($wpr.Text)"
}

$captureId = '{0}-{1}' -f (Get-Date -Format 'yyyyMMdd-HHmmss'), ([Guid]::NewGuid().ToString('N').Substring(0, 8))
$captureDirectory = Join-Path $capturesRoot $captureId
New-Item -ItemType Directory -Path $captureDirectory -Force | Out-Null
$bridgeOffset = if (Test-Path -LiteralPath $bridgeLogPath) {
    (Get-Item -LiteralPath $bridgeLogPath).Length
} else { 0 }
$startUtc = [DateTime]::UtcNow
$state = [ordered]@{
    schema = 1
    capture_id = $captureId
    capture_directory = $captureDirectory
    start_utc = $startUtc.ToString('o')
    start_qpc = [Diagnostics.Stopwatch]::GetTimestamp()
    qpc_frequency = [Diagnostics.Stopwatch]::Frequency
    bridge_log_offset = $bridgeOffset
    wpr_started = $false
}
Save-EnvironmentSnapshot -CaptureDirectory $captureDirectory
Write-Utf8NoBom -Path (Join-Path $captureDirectory 'wpr-preflight.txt') -Text $wpr.Text
Save-Json -Path $statePath -Value $state

$started = Invoke-Wpr -Arguments @('-start', ("{0}!FiosAudioDropout.Light" -f $wprProfilePath))
Write-Utf8NoBom -Path (Join-Path $captureDirectory 'wpr-start.txt') -Text $started.Text
if ($started.ExitCode -ne 0) {
    if (Test-Path -LiteralPath $statePath) { Remove-Item -LiteralPath $statePath -Force }
    throw "WPR Audio 跟踪启动失败（代码 $($started.ExitCode)）：`n$($started.Text)"
}

$state.wpr_started = $true
Save-Json -Path $statePath -Value $state
Save-Json -Path $markerPath -Value ([ordered]@{
    capture_id = $captureId
    start_utc = $state.start_utc
})

$componentAcknowledged = $false
$acknowledgeDeadline = [DateTime]::UtcNow.AddSeconds(2)
while ([DateTime]::UtcNow -lt $acknowledgeDeadline) {
    if ((Test-Path -LiteralPath $bridgeLogPath) -and
        (Get-Item -LiteralPath $bridgeLogPath).Length -gt $bridgeOffset) {
        $componentAcknowledged = $true
        break
    }
    Start-Sleep -Milliseconds 100
}
Write-Utf8NoBom -Path (Join-Path $captureDirectory 'component-status.txt') -Text (
    if ($componentAcknowledged) {
        "foobar2000 component acknowledged the capture marker.`r`n"
    } else {
        "No component acknowledgement within 2 seconds; ETW capture remains active.`r`n"
    })

Clear-Host
Write-Host 'FiosLivetube 0.2.2 断音抓取正在运行' -ForegroundColor Green
Write-Host 'Windows 音频 ETW 使用内存环形缓冲，不会持续写入巨大文件。'
if (-not $componentAcknowledged) {
    Write-Host '组件时间线暂未响应；系统级 ETW 仍会完整抓取断音。' -ForegroundColor Yellow
}
Write-Host '请保持网易云音乐和 foobar2000 正常播放。'
Write-Host "听到短暂断音后，立刻回到此窗口按 Enter。" -ForegroundColor Yellow
Write-Host '不要在没有出现故障时长时间放置；如需恢复，可重新运行本脚本并使用 -Action Stop。'

$reported = $false
try {
    if ($AutoStopSeconds -gt 0) {
        Start-Sleep -Seconds $AutoStopSeconds
    } else {
        [void] (Read-Host)
        $reported = $true
    }
} finally {
    Complete-Capture -State ([pscustomobject] $state) -ReportedDropout:$reported
}
