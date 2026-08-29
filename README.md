# FiosLivetube-NCMtoFB

把网易云音乐 Windows 客户端解码后的实时 PCM 单向送入 foobar2000 播放引擎。

网易云音乐继续负责界面、登录、曲库、播放列表、播放/暂停、上一首和下一首；foobar2000 负责 DSP、音量与最终音频输出。本项目不解析歌曲地址、不解密 NCM 文件，也不做播放列表同步。

## 工作状态

- 已验证环境：网易云音乐 `3.1.38.205386`、foobar2000 `2.25.10 x64`、Windows。
- PCM 格式：48 kHz、signed 16-bit little-endian、双声道。
- 默认预缓冲 2 秒真实 PCM，最大队列 12 秒；队列暂时耗尽时阻塞等待，不插入静音片段。
- 首次出声会有约 2 秒额外延迟，这是为了抵抗网易云 PCM 回调抖动。

网易云内部接口不是公开稳定 API。其他版本可能可用，但不能视为已经验证。

## 组成

- `betterncm-plugin/`：BetterNCM 插件，订阅网易云内部 `AudioPlayer` 的 PCM 回调，通过本机 WebSocket 发送原始 PCM。
- `foobar-component/`：foobar2000 x64 输入组件，在 `127.0.0.1:37391` 接收 PCM，并注册 `ncm-pcm://live` 输入。
- `scripts/`：Windows 构建和发布包脚本。
- `docs/architecture.md`：数据流、缓冲策略和协议说明。

## 安装

需要 Windows 10/11 x64、foobar2000 v2 x64、网易云音乐 v3 和 BetterNCM。

当前预编译附件没有 Authenticode 数字签名。请只从项目自己的 GitHub Releases 下载，并用同一 Release 中的 `SHA256SUMS.txt` 核对文件哈希；不信任预编译文件时可按下文自行构建。

1. 在 foobar2000 的 `Preferences > Components` 中安装 `foo_ncm_pcm_bridge-0.1.0.fb2k-component`，然后重启 foobar2000。
2. 通过 BetterNCM 的本地插件安装功能安装 `FiosLivetube-NCMtoFB-0.1.0.plugin`。若当前 BetterNCM 版本没有该入口，可把 `.plugin` 文件放入 BetterNCM 的 `plugins` 目录后重启网易云音乐。
3. 在插件设置中确认 foobar2000 可执行文件路径。
4. 直接在网易云音乐界面点击播放。插件会连接或启动 foobar2000，随后由 foobar2000 输出声音。

连接建立时，foobar2000 组件会临时静音 Windows 中的 `cloudmusic.exe` 音频会话，防止网易云原声与 foobar2000 重叠；断开连接时恢复这些会话原来的静音状态。

### foobar2000 独占输出

如果 foobar2000 使用 WASAPI Exclusive/ASIO 独占一张声卡，网易云音乐仍需要成功打开自己的输出设备，才会开始产生 PCM。请在网易云音乐中选择另一张可用输出设备，不要与 foobar2000 独占的设备相同。

这不是桥接故障：建立连接后，组件仍会静音网易云的 Windows 音频会话，实际听到的声音只经过 foobar2000。

## 构建

要求：

- Visual Studio 2022，安装“使用 C++ 的桌面开发”和 MSVC v142 build tools；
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

## 当前边界

- 只传输音频，不同步歌名、封面、歌词、播放列表或进度条。
- foobar2000 中的暂停、切歌和进度条不反向控制网易云音乐。
- 不传输时间戳；切歌时可能短暂听到缓冲区中的上一首内容。
- 不保证无损或 bit-perfect：PCM 固定为 48 kHz / 16-bit / 双声道，并会经过 foobar2000 的 DSP/输出链。
- 只监听回环地址，但 URL 中的固定标记是公开协议字段，不是身份认证。详见 `SECURITY.md`。

## 参考与许可

BetterNCM PCM 捕获与单例订阅思路参考了 [InfLink-rs](https://github.com/apoint123/inflink-rs)。本项目采用 `GPL-3.0-only`；foobar2000 SDK 与 PFC 的许可证见 `THIRD_PARTY_NOTICES.md`。

网易云音乐、BetterNCM 与 foobar2000 均为各自权利人的商标或项目；本项目与这些权利人无隶属或背书关系。
