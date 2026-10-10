# ！！！不要用，新版本有问题！！等我修复。。

# FiosLivetube-NCMtoFB

让网易云音乐 Windows 客户端继续作为操作界面，但把实际可听的音频交给 foobar2000 打开、解码并输出。

当前版本不传输网易云解码后的 PCM。BetterNCM 插件从网易云内部播放调用中取得当前音频源、音质级别与播放命令，通过本机 WebSocket 发给 foobar2000 组件；组件再调用 foobar2000 自己的输入解码器读取原始压缩流。网易云仍保留一个静音的“影子播放”会话，用于维持客户端 UI、播放进度和内部状态。

## 一键安装（推荐）

要求 Windows 10/11 x64。已验证并建议使用网易云音乐 `3.1.38.205386` x64 和 foobar2000 `2.25.10` x64。

1. 从 [v0.2.2 Release](https://github.com/fiocadny/FiosLivetube-NCMtoFB/releases/tag/v0.2.2) 下载 `FiosLivetube-NCMtoFB-0.2.2-setup.exe` 和 `SHA256SUMS.txt`，先核对 SHA-256。
2. 保存尚未落盘的播放器配置，然后运行安装器并允许 UAC 管理员权限。
3. 若检测到的播放器版本不同于已验证版本，请根据安装器提示选择取消或自行承担风险继续。
4. 安装完成后启动 foobar2000 和网易云音乐，直接在网易云界面点击播放。

> [!IMPORTANT]
> 若 foobar2000 使用 WASAPI Exclusive 或 ASIO 独占声卡，必须在网易云音乐的播放设置中手动选择另一张可用输出设备。两者使用同一张被独占的声卡时，网易云客户端可能因无法打开输出设备而不开始播放，桥接也就不会出声。

需要卸载时，请从 Windows“已安装的应用”或“程序和功能”中移除本项目。

当前预编译安装器没有 Authenticode 数字签名，首次运行可能出现 SmartScreen 提示。请只从本仓库的 GitHub Releases 下载，并以同一 Release 内的 `SHA256SUMS.txt` 为准；不信任预编译文件时可按后文自行构建。

## 已知的BUG
- 由于未知原因偶发部分情况下切歌时会出现刚开始没有声音的问题（约1-3s）
- 已知在播放时偶有断音问题（约1s内）

## 确定的边界
- 本项目不支持任何解灰，所有权限均来自网易云音乐NCM原生
- 本项目不支持网易云音乐NCM的环绕声、全景声等超过2声道的解码

## 0.2.2 工作状态

- 开发与构建基线：网易云音乐 `3.1.38.205386`、foobar2000 `2.25.10 x64`、Windows。
- 支持网易云暴露出的 HTTP/HTTPS 音频地址，以及普通的本地绝对路径。
- 在线签名地址由 foobar2000 的 HTTP 文件系统读取；插件只提供干净的格式提示，避免查询参数干扰 M4A/FLAC 等解码器选择。
- foobar2000 的实际输入解码器负责提供编码、码率、采样率、位深和声道信息；网易云传来的 `format` 只在解码器没有报告编码时作为后备值。
- 普通音质的 `audio_chunk` 不做重采样或声道转换，按源采样率直接进入 foobar2000 的 DSP/输出链。
- “超清母带”会话由 foobar2000 先解码网易云提供的 FLAC，再用 foobar2000 重采样器转换为 192 kHz 双声道浮点 PCM，最后调用本机网易云已安装的母带 AI 处理器；送入 foobar2000 DSP/输出链的实际音频块为 192 kHz。
- 母带适配器严格锁定已验证的网易云 `3.1.38.205386` DLL 与本机模型文件哈希；缺少文件、版本不符或初始化失败时自动退回原始 FLAC 解码，不会把普通音源伪装成 192 kHz。
- 播放、暂停、停止和拖动进度从网易云单向传给 foobar2000。
- 暂停立即生效；默认继续持有 foobar2000 输出设备 5 秒。5 秒内恢复直接继续，超时后停止 foobar2000 以释放独占设备；再次播放时从记录位置重开源。
- 切歌以独立会话标识隔离，不再残留上一首 PCM 队列；正常切歌与自动下一首期间不会短暂解除网易云静音。
- 活动播放列表中最多保留一个 `ncm-bridge://...` 临时项目。
- 切歌会先刷新当前音质对应的带签名资源地址，再向 foobar2000 交接；已修复 0.2.0 中超清母带切歌容易无声并报 403 的问题。
- LOAD 阶段保留旧播放项，直到新源实际 PLAY 时才交接；迟到 STOP 会复核网易云 UI 状态，降低普通音质切歌开头静音或误停的概率。

网易云内部接口不是公开稳定 API。其他网易云版本可能可用，但不能视为已经验证。

## 0.2.2 短暂断音修复与诊断

针对“foobar2000 波形连续，但实际声音偶发中断不到一秒”的问题，0.2.2 会就地吸收播放期间同曲同音质的重复 LOAD，避免无意义地释放并重建 foobar2000 输出流；真实换曲、音质或编码变化仍会正常重建解码链。版本同时提供默认关闭的跨层诊断：重启 foobar2000 后，双击安装目录或 release ZIP 内的 `tools\capture-audio-dropout.cmd`；听到断音时立即在抓取窗口按 Enter，即可在 `%LOCALAPPDATA%\FiosLivetube-NCMtoFB\diagnostics\captures` 生成诊断 ZIP。

抓取器不会保存 PCM 音频、歌曲内容或网易云的带签名资源 URL。完整使用方法、诊断包字段与判读规则见 [`docs/audio-dropout-diagnostics.md`](docs/audio-dropout-diagnostics.md)。

## 组成

- `betterncm-plugin/`：观察网易云 `audioplayer.load/play/pause/seek/stop`，发送曲目源、元数据和控制命令。
- `foobar-component/`：监听 `127.0.0.1:37391`，注册 `ncm-bridge://<session>` 输入，再把原始源交给 foobar2000 内置或已安装的输入解码器。
- `scripts/`：Windows 构建和发布包脚本。
- `docs/architecture.md`：线协议、播放状态机、静音策略和 5 秒释放逻辑。

组件 DLL 与 BetterNCM slug 中仍保留 `pcm_bridge` / `NCMFoobarPCMBridge` 旧名，以便从 0.1.0 平滑升级；自 0.2.0 起，数据通道已经不再传输 PCM。

## 手动安装

1. 先安装 BetterNCM 1.3.4。
2. 在 foobar2000 的 `Preferences > Components` 中安装 `foo_ncm_pcm_bridge-0.2.2.fb2k-component`，然后重启 foobar2000。
3. 通过 BetterNCM 的本地插件安装功能安装 `FiosLivetube-NCMtoFB-0.2.2.plugin`。若当前 BetterNCM 版本没有该入口，可把 `.plugin` 文件放入 BetterNCM 的 `plugins` 目录后重启网易云音乐。
4. 在插件设置中确认 foobar2000 可执行文件路径；“暂停后释放独占设备”默认是 `5000 ms`。

组件会静音 Windows 中的 `cloudmusic.exe` 音频会话，防止网易云影子播放与 foobar2000 重叠。关闭桥接、切换到不支持的源或 WebSocket 断开时，组件恢复这些会话原来的静音状态。

### foobar2000 独占输出

网易云客户端仍会创建自己的影子播放会话，因此必须能成功打开一张输出设备。若 foobar2000 使用 WASAPI Exclusive/ASIO 独占设备，请在网易云音乐中选择另一张可用输出设备，不要与 foobar2000 独占的设备相同。

暂停时 foobar2000 先保持独占设备约 5 秒；持续暂停超过该时间才执行停止并释放。等待时间可在 BetterNCM 插件设置中调整为 0–60000 ms。

普通音质下，桥接组件不会固定输出采样率。未启用重采样 DSP 时，WASAPI Exclusive/ASIO 会按 foobar2000 解码出的源采样率重新打开设备。“超清母带”成功启用时，组件实际输出 192 kHz PCM，foobar2000 状态信息和独占设备应切换到 192 kHz；若版本校验失败并回退，则仍显示并输出原始 FLAC 的真实采样率。部分声卡驱动的控制面板会在播放开始后延迟数秒才刷新采样率。

母带 AI 需要先积累约一秒处理窗口，开始播放、Seek 和暂停超时后重开时会比普通音质多出一段启动延迟。这是当前实现为了连续输出所保留的处理延迟，不会用静音块或重复块伪造数据。

## 从 0.1.0 升级

0.2.0 的 WebSocket 协议与 0.1.0 不兼容，必须同时升级 foobar2000 组件和 BetterNCM 插件。不要混用两个版本的附件。

升级后不再有“2 秒 PCM 预缓冲”“队列字节数”等 0.1.0 设置；网络缓冲、解码、DSP 和最终输出都由 foobar2000 负责。

## 构建

要求：

- Visual Studio 2022，安装“使用 C++ 的桌面开发”和 MSVC v142 build tools；
- Inno Setup 6（生成一键 EXE 安装器）；
- PowerShell 5.1 或更新版本；
- [foobar2000 SDK](https://www.foobar2000.org/SDK)，本项目验证的是 `2025-03-07` 版本。

把 SDK 解压到仓库的 `deps/foobar2000-sdk`，然后运行：

```powershell
.\scripts\build.ps1
.\scripts\package.ps1 -SkipBuild
```

也可以把 SDK 放在任意目录：

```powershell
.\scripts\package.ps1 -SdkRoot D:\dev\foobar2000-sdk
```

发布附件与 `SHA256SUMS.txt` 生成在 `dist/`。SDK 本身不会被打进源码包。

仅重建安装器可运行 `.\scripts\build-installer.ps1`；安装/卸载隔离验收使用测试构建：

```powershell
.\scripts\build-installer.ps1 -TestBuild
.\scripts\test-installer.ps1
```

已启动装有 0.2.2 组件的 foobar2000 时，可用 Node.js 检查 v2 WebSocket 握手：

```powershell
node .\tools\test-websocket.js
```

向脚本传入一个本地音频绝对路径或 HTTP/HTTPS 音频地址，会执行一次 PLAY → 短暂停恢复 → 超时释放 → 重开 → CLEAR 的人工集成测试：

```powershell
node .\tools\test-websocket.js "D:\Music\test.flac"
```

## 当前边界

- 这是单向桥接：foobar2000 自己的播放按钮、进度条和切歌操作不会反向控制网易云。
- 不同步歌单、歌词、封面或完整媒体库；只传当前曲目的基础元数据。
- 当前版本依赖网易云 `audioplayer.load` 暴露可直接读取的源。没有源、`orpheus:` 源和本地加密 `.ncm` 文件会退出桥接并保留网易云原声。
- “由 foobar2000 解码”不等于网易云完全停止内部解码；当前网易云仍运行静音的影子播放，以维持原生 UI 状态。
- 在线签名地址可能过期。暂停超过 5 秒后的重开若遇到地址失效，需要在网易云重新加载该曲目。
- 是否 bit-perfect 取决于源格式、foobar2000 解码器、DSP、ReplayGain 和输出设置。
- 若启用了 foobar2000 的重采样 DSP，声卡看到的是 DSP 输出采样率而非音源采样率；桥接组件不会越过或修改用户的 DSP 配置。
- “超清母带”例外地包含一次明确的 192 kHz 重采样和网易云母带 AI 处理，因此不属于原始 FLAC 的 bit-perfect 直通；普通音质路径仍不经过这条处理链。
- 母带功能依赖用户电脑上合法安装的网易云 DLL 与模型。本仓库及发布附件不包含、提取或再分发这些专有文件；网易云升级后若文件哈希变化，组件会安全回退，等待项目适配新版本。
- 只监听回环地址，但 URL 中的固定标记是公开协议字段，不是身份认证。详见 `SECURITY.md`。

## 参考与许可

BetterNCM 播放模块定位与订阅思路参考了 [InfLink-rs](https://github.com/apoint123/inflink-rs)；把外部源再交给 foobar2000 输入解码器的结构参考了 [fb2k-qobuz](https://github.com/Chocobo1/fb2k_qobuz) 与 [foo_input_nemuc](https://github.com/hozuki/foo_input_nemuc)。

本项目采用 `GPL-3.0-only`；foobar2000 SDK 与 PFC 的许可证见 `THIRD_PARTY_NOTICES.md`。

网易云音乐、BetterNCM 与 foobar2000 均为各自权利人的商标或项目；本项目与这些权利人无隶属或背书关系。
