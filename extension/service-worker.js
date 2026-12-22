/*
 * Fushi Study Bridge — MV3 service worker.
 *
 * Responsibilities:
 *   - read chrome.storage.local.bridgeUrl, connect WebSocket, send hello,
 *     ping every 20 s, validate pong, auto-reconnect with backoff,
 *     chrome.alarms fallback wake-up, badge + public state for popup
 *   - on protocol `prompt`: ack accepted, dispatch to the best/open
 *     chat.deepseek.com tab, relay `queued` once and the final `result`
 *   - keep prompts queued and never lose one on transient failures
 */
importScripts(
  'src/shared/constants.js',
  'src/shared/text.js',
  'src/shared/url.js',
  'src/shared/tabs.js',
  'src/shared/status.js',
  'src/shared/protocol.js'
);

const {
  VERSION,
  TIMING,
  MSG,
  STORAGE_KEYS,
  DEEPSEEK_URL,
  DEEPSEEK_MATCH_PATTERN
} = FushiCore;
const { parseBridgeUrl, maskBridgeUrl, describeCloseEvent } = FushiCore;
const {
  parseIncoming,
  normalizePrompt,
  buildHello,
  buildPing,
  buildAck,
  buildResult
} = FushiCore;
const { isDeepSeekUrl, chooseDeepSeekTab } = FushiCore;
const { badgeForConnection } = FushiCore;
const { previewText, formatDetail } = FushiCore;

const CONTENT_SCRIPT_FILES = [
  'src/shared/constants.js',
  'src/shared/text.js',
  'src/content/selectors.js',
  'src/content/writer.js',
  'content/content.js'
];

const WS_OPEN = 1;
const WS_CONNECTING = 0;

/* ---------------- runtime state ---------------- */

let ws = null;
let wsUrl = '';
let wsGeneration = 0;
let connectTimeoutTimer = null;
let reconnectTimer = null;
let pingTimer = null;
let nextPingAt = 0;
let reconnectAttempt = 0;
let restartTimer = null;
let lastConnectAttemptAt = 0;

let connection = {
  status: 'unconfigured',
  detail: '尚未配置配对地址。',
  since: Date.now(),
  connectedAt: 0,
  lastActivityAt: 0,
  lastPongAt: 0,
  server: '',
  serverVersion: ''
};

let lastError = null; // {message, at, source:'connection'|'task'}
let settings = { focusDeepSeek: true };
let lastUsedTabId = null;

let pendingQueue = []; // [{id, text, meta, receivedAt, queuedSent}]
let activeTask = null; // {id, prompt, tabId, phase, queuedSent, startedAt, dispatchedAt, lastContentAt, ...}
let recentResults = []; // [{type,id,ok,state,detail,at}]
let outbox = []; // protocol frames waiting for the socket to reopen
let pumpRunning = false;
let loaded = false;
let watchdogTimer = null;
let resolveReady = null;
const readyPromise = new Promise(function (resolve) { resolveReady = resolve; });

/* ---------------- small utilities ---------------- */

function log() {
  try {
    const args = Array.prototype.slice.call(arguments);
    console.info.apply(console, ['[Fushi Study Bridge SW]'].concat(args));
  } catch (_err) { /* ignore */ }
}

function sleep(ms) {
  return new Promise(function (resolve) { setTimeout(resolve, ms); });
}

function callChrome(fn) {
  try {
    const result = fn();
    if (result && typeof result.catch === 'function') result.catch(function () {});
  } catch (_err) { /* ignore */ }
}

function toWireResult(entry) {
  return {
    type: 'result',
    id: String(entry.id),
    ok: !!entry.ok,
    state: entry.state === 'sent' || entry.state === 'queued' ? entry.state : 'error',
    detail: entry.detail == null ? '' : String(entry.detail)
  };
}

function rememberResult(frame, at) {
  const entry = {
    type: 'result',
    id: String(frame.id),
    ok: !!frame.ok,
    state: frame.state,
    detail: frame.detail || '',
    at: typeof at === 'number' ? at : Date.now()
  };
  recentResults = recentResults.filter(function (r) { return r.id !== entry.id; });
  recentResults.push(entry);
  if (recentResults.length > TIMING.MAX_RECENT_RESULTS) {
    recentResults = recentResults.slice(recentResults.length - TIMING.MAX_RECENT_RESULTS);
  }
  return entry;
}

function findRecentResult(id) {
  for (let i = recentResults.length - 1; i >= 0; i -= 1) {
    if (recentResults[i].id === id) return recentResults[i];
  }
  return null;
}

/* ---------------- persistence ---------------- */

async function loadPersisted() {
  let local = {};
  let session = {};
  try { local = await chrome.storage.local.get([
    STORAGE_KEYS.bridgeUrl,
    STORAGE_KEYS.settings,
    STORAGE_KEYS.lastError,
    STORAGE_KEYS.lastUsedTabId
  ]); } catch (err) { log('local load failed', String(err)); }
  try { session = await chrome.storage.session.get([STORAGE_KEYS.runtime]); } catch (err) { log('session load failed', String(err)); }

  if (local[STORAGE_KEYS.settings] && typeof local[STORAGE_KEYS.settings] === 'object') {
    settings = Object.assign({ focusDeepSeek: true }, local[STORAGE_KEYS.settings]);
  }
  lastError = local[STORAGE_KEYS.lastError] && local[STORAGE_KEYS.lastError].message ? local[STORAGE_KEYS.lastError] : null;
  const tabId = Number(local[STORAGE_KEYS.lastUsedTabId]);
  lastUsedTabId = Number.isFinite(tabId) && local[STORAGE_KEYS.lastUsedTabId] != null ? tabId : null;

  const rt = session[STORAGE_KEYS.runtime];
  if (rt && typeof rt === 'object') {
    if (Array.isArray(rt.pendingQueue)) {
      pendingQueue = rt.pendingQueue.filter(function (p) {
        return p && typeof p.id === 'string' && typeof p.text === 'string' && p.text.trim();
      }).map(function (p) {
        return {
          id: p.id,
          text: p.text,
          meta: p.meta && typeof p.meta === 'object' ? p.meta : {},
          receivedAt: Number(p.receivedAt) || Date.now(),
          queuedSent: !!p.queuedSent
        };
      });
    }
    if (Array.isArray(rt.recentResults)) {
      recentResults = rt.recentResults.filter(function (r) { return r && typeof r.id === 'string'; }).slice(-TIMING.MAX_RECENT_RESULTS);
    }
    if (Array.isArray(rt.outbox)) {
      outbox = rt.outbox.filter(function (m) { return m && typeof m.type === 'string'; }).slice(-TIMING.MAX_OUTBOX);
    }
    if (rt.activeTask && rt.activeTask.prompt && typeof rt.activeTask.id === 'string') {
      activeTask = {
        id: rt.activeTask.id,
        prompt: rt.activeTask.prompt,
        tabId: rt.activeTask.tabId == null ? null : rt.activeTask.tabId,
        phase: rt.activeTask.phase || 'recovering',
        queuedSent: !!rt.activeTask.queuedSent,
        startedAt: Number(rt.activeTask.startedAt) || Date.now(),
        dispatchedAt: Number(rt.activeTask.dispatchedAt) || 0,
        lastContentAt: Date.now(),
        watchdogBusy: false,
        recoveryInProgress: false,
        finalizing: false,
        injected: false
      };
      /* If the previous worker died before the content script accepted the
         task, put it back at the head of the queue; content-side de-dupe makes
         a redelivery safe if it did actually reach the tab. */
      if (!activeTask.dispatchedAt) {
        pendingQueue.unshift({
          id: activeTask.prompt.id,
          text: activeTask.prompt.text,
          meta: activeTask.prompt.meta || {},
          receivedAt: activeTask.startedAt,
          queuedSent: !!activeTask.queuedSent
        });
        activeTask = null;
      }
    }
  }
  loaded = true;
}

let persistChain = Promise.resolve();
function persistRuntime() {
  const snapshot = {
    pendingQueue: pendingQueue.map(function (p) {
      return { id: p.id, text: p.text, meta: p.meta || {}, receivedAt: p.receivedAt, queuedSent: !!p.queuedSent };
    }),
    activeTask: activeTask ? {
      id: activeTask.id,
      prompt: activeTask.prompt,
      tabId: activeTask.tabId,
      phase: activeTask.phase,
      queuedSent: !!activeTask.queuedSent,
      startedAt: activeTask.startedAt,
      dispatchedAt: activeTask.dispatchedAt || 0
    } : null,
    recentResults: recentResults.map(function (r) {
      return { type: 'result', id: r.id, ok: r.ok, state: r.state, detail: r.detail, at: r.at };
    }),
    outbox: outbox.slice(-TIMING.MAX_OUTBOX),
    updatedAt: Date.now()
  };
  persistChain = persistChain.catch(function () {}).then(function () {
    return chrome.storage.session.set({ [STORAGE_KEYS.runtime]: snapshot }).catch(function (err) {
      log('session persist failed', String(err));
    });
  });
  return persistChain;
}

function buildPublicState() {
  return {
    version: VERSION,
    connection: {
      status: connection.status,
      detail: connection.detail,
      urlMasked: wsUrl ? maskBridgeUrl(wsUrl) : '',
      server: connection.server || '',
      serverVersion: connection.serverVersion || '',
      since: connection.since,
      connectedAt: connection.connectedAt || 0,
      attempt: reconnectAttempt
    },
    lastError: lastError ? { message: lastError.message, at: lastError.at, source: lastError.source } : null,
    activeTask: activeTask ? {
      id: activeTask.id,
      phase: activeTask.phase || 'starting',
      startedAt: activeTask.startedAt,
      tabId: activeTask.tabId == null ? null : activeTask.tabId,
      preview: previewText(activeTask.prompt.text, TIMING.PREVIEW_MAX_LENGTH)
    } : null,
    queue: pendingQueue.map(function (p) {
      return { id: p.id, preview: previewText(p.text, TIMING.PREVIEW_MAX_LENGTH) };
    }),
    pendingCount: pendingQueue.length + (activeTask ? 1 : 0),
    recentResults: recentResults.slice(-5).reverse().map(function (r) {
      return { id: r.id, state: r.state, ok: !!r.ok, detail: r.detail || '', at: r.at };
    }),
    updatedAt: Date.now()
  };
}

let publicStateTimer = null;
function publishPublicState() {
  if (publicStateTimer) return;
  publicStateTimer = setTimeout(function () {
    publicStateTimer = null;
    callChrome(function () {
      return chrome.storage.session.set({ [STORAGE_KEYS.publicState]: buildPublicState() });
    });
  }, 20);
}

function updateBadge() {
  const badge = badgeForConnection(connection.status);
  callChrome(function () { return chrome.action.setBadgeText({ text: badge.text }); });
  callChrome(function () { return chrome.action.setBadgeBackgroundColor({ color: badge.color }); });
  callChrome(function () { return chrome.action.setTitle({ title: badge.title }); });
}

function refreshUi() {
  publishPublicState();
  updateBadge();
}

function setConnection(status, detail) {
  connection.status = status;
  connection.detail = detail || '';
  connection.since = Date.now();
  refreshUi();
}

async function setLastError(message, source) {
  lastError = {
    message: formatDetail(message, '发生错误。', TIMING.DETAIL_MAX_LENGTH),
    at: Date.now(),
    source: source === 'connection' ? 'connection' : 'task'
  };
  callChrome(function () { return chrome.storage.local.set({ [STORAGE_KEYS.lastError]: lastError }); });
  refreshUi();
}

async function clearLastError(source) {
  if (!lastError) return;
  if (source && lastError.source !== source) return;
  lastError = null;
  callChrome(function () { return chrome.storage.local.remove(STORAGE_KEYS.lastError); });
  refreshUi();
}

async function rememberLastUsedTab(tabId) {
  lastUsedTabId = tabId == null ? null : Number(tabId);
  callChrome(function () {
    if (lastUsedTabId == null) return chrome.storage.local.remove(STORAGE_KEYS.lastUsedTabId);
    return chrome.storage.local.set({ [STORAGE_KEYS.lastUsedTabId]: lastUsedTabId });
  });
  refreshUi();
}

/* ---------------- WebSocket connection ---------------- */

function clearConnectTimeout() {
  if (connectTimeoutTimer) { clearTimeout(connectTimeoutTimer); connectTimeoutTimer = null; }
}

function clearReconnectTimer() {
  if (reconnectTimer) { clearTimeout(reconnectTimer); reconnectTimer = null; }
}

function clearPingLoop() {
  if (pingTimer) { clearInterval(pingTimer); pingTimer = null; }
  nextPingAt = 0;
}

function detachSocket(socket) {
  if (!socket) return;
  try { socket.onopen = null; } catch (_err) { /* ignore */ }
  try { socket.onmessage = null; } catch (_err) { /* ignore */ }
  try { socket.onerror = null; } catch (_err) { /* ignore */ }
  try { socket.onclose = null; } catch (_err) { /* ignore */ }
}

/* Tear down the current socket without scheduling a reconnect. */
function closeSocket(reason) {
  wsGeneration += 1;
  clearConnectTimeout();
  clearPingLoop();
  const socket = ws;
  ws = null;
  if (socket) {
    detachSocket(socket);
    try { socket.close(1000, reason || 'client-close'); } catch (_err) { /* ignore */ }
  }
}

function scheduleReconnect() {
  if (reconnectTimer) return;
  const exponent = Math.max(0, reconnectAttempt - 1);
  const base = Math.min(TIMING.RECONNECT_MAX_MS, TIMING.RECONNECT_BASE_MS * Math.pow(2, exponent));
  const delay = Math.round(base * (0.85 + Math.random() * 0.3));
  reconnectTimer = setTimeout(function () {
    reconnectTimer = null;
    connectToBridge({ auto: true, reason: 'reconnect' }).catch(function (err) { log('reconnect crashed', String(err)); });
  }, delay);
}

function handleConnectionLost(code, reason, wasClean) {
  const hadConnected = connection.connectedAt > 0;
  clearConnectTimeout();
  clearPingLoop();
  ws = null;
  reconnectAttempt += 1;
  const detail = describeCloseEvent(code, reason, hadConnected);
  setConnection('error', detail);
  setLastError(detail, 'connection');
  log('connection lost', 'code=' + code, 'attempt=' + reconnectAttempt);
  scheduleReconnect();
}

function openSocket(url) {
  closeSocket('reconnect');
  clearReconnectTimer();
  lastConnectAttemptAt = Date.now();
  const gen = (wsGeneration += 1);
  wsUrl = url;
  setConnection('connecting', '正在连接桌面助手…');

  let socket;
  try {
    socket = new WebSocket(url);
  } catch (err) {
    ws = null;
    reconnectAttempt += 1;
    const detail = '无法创建 WebSocket 连接：' + String((err && err.message) || err);
    setConnection('error', detail);
    setLastError(detail, 'connection');
    scheduleReconnect();
    return;
  }
  ws = socket;

  connectTimeoutTimer = setTimeout(function () {
    if (gen !== wsGeneration || ws !== socket) return;
    if (socket.readyState === WS_CONNECTING) {
      detachSocket(socket);
      ws = null;
      wsGeneration += 1;
      try { socket.close(); } catch (_err) { /* ignore */ }
      reconnectAttempt += 1;
      const detail = '连接桌面助手超时。请确认托盘助手已启动，且配对地址与端口一致。';
      setConnection('error', detail);
      setLastError(detail, 'connection');
      scheduleReconnect();
    }
  }, TIMING.WS_CONNECT_TIMEOUT_MS);

  socket.onopen = function () {
    if (gen !== wsGeneration || ws !== socket) {
      try { socket.close(); } catch (_err) { /* ignore */ }
      return;
    }
    handleOpen(gen, socket);
  };
  socket.onmessage = function (event) {
    if (gen !== wsGeneration || ws !== socket) return;
    handleSocketMessage(gen, event.data);
  };
  socket.onerror = function () {
    /* Browsers do not expose details here; onclose always follows. */
  };
  socket.onclose = function (event) {
    if (gen !== wsGeneration || ws !== socket) return;
    wsGeneration += 1;
    handleConnectionLost(event.code, event.reason || '', !!event.wasClean);
  };
}

function handleOpen(gen, socket) {
  clearConnectTimeout();
  clearReconnectTimer();
  reconnectAttempt = 0;
  connection.connectedAt = Date.now();
  connection.lastActivityAt = Date.now();
  connection.lastPongAt = Date.now();
  connection.server = '';
  connection.serverVersion = '';
  setConnection('connected', '已连接桌面助手，正在等待 ready…');
  clearLastError('connection');

  try {
    socket.send(JSON.stringify(buildHello(VERSION)));
  } catch (err) {
    log('hello send failed', String(err));
  }
  startPingLoop(gen, socket);
  flushOutbox();
  log('connected', maskBridgeUrl(wsUrl));
  if (activeTask && activeTask.dispatchedAt) {
    setTimeout(function () { recoverActiveTask(); }, 300);
  }
}

function startPingLoop(gen, socket) {
  clearPingLoop();
  nextPingAt = Date.now() + TIMING.WS_PING_INTERVAL_MS;
  pingTimer = setInterval(function () {
    if (gen !== wsGeneration || ws !== socket || socket.readyState !== WS_OPEN) return;
    const now = Date.now();
    if (now >= nextPingAt) {
      nextPingAt = now + TIMING.WS_PING_INTERVAL_MS;
      try {
        socket.send(JSON.stringify(buildPing()));
      } catch (_err) { /* onclose handles */ }
    }
    if (now - connection.lastActivityAt > TIMING.WS_PONG_TIMEOUT_MS) {
      /* No pong / any frame for over two ping intervals: treat as dead. */
      wsGeneration += 1;
      clearConnectTimeout();
      clearPingLoop();
      detachSocket(socket);
      ws = null;
      try { socket.close(); } catch (_err) { /* ignore */ }
      reconnectAttempt += 1;
      const detail = '桌面助手心跳超时，正在自动重连…';
      setConnection('error', detail);
      setLastError(detail, 'connection');
      scheduleReconnect();
    }
  }, 5000);
}

function deliver(payload, options) {
  const opts = options || {};
  const socket = ws;
  if (socket && socket.readyState === WS_OPEN) {
    try {
      socket.send(JSON.stringify(payload));
      return true;
    } catch (_err) { /* fall through to outbox */ }
  }
  if (opts.buffer) {
    /* Skip an identical already-buffered frame. */
    const encoded = JSON.stringify(payload);
    let duplicate = false;
    for (let i = 0; i < outbox.length; i += 1) {
      if (JSON.stringify(outbox[i]) === encoded) { duplicate = true; break; }
    }
    if (!duplicate) {
      outbox.push(payload);
      if (outbox.length > TIMING.MAX_OUTBOX) outbox = outbox.slice(outbox.length - TIMING.MAX_OUTBOX);
      persistRuntime();
    }
  }
  return false;
}

function flushOutbox() {
  const socket = ws;
  if (!socket || socket.readyState !== WS_OPEN || !outbox.length) return;
  const queued = outbox.slice();
  outbox = [];
  for (let i = 0; i < queued.length; i += 1) {
    try {
      socket.send(JSON.stringify(queued[i]));
    } catch (_err) {
      outbox = queued.slice(i).concat(outbox);
      break;
    }
  }
  persistRuntime();
}

async function connectToBridge(options) {
  const opts = options || {};
  if (!loaded) await loadPersisted();

  let stored = {};
  try { stored = await chrome.storage.local.get([STORAGE_KEYS.bridgeUrl]); } catch (err) { log('bridgeUrl read failed', String(err)); }
  const raw = stored[STORAGE_KEYS.bridgeUrl];

  if (!raw) {
    clearReconnectTimer();
    reconnectAttempt = 0;
    closeSocket('unconfigured');
    wsUrl = '';
    setConnection('unconfigured', '尚未配置配对地址。请在设置中粘贴托盘助手的配对地址。');
    return;
  }

  const parsed = parseBridgeUrl(raw);
  if (!parsed.ok) {
    clearReconnectTimer();
    reconnectAttempt = 0;
    closeSocket('invalid-url');
    wsUrl = '';
    const detail = '配对地址无效：' + parsed.error;
    setConnection('error', detail);
    setLastError(detail, 'connection');
    return;
  }

  if (!opts.force && ws && wsUrl === parsed.url && (ws.readyState === WS_OPEN || ws.readyState === WS_CONNECTING)) return;
  clearReconnectTimer();
  openSocket(parsed.url);
  if (opts.reason === 'startup') log('connecting from startup');
}

/* Debounced restart used by options save / reconnect button / storage changes. */
function requestRestart(reason) {
  if (restartTimer) clearTimeout(restartTimer);
  restartTimer = setTimeout(function () {
    restartTimer = null;
    clearReconnectTimer();
    reconnectAttempt = 0;
    connectToBridge({ reason: reason || 'restart', force: true }).catch(function (err) { log('restart crashed', String(err)); });
  }, 60);
}

/*
 * When the popup/options page is open it polls UI_GET_STATE. If the tray was
 * just restarted, waiting for the backoff timer (up to RECONNECT_MAX_MS, or a
 * sleeping worker's alarm) makes the extension look stuck until the user
 * clicks 重新连接. Nudge a disconnected worker right away, rate-limited so an
 * open popup cannot spin while the tray is still down.
 */
function nudgeReconnectFromUi() {
  if (!loaded) return;
  if (ws && (ws.readyState === WS_OPEN || ws.readyState === WS_CONNECTING)) return;
  if (connection.status === 'unconfigured') return;
  if (Date.now() - lastConnectAttemptAt < TIMING.RECONNECT_UI_NUDGE_MIN_MS) return;
  lastConnectAttemptAt = Date.now();
  clearReconnectTimer();
  connectToBridge({ auto: true, reason: 'ui-nudge' }).catch(function (err) {
    log('ui nudge failed', String(err));
  });
}

async function ensureAliveWork() {
  await readyPromise;
  if (ws && (ws.readyState === WS_OPEN || ws.readyState === WS_CONNECTING)) {
    if (ws.readyState === WS_OPEN && !pingTimer) startPingLoop(wsGeneration, ws);
    return;
  }
  if (reconnectTimer) return;
  if (connection.status === 'unconfigured') {
    /* Re-read storage in case it was changed without an event (e.g. SW wake). */
    const stored = await chrome.storage.local.get([STORAGE_KEYS.bridgeUrl]).catch(function () { return {}; });
    if (!stored[STORAGE_KEYS.bridgeUrl]) return;
  }
  await connectToBridge({ auto: true, reason: 'alarm' });
}

function setupAlarm() {
  try {
    chrome.alarms.create(TIMING.ALARM_NAME, {
      delayInMinutes: TIMING.ALARM_PERIOD_MINUTES,
      periodInMinutes: TIMING.ALARM_PERIOD_MINUTES
    });
  } catch (err) { log('alarm create failed', String(err)); }
}

/* ---------------- incoming protocol frames ---------------- */

function handleSocketMessage(gen, raw) {
  if (gen !== wsGeneration) return;
  connection.lastActivityAt = Date.now();
  const parsed = parseIncoming(typeof raw === 'string' ? raw : String(raw == null ? '' : raw));
  if (!parsed.ok) {
    log('ignored frame', parsed.error);
    return;
  }
  const message = parsed.message;
  if (message.type === 'pong') {
    connection.lastPongAt = Date.now();
    return;
  }
  if (message.type === 'ready') {
    connection.server = typeof message.server === 'string' ? message.server.slice(0, 80) : '';
    connection.serverVersion = typeof message.version === 'string' ? message.version.slice(0, 40) : '';
    const label = connection.server ? connection.server + (connection.serverVersion ? ' ' + connection.serverVersion : '') : '桌面助手';
    setConnection('connected', '已连接 ' + label + '，等待提示词。');
    return;
  }
  if (message.type === 'prompt') {
    handleIncomingPrompt(message);
    return;
  }
  /* Unknown types are ignored per protocol. */
}

function handleIncomingPrompt(message) {
  const normalized = normalizePrompt(message);
  if (!normalized.ok) {
    log('invalid prompt', normalized.error);
    if (normalized.id) {
      deliver(buildResult({ id: normalized.id, state: 'error', detail: '提示词无效：' + normalized.error }), { buffer: true });
    }
    return;
  }
  handlePrompt(normalized.prompt).catch(function (err) { log('handlePrompt error', String(err)); });
}

async function handlePrompt(prompt) {
  const id = prompt.id;

  if (activeTask && activeTask.id === id) {
    deliver(buildAck(id));
    return;
  }
  if (pendingQueue.some(function (p) { return p.id === id; })) {
    deliver(buildAck(id));
    return;
  }
  const done = findRecentResult(id);
  if (done) {
    deliver(buildAck(id));
    deliver(toWireResult(done), { buffer: true });
    return;
  }

  /* ack = extension accepted the prompt and is about to hand it to the tab. */
  deliver(buildAck(id));

  const item = {
    id: id,
    text: prompt.text,
    meta: prompt.meta || {},
    receivedAt: Date.now(),
    queuedSent: false
  };
  const behind = !!activeTask || pendingQueue.length > 0;
  pendingQueue.push(item);
  if (behind) {
    /* Another prompt is being handled: tell the assistant once that this one
       is queued. The in-flight prompt's own `queued` is sent only when the
       tab reports busy. */
    item.queuedSent = true;
    deliver(buildResult({ id: id, state: 'queued' }), { buffer: true });
  }
  log('prompt accepted', id, 'chars=' + prompt.text.length, 'behind=' + behind);
  await persistRuntime();
  refreshUi();
  pumpQueue();
}

/* ---------------- prompt pipeline ---------------- */

function pumpQueue() {
  if (pumpRunning || activeTask) return;
  if (!pendingQueue.length) return;
  pumpRunning = true;
  (async function () {
    try {
      while (!activeTask && pendingQueue.length) {
        const item = pendingQueue.shift();
        activeTask = {
          id: item.id,
          prompt: { id: item.id, text: item.text, meta: item.meta || {} },
          tabId: null,
          phase: 'starting',
          queuedSent: !!item.queuedSent,
          startedAt: item.receivedAt || Date.now(),
          dispatchedAt: 0,
          lastContentAt: Date.now(),
          watchdogBusy: false,
          recoveryInProgress: false,
          finalizing: false,
          injected: false
        };
        await persistRuntime();
        refreshUi();
        const task = activeTask;
        try {
          await runActiveTask(task);
        } catch (err) {
          if (activeTask === task) {
            await finalizeActiveTask({
              state: 'error',
              detail: formatDetail('扩展内部错误：' + String((err && err.message) || err), '扩展内部错误，提示词未发送。', TIMING.DETAIL_MAX_LENGTH)
            });
          }
        }
      }
    } finally {
      pumpRunning = false;
    }
    if (!activeTask && pendingQueue.length) pumpQueue();
  })();
}

async function findOrOpenDeepSeekTab(task) {
  const tabs = await chrome.tabs.query({ url: DEEPSEEK_MATCH_PATTERN });
  let lastFocused = null;
  try { lastFocused = await chrome.windows.getLastFocused({ windowTypes: ['normal'] }); } catch (_err) { lastFocused = null; }
  const chosen = chooseDeepSeekTab(tabs, {
    lastUsedTabId: lastUsedTabId,
    lastFocusedWindowId: lastFocused ? lastFocused.id : null
  });
  const focus = settings.focusDeepSeek !== false;

  if (chosen) {
    if (focus) {
      try { await chrome.tabs.update(chosen.id, { active: true }); } catch (_err) { /* ignore */ }
      try { await chrome.windows.update(chosen.windowId, { focused: true }); } catch (_err) { /* ignore */ }
    }
    await rememberLastUsedTab(chosen.id);
    return { tabId: chosen.id, created: false };
  }

  const createProps = { url: DEEPSEEK_URL, active: focus };
  if (lastFocused && lastFocused.id != null) createProps.windowId = lastFocused.id;
  let createdTab = null;
  try {
    createdTab = await chrome.tabs.create(createProps);
  } catch (err) {
    try {
      createdTab = await chrome.tabs.create({ url: DEEPSEEK_URL, active: focus });
    } catch (err2) {
      throw new Error('无法打开 DeepSeek 标签页：' + String((err2 && err2.message) || err2));
    }
  }
  if (!createdTab || createdTab.id == null) throw new Error('无法打开 DeepSeek 标签页（未返回标签页 ID）。');
  await rememberLastUsedTab(createdTab.id);
  return { tabId: createdTab.id, created: true };
}

async function runActiveTask(task) {
  task.phase = 'locating-tab';
  refreshUi();

  let target;
  try {
    target = await findOrOpenDeepSeekTab(task);
  } catch (err) {
    await finalizeActiveTask({ state: 'error', detail: '无法找到或打开 DeepSeek 标签页：' + String((err && err.message) || err) });
    return;
  }
  if (activeTask !== task) return;
  task.tabId = target.tabId;
  task.phase = 'dispatching';
  await persistRuntime();
  refreshUi();

  const outcome = await deliverTaskToContent(task, target.tabId);
  if (activeTask !== task) return;

  if (outcome.kind === 'accepted') return; // content now reports progress/result
  if (outcome.kind === 'duplicate' && outcome.result) {
    await finalizeActiveTask({
      state: outcome.result.state === 'sent' ? 'sent' : 'error',
      detail: outcome.result.detail || ''
    });
    return;
  }
  if (outcome.kind === 'cancelled') return;
  await finalizeActiveTask({ state: 'error', detail: outcome.detail || '未能把提示词交给 DeepSeek 页面。' });
}

function sendTabMessage(tabId, message) {
  return new Promise(function (resolve, reject) {
    try {
      chrome.tabs.sendMessage(tabId, message, { frameId: 0 }, function (response) {
        let err = null;
        try { err = chrome.runtime.lastError; } catch (_err) { err = null; }
        if (err) reject(new Error(String(err.message || err)));
        else resolve(response);
      });
    } catch (err) {
      reject(err);
    }
  });
}

async function injectContentScript(tabId) {
  try {
    await chrome.scripting.executeScript({ target: { tabId: tabId }, files: CONTENT_SCRIPT_FILES });
    return { injected: true };
  } catch (err) {
    return { injected: false, error: String((err && err.message) || err) };
  }
}

async function getContentStatus(tabId, id) {
  try {
    const status = await sendTabMessage(tabId, { type: MSG.CONTENT_GET_STATUS, id: id });
    return status && typeof status === 'object' ? status : null;
  } catch (_err) {
    return null;
  }
}

/*
 * Hand the prompt to the tab's content script. Handles: tab still loading,
 * tab not yet navigated to DeepSeek, content script missing (inject via
 * chrome.scripting and retry), content busy, duplicate delivery after a worker
 * restart. Returns {kind:'accepted'|'duplicate'|'failed'|'cancelled', ...}.
 */
async function deliverTaskToContent(task, tabId) {
  const deadline = Date.now() + TIMING.TAB_READY_TIMEOUT_MS;
  let lastInjectAt = 0;
  let lastReason = '';
  let sawCorrectUrl = false;

  while (Date.now() < deadline) {
    if (activeTask !== task) return { kind: 'cancelled' };

    let tab = null;
    try {
      tab = await chrome.tabs.get(tabId);
    } catch (_err) {
      return { kind: 'failed', detail: 'DeepSeek 标签页已关闭，提示词未发送。' };
    }
    if (!tab) return { kind: 'failed', detail: 'DeepSeek 标签页已关闭，提示词未发送。' };
    const tabUrl = tab.url || tab.pendingUrl || '';
    if (isDeepSeekUrl(tabUrl)) sawCorrectUrl = true;
    if (tabUrl && /^https?:/i.test(tabUrl) && !isDeepSeekUrl(tabUrl)) {
      return { kind: 'failed', detail: 'DeepSeek 标签页跳转到了其他页面，提示词未发送。请回到 chat.deepseek.com 后重试。' };
    }

    try {
      const response = await sendTabMessage(tabId, { type: MSG.CONTENT_EXECUTE, prompt: task.prompt });
      if (response && response.accepted === true) {
        task.dispatchedAt = Date.now();
        task.lastContentAt = Date.now();
        task.phase = 'accepted';
        await persistRuntime();
        refreshUi();
        log('prompt dispatched', task.id, 'tab=' + tabId);
        return { kind: 'accepted' };
      }
      if (response && response.accepted === false) {
        if (response.busy) {
          lastReason = 'DeepSeek 标签页正在处理另一条提示词';
        } else if (response.duplicate) {
          if (response.result) return { kind: 'duplicate', result: response.result };
          task.dispatchedAt = Date.now();
          task.lastContentAt = Date.now();
          task.phase = 'accepted';
          await persistRuntime();
          return { kind: 'accepted' };
        } else if (response.error === 'invalid-prompt') {
          return { kind: 'failed', detail: '提示词格式无效，未发送。' };
        } else {
          lastReason = String(response.error || '内容脚本拒绝了任务');
        }
      }
    } catch (err) {
      lastReason = String((err && err.message) || err);
      /* Typically "Receiving end does not exist" / "Could not establish
         connection": the content script is not loaded (tab opened before the
         extension was installed/reloaded, or page still loading). Inject and
         retry. The content script is idempotent, so double injection is safe. */
      if (Date.now() - lastInjectAt >= 500) {
        lastInjectAt = Date.now();
        const injected = await injectContentScript(tabId);
        if (injected.injected) {
          task.injected = true;
          await sleep(120);
          continue;
        }
        lastReason = injected.error || lastReason;
      }
    }
    await sleep(TIMING.TAB_READY_RETRY_MS);
  }

  if (activeTask !== task) return { kind: 'cancelled' };
  let detail;
  if (!sawCorrectUrl) {
    detail = 'DeepSeek 标签页在 45 秒内没有加载出 chat.deepseek.com，提示词未发送。请检查网络或手动打开页面后重试。';
  } else if (lastReason && /busy|另一条/.test(lastReason)) {
    detail = 'DeepSeek 标签页一直处于忙碌状态（已有另一条提示词在处理），提示词未发送。请稍后重试。';
  } else {
    detail = '无法连接 DeepSeek 页面中的扩展脚本（标签页可能仍在加载、已刷新或被页面限制），提示词未发送。请刷新 chat.deepseek.com 后重试。';
  }
  return { kind: 'failed', detail: detail };
}

async function finalizeActiveTask(result) {
  const task = activeTask;
  if (!task || task.finalizing) return;
  task.finalizing = true;
  activeTask = null;

  const frame = buildResult({
    id: task.id,
    state: result && result.state === 'sent' ? 'sent' : 'error',
    detail: result ? result.detail : ''
  });
  rememberResult(frame);
  deliver(frame, { buffer: true });

  if (frame.state === 'error') {
    await setLastError(frame.detail, 'task');
  } else if (lastError && lastError.source === 'task') {
    await clearLastError('task');
  }
  log('task finalized', task.id, frame.state, frame.detail || '');
  await persistRuntime();
  refreshUi();
  pumpQueue();
}

function onContentProgress(message, sender) {
  if (!activeTask || message.id !== activeTask.id) return;
  if (sender && sender.tab && activeTask.tabId != null && sender.tab.id !== activeTask.tabId) {
    /* A stale tab still working on the same id: ignore it. */
    return;
  }
  activeTask.lastContentAt = Date.now();
  if (typeof message.phase === 'string' && message.phase) {
    const phaseChanged = activeTask.phase !== message.phase;
    activeTask.phase = message.phase;
    if (message.phase === 'queued' && !activeTask.queuedSent) {
      activeTask.queuedSent = true;
      deliver(buildResult({ id: activeTask.id, state: 'queued' }), { buffer: true });
      persistRuntime();
      refreshUi();
      return;
    }
    if (!message.heartbeat && phaseChanged) {
      persistRuntime();
      refreshUi();
    }
  }
}

async function onContentResult(message, sender) {
  if (!message || typeof message.id !== 'string') return;
  if (message.state !== 'sent' && message.state !== 'error') return;

  if (activeTask && activeTask.id === message.id) {
    await finalizeActiveTask({ state: message.state, detail: message.detail || '' });
    return;
  }

  /* Late result (worker restarted, or duplicate): dedupe by id+state. */
  const existing = findRecentResult(message.id);
  if (existing && existing.state === message.state) return;
  const frame = buildResult({ id: message.id, state: message.state, detail: message.detail || '' });
  rememberResult(frame);
  deliver(frame, { buffer: true });
  if (frame.state === 'error') await setLastError(frame.detail, 'task');
  else if (lastError && lastError.source === 'task') await clearLastError('task');
  await persistRuntime();
  refreshUi();
  pumpQueue();
}

/* ---------------- recovery & watchdog ---------------- */

async function recoverActiveTask() {
  const task = activeTask;
  if (!task || !task.dispatchedAt || task.finalizing || task.recoveryInProgress) return;
  task.recoveryInProgress = true;
  try {
    const status = task.tabId == null ? null : await getContentStatus(task.tabId, task.id);
    if (activeTask !== task) return;
    if (status && status.result && status.result.id === task.id) {
      await finalizeActiveTask(status.result);
      return;
    }
    if (status && status.activeTaskId === task.id) {
      task.lastContentAt = Date.now();
      task.phase = (status.activeTask && status.activeTask.phase) || task.phase;
      return;
    }
    /* Content no longer knows the task and has no result. Could be a page
       reload or a lost worker; do not blindly re-send (risk of double send).
       The watchdog turns this into a clear error shortly. */
    task.lastContentAt = Date.now() - TIMING.CONTENT_SILENCE_LIMIT_MS;
  } finally {
    if (activeTask === task) task.recoveryInProgress = false;
  }
}

async function checkActiveTaskSilence() {
  const task = activeTask;
  if (!task || !task.dispatchedAt || task.watchdogBusy || task.recoveryInProgress) return;
  task.watchdogBusy = true;
  try {
    const status = task.tabId == null ? null : await getContentStatus(task.tabId, task.id);
    if (activeTask !== task) return;
    if (status && status.result && status.result.id === task.id) {
      await finalizeActiveTask(status.result);
      return;
    }
    if (status && status.activeTaskId === task.id) {
      task.lastContentAt = Date.now();
      task.phase = (status.activeTask && status.activeTask.phase) || task.phase;
      return;
    }
    await finalizeActiveTask({
      state: 'error',
      detail: '长时间没有收到 DeepSeek 页面的进度（标签页可能已刷新或扩展脚本被中断），未能确认发送结果。请查看 DeepSeek 页面后重试。'
    });
  } finally {
    if (activeTask === task) task.watchdogBusy = false;
  }
}

async function verifyAfterTabNavigation(tabId) {
  await sleep(2500);
  const task = activeTask;
  if (!task || task.tabId !== tabId || !task.dispatchedAt) return;
  const status = await getContentStatus(tabId, task.id);
  if (activeTask !== task) return;
  if (status && status.result && status.result.id === task.id) {
    await finalizeActiveTask(status.result);
    return;
  }
  if (status && status.activeTaskId === task.id) {
    task.lastContentAt = Date.now();
    return;
  }
  await finalizeActiveTask({
    state: 'error',
    detail: 'DeepSeek 标签页在发送过程中刷新或跳转，未能确认发送结果。请查看页面：若提示词未发送，请重新触发（原输入可能已丢失）。'
  });
}

/* ---------------- UI actions ---------------- */

async function openOrFocusDeepSeek() {
  const tabs = await chrome.tabs.query({ url: DEEPSEEK_MATCH_PATTERN });
  let lastFocused = null;
  try { lastFocused = await chrome.windows.getLastFocused({ windowTypes: ['normal'] }); } catch (_err) { lastFocused = null; }
  const chosen = chooseDeepSeekTab(tabs, {
    lastUsedTabId: lastUsedTabId,
    lastFocusedWindowId: lastFocused ? lastFocused.id : null
  });
  if (chosen) {
    try { await chrome.tabs.update(chosen.id, { active: true }); } catch (_err) { /* ignore */ }
    try { await chrome.windows.update(chosen.windowId, { focused: true }); } catch (_err) { /* ignore */ }
    await rememberLastUsedTab(chosen.id);
    return { tabId: chosen.id, created: false };
  }
  const createProps = { url: DEEPSEEK_URL, active: true };
  if (lastFocused && lastFocused.id != null) createProps.windowId = lastFocused.id;
  let tab = null;
  try {
    tab = await chrome.tabs.create(createProps);
  } catch (_err) {
    tab = await chrome.tabs.create({ url: DEEPSEEK_URL, active: true });
  }
  if (tab && tab.id != null) await rememberLastUsedTab(tab.id);
  return { tabId: tab ? tab.id : null, created: true };
}

async function handleUiMessage(message, sender) {
  if (!message || typeof message.type !== 'string') return { ok: false, error: 'invalid' };
  if (message.type === MSG.UI_GET_STATE) {
    nudgeReconnectFromUi();
    return { ok: true, state: buildPublicState() };
  }
  if (message.type === MSG.UI_RECONNECT) {
    requestRestart('ui');
    return { ok: true };
  }
  if (message.type === MSG.UI_CLEAR_ERROR) {
    await clearLastError();
    return { ok: true };
  }
  if (message.type === MSG.UI_OPEN_DEEPSEEK) {
    const res = await openOrFocusDeepSeek();
    return { ok: true, tabId: res.tabId, created: res.created };
  }
  return { ok: false, error: 'unknown-message' };
}

/* ---------------- event listeners (registered synchronously) ---------------- */

chrome.runtime.onMessage.addListener(function (message, sender, sendResponse) {
  if (!message || typeof message.type !== 'string') return;
  (async function () {
    await readyPromise;
    try {
      if (message.type === MSG.CONTENT_PROGRESS) {
        onContentProgress(message, sender);
        return { ok: true };
      }
      if (message.type === MSG.CONTENT_RESULT) {
        await onContentResult(message, sender);
        return { ok: true };
      }
      return await handleUiMessage(message, sender);
    } catch (err) {
      log('message handler error', String(err));
      return { ok: false, error: String((err && err.message) || err) };
    }
  })().then(function (response) {
    try { sendResponse(response); } catch (_err) { /* ignore */ }
  }, function (err) {
    try { sendResponse({ ok: false, error: String(err) }); } catch (_err) { /* ignore */ }
  });
  return true;
});

chrome.storage.onChanged.addListener(function (changes, areaName) {
  if (areaName !== 'local') return;
  if (changes[STORAGE_KEYS.bridgeUrl]) {
    requestRestart('storage');
  }
  if (changes[STORAGE_KEYS.settings] && changes[STORAGE_KEYS.settings].newValue) {
    settings = Object.assign({ focusDeepSeek: true }, changes[STORAGE_KEYS.settings].newValue);
    refreshUi();
  }
});

chrome.alarms.onAlarm.addListener(function (alarm) {
  if (!alarm || alarm.name !== TIMING.ALARM_NAME) return;
  ensureAliveWork().catch(function (err) { log('alarm work failed', String(err)); });
});

chrome.runtime.onInstalled.addListener(function (details) {
  ensureAliveWork().catch(function () {});
  if (details && details.reason === 'install') {
    callChrome(function () { return chrome.runtime.openOptionsPage(); });
  }
});

chrome.runtime.onStartup.addListener(function () {
  ensureAliveWork().catch(function () {});
});

chrome.tabs.onActivated.addListener(function (activeInfo) {
  if (!activeInfo) return;
  chrome.tabs.get(activeInfo.tabId, function (tab) {
    let err = null;
    try { err = chrome.runtime.lastError; } catch (_err) { err = null; }
    if (err || !tab) return;
    if (isDeepSeekUrl(tab.url || tab.pendingUrl || '')) rememberLastUsedTab(tab.id);
  });
});

chrome.tabs.onRemoved.addListener(function (tabId) {
  if (lastUsedTabId === tabId) {
    lastUsedTabId = null;
    callChrome(function () { return chrome.storage.local.remove(STORAGE_KEYS.lastUsedTabId); });
  }
  if (activeTask && activeTask.tabId === tabId) {
    const detail = activeTask.dispatchedAt
      ? 'DeepSeek 标签页已关闭，未能确认发送结果；若尚未发送，提示词可能已丢失。请重新打开页面后重试。'
      : 'DeepSeek 标签页已关闭，提示词未发送。';
    finalizeActiveTask({ state: 'error', detail: detail }).catch(function () {});
  }
});

chrome.tabs.onUpdated.addListener(function (tabId, changeInfo) {
  if (!activeTask || activeTask.tabId !== tabId || !activeTask.dispatchedAt) return;
  if (changeInfo && changeInfo.status === 'loading') {
    setTimeout(function () { verifyAfterTabNavigation(tabId).catch(function () {}); }, 0);
  }
});

/* ---------------- bootstrap ---------------- */

function startWatchdog() {
  if (watchdogTimer) clearInterval(watchdogTimer);
  watchdogTimer = setInterval(function () {
    if (!activeTask || !activeTask.dispatchedAt) return;
    if (Date.now() - activeTask.lastContentAt > TIMING.CONTENT_SILENCE_LIMIT_MS) {
      checkActiveTaskSilence().catch(function (err) { log('watchdog error', String(err)); });
    }
  }, TIMING.WATCHDOG_INTERVAL_MS);
}

(async function bootstrap() {
  try {
    await loadPersisted();
  } catch (err) {
    log('bootstrap load failed', String(err));
  }
  try {
    setupAlarm();
    startWatchdog();
    await connectToBridge({ reason: 'startup' });
  } catch (err) {
    log('bootstrap connect failed', String(err));
  }
  try {
    refreshUi();
    pumpQueue();
    if (activeTask) setTimeout(function () { recoverActiveTask().catch(function () {}); }, 1200);
  } catch (err) {
    log('bootstrap post failed', String(err));
  } finally {
    if (resolveReady) { resolveReady(); resolveReady = null; }
  }
})();
