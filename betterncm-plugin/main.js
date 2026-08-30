// SPDX-License-Identifier: GPL-3.0-only
(() => {
  "use strict";

  const TAG = "NCMFoobarPCMBridge";
  const WS_URL = "ws://127.0.0.1:37391/ncm-foobar/v2?token=b541dc61f9af44f8ad7d32c84e87f51b";
  const ENABLED_KEY = `${TAG}.enabled`;
  const FOOBAR_PATH_KEY = `${TAG}.foobarPath`;
  const PAUSE_HOLD_KEY = `${TAG}.pauseHoldMs`;
  const DEFAULT_FOOBAR_PATH = "C:\\Program Files\\foobar2000\\foobar2000.exe";
  const DEFAULT_PAUSE_HOLD_MS = 5000;

  const state = {
    enabled: localStorage.getItem(ENABLED_KEY) !== "false",
    status: "等待加载",
    ws: null,
    reconnectTimer: 0,
    launchAt: 0,
    configRoot: null,
    current: null,
    sessionSequence: 0,
    commandsSent: 0,
    lastCommandKey: "",
    lastCommandAt: 0,
    channelHost: null,
    originalChannelCall: null,
    wrappedChannelCall: null,
    subscriptions: [],
  };

  const log = (...args) => console.log(`[${TAG}]`, ...args);
  const warn = (...args) => console.warn(`[${TAG}]`, ...args);

  function pauseHoldMs() {
    const stored = localStorage.getItem(PAUSE_HOLD_KEY);
    if (stored === null || !stored.trim()) return DEFAULT_PAUSE_HOLD_MS;
    const parsed = Number(stored);
    if (!Number.isFinite(parsed)) return DEFAULT_PAUSE_HOLD_MS;
    return Math.max(0, Math.min(60000, Math.round(parsed)));
  }

  function setStatus(value) {
    state.status = value;
    renderStatus();
  }

  function renderStatus() {
    if (!state.configRoot) return;
    const status = state.configRoot.querySelector("[data-role=status]");
    const source = state.configRoot.querySelector("[data-role=source]");
    const counters = state.configRoot.querySelector("[data-role=counters]");
    const toggle = state.configRoot.querySelector("[data-role=toggle]");
    if (status) status.textContent = state.status;
    if (source) {
      const current = state.current;
      const quality = current && firstText(
        current.soundQuality, current.destLevel);
      source.textContent = current
        ? `${current.title || "未知曲目"} / ${current.format || "自动识别"} / ${quality || "未标记音质"} / ${current.sourceKind}`
        : "等待网易云加载曲目";
    }
    if (counters) counters.textContent = `${state.commandsSent.toLocaleString()} 条控制命令`;
    if (toggle) toggle.textContent = state.enabled ? "关闭桥接" : "开启桥接";
  }

  function encodeField(value) {
    const text = value === undefined || value === null ? "" : String(value);
    try {
      return encodeURIComponent(text);
    } catch (_) {
      return encodeURIComponent(text.replace(/[\uD800-\uDFFF]/g, "�"));
    }
  }

  function sendFields(fields, dedupeKey) {
    if (!state.enabled) return false;
    const ws = state.ws;
    if (!ws || ws.readyState !== WebSocket.OPEN) return false;
    const now = performance.now();
    if (dedupeKey && state.lastCommandKey === dedupeKey && now - state.lastCommandAt < 180) {
      return true;
    }
    ws.send(fields.map(encodeField).join("\t"));
    state.commandsSent++;
    state.lastCommandKey = dedupeKey || "";
    state.lastCommandAt = now;
    renderStatus();
    return true;
  }

  function sendLoad(current) {
    if (!current) return;
    sendFields([
      "LOAD", current.sessionId, current.source, current.format,
      current.title, current.artist, current.album, current.durationMs,
      current.playId, current.soundQuality, current.destLevel,
    ]);
  }

  function sendPlay(current) {
    if (!current) return;
    sendFields(["PLAY", current.sessionId, current.positionMs],
      `PLAY:${current.sessionId}:${Math.round(current.positionMs / 250)}`);
  }

  function sendPause(current) {
    if (!current) return;
    sendFields(["PAUSE", current.sessionId, current.positionMs, pauseHoldMs()],
      `PAUSE:${current.sessionId}`);
  }

  function sendSeek(current) {
    if (!current) return;
    sendFields(["SEEK", current.sessionId, current.positionMs],
      `SEEK:${current.sessionId}:${Math.round(current.positionMs)}`);
  }

  function sendStop(current) {
    if (!current) return;
    sendFields(["STOP", current.sessionId], `STOP:${current.sessionId}`);
  }

  function sendClear(current) {
    if (!current) return;
    sendFields(["CLEAR", current.sessionId], `CLEAR:${current.sessionId}`);
  }

  function replayCurrentState() {
    const current = state.current;
    if (!current) return;
    sendLoad(current);
    // A paused shadow player should not reacquire the exclusive device merely
    // because foobar2000 or the WebSocket connection restarted.
    if (current.playing && !current.paused) sendPlay(current);
  }

  async function launchFoobar() {
    const now = Date.now();
    if (now - state.launchAt < 15000) return;
    state.launchAt = now;
    const path = (localStorage.getItem(FOOBAR_PATH_KEY) || DEFAULT_FOOBAR_PATH).trim();
    try {
      if (!path || /["\r\n]/.test(path)) throw new Error("foobar2000 路径无效");
      await betterncm.app.exec(`\"${path}\"`, false, true);
      log("已请求启动 foobar2000", path);
    } catch (error) {
      warn("启动 foobar2000 失败", error);
    }
  }

  function scheduleReconnect() {
    clearTimeout(state.reconnectTimer);
    if (!state.enabled) return;
    state.reconnectTimer = setTimeout(connect, 1500);
  }

  function connect() {
    clearTimeout(state.reconnectTimer);
    if (!state.enabled) return;
    if (state.ws && (state.ws.readyState === WebSocket.OPEN ||
        state.ws.readyState === WebSocket.CONNECTING)) return;
    setStatus("正在连接 foobar2000…");
    const ws = new WebSocket(WS_URL);
    state.ws = ws;
    ws.addEventListener("open", () => {
      if (state.ws !== ws) return;
      setStatus("已连接；原始音频流由 foobar2000 解码");
      sendFields(["HELLO", "2", "source-stream-control"]);
      replayCurrentState();
    });
    ws.addEventListener("close", () => {
      if (state.ws === ws) state.ws = null;
      if (state.enabled) {
        setStatus("foobar2000 未连接，正在重试…");
        launchFoobar();
        scheduleReconnect();
      }
    });
    ws.addEventListener("error", () => {
      if (state.ws === ws) setStatus("连接失败，尝试启动 foobar2000…");
    });
  }

  async function getWebpackRequire() {
    return new Promise((resolve, reject) => {
      const id = `__ncm_foobar_${Date.now()}`;
      const webpackGlobal = window.webpackJsonp;
      if (!webpackGlobal) {
        reject(new Error("找不到 webpackJsonp"));
        return;
      }
      const timeout = setTimeout(
        () => reject(new Error("获取 webpack require 超时")), 5000);
      const modules = {
        [id]: (_module, _exports, require) => {
          clearTimeout(timeout);
          resolve(require);
        },
      };
      if (webpackGlobal[0] && Array.isArray(webpackGlobal[0])) {
        webpackGlobal.push([[id], modules, [[id]]]);
      } else {
        webpackGlobal.push([[id], modules]);
      }
    });
  }

  function findAudioPlayer(require) {
    if (!require || !require.c) return null;
    for (const id of Object.keys(require.c)) {
      const raw = require.c[id] && require.c[id].exports;
      const exported = raw && (raw.default || raw);
      const player = exported && exported.AudioPlayer;
      if (player && typeof player.subscribePlayStatus === "function") return player;
    }
    return null;
  }

  async function waitForAudioPlayer() {
    const require = await getWebpackRequire();
    for (let attempt = 0; attempt < 120; attempt++) {
      const player = findAudioPlayer(require);
      if (player) return player;
      await new Promise(resolve => setTimeout(resolve, 250));
    }
    throw new Error("30 秒内没有找到网易云 AudioPlayer 模块");
  }

  async function waitForChannel() {
    for (let attempt = 0; attempt < 120; attempt++) {
      if (window.channel && typeof window.channel.call === "function") return window.channel;
      await new Promise(resolve => setTimeout(resolve, 250));
    }
    throw new Error("30 秒内没有找到网易云 channel.call");
  }

  function safePlayingInfo() {
    try {
      if (betterncm.ncm && typeof betterncm.ncm.getPlaying === "function") {
        return betterncm.ncm.getPlaying() || {};
      }
    } catch (error) {
      warn("读取当前曲目信息失败", error);
    }
    return {};
  }

  function firstText(...values) {
    for (const value of values) {
      if (typeof value === "string" && value.trim()) return value.trim();
    }
    return "";
  }

  function nestedTextByKeys(root, keys) {
    if (!root || typeof root !== "object") return "";
    const wanted = new Set(keys);
    const seen = new WeakSet();
    const queue = [{ value: root, depth: 0 }];
    let visited = 0;
    while (queue.length && visited++ < 256) {
      const item = queue.shift();
      const value = item.value;
      if (!value || typeof value !== "object" || seen.has(value)) continue;
      seen.add(value);
      let propertyNames;
      try {
        propertyNames = Object.keys(value);
      } catch (_) {
        continue;
      }
      for (const name of propertyNames) {
        let child;
        try {
          child = value[name];
        } catch (_) {
          continue;
        }
        if (wanted.has(name)) {
          const text = firstText(child);
          if (text) return text;
        }
        if (item.depth < 4 && child && typeof child === "object") {
          queue.push({ value: child, depth: item.depth + 1 });
        }
      }
    }
    return "";
  }

  function playerQualityFromUi() {
    // CloudMusic 3.1.38 does not always include the selected quality in the
    // audioplayer.load payload. Its mini-player still exposes the effective
    // quality as a visible tag next to the playback controls. Only accept the
    // exact Master label and only near the active play button, so a quality
    // option elsewhere on the page cannot accidentally enable AI processing.
    const playButton = document.getElementById("btn_pc_minibar_play");
    if (!playButton || typeof playButton.getBoundingClientRect !== "function") return "";
    const playRect = playButton.getBoundingClientRect();
    if (playRect.width <= 0 || playRect.height <= 0) return "";

    let scope = playButton;
    for (let depth = 0; depth < 8 && scope; depth++, scope = scope.parentElement) {
      let candidates;
      try {
        candidates = scope.querySelectorAll(
          '[role="menuitem"], [title], [aria-label], button, a, span');
      } catch (_) {
        continue;
      }
      for (const element of candidates) {
        const labels = [
          element.textContent,
          element.getAttribute && element.getAttribute("title"),
          element.getAttribute && element.getAttribute("aria-label"),
        ].map(value => firstText(value));
        if (!labels.some(value => value === "超清母带" || value === "Tag: 超清母带")) continue;
        const rect = element.getBoundingClientRect();
        if (rect.width > 0 && rect.height > 0 &&
            Math.abs((rect.top + rect.bottom) / 2 -
              (playRect.top + playRect.bottom) / 2) <= 160) {
          return "jymaster";
        }
      }
    }
    return "";
  }

  function artistText(track) {
    const artists = track && (track.artists || track.ar || track.resourceArtists);
    if (!Array.isArray(artists)) return firstText(track && track.artist, track && track.author);
    return artists.map(item => firstText(item && item.name, item)).filter(Boolean).join(" / ");
  }

  function normalizeDurationMs(value) {
    const parsed = Number(value);
    if (!Number.isFinite(parsed) || parsed <= 0) return 0;
    return parsed < 24 * 60 * 60 ? Math.round(parsed * 1000) : Math.round(parsed);
  }

  function sourceFormat(source, declared) {
    const explicit = firstText(declared).toLowerCase();
    if (explicit) return explicit;
    const clean = String(source).split(/[?#]/, 1)[0];
    const match = clean.match(/\.([a-zA-Z0-9]{2,5})$/);
    return match ? match[1].toLowerCase() : "";
  }

  function eventBelongsToCurrent(playId) {
    const current = state.current;
    if (!current || !playId || !current.playId) return true;
    const eventId = String(playId);
    const currentId = String(current.playId);
    if (eventId === currentId) return true;
    return eventId.split("_")[0] === currentId.split("_")[0];
  }

  function captureLoad(args) {
    const parameters = Array.isArray(args) ? args : [];
    const options = parameters[1] && typeof parameters[1] === "object"
      ? parameters[1] : {};
    const playId = firstText(options.playId, parameters[0], options.songId);
    const onlineUrl = firstText(options.musicurl, options.musicUrl, options.url);
    const localPath = firstText(options.path, options.filePath);
    // Online playback can expose both a transient/cache path and the original
    // signed media URL. The cache path is often not a standalone media file;
    // prefer the URL so foobar2000 receives the original compressed stream.
    const source = onlineUrl || localPath;

    if (!source || /\.ncm(?:$|[?#])/i.test(source) || /^orpheus:/i.test(source)) {
      if (state.current) sendClear(state.current);
      state.current = null;
      setStatus(source && /\.ncm(?:$|[?#])/i.test(source)
        ? "本地 .ncm 暂未接入 0.2.0 流式解码，保留网易云原声"
        : "当前曲目没有可交给 foobar2000 的音频源");
      renderStatus();
      return;
    }

    const playing = safePlayingInfo();
    const track = playing.originFromTrack && playing.originFromTrack.track
      ? playing.originFromTrack.track
      : (playing.data || playing.track || playing);
    const title = firstText(track && track.name, track && track.title,
      playing.resourceName, `网易云曲目 ${options.songId || ""}`);
    const artist = artistText(track) || artistText(playing);
    const albumObject = track && (track.album || track.al);
    const album = firstText(albumObject && albumObject.name,
      track && track.albumName, playing.albumName);
    const durationMs = normalizeDurationMs(options.duration ||
      (track && (track.duration || track.dt)) || playing.duration);
    // 3.1.38 has emitted these fields both directly and inside a nested load
    // options object. Keep the direct fast path, then perform a bounded,
    // cycle-safe lookup rather than depending on one private object layout.
    const playerQuality = playerQualityFromUi();
    const soundQuality = firstText(options.soundQuality,
      nestedTextByKeys(parameters, ["soundQuality"]), playerQuality).toLowerCase();
    const destLevel = firstText(options.destLevel, options.level,
      nestedTextByKeys(parameters, ["destLevel"]),
      nestedTextByKeys(parameters, ["level"]), playerQuality).toLowerCase();
    const sessionId = `s${Date.now().toString(36)}${(++state.sessionSequence).toString(36)}`;

    state.current = {
      sessionId,
      playId,
      source,
      sourceKind: onlineUrl ? "在线源" : "本地文件",
      format: sourceFormat(source, options.format),
      title,
      artist,
      album,
      durationMs,
      soundQuality,
      destLevel,
      positionMs: 0,
      playing: false,
      paused: false,
    };
    sendLoad(state.current);
    setStatus("已捕获曲目源，等待播放命令");
    log("捕获 audioplayer.load", {
      sessionId, playId, format: state.current.format,
      soundQuality, destLevel, sourceKind: state.current.sourceKind,
    });
  }

  function markPlay() {
    const current = state.current;
    if (!current) return;
    current.playing = true;
    current.paused = false;
    sendPlay(current);
  }

  function markPause() {
    const current = state.current;
    if (!current || !current.playing) return;
    current.paused = true;
    sendPause(current);
  }

  function markSeek(seconds) {
    const current = state.current;
    const parsed = Number(seconds);
    if (!current || !Number.isFinite(parsed)) return;
    current.positionMs = Math.max(0, parsed * 1000);
    sendSeek(current);
  }

  function markStop() {
    const current = state.current;
    if (!current) return;
    current.playing = false;
    current.paused = false;
    sendStop(current);
  }

  function observeChannelCall(command, args) {
    if (!state.enabled || typeof command !== "string") return;
    if (command === "audioplayer.load") captureLoad(args);
    else if (command === "audioplayer.play") markPlay();
    else if (command === "audioplayer.pause") markPause();
    else if (command === "audioplayer.seek") markSeek(args && args[2]);
    else if (command === "audioplayer.stop") markStop();
  }

  function installChannelObserver(channelHost) {
    if (state.wrappedChannelCall) return;
    const original = channelHost.call;
    const wrapped = function(...callArgs) {
      try {
        observeChannelCall(callArgs[0], callArgs[2]);
      } catch (error) {
        warn("观察网易云播放命令失败", error);
      }
      return original.apply(this, callArgs);
    };
    state.channelHost = channelHost;
    state.originalChannelCall = original;
    state.wrappedChannelCall = wrapped;
    channelHost.call = wrapped;
    log("已观察网易云 audioplayer 控制命令（不取消原生调用）");
  }

  function subscribePlayer(player, type, callback) {
    try {
      player.subscribePlayStatus({ type, callback });
      state.subscriptions.push({ player, callback });
    } catch (error) {
      warn(`订阅 ${type} 失败`, error);
    }
  }

  function installPlayStatusObservers(player) {
    subscribePlayer(player, "playstate", info => {
      if (!info || !eventBelongsToCurrent(info.playId)) return;
      const value = String(info.state || "").toLowerCase();
      if (value.includes("pause")) markPause();
      else if (value.includes("play") || value.includes("resume")) markPlay();
    });
    subscribePlayer(player, "playprogress", info => {
      if (!info || !eventBelongsToCurrent(info.playId)) return;
      const seconds = Number(info.current);
      if (state.current && Number.isFinite(seconds)) {
        state.current.positionMs = Math.max(0, seconds * 1000);
      }
    });
    subscribePlayer(player, "seek", info => {
      if (!info || !eventBelongsToCurrent(info.playId)) return;
      markSeek(info.position);
    });
    subscribePlayer(player, "end", info => {
      if (!info || !eventBelongsToCurrent(info.playId)) return;
      markStop();
    });
  }

  function setEnabled(enabled) {
    const nextEnabled = !!enabled;
    if (!nextEnabled && state.enabled && state.current) {
      // CLEAR must be sent while sendFields still considers the bridge enabled.
      // Closing the socket then provides a second fail-safe restore path.
      sendClear(state.current);
    }
    state.enabled = nextEnabled;
    localStorage.setItem(ENABLED_KEY, String(state.enabled));
    if (state.enabled) {
      connect();
    } else {
      clearTimeout(state.reconnectTimer);
      if (state.ws) state.ws.close(1000, "disabled");
      state.ws = null;
      setStatus("桥接已关闭；网易云恢复原声音频会话");
    }
    renderStatus();
  }

  function createConfig() {
    const root = document.createElement("div");
    root.innerHTML = `
      <style>
        .nfpb { padding:20px; color:var(--ncm-text, inherit); font-size:15px; line-height:1.6; }
        .nfpb-card { padding:16px; border:1px solid rgba(127,127,127,.35); border-radius:10px; margin-bottom:12px; }
        .nfpb-row { display:flex; justify-content:space-between; gap:16px; margin:8px 0; }
        .nfpb button { padding:8px 16px; border-radius:6px; cursor:pointer; }
        .nfpb input { width:100%; box-sizing:border-box; padding:8px; margin-top:6px; }
        .nfpb-note { opacity:.72; font-size:13px; }
      </style>
      <div class="nfpb">
        <h2>FiosLivetube-NCMtoFB 0.2.0</h2>
        <div class="nfpb-card">
          <div class="nfpb-row"><span>状态</span><strong data-role="status"></strong></div>
          <div class="nfpb-row"><span>当前音频源</span><span data-role="source"></span></div>
          <div class="nfpb-row"><span>协议统计</span><span data-role="counters"></span></div>
          <button data-role="toggle"></button>
        </div>
        <div class="nfpb-card">
          <label>foobar2000 路径<input data-role="foobar-path"></label>
          <label>暂停后释放独占设备的等待时间（毫秒）<input data-role="pause-hold" type="number" min="0" max="60000" step="500"></label>
          <p class="nfpb-note">暂停会立即生效；默认继续占用设备 5 秒。5 秒内恢复无需重开音频流，超过后执行停止并释放设备。</p>
          <p class="nfpb-note">0.2.0 传输曲目源和控制命令，原始压缩流由 foobar2000 解码，不再传输 48 kHz PCM。</p>
        </div>
      </div>`;
    state.configRoot = root;
    const pathInput = root.querySelector("[data-role=foobar-path]");
    const holdInput = root.querySelector("[data-role=pause-hold]");
    pathInput.value = localStorage.getItem(FOOBAR_PATH_KEY) || DEFAULT_FOOBAR_PATH;
    holdInput.value = String(pauseHoldMs());
    pathInput.addEventListener("change", () =>
      localStorage.setItem(FOOBAR_PATH_KEY, pathInput.value.trim()));
    holdInput.addEventListener("change", () => {
      const value = Math.max(0, Math.min(60000, Number(holdInput.value) || 0));
      localStorage.setItem(PAUSE_HOLD_KEY, String(Math.round(value)));
      holdInput.value = String(Math.round(value));
    });
    root.querySelector("[data-role=toggle]").addEventListener("click", () =>
      setEnabled(!state.enabled));
    renderStatus();
    return root;
  }

  plugin.onLoad(async () => {
    try {
      setStatus("正在定位网易云播放模块…");
      const [channelHost, player] = await Promise.all([
        waitForChannel(), waitForAudioPlayer(),
      ]);
      installChannelObserver(channelHost);
      installPlayStatusObservers(player);
      if (state.enabled) connect();
      else setStatus("桥接已关闭");
    } catch (error) {
      warn("0.2.0 初始化失败", error);
      setStatus(`初始化失败：${error && error.message ? error.message : error}`);
    }
  });

  plugin.onConfig(() => state.configRoot || createConfig());
})();
