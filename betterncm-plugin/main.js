// SPDX-License-Identifier: GPL-3.0-only
(() => {
  "use strict";

  const TAG = "NCMFoobarPCMBridge";
  const WS_URL = "ws://127.0.0.1:37391/ncm-foobar/v1?token=b541dc61f9af44f8ad7d32c84e87f51b";
  const ENABLED_KEY = `${TAG}.enabled`;
  const FOOBAR_PATH_KEY = `${TAG}.foobarPath`;
  const DEFAULT_FOOBAR_PATH = "C:\\Program Files\\foobar2000\\foobar2000.exe";
  const state = {
    enabled: localStorage.getItem(ENABLED_KEY) !== "false",
    status: "等待加载",
    ws: null,
    reconnectTimer: 0,
    launchAt: 0,
    captureControl: null,
    configRoot: null,
    packets: 0,
    bytes: 0,
    dropped: 0,
    sourceRate: "等待 PCM",
    metricStartedAt: 0,
    metricFirstPts: null,
    metricPackets: 0,
    metricBytes: 0,
  };

  const log = (...args) => console.log(`[${TAG}]`, ...args);
  const warn = (...args) => console.warn(`[${TAG}]`, ...args);

  function setStatus(value) {
    state.status = value;
    renderStatus();
  }

  function renderStatus() {
    if (!state.configRoot) return;
    const status = state.configRoot.querySelector("[data-role=status]");
    const counters = state.configRoot.querySelector("[data-role=counters]");
    const sourceRate = state.configRoot.querySelector("[data-role=source-rate]");
    const toggle = state.configRoot.querySelector("[data-role=toggle]");
    if (status) status.textContent = state.status;
    if (counters) {
      counters.textContent = `${state.packets.toLocaleString()} 包 / ${(state.bytes / 1048576).toFixed(1)} MiB / 丢弃 ${state.dropped}`;
    }
    if (sourceRate) sourceRate.textContent = state.sourceRate;
    if (toggle) toggle.textContent = state.enabled ? "关闭桥接" : "开启桥接";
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
      if (player &&
          typeof player.subscribePlayStatus === "function" &&
          typeof player.subscribeAudioData === "function") {
        return player;
      }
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

  function installDirectCapture(player, onAudio, initiallyEnabled) {
    const originalEnable = typeof player.setAudioDataEnableState === "function"
      ? player.setAudioDataEnableState.bind(player) : null;
    const originalSubscribe = player.subscribeAudioData.bind(player);
    const originalUnsubscribe = typeof player.unsubscribeAudioData === "function"
      ? player.unsubscribeAudioData.bind(player) : null;
    const nativeCallbacks = new Set();
    let ncmWantsAudio = false;
    let internallySubscribed = false;
    let pluginEnabled = !!initiallyEnabled;

    const dispatch = payload => {
      for (const callback of nativeCallbacks) {
        try { callback(payload); } catch (error) { warn("网易云原始 PCM 回调出错", error); }
      }
      if (pluginEnabled) onAudio(payload);
    };

    const syncEnable = () => originalEnable && originalEnable(ncmWantsAudio || pluginEnabled);
    const ensureSubscribed = () => {
      const wanted = nativeCallbacks.size > 0 || pluginEnabled;
      if (wanted && !internallySubscribed) {
        internallySubscribed = true;
        originalSubscribe(dispatch);
      } else if (!wanted && internallySubscribed) {
        internallySubscribed = false;
        if (originalUnsubscribe) originalUnsubscribe();
      }
    };

    if (originalEnable) {
      player.setAudioDataEnableState = enabled => {
        ncmWantsAudio = !!enabled;
        syncEnable();
      };
    }
    player.subscribeAudioData = callback => {
      if (typeof callback === "function") nativeCallbacks.add(callback);
      ensureSubscribed();
      return true;
    };
    if (originalUnsubscribe) {
      player.unsubscribeAudioData = () => {
        nativeCallbacks.clear();
        ensureSubscribed();
      };
    }
    syncEnable();
    ensureSubscribed();

    log("已接管网易云 AudioPlayer PCM 单例订阅");
    return enabled => {
      pluginEnabled = !!enabled;
      syncEnable();
      ensureSubscribed();
    };
  }

  function installInfLinkCapture(onAudio, initiallyEnabled) {
    const api = window.InfLinkApi;
    if (!api || typeof api.addEventListener !== "function") return null;
    const callback = event => onAudio(event && event.detail);
    let listening = false;
    const setCaptureEnabled = enabled => {
      if (!!enabled === listening) return;
      listening = !!enabled;
      if (listening) api.addEventListener("audioDataUpdate", callback);
      else api.removeEventListener("audioDataUpdate", callback);
    };
    setCaptureEnabled(initiallyEnabled);
    log("复用现有 InfLink PCM 事件");
    return setCaptureEnabled;
  }

  function handleAudio(payload) {
    if (!state.enabled || !payload) return;
    const audioData = payload.data;
    if (!(audioData instanceof ArrayBuffer) && !ArrayBuffer.isView(audioData)) return;
    const now = performance.now();
    const pts = Number(payload.pts);
    if (!state.metricStartedAt) {
      state.metricStartedAt = now;
      state.metricFirstPts = Number.isFinite(pts) ? pts : null;
    }
    state.metricPackets++;
    state.metricBytes += audioData.byteLength;
    const metricElapsed = now - state.metricStartedAt;
    if (metricElapsed >= 1000) {
      const bytesPerSecond = state.metricBytes * 1000 / metricElapsed;
      const realtimeRatio = bytesPerSecond / (48000 * 2 * 2);
      const ptsAdvance = Number.isFinite(pts) && state.metricFirstPts !== null
        ? pts - state.metricFirstPts : NaN;
      state.sourceRate = `${(bytesPerSecond / 1048576).toFixed(2)} MiB/s (${realtimeRatio.toFixed(1)}× PCM), ` +
        `${(state.metricPackets * 1000 / metricElapsed).toFixed(0)} 包/s, ` +
        `PTS +${Number.isFinite(ptsAdvance) ? ptsAdvance.toFixed(1) : "?"} / ${metricElapsed.toFixed(0)} ms, ` +
        `末包 ${audioData.byteLength} B`;
      state.metricStartedAt = now;
      state.metricFirstPts = Number.isFinite(pts) ? pts : null;
      state.metricPackets = 0;
      state.metricBytes = 0;
      renderStatus();
    }
    const ws = state.ws;
    if (!ws || ws.readyState !== WebSocket.OPEN) {
      state.dropped++;
      return;
    }
    if (ws.bufferedAmount > 768 * 1024) {
      state.dropped++;
      return;
    }
    ws.send(audioData);
    state.packets++;
    state.bytes += audioData.byteLength;
    if ((state.packets & 127) === 0) renderStatus();
  }

  async function launchFoobar() {
    const now = Date.now();
    if (now - state.launchAt < 15000) return;
    state.launchAt = now;
    const path = (localStorage.getItem(FOOBAR_PATH_KEY) || DEFAULT_FOOBAR_PATH).trim();
    try {
      if (!path || /["\r\n]/.test(path)) throw new Error("foobar2000 路径无效");
      await betterncm.app.exec(`\"${path}\" \"ncm-pcm://live\"`, false, true);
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
    if (state.ws && (state.ws.readyState === WebSocket.OPEN || state.ws.readyState === WebSocket.CONNECTING)) return;
    setStatus("正在连接 foobar2000…");
    const ws = new WebSocket(WS_URL);
    ws.binaryType = "arraybuffer";
    state.ws = ws;
    ws.addEventListener("open", () => {
      if (state.ws !== ws) return;
      setStatus("已连接；音频由 foobar2000 输出");
      ws.send(JSON.stringify({ type: "hello", version: 1, pcm: "s16le/48000/2" }));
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

  function setEnabled(enabled) {
    state.enabled = !!enabled;
    localStorage.setItem(ENABLED_KEY, String(state.enabled));
    if (state.captureControl) state.captureControl(state.enabled);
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
        .nfpb { padding: 20px; color: var(--ncm-text, inherit); font-size: 15px; line-height: 1.6; }
        .nfpb-card { padding: 16px; border: 1px solid rgba(127,127,127,.35); border-radius: 10px; margin-bottom: 12px; }
        .nfpb-row { display:flex; justify-content:space-between; gap:16px; margin:8px 0; }
        .nfpb button { padding:8px 16px; border-radius:6px; cursor:pointer; }
        .nfpb input { width:100%; box-sizing:border-box; padding:8px; margin-top:6px; }
        .nfpb-note { opacity:.72; font-size:13px; }
      </style>
      <div class="nfpb">
        <h2>FiosLivetube-NCMtoFB</h2>
        <div class="nfpb-card">
          <div class="nfpb-row"><span>状态</span><strong data-role="status"></strong></div>
          <div class="nfpb-row"><span>传输统计</span><span data-role="counters"></span></div>
          <div class="nfpb-row"><span>源回调速率</span><span data-role="source-rate"></span></div>
          <button data-role="toggle"></button>
        </div>
        <div class="nfpb-card">
          <label>foobar2000 路径<input data-role="foobar-path"></label>
          <p class="nfpb-note">PCM 固定为 48 kHz / 16-bit / 双声道，声音经过 foobar2000 的 DSP 与输出设备链路，但不是原始采样率直通。</p>
        </div>
      </div>`;
    state.configRoot = root;
    const pathInput = root.querySelector("[data-role=foobar-path]");
    pathInput.value = localStorage.getItem(FOOBAR_PATH_KEY) || DEFAULT_FOOBAR_PATH;
    pathInput.addEventListener("change", () => localStorage.setItem(FOOBAR_PATH_KEY, pathInput.value.trim()));
    root.querySelector("[data-role=toggle]").addEventListener("click", () => setEnabled(!state.enabled));
    renderStatus();
    return root;
  }

  plugin.onLoad(async () => {
    try {
      state.captureControl = installInfLinkCapture(handleAudio, state.enabled);
      if (!state.captureControl) {
        setStatus("正在定位网易云 AudioPlayer…");
        const player = await waitForAudioPlayer();
        state.captureControl = installDirectCapture(player, handleAudio, state.enabled);
      }
      if (state.enabled) connect(); else setStatus("桥接已关闭");
    } catch (error) {
      warn("PCM 捕获初始化失败", error);
      setStatus(`PCM 捕获失败：${error && error.message ? error.message : error}`);
    }
  });

  plugin.onConfig(() => state.configRoot || createConfig());
})();
