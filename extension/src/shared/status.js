/*
 * Fushi Study Bridge — pure presentation helpers for connection status.
 */
(function (root, factory) {
  'use strict';
  var api = factory();
  root.FushiCore = Object.assign(root.FushiCore || {}, api);
  if (typeof module === 'object' && module.exports) module.exports = api;
})(typeof globalThis !== 'undefined' ? globalThis : this, function () {
  'use strict';

  var COLORS = {
    connected: '#15803d',
    connecting: '#b45309',
    error: '#b91c1c',
    unconfigured: '#6b7280'
  };

  function connectionLabel(status) {
    switch (status) {
      case 'connected':
        return '已连接';
      case 'connecting':
        return '正在连接…';
      case 'error':
        return '未连接，自动重试中';
      case 'unconfigured':
        return '尚未配置';
      default:
        return '未知状态';
    }
  }

  /* chrome.action badge mapping: ON / … / ! / (empty). Badge text max 4 chars. */
  function badgeForConnection(status) {
    switch (status) {
      case 'connected':
        return { text: 'ON', color: COLORS.connected, title: 'Fushi Study Bridge — 已连接' };
      case 'connecting':
        return { text: '…', color: COLORS.connecting, title: 'Fushi Study Bridge — 正在连接桌面助手…' };
      case 'error':
        return { text: '!', color: COLORS.error, title: 'Fushi Study Bridge — 未连接，正在自动重试' };
      default:
        return { text: '', color: COLORS.unconfigured, title: 'Fushi Study Bridge — 尚未配置配对地址' };
    }
  }

  function badgeForErrorDetail(detail) {
    return { text: '!', color: COLORS.error, title: 'Fushi Study Bridge — ' + String(detail || '发生错误') };
  }

  return {
    BADGE_COLORS: COLORS,
    connectionLabel: connectionLabel,
    badgeForConnection: badgeForConnection,
    badgeForErrorDetail: badgeForErrorDetail
  };
});
