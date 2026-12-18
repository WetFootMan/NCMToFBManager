# FiosLivetube-NCMtoFB（NCM → Foobar 音频桥接控制台 0.2.3）

让网易云音乐 Windows 客户端继续作为操作界面，将原始音频源、音质级别与播放控制单向转交给 foobar2000 打开、解码并输出（支持 WASAPI 独占、ASIO 与高规格输出），并配套绿色单文件桌面控制台管理部署、热启停、独占音量调节与静音修复。

---

## 项目来源、引用与致谢

本项目基于开源上游仓库 [**FiosLivetube-NCMtoFB**](https://github.com/fiocadny/FiosLivetube-NCMtoFB)（作者：**fiocadny**，采用 `GPL-3.0-only` 协议）进行维护与增强开发。

衷心感谢原作者 **fiocadny** 在整体桥接架构上的原创工作，包括 BetterNCM 播放源捕获、Loopback WebSocket 协议设计、foobar2000 原生输入解码桥接、192 kHz 超清母带本地适配以及 WPR 跨层断音诊断体系。

同时感谢并引用以下开源项目与基础组件（详细许可声明见 [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md)）：

- **[FiosLivetube-NCMtoFB](https://github.com/fiocadny/FiosLivetube-NCMtoFB)**（`GPL-3.0-only`）：本项目代码基底与核心桥接架构来源。
- **[BetterNCM (v1.3.4)](https://github.com/std-microblock/chromatic/tree/1.3.4)**（`GPL-3.0`）：网易云音乐客户端插件加载器（`BetterNCMII.dll`）。
- **[InfLink-rs](https://github.com/apoint123/inflink-rs)**（`GPL-3.0-only`）：BetterNCM 播放模块定位与订阅思路参考来源。
- **[fb2k-qobuz](https://github.com/Chocobo1/fb2k_qobuz)** 与 **[foo_input_nemuc](https://github.com/hozuki/foo_input_nemuc)**：将外部音频源转交 foobar2000 输入解码器的结构参考。
- **[foobar2000 2.x SDK](https://www.foobar2000.org/SDK) & PFC**：Peter Pawlowski 提供的 foobar2000 组件开发套件（构建时依赖 `2025-03-07` SDK，未随源码仓库分发）。

---

## 0.2.3 版本核心特性

在原版 `0.2.2` 核心解码桥接的基础上，当前版本重点完善了图形控制台、日常热启停体验、独占模式音量控制与老版本兼容性：

- **深色 Hi-Fi 桌面控制台（`NcmToFBManager.exe`）**：基于 .NET Framework 4.x WinForms 构建的绿色单文件管理器（侧边栏导航、状态卡片、40 段 LED 实时电平表），内置 `BetterNCMII.dll`、`NCMFoobarPCMBridge` 插件、`foo_ncm_pcm_bridge.dll` 与 WPR 诊断脚本。
- **安装一次、随时热启停**：采用 `bridge.disabled` 状态标记与控制端口 `127.0.0.1:37392`（`ENABLE 0|1`）实现秒级启用/停用桥接，无需反复删除插件或重启播放器；支持“启动自动启用、关闭自动停用并恢复网易云原声”。
- **独占模式（WASAPI Exclusive / ASIO）主音量旋钮**：
  - 控制台主旋钮可直接调节 foobar2000 内部数字音量（dB），跨过系统混音器在独占/ASIO 下依然有效；
  - 实时显示数字电平（dBFS）与可校准的参考听音分贝（SPL dB）估算；
  - 默认开启 **“锁定旋钮音量”**（组件侧 `LOCKVOL` 守护 + 防抖冷却），防止切歌或从任务栏恢复 foobar2000 窗口时音量被重置回 100%。
- **网易云静音修复与关联关闭保护**：
  - 通过多端点 CoreAudio 会话恢复与 Windows 持久化策略静音清理修复退出后网易云无声问题；
  - 提供一键 **“解除网易云静音”**；支持可选联动关闭（先关闭 `foobar2000` 再关闭 `cloudmusic`）。
- **兼容更多版本与环境**：
  - 默认允许各类网易云音乐与 foobar2000 版本直接桥接，移除冗余版本校验拦截弹窗；
  - C++ 组件构建启用 `_DISABLE_CONSTEXPR_MUTEX_CONSTRUCTOR`（见 `foobar-component/compat-crt.props`），修复 foobar2000 2.1.5.0 等携带较旧 `MSVCP140.dll` 版本启动时的崩溃问题。

---

## 快速使用（推荐单文件发布包）

### 运行前提

- **操作系统**：64 位 Windows 10 / Windows 11
- **播放器**：64 位网易云音乐 Windows 客户端、64 位 foobar2000 2.x
- **运行库**：`NcmToFBManager.exe` 为绿色单文件，未内嵌微软 VC++ 安装包。如极少数精简版系统提示缺少 `MSVCP140.dll` / `VCRUNTIME140.dll`，请安装微软官方 [`VC_redist.x64.exe`](https://aka.ms/vc14/vc_redist.x64.exe)。

### 使用步骤

1. 从 [GitHub Releases](https://github.com/WetFootMan/NCMToFBManager/releases) 下载 **`NcmToFBManager-0.2.3-win-x64.zip`**，并对照同页面 **`SHA256SUMS.txt`** 核对 SHA-256 哈希。
2. 解压后右键以管理员身份运行 **`NcmToFBManager.exe`**（首次部署需要向播放器目录写入文件）。
3. 进入左侧 **“设置”** 页确认网易云音乐与 foobar2000 路径（支持自动检测及便携版 foobar2000）。
4. 回到 **“控制台”** 点击 **“安装并启用桥接”**；部署完成后文件常驻保留，日常可直接点击 **“停用桥接 / 启用桥接”** 热切换。

> [!IMPORTANT]
> 若 foobar2000 使用 **WASAPI Exclusive** 或 **ASIO** 独占声卡，请在网易云音乐“设置 → 播放 → 输出设备”中手动选择另一张闲置音频设备。两者占用同一独占设备时，网易云客户端可能无法启动影子播放，导致桥接不出声。

### 安全提示与校验说明

- 当前开源构建的 `NcmToFBManager.exe` **未附带商业代码签名证书**（且不附带他机不可信的自签名证书），首次运行可能触发 Windows SmartScreen 拦截，核对 `SHA256SUMS.txt` 一致后点击 **“更多信息 → 仍要运行”** 即可。
- 由于内置 BetterNCM 标准 `msimg32.dll` 侧加载机制，部分安全软件可能产生启发式误报，请始终仅从公开 Release 与对应源码构建渠道获取并核验哈希。

---

## 仓库结构

- `betterncm-plugin/`：BetterNCM 插件（`main.js`、`manifest.json`），负责观察网易云 `audioplayer.load/play/pause/seek/stop` 并向本机推送音频源与控制指令。
- `foobar-component/`：foobar2000 C++20 组件（`foo_ncm_pcm_bridge.dll`），监听 `127.0.0.1:37391` 音频桥接端口与 `127.0.0.1:37392` 控制/诊断/音量锁定端口。
- `gui/NcmToFBManager/`：桌面图形控制台源码（`.NET Framework 4.x` / C# 5.0 兼容），封装一键部署、热启停、`VolumeKnobControl`、CoreAudio 静音修复与内置自检（`--selftest` / `--selftest-deploy` / `--repair` / `--unmute-ncm`）。
- `scripts/`：构建与发布脚本：
  - `build.ps1`：使用 VS 2022 MSBuild 与 `compat-crt.props` 编译 `foo_ncm_pcm_bridge.dll`（Release x64）
  - `build-gui.ps1`：打包本地组件与缓存载荷并编译单文件 `NcmToFBManager.exe`
  - `package.ps1`：一键清理 `dist/`、编 C++ 组件、编 EXE、跑内置自检并输出用户包 ZIP、GPL 源码包 ZIP 与 `SHA256SUMS.txt`
  - `build-installer.ps1` / `test-installer.ps1`：传统 Inno Setup 安装器脚本与测试脚本
- `tools/`：WPR 音频断音诊断抓取脚本（`capture-audio-dropout.cmd` / `.ps1` / `FiosAudioDropout.wprp`）与 WebSocket 联调脚本（`test-websocket.js`）。
- `docs/`：[`architecture.md`](docs/architecture.md)（协议与状态机）、[`audio-dropout-diagnostics.md`](docs/audio-dropout-diagnostics.md)（断音诊断说明）、[`使用说明.txt`](docs/使用说明.txt)（随包发布用户手册）。

---

## 音频桥接机制与已知边界

- **单向桥接**：播放、暂停、拖动进度和停止由网易云单向传给 foobar2000；foobar2000 侧直接切歌或点播放不会反向同步回网易云。
- **影子播放与独占保持**：网易云仍维持一个本地静音会话以驱动原生 UI 与进度；暂停时 foobar2000 默认保持独占设备 `5000 ms`（可在插件配置调整 `0–60000 ms`），超时后释放设备并在恢复播放时从记录位置重开。
- **普通音质与超清母带（`jymaster`）**：
  - 普通及 Hi-Res 无损曲目按原流采样率直接交由 foobar2000 解码输出（不在桥接层重采样）；
  - “超清母带”本地增强依赖版本精确匹配的本机网易云 DLL 与模型（`3.1.38.205386` 锁定校验），其他版本会自动安全回退为原始 FLAC 解码；本仓库及发行包均不包含任何网易云专有二进制或模型文件。
- **功能边界**：不支持破解灰歌、VIP 权限绕过，也不支持超过 2 声道（如环绕声/全景声）的解码。
- **本地诊断工具**：听歌偶发短暂断音时，可通过管理器“诊断”页或 `tools\capture-audio-dropout.cmd` 触发 WPR 环形缓冲抓包，产物保存于 `%LOCALAPPDATA%\FiosLivetube-NCMtoFB\diagnostics\captures`（不保存 PCM 音频或带签名隐私 URL）。
- **安全边界**：详细本机回环威胁模型见 [`SECURITY.md`](SECURITY.md)。

---

## 从源码构建与一键打包

### 构建环境要求

- Visual Studio 2022（安装“使用 C++ 的桌面开发”）
- Windows 自带 PowerShell 5.1 与 `.NET Framework 4.x` (`csc.exe`)
- [foobar2000 SDK](https://www.foobar2000.org/SDK)（基线版本 `2025-03-07`，解压至 `deps/foobar2000-sdk`，不会被打进源码包）
- （可选）Node.js（仅用于语法检查与 WebSocket 联调）

### 常用命令

1. **一键完整编译、自检并生成发布包（推荐）**：

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\package.ps1
```

运行后会在**本地** `dist/` 目录生成以下文件（`dist/` 已被 `.gitignore` 忽略，**不会随源码提交到 Git 仓库根目录**；直接下载成品请前往 [GitHub Releases](https://github.com/WetFootMan/NCMToFBManager/releases)）：
- `NcmToFBManager-0.2.3-win-x64.zip`（可直接对外分发的压缩包）
- `NcmToFBManager.exe`（单文件程序本体）
- `FiosLivetube-NCMtoFB-0.2.3-source.zip`（GPL-3.0 源码包）
- `SHA256SUMS.txt`（全部产物的 SHA-256 清单）

2. **分步编译与检查**：

```powershell
# 仅编译 foobar2000 C++ 组件
powershell -ExecutionPolicy Bypass -File .\scripts\build.ps1

# 仅编译单文件桌面控制台（默认跳过自签名；加 -KeepSelfSigned 可用本机测试证书）
powershell -ExecutionPolicy Bypass -File .\scripts\build-gui.ps1 -SkipSign

# 插件与脚本语法检查
node --check .\betterncm-plugin\main.js
node --check .\tools\test-websocket.js
```

---

## 开源协议与免责声明

本项目遵循 **`GPL-3.0-only`** 开源协议，完整条款见 [`LICENSE`](LICENSE)，第三方组件及依赖声明见 [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md)。

网易云音乐、BetterNCM 与 foobar2000 均为各自权利人的商标或独立项目；本项目与其无任何隶属或官方背书关系。
