/*
 * Fushi Study Bridge — shared constants.
 *
 * Loaded as a classic script in every extension context (service worker via
 * importScripts, content scripts via manifest order, popup/options via script
 * tags) and as a CommonJS module in Node's built-in test runner.
 */
(function (root, factory) {
  'use strict';
  var api = factory();
  root.FushiCore = Object.assign(root.FushiCore || {}, api);
  if (typeof module === 'object' && module.exports) module.exports = api;
})(typeof globalThis !== 'undefined' ? globalThis : this, function () {
  'use strict';

  var VERSION = '0.5.0';
  var EXTENSION_NAME = 'Fushi Study Bridge';

  var DEEPSEEK_ORIGIN = 'https://chat.deepseek.com';
  var DEEPSEEK_URL = 'https://chat.deepseek.com/';
  var DEEPSEEK_MATCH_PATTERN = 'https://chat.deepseek.com/*';

  /* chrome.storage.local keys. `bridgeUrl` is part of the pairing contract. */
  var STORAGE_KEYS = Object.freeze({
    bridgeUrl: 'bridgeUrl',
    settings: 'fsbSettings',
    lastError: 'fsbLastError',
    lastUsedTabId: 'fsbLastUsedTabId',
    runtime: 'fsbRuntime', // chrome.storage.session only
    publicState: 'fsbPublicState' // chrome.storage.session only
  });

  /* Message types between background <-> content script <-> popup/options. */
  var MSG = Object.freeze({
    // background -> content
    CONTENT_PING: 'fsb.content.ping',
    CONTENT_EXECUTE: 'fsb.content.execute',
    CONTENT_GET_STATUS: 'fsb.content.getStatus',
    // content -> background
    CONTENT_PROGRESS: 'fsb.content.progress',
    CONTENT_RESULT: 'fsb.content.result',
    // popup / options -> background
    UI_GET_STATE: 'fsb.ui.getState',
    UI_RECONNECT: 'fsb.ui.reconnect',
    UI_OPEN_DEEPSEEK: 'fsb.ui.openDeepSeek',
    UI_CLEAR_ERROR: 'fsb.ui.clearError'
  });

  var CONNECTION_STATUS = Object.freeze({
    UNCONFIGURED: 'unconfigured',
    CONNECTING: 'connecting',
    CONNECTED: 'connected',
    ERROR: 'error'
  });

  var TIMING = Object.freeze({
    /* WebSocket keep-alive: contract says ping every 20 seconds. */
    WS_PING_INTERVAL_MS: 20000,
    WS_CONNECT_TIMEOUT_MS: 8000,
    WS_PONG_TIMEOUT_MS: 45000,
    /* Auto reconnect backoff (exponential, capped). Keep the cap short: the tray
       may be restarted at any moment, and a 30 s cap made a fresh tray look
       "stuck" until the user clicked 重新连接. Loopback retries are cheap. */
    RECONNECT_BASE_MS: 600,
    RECONNECT_MAX_MS: 4000,
    /* While the popup/options page is polling state, nudge a disconnected
       worker at most this often (instead of waiting for the backoff timer). */
    RECONNECT_UI_NUDGE_MIN_MS: 1200,
    /* chrome.alarms fallback: wakes a sleeping service worker. >= 0.5 min. */
    ALARM_NAME: 'fsb-keepalive',
    ALARM_PERIOD_MINUTES: 0.5,
    /* Background <-> content script. */
    CONTENT_PING_TIMEOUT_MS: 1200,
    TAB_READY_TIMEOUT_MS: 45000,
    TAB_READY_RETRY_MS: 350,
    WATCHDOG_INTERVAL_MS: 5000,
    CONTENT_SILENCE_LIMIT_MS: 40000,
    /* Content script task timings. */
    PAGE_READY_TIMEOUT_MS: 30000,
    IDLE_WAIT_TIMEOUT_MS: 10 * 60 * 1000,
    IDLE_POLL_MS: 500,
    FILL_CONFIRM_DELAY_MS: 70,
    ENTER_CONFIRM_WAIT_MS: 1400,
    CLICK_CONFIRM_WAIT_MS: 1600,
    DISABLED_SEND_GRACE_MS: 900,
    MAX_SOFT_ENTER_NO_EFFECT: 3,
    SOFT_RETRY_DELAYS_MS: [800, 1600, 2400],
    PROGRESS_HEARTBEAT_MS: 8000,
    EVIDENCE_POLL_MS: 120,
    /* Limits. */
    MAX_PROMPT_TEXT_LENGTH: 200000,
    MAX_RECENT_RESULTS: 20,
    MAX_OUTBOX: 40,
    DETAIL_MAX_LENGTH: 240,
    PREVIEW_MAX_LENGTH: 90
  });

  return {
    VERSION: VERSION,
    EXTENSION_NAME: EXTENSION_NAME,
    DEEPSEEK_ORIGIN: DEEPSEEK_ORIGIN,
    DEEPSEEK_URL: DEEPSEEK_URL,
    DEEPSEEK_MATCH_PATTERN: DEEPSEEK_MATCH_PATTERN,
    STORAGE_KEYS: STORAGE_KEYS,
    MSG: MSG,
    CONNECTION_STATUS: CONNECTION_STATUS,
    TIMING: TIMING
  };
});
