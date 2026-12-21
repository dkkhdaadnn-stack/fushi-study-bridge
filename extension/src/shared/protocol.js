/*
 * Fushi Study Bridge — local WebSocket protocol helpers (docs/protocol.md).
 *
 * The message shapes here are a contract; do not change them without updating
 * docs/protocol.md (which this extension does not own).
 */
(function (root, factory) {
  'use strict';
  var base = root.FushiCore || {};
  var constants = base.TIMING ? base : (typeof require === 'function' ? require('./constants.js') : {});
  var textApi = base.formatDetail ? base : (typeof require === 'function' ? require('./text.js') : {});
  var api = factory(constants, textApi);
  root.FushiCore = Object.assign(root.FushiCore || {}, api);
  if (typeof module === 'object' && module.exports) module.exports = api;
})(typeof globalThis !== 'undefined' ? globalThis : this, function (C, T) {
  'use strict';

  var VERSION = (C && C.VERSION) || '0.2.0';
  var TIMING = (C && C.TIMING) || {};
  var formatDetail = T.formatDetail || function (text, fallback, max) {
    var s = String(text == null ? '' : text).replace(/\s+/g, ' ').trim() || String(fallback || '未知错误');
    var limit = max || 240;
    return s.length > limit ? s.slice(0, limit - 1) + '…' : s;
  };

  var RESULT_STATES = ['sent', 'queued', 'error'];
  var INBOUND_TYPES = Object.freeze({ READY: 'ready', PROMPT: 'prompt', PONG: 'pong' });
  var PROMPT_META_FIELDS = ['mode', 'title', 'cue', 'positionMs', 'playbackMode'];

  /*
   * Parse an incoming text frame. Unknown `type`s are still valid messages —
   * callers must ignore them (protocol: “未知 type 应忽略”).
   * Returns {ok:true, message} or {ok:false, error}.
   */
  function parseIncoming(raw) {
    if (typeof raw !== 'string') return { ok: false, error: '消息不是文本帧' };
    var trimmed = raw.trim();
    if (!trimmed) return { ok: false, error: '收到空消息' };
    var parsed;
    try {
      parsed = JSON.parse(trimmed);
    } catch (_err) {
      return { ok: false, error: '收到无法解析的 JSON' };
    }
    if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
      return { ok: false, error: '消息必须是 JSON 对象' };
    }
    if (typeof parsed.type !== 'string' || !parsed.type) {
      return { ok: false, error: '消息缺少 type 字段' };
    }
    return { ok: true, message: parsed };
  }

  /* Keep only the documented, display-only meta fields; never trust types. */
  function normalizeMeta(meta) {
    var out = {};
    if (!meta || typeof meta !== 'object' || Array.isArray(meta)) return out;
    for (var i = 0; i < PROMPT_META_FIELDS.length; i += 1) {
      var key = PROMPT_META_FIELDS[i];
      if (!Object.prototype.hasOwnProperty.call(meta, key)) continue;
      var value = meta[key];
      if (key === 'positionMs') {
        if (typeof value === 'number' && isFinite(value)) out[key] = value;
      } else if (typeof value === 'string') {
        out[key] = value.slice(0, 300);
      }
    }
    return out;
  }

  /*
   * Validate and normalize a `prompt` message.
   * `text` is returned VERBATIM (never trimmed or rewritten) — only checked for
   * being a non-empty string.
   * Returns {ok:true, prompt:{id,text,meta}} or {ok:false, id?, error}.
   */
  function normalizePrompt(message) {
    if (!message || typeof message !== 'object' || Array.isArray(message)) {
      return { ok: false, error: '提示词消息格式无效' };
    }
    var id = message.id;
    if (typeof id === 'number' && isFinite(id)) id = String(id);
    if (typeof id !== 'string') {
      return { ok: false, error: '提示词缺少 id' };
    }
    if (!id.trim()) {
      return { ok: false, error: '提示词 id 为空' };
    }
    if (id.length > 200) {
      return { ok: false, id: id.slice(0, 200), error: '提示词 id 过长' };
    }
    var text = message.text;
    if (typeof text !== 'string') {
      return { ok: false, id: id, error: '提示词 text 不是字符串' };
    }
    if (!text.trim()) {
      return { ok: false, id: id, error: '提示词内容为空' };
    }
    var maxLength = (TIMING && TIMING.MAX_PROMPT_TEXT_LENGTH) || 200000;
    if (text.length > maxLength) {
      return { ok: false, id: id, error: '提示词过长（' + text.length + ' 字符，上限 ' + maxLength + '）' };
    }
    if (text.indexOf('\u0000') !== -1) {
      return { ok: false, id: id, error: '提示词包含非法空字符' };
    }
    return { ok: true, prompt: { id: id, text: text, meta: normalizeMeta(message.meta) } };
  }

  function buildHello(version) {
    return { type: 'hello', version: version || VERSION };
  }

  function buildPing() {
    return { type: 'ping' };
  }

  function buildAck(id) {
    return { type: 'ack', id: String(id), kind: 'accepted' };
  }

  /*
   * Tell the desktop assistant whether it may show bottom-right balloon
   * notifications. The extension stores the user's choice and re-sends it
   * after every (re)connect/hello so the assistant can persist it in settings.json.
   */
  function buildSetNotifications(enabled) {
    return { type: 'set-notifications', enabled: !!enabled };
  }

  /*
   * Build the protocol `result` frame.
   *   state=sent   -> ok:true,  detail:""
   *   state=queued -> ok:true,  detail:""   (accepted, will be sent later)
   *   state=error  -> ok:false, detail: a short Chinese explanation
   * `ok` is derived from `state` so an inconsistent frame cannot be produced.
   */
  function buildResult(input) {
    var raw = input || {};
    var id = raw.id == null ? '' : String(raw.id);
    var state = RESULT_STATES.indexOf(raw.state) !== -1 ? raw.state : 'error';
    if (state === 'error') {
      return {
        type: 'result',
        id: id,
        ok: false,
        state: 'error',
        detail: formatDetail(raw.detail, '发送失败，请查看 DeepSeek 标签页。', (TIMING && TIMING.DETAIL_MAX_LENGTH) || 240)
      };
    }
    return { type: 'result', id: id, ok: true, state: state, detail: '' };
  }

  function isPong(message) {
    return !!message && message.type === 'pong';
  }

  function isReady(message) {
    return !!message && message.type === 'ready';
  }

  return {
    RESULT_STATES: RESULT_STATES,
    INBOUND_TYPES: INBOUND_TYPES,
    parseIncoming: parseIncoming,
    normalizeMeta: normalizeMeta,
    normalizePrompt: normalizePrompt,
    buildHello: buildHello,
    buildPing: buildPing,
    buildAck: buildAck,
    buildSetNotifications: buildSetNotifications,
    buildResult: buildResult,
    isPong: isPong,
    isReady: isReady
  };
});
