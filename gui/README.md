# NCM → Foobar 桥接管理器（GUI）

一个 Windows 图形界面管理器（单文件 exe），把项目 0.2.2 的检测、部署/修复、启动和诊断收进一个窗口。
它本身不播放音频：部署完成后，在网易云音乐播放歌曲，实际解码与输出仍由 foobar2000 完成（项目原有桥接机制）。

## 构建

要求：Windows 10/11 x64，.NET Framework 4.x（系统自带 `csc.exe`），不需要 Visual Studio。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\build-gui.ps1
# 如默认网络无法访问 GitHub，可指定代理：
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\build-gui.ps1 -Proxy http://127.0.0.1:7890
```

脚本会：

1. 下载并 SHA-256 校验 `BetterNCMII.dll`、`foo_ncm_pcm_bridge-0.2.2.fb2k-component`、`FiosLivetube-NCMtoFB-0.2.2.plugin` 到 `dist\gui-payload`（已存在且哈希正确则复用）；
2. 从组件包提取 DLL、从插件包提取 `main.js`/`manifest.json`，并与仓库源码逐字节比对；
3. 把载荷和 `tools` 下的断音抓取器作为资源嵌入，用 .NET Framework 自带的 `csc.exe` 编译出 `dist\NcmToFBManager.exe`（x64）。

## 使用

双击 `dist\NcmToFBManager.exe`（非管理员启动时会自动请求 UAC 提权）。

界面分四页：

- **首页**：桥接状态总览；一键部署/修复桥接、卸载桥接（恢复原状）、启动网易云音乐、启动 foobar2000、刷新状态。
- **设置**：播放器路径（自动检测/手动浏览）、关闭本管理器时连带关闭网易云/foobar2000 的勾选项、兼容性选项、打开组件/插件目录。
- **诊断**：启动/停止项目自带的 WPR 断音抓取器、打开诊断包目录和桥接事件日志。
- **使用说明**：完整步骤、部署位置、注意事项、断连恢复行为与退出联动。

### 断连恢复与退出联动

- 网易云或 foobar2000 任意一方关闭后，桥接自动断开、插件不再自动拉起 foobar2000，组件/插件恢复网易云原声；foobar2000 重新启动后约 2 秒自动重连。
- “设置”页“关闭本管理器时”可勾选网易云音乐和/或 foobar2000（默认不勾选），关闭本 exe 时会同时结束所选播放器，不自动重启；关闭前会先解除网易云音频会话静音。
- 部署后 foobar2000 的实际路径会被注入插件默认路径（`DEFAULT_FOOBAR_PATH`），避免默认 Program Files 路径找不到程序。
- 管理器在卸载桥接、检测到 foobar2000 退出或关闭本程序时会解除 `cloudmusic.exe` 的 Windows 音频会话静音，避免残留无声。

### 一键部署会写入

| 文件 | 位置 |
| --- | --- |
| BetterNCM 1.3.4 加载器 | `<网易云目录>\msimg32.dll` |
| 桥接插件包 | `<BetterNCM 数据目录>\plugins\NCMFoobarPCMBridge.plugin` |
| 插件运行文件 | `<BetterNCM 数据目录>\plugins_runtime\NCMFoobarPCMBridge\main.js`、`manifest.json`、`.plugin.path.meta` |
| foobar2000 组件 | `<foobar 配置目录>\user-components-x64\foo_ncm_pcm_bridge\foo_ncm_pcm_bridge.dll` |

- 部署前会要求关闭正在运行的网易云音乐和 foobar2000（强制结束前会等待 3 秒正常退出）。
- 目标位置已有不同文件时会先备份到 `%LOCALAPPDATA%\FiosLivetube-NCMtoFB\manager\backups\<时间>\`。
- 部署记录保存在 `%LOCALAPPDATA%\FiosLivetube-NCMtoFB\manager\state.txt`。
- “卸载桥接（恢复原状）”只删除/恢复本管理器记录且安装后未被修改的文件；安装后被其它程序改过的文件会跳过并保留。

### 已验证与未验证组合

已验证并建议使用的宿主版本：**网易云音乐 3.1.38.205386 x64**、**foobar2000 2.25.10 x64**。

界面允许在非验证版本上继续部署（必须勾选风险确认），但：

- 母带增强（jymaster）只支持 3.1.38.205386 对应的本机 DLL/模型哈希，其他版本会自动回退普通解码；
- 其他行为未经作者验证，可能无声、切歌异常或使播放器不稳定；
- 已知问题：切歌开头偶发 1–3 秒无声、播放中偶发不到 1 秒断音。

如果 foobar2000 使用 WASAPI Exclusive 或 ASIO 独占声卡，必须在网易云音乐设置里选另一张输出设备（项目 README 的重要提示）。

### 关于 foobar2000 路径

管理器部署时会自动识别常见路径、注册表卸载项与正在运行的进程。对于自定义/便携版路径（如 `D:\foobar2000\...`），可在界面用“浏览…”指定；便携模式通过目录下的 `portable_mode_enabled` 检测，组件会部署到 `<foobar 目录>\profile\user-components-x64`。

## 无界面自检

```powershell
dist\NcmToFBManager.exe --selftest report.txt              # 只检测路径与状态，不写系统目录
dist\NcmToFBManager.exe --selftest-deploy sandbox out.txt # 在临时沙箱中测试部署/恢复（含备份还原）
```

## 资源与许可

管理器源码沿用项目许可证（GPL-3.0-only）。编译时嵌入的 BetterNCM 1.3.4、foobar2000 组件 0.2.2 与桥接插件 0.2.2 来自各自官方发布包，构建脚本会校验它们的 SHA-256；本项目不重新分发这些二进制到 Git 仓库（`dist/` 已被忽略）。