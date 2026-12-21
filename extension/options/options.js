/* Fushi Study Bridge — options page logic (no inline scripts; MV3 CSP friendly). */
(function () {
  'use strict';

  var C = globalThis.FushiCore || {};
  var MSG = C.MSG || {};
  var VERSION = C.VERSION || '0.2.0';
  var STORAGE_KEYS = C.STORAGE_KEYS || { bridgeUrl: 'bridgeUrl', settings: 'fsbSettings', publicState: 'fsbPublicState' };
  var DEFAULT_SETTINGS = C.DEFAULT_SETTINGS || { focusDeepSeek: true, showBalloonNotifications: true };
  var parseBridgeUrl = C.parseBridgeUrl || function () { return { ok: false, error: '内部错误：URL 校验模块未加载。' }; };
  var connectionLabel = C.connectionLabel || function (s) { return s || '未知状态'; };

  var STATUS_CLASSES = {
    connected: 'pill pill-connected',
    connecting: 'pill pill-connecting',
    error: 'pill pill-error',
    unconfigured: 'pill pill-unconfigured'
  };

  function $(id) { return document.getElementById(id); }

  var els = {
    versionBadge: $('versionBadge'),
    footerVersion: $('footerVersion'),
    statusPill: $('statusPill'),
    statusLabel: $('statusLabel'),
    connectionDetail: $('connectionDetail'),
    maskedUrl: $('maskedUrl'),
    statusError: $('statusError'),
    statusErrorText: $('statusErrorText'),
    form: $('pairForm'),
    input: $('bridgeUrlInput'),
    toggle: $('toggleVisibility'),
    fieldError: $('fieldError'),
    fieldWarnings: $('fieldWarnings'),
    focusDeepSeek: $('focusDeepSeek'),
    notify: $('showBalloonNotifications'),
    notifySaveState: $('notifySaveState'),
    saveButton: $('saveButton'),
    clearButton: $('clearButton'),
    saveState: $('saveState')
  };

  var storedBridgeUrl = '';
  var savedPending = false;
  var saving = false;
  var pollTimer = null;
  var lastConnectionStatus = 'unconfigured';
  var notifySaving = false;

  function setText(el, text) { if (el) el.textContent = text == null ? '' : String(text); }

  function normalizeSettings(raw) {
    var source = raw && typeof raw === 'object' && !Array.isArray(raw) ? raw : {};
    return {
      focusDeepSeek: Object.prototype.hasOwnProperty.call(source, 'focusDeepSeek') ? source.focusDeepSeek !== false : DEFAULT_SETTINGS.focusDeepSeek !== false,
      showBalloonNotifications: Object.prototype.hasOwnProperty.call(source, 'showBalloonNotifications') ? source.showBalloonNotifications !== false : DEFAULT_SETTINGS.showBalloonNotifications !== false
    };
  }

  async function mergeSettings(patch) {
    var stored = await chrome.storage.local.get([STORAGE_KEYS.settings]);
    var next = normalizeSettings(Object.assign({}, stored && stored[STORAGE_KEYS.settings], patch));
    await chrome.storage.local.set({ [STORAGE_KEYS.settings]: next });
    return next;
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

  function setSaveState(text, kind) {
    setText(els.saveState, text || '');
    els.saveState.className = 'save-state' + (kind === 'ok' ? ' is-ok' : kind === 'error' ? ' is-error' : '');
  }

  function setNotifyState(text, kind) {
    setText(els.notifySaveState, text || '');
    els.notifySaveState.className = 'save-state notify-state' + (kind === 'ok' ? ' is-ok' : kind === 'error' ? ' is-error' : '');
  }

  function hideFieldMessages() {
    els.fieldError.hidden = true;
    setText(els.fieldError, '');
    els.fieldWarnings.hidden = true;
    setText(els.fieldWarnings, '');
  }

  function showFieldError(message) {
    els.fieldWarnings.hidden = true;
    setText(els.fieldError, message);
    els.fieldError.hidden = false;
    els.input.setAttribute('aria-invalid', 'true');
  }

  function showFieldWarnings(warnings) {
    if (!warnings || !warnings.length) return;
    setText(els.fieldWarnings, warnings.map(function (w) { return '提示：' + w; }).join('\n'));
    els.fieldWarnings.hidden = false;
  }

  function renderState(state) {
    if (!state || typeof state !== 'object') return;
    var conn = state.connection || {};
    var status = conn.status || 'unconfigured';
    lastConnectionStatus = status;
    els.statusPill.className = STATUS_CLASSES[status] || STATUS_CLASSES.unconfigured;
    setText(els.statusLabel, connectionLabel(status));
    setText(els.connectionDetail, conn.detail || '等待桌面助手连接信息…');
    setText(els.maskedUrl, conn.urlMasked || '');

    if (state.lastError && state.lastError.message) {
      els.statusError.hidden = false;
      setText(els.statusErrorText, state.lastError.message);
    } else {
      els.statusError.hidden = true;
      setText(els.statusErrorText, '');
    }

    if (savedPending) {
      if (status === 'connected') {
        savedPending = false;
        setSaveState('已保存，并已连接桌面助手。', 'ok');
      } else if (status === 'error') {
        setSaveState('已保存，但连接失败：正在自动重试…', 'error');
      } else if (status === 'connecting') {
        setSaveState('已保存，正在重新连接…', '');
      }
    }
  }

  async function refreshState() {
    var response = await sendMessage({ type: MSG.UI_GET_STATE });
    if (response && response.ok && response.state) {
      renderState(response.state);
    } else {
      els.statusPill.className = STATUS_CLASSES.error;
      setText(els.statusLabel, '后台未响应');
      setText(els.connectionDetail, '无法读取扩展状态：' + ((response && response.error) || '请刷新页面或重新加载扩展。'));
    }
  }

  function setSaving(busy) {
    saving = busy;
    els.saveButton.disabled = busy;
    els.clearButton.disabled = busy;
    els.saveButton.textContent = busy ? '正在保存…' : '保存并重连';
  }

  async function handleSubmit(event) {
    if (event) event.preventDefault();
    if (saving) return;
    hideFieldMessages();
    els.input.removeAttribute('aria-invalid');

    var parsed = parseBridgeUrl(els.input.value);
    if (!parsed.ok) {
      showFieldError(parsed.error);
      setSaveState('未保存：配对地址无效。', 'error');
      els.input.focus();
      return;
    }
    showFieldWarnings(parsed.warnings);

    setSaving(true);
    setSaveState('正在保存…', '');
    try {
      var payload = {};
      payload[STORAGE_KEYS.bridgeUrl] = parsed.url;
      var storedSettings = await chrome.storage.local.get([STORAGE_KEYS.settings]);
      payload[STORAGE_KEYS.settings] = normalizeSettings(Object.assign(
        {},
        storedSettings && storedSettings[STORAGE_KEYS.settings],
        { focusDeepSeek: !!els.focusDeepSeek.checked }
      ));
      await chrome.storage.local.set(payload);
      storedBridgeUrl = parsed.url;
      els.input.value = parsed.url; // normalized form (trimmed, loopback host, token re-encoded)
      savedPending = true;
      setSaveState('已保存，正在重新连接…', '');
      /* Storage change already triggers a reconnect; this explicit request also
         covers saving an unchanged URL and is coalesced in the worker. */
      await sendMessage({ type: MSG.UI_RECONNECT });
      setTimeout(refreshState, 250);
      setTimeout(refreshState, 900);
      setTimeout(refreshState, 1800);
    } catch (err) {
      savedPending = false;
      showFieldError('保存失败：' + String((err && err.message) || err));
      setSaveState('保存失败。', 'error');
    } finally {
      setSaving(false);
    }
  }

  async function handleClear() {
    if (saving) return;
    hideFieldMessages();
    els.input.removeAttribute('aria-invalid');
    saving = true;
    els.clearButton.disabled = true;
    try {
      await chrome.storage.local.remove([STORAGE_KEYS.bridgeUrl]);
      storedBridgeUrl = '';
      els.input.value = '';
      savedPending = false;
      setSaveState('已清除配对地址。', '');
      await sendMessage({ type: MSG.UI_RECONNECT });
      setTimeout(refreshState, 250);
      setTimeout(refreshState, 800);
    } catch (err) {
      showFieldError('清除失败：' + String((err && err.message) || err));
    } finally {
      saving = false;
      els.clearButton.disabled = false;
    }
  }

  /* 右下角弹窗通知：切换即保存；SW 监听 fsbSettings 变化后通过 ws 同步给桌面助手。 */
  async function handleNotifyChange() {
    if (notifySaving) return;
    notifySaving = true;
    var enabled = !!els.notify.checked;
    els.notify.disabled = true;
    setNotifyState('正在保存…', '');
    try {
      await mergeSettings({ showBalloonNotifications: enabled });
      var connected = lastConnectionStatus === 'connected';
      var message = enabled
        ? '已开启并保存：右下角弹窗通知会恢复显示。'
        : '已关闭并保存：桌面助手不再显示右下角弹窗通知。';
      if (!connected) {
        message = (enabled ? '已开启并保存' : '已关闭并保存') + '；桌面助手连接后自动同步。';
      }
      setNotifyState(message, 'ok');
    } catch (err) {
      els.notify.checked = !enabled;
      setNotifyState('保存失败：' + String((err && err.message) || err), 'error');
    } finally {
      notifySaving = false;
      els.notify.disabled = false;
    }
  }

  els.form.addEventListener('submit', handleSubmit);
  els.clearButton.addEventListener('click', handleClear);
  els.notify.addEventListener('change', handleNotifyChange);

  els.input.addEventListener('input', function () {
    hideFieldMessages();
    els.input.removeAttribute('aria-invalid');
    if (!saving) setSaveState('', '');
  });

  els.toggle.addEventListener('click', function () {
    var visible = els.input.type === 'password';
    els.input.type = visible ? 'text' : 'password';
    els.toggle.setAttribute('aria-pressed', visible ? 'true' : 'false');
    els.toggle.setAttribute('aria-label', visible ? '隐藏配对地址' : '显示配对地址');
    setText(els.toggle, visible ? '隐藏' : '显示');
  });

  chrome.storage.onChanged.addListener(function (changes, areaName) {
    if (areaName === 'session' && changes[STORAGE_KEYS.publicState] && changes[STORAGE_KEYS.publicState].newValue) {
      try { renderState(changes[STORAGE_KEYS.publicState].newValue); } catch (_err) { /* ignore */ }
      return;
    }
    if (areaName !== 'local') return;
    if (changes[STORAGE_KEYS.bridgeUrl] && document.activeElement !== els.input) {
      storedBridgeUrl = changes[STORAGE_KEYS.bridgeUrl].newValue || '';
      els.input.value = storedBridgeUrl;
      savedPending = false;
    }
    if (changes[STORAGE_KEYS.settings] && document.activeElement !== els.focusDeepSeek) {
      var settings = normalizeSettings(changes[STORAGE_KEYS.settings].newValue);
      els.focusDeepSeek.checked = settings.focusDeepSeek;
      if (document.activeElement !== els.notify) els.notify.checked = settings.showBalloonNotifications;
    } else if (changes[STORAGE_KEYS.settings] && document.activeElement === els.focusDeepSeek) {
      var changedSettings = normalizeSettings(changes[STORAGE_KEYS.settings].newValue);
      if (document.activeElement !== els.notify) els.notify.checked = changedSettings.showBalloonNotifications;
    }
  });

  document.addEventListener('visibilitychange', function () {
    if (!document.hidden) refreshState();
  });

  (async function init() {
    setText(els.versionBadge, 'v' + VERSION);
    setText(els.footerVersion, 'v' + VERSION);
    try {
      var stored = await chrome.storage.local.get([STORAGE_KEYS.bridgeUrl, STORAGE_KEYS.settings]);
      storedBridgeUrl = stored[STORAGE_KEYS.bridgeUrl] || '';
      els.input.value = storedBridgeUrl;
      var settings = stored[STORAGE_KEYS.settings] || {};
      var normalized = normalizeSettings(settings);
      els.focusDeepSeek.checked = normalized.focusDeepSeek;
      els.notify.checked = normalized.showBalloonNotifications;
    } catch (_err) {
      /* no stored values yet */
    }
    refreshState();
    pollTimer = setInterval(refreshState, 1000);
  })();

  window.addEventListener('beforeunload', function () {
    if (pollTimer) clearInterval(pollTimer);
  });
})();
