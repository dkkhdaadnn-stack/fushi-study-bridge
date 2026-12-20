/*
 * Fushi Study Bridge — pairing URL validation and display helpers.
 *
 * Security: the pairing token is only ever sent to a loopback WebSocket.
 * Non-loopback hosts are rejected so a mistyped/pasted URL cannot leak the
 * token to a remote server.
 */
(function (root, factory) {
  'use strict';
  var api = factory();
  root.FushiCore = Object.assign(root.FushiCore || {}, api);
  if (typeof module === 'object' && module.exports) module.exports = api;
})(typeof globalThis !== 'undefined' ? globalThis : this, function () {
  'use strict';

  var DEFAULT_BRIDGE_PORT = 47831;
  var LOOPBACK_HOSTS = ['127.0.0.1', 'localhost'];

  function isLoopbackHost(hostname) {
    return LOOPBACK_HOSTS.indexOf(String(hostname || '').toLowerCase()) !== -1;
  }

  /*
   * Validate + normalize a pairing URL.
   * Success: {ok:true, url, host, port, token, warnings:[]}
   * Failure: {ok:false, error}
   */
  function parseBridgeUrl(input) {
    var raw = typeof input === 'string' ? input.trim() : '';
    if (!raw) {
      return {
        ok: false,
        error: '请粘贴托盘助手复制的配对地址（形如 ws://127.0.0.1:47831/ws?token=…）。'
      };
    }

    var u;
    try {
      u = new URL(raw);
    } catch (_err) {
      return { ok: false, error: '配对地址格式无效，请完整粘贴形如 ws://127.0.0.1:47831/ws?token=… 的地址。' };
    }

    if (u.protocol !== 'ws:') {
      if (u.protocol === 'http:' || u.protocol === 'https:') {
        return { ok: false, error: '配对地址必须以 ws:// 开头（不是 http:// 或 https://）。' };
      }
      return { ok: false, error: '配对地址必须以 ws:// 开头。' };
    }

    var host = u.hostname.toLowerCase();
    if (!isLoopbackHost(host)) {
      return {
        ok: false,
        error: '出于安全考虑，只允许连接本机回环地址（127.0.0.1 或 localhost）；不会把配对令牌发往其他主机。'
      };
    }
    if (u.username || u.password) {
      return { ok: false, error: '配对地址不应包含用户名或密码。' };
    }
    if (!u.port) {
      return { ok: false, error: '配对地址缺少端口（默认应为 47831），请从托盘助手重新复制完整地址。' };
    }
    if (u.pathname !== '/ws') {
      return { ok: false, error: '配对地址的路径应为 /ws，请从托盘助手重新复制完整地址。' };
    }

    var token = u.searchParams.get('token') || '';
    if (!token.trim()) {
      return { ok: false, error: '配对地址缺少 token 参数，请从托盘助手重新复制。' };
    }

    var warnings = [];
    if (host === 'localhost') {
      warnings.push('建议使用 127.0.0.1：助手只监听 IPv4 回环地址，部分系统上 localhost 可能先解析为 ::1 而连接失败。');
    }
    if (!/^[0-9a-fA-F]{32,}$/.test(token)) {
      warnings.push('token 不是至少 32 位十六进制字符，请确认复制完整。');
    }

    return {
      ok: true,
      url: 'ws://' + host + ':' + u.port + '/ws?token=' + encodeURIComponent(token),
      host: host,
      port: Number(u.port),
      token: token,
      warnings: warnings
    };
  }

  function isValidBridgeUrl(input) {
    return parseBridgeUrl(input).ok === true;
  }

  function maskToken(token) {
    var s = String(token || '');
    if (!s) return '';
    if (s.length <= 8) return '••••••';
    return s.slice(0, 4) + '…' + s.slice(-4);
  }

  /* Display-safe pairing address: token is shortened so popups/screenshots do not leak it. */
  function maskBridgeUrl(value) {
    var raw = String(value == null ? '' : value).trim();
    if (!raw) return '';
    try {
      var u = new URL(raw);
      var token = u.searchParams.get('token') || '';
      var query = token ? '?token=' + maskToken(token) : '';
      return u.protocol + '//' + u.host + u.pathname + query;
    } catch (_err) {
      return '';
    }
  }

  /*
   * Turn a WebSocket close event into a short Chinese explanation. Never
   * includes the pairing token.
   */
  function describeCloseEvent(code, reason, everConnected) {
    var r = '';
    if (typeof reason === 'string') r = reason.replace(/\s+/g, ' ').trim().slice(0, 120);
    switch (Number(code)) {
      case 1000:
        return '桌面助手关闭了连接，正在自动重连…';
      case 1001:
        return '桌面助手正在退出，稍后会自动重连…';
      case 1003:
      case 1008:
        return '配对被拒绝：令牌可能已失效，请从托盘助手重新复制配对地址并在设置中保存。';
      case 1006:
        return everConnected
          ? '与桌面助手的连接意外中断，正在自动重连…'
          : '无法连接桌面助手。请确认托盘助手已启动，且端口与配对地址一致。';
      case 1011:
        return '桌面助手内部出错，正在自动重连…';
      case 1013:
        return '桌面助手暂时不可用，稍后会自动重连…';
      default:
        return '连接已断开' + (r ? '（' + r + '）' : '') + '，正在自动重连…';
    }
  }

  return {
    DEFAULT_BRIDGE_PORT: DEFAULT_BRIDGE_PORT,
    isLoopbackHost: isLoopbackHost,
    parseBridgeUrl: parseBridgeUrl,
    isValidBridgeUrl: isValidBridgeUrl,
    maskToken: maskToken,
    maskBridgeUrl: maskBridgeUrl,
    describeCloseEvent: describeCloseEvent
  };
});
