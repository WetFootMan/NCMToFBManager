# 0.2.2 短暂断音诊断

此工具用于捕获“foobar2000 波形连续，但实际声音短暂中断后自行恢复”的偶发故障。它不是传统网络抓包器；重点是检查 foobar2000 输出端、Windows 音频引擎、WASAPI/ASIO 设备和驱动链路。

## 使用方法

1. 使用包含 0.2.2 诊断代码的 `foo_ncm_pcm_bridge.dll`，重启 foobar2000。
2. 双击 `tools\capture-audio-dropout.cmd`，同意管理员权限请求。
3. 保持网易云音乐与 foobar2000 正常播放。
4. 听到短暂断音后，立刻回到抓取窗口按 Enter。
5. 抓取器会在 `%LOCALAPPDATA%\FiosLivetube-NCMtoFB\diagnostics\captures` 生成 ZIP 诊断包。

如果抓取窗口意外关闭，可以用管理员 PowerShell 执行：

```powershell
.\tools\capture-audio-dropout.ps1 -Action Stop
```

查看当前状态：

```powershell
.\tools\capture-audio-dropout.ps1 -Action Status
```

## 诊断包内容

- `audio-glitch.etl`：由 Windows 自带 WPR 记录的定界环形 ETW 跟踪，包含音频引擎、MMCSS、线程调度、DPC/中断与驱动框架事件。
- `bridge-events.jsonl`：桥接命令、解码块、foobar 输出块和播放状态的高精度时间线。
- `reported-dropout.json`：用户按 Enter 的 UTC/QPC 故障标记。
- `component-status.txt`：foobar2000 组件是否在两秒内确认诊断标记；未确认不影响系统 ETW 抓取。
- `environment.json`：Windows、音频设备、驱动、宿主进程与音频服务快照。
- `windows-events.json`：抓取期间的相关 Windows 事件。
- `manifest.json`：文件大小、SHA-256 与抓取元数据。

组件只在 `%LOCALAPPDATA%\FiosLivetube-NCMtoFB\diagnostics\capture.active` 存在时记录诊断时间线。默认播放不启用诊断。

诊断包不保存 PCM 音频、歌曲内容或网易云音乐的带签名资源 URL；输出块仅保存时间间隔和振幅统计值。环境快照会包含本机名、设备名、驱动版本、进程路径等排障信息，公开上传前应自行检查。

## 判读原则

- `decoder` 出现长间隔：源读取或解码链路可能饥饿。
- `decoder` 连续、`foobar-output` 出现长间隔：DSP/foobar 输出调度链路可疑。
- 两者连续且 `foobar-output` 同期为非静音，ETW 报告 glitch：Windows 音频引擎、独占端点或驱动链路可疑。
- `foobar-output` 同期样本接近全零：声音中断发生在送入设备之前，需要继续追查 DSP、音量或播放状态事件。
