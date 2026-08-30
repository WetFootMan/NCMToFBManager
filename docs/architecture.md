# Architecture

## 0.2.0 数据流

```text
网易云 UI
  │
  ├─ audioplayer.load ── 音频源 / 元数据 ───────────┐
  ├─ play / pause / seek / stop ── 控制命令 ───────┤
  │                                                ▼
  └─ 网易云影子播放 ── Windows 会话静音      本机 WebSocket v2
                                                   │
                                                   ▼
                                      ncm-bridge://<session>
                                                   │
                                                   ▼
                                    foobar2000 输入解码器
                                                   │
                         ┌─────────────────────────┴──────────────────────┐
                         │ 普通音质                                       │ jymaster
                         ▼                                                ▼
                  原始采样率 audio_chunk                    foobar 重采样到 192 kHz
                         │                                                │
                         │                                      本机网易云母带 AI
                         │                                                │
                         └─────────────────────────┬──────────────────────┘
                                                   ▼
                                       DSP / ReplayGain / 输出
```

网易云是唯一控制端。BetterNCM 插件观察原生播放调用，但不取消它们；foobar2000 组件负责静音网易云的 Windows 音频会话。这样网易云原生 UI 和内部进度仍能工作，而可听音频来自 foobar2000。

与 0.1.0 相比，0.2.0 不订阅可视化 PCM 回调，不再建立 PCM 环形队列，也不做固定 48 kHz / 16-bit / 双声道转换。组件把 HTTP/HTTPS 地址或普通本地文件交给 `input_entry::g_open_for_decoding`，由 foobar2000 的输入系统选择实际解码器。HTTP/HTTPS 源先通过 foobar2000 的 HTTP 文件系统打开，再以 `ncm-stream.<format>` 作为不含签名查询串的解码提示；网络缓存、Range 请求和 seek 能力仍由 foobar2000 管理。

`get_info()` 直接复制底层输入解码器报告的技术信息，再覆盖网易云提供的标题、歌手和专辑。因而编码、码率、采样率、位深和声道来自实际音源，而不是根据 URL 或网易云格式标签猜测。普通音质的 `decode_run()` 返回底层解码器产生的同一个 `audio_chunk`，不修改采样率、声道布局或样本；首个有效 PCM 块的格式同时作为动态信息报告给 foobar2000。之后是否重采样只取决于用户的 DSP 和输出配置。

### 超清母带分支

BetterNCM 在 `audioplayer.load` 中同时传递 `soundQuality` 与 `destLevel`。只有字段明确且不矛盾地表示 `jymaster` 时，输入实例才尝试母带分支；旧版九字段消息、其他音质和互相矛盾的字段始终走普通路径。

母带分支仍由 foobar2000 输入系统解码 FLAC。源 PCM 必须是双声道；若不是 192 kHz，先通过 foobar2000 自带重采样器转换成 192 kHz 浮点 PCM，再按 4096 帧分块送入网易云本机母带 AI。AI 的输出参数必须精确协商为 192000 Hz / 双声道，否则立即失败。AI 有约一秒内部处理窗口，因此组件允许较高启动延迟并积累真实输出，不插入静音或重复帧。

适配器只支持经过验证的网易云 `3.1.38.205386`：每次创建处理器都重新计算 `cloudmusic.dll`、`neaudioaiif.dll` 和两个模型文件的 SHA-256，全部匹配后才调用版本锁定的工厂、虚表槽位和解密 RVA。模型只从用户本机读取并在内存中解密缓存，不写出解密副本。任一文件缺失、哈希改变、原生调用异常、格式异常或处理中断都会关闭母带链；若源可定位则按已经输出的逻辑位置重新打开原始音源继续播放。

首个母带输出块以及底层解码器之后的动态信息更新都会被覆写为实际下游格式 `192000 Hz / 2 声道`，防止迟到的 FLAC `44100 Hz` 信息把 foobar2000 状态栏改回源采样率。音频设备的实际切换仍由 foobar2000 输出模块根据 192 kHz `audio_chunk` 完成。

## WebSocket v2 协议

- 地址：`ws://127.0.0.1:37391/ncm-foobar/v2?token=...`
- 客户端：BetterNCM 插件。
- 帧类型：只接受完整、带掩码的 WebSocket 文本帧；单帧上限 256 KiB。
- 字段：每条消息由制表符分隔，各字段单独使用 `encodeURIComponent` 百分号编码。
- 固定 `token` 是公开的协议版本标记，不是身份认证。

命令：

```text
HELLO  2  source-stream-control
LOAD   session  source  format  title  artist  album  durationMs  playId  [soundQuality]  [destLevel]
PLAY   session  positionMs
PAUSE  session  positionMs  holdMs
SEEK   session  positionMs
STOP   session
CLEAR  session
```

语义：

- `LOAD`：登记一个新曲目会话，并立即取得网易云静音所有权；若上一会话仍在播放则停止它。
- `soundQuality`、`destLevel` 是可选字段；旧版九字段 `LOAD` 仍然有效。只有值明确为 `jymaster` 时，组件才会尝试母带增强路径。
- `PLAY`：首次播放或已经释放输出时，从记录位置打开 `ncm-bridge://<session>`；短暂停恢复时直接解除暂停。
- `PAUSE`：立即暂停，并启动可取消的释放计时器。重复的同一暂停事件不会延长等待时间。
- `SEEK`：未释放时直接调用 foobar2000 seek；已释放时只更新下次重开位置。
- `STOP`：停止 foobar2000，但保留源、网易云静音所有权和再次 PLAY 的能力。
- `CLEAR`：停止、清除当前会话并恢复网易云原来的静音状态。关闭桥接或遇到不支持的源时使用。
- WebSocket 断开：等价于强制 CLEAR。

服务端只接受 HTTP/HTTPS、`file://`、Windows 盘符绝对路径和 UNC 路径，并拒绝递归的 `ncm-bridge://` 输入。

## 会话与切歌

每次 `LOAD` 都使用新的 session ID。主线程动作同时携带 session 与 revision；动作真正执行前必须再次匹配当前状态，因此旧曲目的延迟 PAUSE、SEEK 或计时器不能作用于新曲目。

组件在活动播放列表中删除旧的 `ncm-bridge://` 临时项目，只保留当前会话。普通用户曲目不会被删除。

0.1.0 的爆音高风险路径是“旧 PCM 队列未切净”和“网易云原声短暂漏出”。0.2.0 分别通过独立源解码、会话隔离，以及 LOAD/STOP 期间持续持有网易云静音来消除这两类路径。

## 暂停 5 秒后释放

```text
PLAYING
  │ PAUSE：立即 pause(true)，记录 foobar 实际位置
  ▼
PAUSED_HELD ── 5 秒内 PLAY ──> 取消计时器，pause(false)
  │
  └─ 计时到期且 session/revision 未变化
                  ▼
             PAUSED_RELEASED
                  │ PLAY
                  ▼
        从记录位置重新打开源
```

计时器运行在独立线程，只负责检查 deadline、session 和 revision。所有 foobar2000 播放 API 都通过主线程回调调用。恢复、切歌、STOP、CLEAR 或断线都会使旧计时器失效。

默认 `holdMs=5000`，BetterNCM 设置允许 0–60000 ms。释放动作调用 foobar2000 stop，因此 WASAPI Exclusive/ASIO 设备会被输出链正常关闭，而不是只把数据源挂起。

## 网易云音频会话

组件枚举所有活动输出设备上的 Windows Core Audio 会话，只处理进程名为 `cloudmusic.exe` 的会话，并记录每个会话原来的静音状态。

当桥接拥有一个受支持源时，每 250 ms 重扫一次，以覆盖网易云在切歌或改设置时新建的音频会话；CLEAR 或断线后恢复记录的原状态。暂停超过 5 秒只释放 foobar2000 输出，不解除网易云静音，因为当前曲目仍归桥接控制。

这不会绕过网易云客户端对输出设备的初始化要求。foobar2000 独占一张设备时，网易云仍需选择另一张可打开的输出设备。
