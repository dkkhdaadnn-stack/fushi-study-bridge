/* Fushi Study Bridge — popup logic (no inline scripts; MV3 CSP friendly). */
(function () {
  'use strict';

  var C = globalThis.FushiCore || {};
  var MSG = C.MSG || {};
  var STORAGE_KEYS = C.STORAGE_KEYS || {};
  var VERSION = C.VERSION || '0.4.5';
  var connectionLabel = C.connectionLabel || function (status) { return status || '未知状态'; };

  var PHASE_LABELS = {
    'starting': '准备中',
    'locating-tab': '选择标签页',
    'dispatching': '连接页面',
    'accepted': '页面已接收',
    'waiting-page': '等待页面加载',
    'waiting-busy': '等待 DeepSeek 空闲',
    'queued': '已排队',
    'filling': '写入提示词',
    'sending': '发送中',
    'waiting-idle': '等待可发送',
    'recovering': '恢复任务'
  };

  var STATUS_CLASSES = {
    connected: 'pill pill-connected',
    connecting: 'pill pill-connecting',
    error: 'pill pill-error',
    unconfigured: 'pill pill-unconfigured'
  };

  function $(id) { return document.getElementById(id); }

  var els = {
    version: $('version'),
    statusPill: $('statusPill'),
    statusLabel: $('statusLabel'),
    connectionDetail: $('connectionDetail'),
    bridgeUrl: $('bridgeUrl'),
    pendingCount: $('pendingCount'),
    serverInfo: $('serverInfo'),
    lastResult: $('lastResult'),
    setupHint: $('setupHint'),
    setupButton: $('setupButton'),
    taskCard: $('taskCard'),
    taskTitle: $('taskTitle'),
    taskPhase: $('taskPhase'),
    taskPreview: $('taskPreview'),
    queueInfo: $('queueInfo'),
    errorCard: $('errorCard'),
    errorTime: $('errorTime'),
    errorText: $('errorText'),
    clearError: $('clearError'),
    versionHint: $('versionHint'),
    versionHintText: $('versionHintText'),
    reloadExtension: $('reloadExtension'),
    openDeepSeek: $('openDeepSeek'),
    reconnect: $('reconnect'),
    openOptions: $('openOptions')
  };

  var actionBusy = false;
  var refreshing = false;
  var pollTimer = null;
  var transientUntil = 0;

  function setText(el, text) {
    if (el) el.textContent = text == null ? '' : String(text);
  }

  function formatClock(timestamp) {
    if (!timestamp) return '';
    try {
      var d = new Date(timestamp);
      if (isNaN(d.getTime())) return '';
      return d.toLocaleTimeString('zh-CN', { hour12: false, hour: '2-digit', minute: '2-digit' });
    } catch (_err) {
      return '';
    }
  }

  function formatDateTime(timestamp) {
    if (!timestamp) return '';
    try {
      var d = new Date(timestamp);
      if (isNaN(d.getTime())) return '';
      var now = new Date();
      var sameDay = d.getFullYear() === now.getFullYear() && d.getMonth() === now.getMonth() && d.getDate() === now.getDate();
      var time = d.toLocaleTimeString('zh-CN', { hour12: false, hour: '2-digit', minute: '2-digit' });
      if (sameDay) return '今天 ' + time;
      return (d.getMonth() + 1) + '月' + d.getDate() + '日 ' + time;
    } catch (_err) {
      return '';
    }
  }

  function sendMessage(message) {
    return new Promise(function (resolve) {
      try {
        chrome.runtime.sendMessage(message, function (response) {
          var err = null;
          try { err = chrome.runtime.lastError; } catch (_err) { err = null; }
          if (err) resolve({ ok: false, error: String(err.message || err) });
          else resolve(response && typeof response === 'object' ? response : { ok: false, error: '扩展后台没有响应' });
        });
      } catch (err) {
        resolve({ ok: false, error: String((err && err.message) || err) });
      }
    });
  }

  function transient(text) {
    transientUntil = Date.now() + 2200;
    setText(els.connectionDetail, text);
  }

  function render(state) {
    if (!state || typeof state !== 'object') return;
    setText(els.version, 'v' + (state.version || VERSION));

    var conn = state.connection || {};
    var status = conn.status || 'unconfigured';
    els.statusPill.className = STATUS_CLASSES[status] || STATUS_CLASSES.unconfigured;
    setText(els.statusLabel, connectionLabel(status));
    if (Date.now() >= transientUntil) {
      setText(els.connectionDetail, conn.detail || '等待桌面助手连接信息…');
    }
    setText(els.bridgeUrl, conn.urlMasked || '');
    els.bridgeUrl.title = conn.urlMasked ? '配对地址（令牌已隐藏）：' + conn.urlMasked : '尚未配置配对地址';
    els.setupHint.hidden = !(status === 'unconfigured' || !conn.urlMasked);

    setText(els.pendingCount, Number(state.pendingCount) || 0);

    var serverText = '—';
    if (conn.server) {
      serverText = conn.server + (conn.serverVersion ? ' ' + conn.serverVersion : '');
    } else if (status === 'connected') {
      serverText = '已连接';
    }
    setText(els.serverInfo, serverText);
    els.serverInfo.title = serverText;

    var mismatch = status === 'connected' && C.versionMismatchNotice
      ? C.versionMismatchNotice(state.version || VERSION, conn.serverVersion || '')
      : null;
    if (mismatch) {
      setText(els.versionHintText, mismatch.text);
      els.versionHint.hidden = false;
      els.reloadExtension.hidden = !mismatch.canReload;
      els.reloadExtension.disabled = actionBusy;
    } else {
      setText(els.versionHintText, '');
      els.versionHint.hidden = true;
      els.reloadExtension.hidden = true;
    }

    var results = Array.isArray(state.recentResults) ? state.recentResults : [];
    if (results.length) {
      var latest = results[0];
      var stateLabel = latest.state === 'sent' ? '已发送' : (latest.state === 'queued' ? '已排队' : '失败');
      var stamp = formatClock(latest.at);
      setText(els.lastResult, stateLabel + (stamp ? ' · ' + stamp : ''));
      els.lastResult.title = latest.detail || stateLabel;
    } else {
      setText(els.lastResult, '—');
      els.lastResult.title = '';
    }

    var queue = Array.isArray(state.queue) ? state.queue : [];
    var active = state.activeTask || null;
    if (active) {
      els.taskCard.hidden = false;
      setText(els.taskTitle, '正在处理');
      setText(els.taskPhase, PHASE_LABELS[active.phase] || active.phase || '处理中');
      setText(els.taskPreview, active.preview || '（提示词内容为空）');
      if (queue.length) {
        els.queueInfo.hidden = false;
        setText(els.queueInfo, '后面还有 ' + queue.length + ' 条提示词排队。');
      } else {
        els.queueInfo.hidden = true;
      }
    } else if (queue.length) {
      els.taskCard.hidden = false;
      setText(els.taskTitle, '排队中');
      setText(els.taskPhase, '等待中');
      setText(els.taskPreview, queue[0].preview || '（提示词内容为空）');
      els.queueInfo.hidden = queue.length < 2;
      setText(els.queueInfo, queue.length > 1 ? '共 ' + queue.length + ' 条提示词排队。' : '');
    } else {
      els.taskCard.hidden = true;
    }

    if (state.lastError && state.lastError.message) {
      els.errorCard.hidden = false;
      setText(els.errorText, state.lastError.message);
      var sourceLabel = state.lastError.source === 'connection' ? '连接' : '发送';
      setText(els.errorTime, (formatDateTime(state.lastError.at) || '') + ' · ' + sourceLabel);
    } else {
      els.errorCard.hidden = true;
    }

    els.reconnect.disabled = actionBusy;
    els.openDeepSeek.disabled = actionBusy;
    if (!els.reloadExtension.hidden) els.reloadExtension.disabled = actionBusy;
  }

  async function refresh() {
    if (refreshing) return;
    refreshing = true;
    try {
      var response = await sendMessage({ type: MSG.UI_GET_STATE });
      if (response && response.ok && response.state) {
        render(response.state);
      } else {
        els.statusPill.className = STATUS_CLASSES.error;
        setText(els.statusLabel, '后台未响应');
        setText(els.connectionDetail, '无法读取扩展状态：' + ((response && response.error) || '请重新打开弹窗或重新加载扩展。'));
      }
    } finally {
      refreshing = false;
    }
  }

  async function withAction(button, work) {
    if (actionBusy) return;
    actionBusy = true;
    button.disabled = true;
    try {
      await work();
    } finally {
      actionBusy = false;
      button.disabled = false;
      els.reconnect.disabled = false;
      els.openDeepSeek.disabled = false;
    }
  }

  els.openDeepSeek.addEventListener('click', function () {
    withAction(els.openDeepSeek, async function () {
      var response = await sendMessage({ type: MSG.UI_OPEN_DEEPSEEK });
      if (response && response.ok) {
        transient(response.created ? '已打开 DeepSeek 标签页。' : '已切换到 DeepSeek 标签页。');
      } else {
        transient('打开 DeepSeek 失败：' + ((response && response.error) || '未知错误'));
      }
      setTimeout(refresh, 250);
    });
  });

  els.reconnect.addEventListener('click', function () {
    withAction(els.reconnect, async function () {
      transient('正在重新连接桌面助手…');
      var response = await sendMessage({ type: MSG.UI_RECONNECT });
      if (!response || !response.ok) {
        transient('重连操作失败：' + ((response && response.error) || '未知错误'));
      }
      setTimeout(refresh, 350);
    });
  });

  els.openOptions.addEventListener('click', function () {
    chrome.runtime.openOptionsPage();
  });

  els.setupButton.addEventListener('click', function () {
    chrome.runtime.openOptionsPage();
  });

  els.reloadExtension.addEventListener('click', function () {
    try {
      transient('正在重新加载扩展…');
      chrome.runtime.reload();
    } catch (_err) {
      transient('重新加载失败，请到 edge://extensions 手动重新加载扩展。');
    }
  });

  els.clearError.addEventListener('click', function () {
    sendMessage({ type: MSG.UI_CLEAR_ERROR }).then(function () {
      els.errorCard.hidden = true;
      refresh();
    });
  });

  chrome.storage.onChanged.addListener(function (changes, areaName) {
    if (areaName === 'session' && changes[STORAGE_KEYS.publicState] && changes[STORAGE_KEYS.publicState].newValue) {
      try { render(changes[STORAGE_KEYS.publicState].newValue); } catch (_err) { /* ignore */ }
    }
    if (areaName === 'local' && changes[STORAGE_KEYS.bridgeUrl]) {
      refresh();
    }
  });

  document.addEventListener('visibilitychange', function () {
    if (!document.hidden) refresh();
  });

  refresh();
  pollTimer = setInterval(function () {
    if (!document.hidden) refresh();
  }, 900);
  window.addEventListener('beforeunload', function () {
    if (pollTimer) clearInterval(pollTimer);
  });
})();
