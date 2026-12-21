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

  function parseVersion(value) {
    var text = String(value == null ? '' : value).trim();
    var match = /^(\d+)\.(\d+)\.(\d+)(?:[-+].*)?$/.exec(text);
    if (!match) return null;
    return [Number(match[1]), Number(match[2]), Number(match[3])];
  }

  /* 返回 -1/0/1；任一侧不是三段式版本时返回 null。 */
  function compareVersions(left, right) {
    var a = parseVersion(left);
    var b = parseVersion(right);
    if (!a || !b) return null;
    for (var i = 0; i < 3; i += 1) {
      if (a[i] !== b[i]) return a[i] < b[i] ? -1 : 1;
    }
    return 0;
  }

  /*
   * 扩展与托盘助手的版本提示：相同（或任一侧未报告版本）返回 null；
   * 否则返回展示文案与是否适合直接“重新加载扩展”。仅当扩展较旧时
   * canReload 为 true；扩展较新时需升级托盘助手。
   */
  function versionMismatchNotice(extensionVersion, bridgeVersion) {
    var ext = String(extensionVersion == null ? '' : extensionVersion).trim();
    var bridge = String(bridgeVersion == null ? '' : bridgeVersion).trim();
    if (!ext || !bridge) return null;
    var cmp = compareVersions(ext, bridge);
    if (cmp === 0) return null;
    if (cmp === null) {
      return {
        kind: 'unknown',
        extensionVersion: ext,
        bridgeVersion: bridge,
        canReload: false,
        text: '扩展 ' + ext + ' 与托盘助手 ' + bridge + ' 版本不一致。请同步更新托盘助手与扩展，并重新加载扩展。'
      };
    }
    if (cmp < 0) {
      return {
        kind: 'extension-older',
        extensionVersion: ext,
        bridgeVersion: bridge,
        canReload: true,
        text: '当前扩展 ' + ext + ' 比托盘助手 ' + bridge + ' 旧。请重新加载扩展；若仍提示，请安装新版扩展。'
      };
    }
    return {
      kind: 'extension-newer',
      extensionVersion: ext,
      bridgeVersion: bridge,
      canReload: false,
      text: '当前扩展 ' + ext + ' 比托盘助手 ' + bridge + ' 新。请安装新版托盘助手，或重新加载与助手同版本的扩展文件。'
    };
  }

  return {
    BADGE_COLORS: COLORS,
    connectionLabel: connectionLabel,
    badgeForConnection: badgeForConnection,
    badgeForErrorDetail: badgeForErrorDetail,
    compareVersions: compareVersions,
    versionMismatchNotice: versionMismatchNotice
  };
});
