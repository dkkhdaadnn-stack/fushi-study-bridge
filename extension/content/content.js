/*
 * Fushi Study Bridge — content script for https://chat.deepseek.com/*
 *
 * Receives at most one prompt task at a time from the service worker, fills
 * the DeepSeek composer, sends it and reports progress/results over
 * chrome.runtime messaging. It never reads cookies/passwords and never
 * bypasses login or captcha walls.
 *
 * Sending strategy (based on the current DeepSeek DOM, 2026-12 bundle):
 *   - DeepSeek's composer is a textarea with placeholder “给 DeepSeek 发送消息 ”
 *     (live DOM 2026-12-20: <textarea name="search" ...>; older: name="user query") and its React
 *     onKeyDown handles Enter itself (preventDefault + submit). There is no
 *     stable label on the send button. So the primary send path is a
 *     cancelable Enter keydown on the textarea after a React-compatible write.
 *   - If a send button with explicit send semantics exists and is enabled it is
 *     tried first (real click).
 *   - Structural (unlabeled) send-button clicks are only used after Enter has
 *     demonstrably inserted text without sending, and never while a stop/busy
 *     signal exists — so we never click “停止生成”.
 *   - While generating, texts stay queued: one `queued` result is sent, then
 *     the script waits and retries Enter sparingly (DeepSeek's onTryToSubmit
 *     silently refuses while generating, so it is harmless).
 */
(function () {
  'use strict';

  var C = globalThis.FushiCore;
  if (!C || !C.MSG || !C.TIMING) return;
  var S = C;
  var W = C;
  var T = C;
  var MSG = C.MSG;
  var TIMING = C.TIMING;
  var VERSION = C.VERSION;

  var RUNTIME_ID = null;
  try { RUNTIME_ID = chrome.runtime.id; } catch (_err) { RUNTIME_ID = null; }
  if (!RUNTIME_ID) return;

  /* Idempotent installation: manifest injection + programmatic injection may
     both run. An instance is alive only while its extension context is valid. */
  var existing = globalThis.__FSB_CONTENT_INSTANCE__;
  if (existing && typeof existing.isAlive === 'function') {
    var stillAlive = false;
    try { stillAlive = existing.isAlive(); } catch (_err) { stillAlive = false; }
    if (stillAlive) return;
  }
  globalThis.__FSB_CONTENT_INSTANCE__ = {
    runtimeId: RUNTIME_ID,
    installedAt: Date.now(),
    isAlive: function () {
      try {
        return chrome.runtime.id === RUNTIME_ID && !!chrome.runtime.getManifest();
      } catch (_err) {
        return false;
      }
    }
  };

  var activeTask = null; // {id, text, meta, startedAt, phase, queuedSent}
  var recentResults = []; // [{type, id, ok, state, detail, at}] newest last
  var MAX_RECENT = (TIMING && TIMING.MAX_RECENT_RESULTS) || 20;

  function sleep(ms) {
    return new Promise(function (resolve) { setTimeout(resolve, ms); });
  }

  function log() {
    try {
      var args = Array.prototype.slice.call(arguments);
      console.info.apply(console, ['[Fushi Study Bridge]'].concat(args));
    } catch (_err) { /* ignore */ }
  }

  function findRecent(id) {
    for (var i = 0; i < recentResults.length; i += 1) {
      if (recentResults[i].id === id) return recentResults[i];
    }
    return null;
  }

  function rememberRecent(entry) {
    var next = recentResults.filter(function (item) { return item.id !== entry.id; });
    next.push(entry);
    if (next.length > MAX_RECENT) next = next.slice(next.length - MAX_RECENT);
    recentResults = next;
  }

  function sendToBackground(payload) {
    return new Promise(function (resolve) {
      try {
        chrome.runtime.sendMessage(payload, function (response) {
          var err = null;
          try { err = chrome.runtime.lastError; } catch (_err) { err = null; }
          if (err) resolve({ ok: false, error: String(err.message || err) });
          else resolve({ ok: true, response: response });
        });
      } catch (err) {
        resolve({ ok: false, error: String((err && err.message) || err) });
      }
    });
  }

  async function sendResultWithRetry(payload) {
    for (var attempt = 0; attempt < 4; attempt += 1) {
      var sent = await sendToBackground(payload);
      if (sent.ok) return true;
      await sleep(250 * (attempt + 1));
    }
    return false;
  }

  function emitProgress(id, phase, extra) {
    if (activeTask && activeTask.id === id) activeTask.phase = phase;
    var payload = { type: MSG.CONTENT_PROGRESS, id: id, phase: phase, at: Date.now() };
    if (extra && typeof extra === 'object') {
      for (var key in extra) {
        if (Object.prototype.hasOwnProperty.call(extra, key)) payload[key] = extra[key];
      }
    }
    sendToBackground(payload);
  }

  function statusSnapshot(id) {
    var result = id ? findRecent(id) : (recentResults.length ? recentResults[recentResults.length - 1] : null);
    return {
      ok: true,
      version: VERSION,
      url: String(location.href),
      activeTaskId: activeTask ? activeTask.id : null,
      activeTask: activeTask ? { id: activeTask.id, phase: activeTask.phase, startedAt: activeTask.startedAt } : null,
      result: result || null,
      recentIds: recentResults.map(function (r) { return r.id; })
    };
  }

  function handleExecute(message, sendResponse) {
    var p = message.prompt || { id: message.id, text: message.text, meta: message.meta };
    if (!p || typeof p.id !== 'string' || typeof p.text !== 'string' || !p.text.trim()) {
      sendResponse({ accepted: false, error: 'invalid-prompt' });
      return;
    }
    if (activeTask) {
      if (activeTask.id === p.id) sendResponse({ accepted: true, duplicate: true });
      else sendResponse({ accepted: false, busy: true, activeTaskId: activeTask.id });
      return;
    }
    var previous = findRecent(p.id);
    if (previous) {
      sendResponse({ accepted: false, duplicate: true, result: previous });
      return;
    }
    sendResponse({ accepted: true });
    startTask({ id: p.id, text: p.text, meta: p.meta && typeof p.meta === 'object' ? p.meta : {} });
  }

  chrome.runtime.onMessage.addListener(function (message, sender, sendResponse) {
    if (!message || typeof message.type !== 'string') return;
    if (sender && sender.id && sender.id !== RUNTIME_ID) return;
    try {
      if (message.type === MSG.CONTENT_PING) {
        sendResponse({ ok: true, version: VERSION, activeTaskId: activeTask ? activeTask.id : null });
      } else if (message.type === MSG.CONTENT_GET_STATUS) {
        sendResponse(statusSnapshot(message.id));
      } else if (message.type === MSG.CONTENT_EXECUTE) {
        handleExecute(message, sendResponse);
      }
    } catch (err) {
      try { sendResponse({ ok: false, error: String((err && err.message) || err) }); } catch (_err) { /* ignore */ }
    }
  });

  /* ---------- task orchestration ---------- */

  function startTask(prompt) {
    var ctx = {
      id: prompt.id,
      text: prompt.text,
      meta: prompt.meta || {},
      queuedSent: false,
      startedAt: Date.now(),
      emitQueued: function () {
        if (ctx.queuedSent) return;
        ctx.queuedSent = true;
        if (activeTask && activeTask.id === ctx.id) activeTask.queuedSent = true;
        emitProgress(ctx.id, 'queued');
      }
    };
    activeTask = {
      id: ctx.id,
      text: ctx.text,
      meta: ctx.meta,
      startedAt: ctx.startedAt,
      phase: 'starting',
      queuedSent: false
    };
    log('task accepted', ctx.id, 'chars=' + ctx.text.length);

    (async function () {
      var outcome;
      try {
        outcome = await executePrompt(ctx);
      } catch (err) {
        outcome = {
          state: 'error',
          detail: T.formatDetail(
            '扩展内部错误：' + String((err && err.message) || err),
            '扩展内部错误，提示词未发送。',
            TIMING.DETAIL_MAX_LENGTH
          )
        };
      }
      if (!outcome || (outcome.state !== 'sent' && outcome.state !== 'error')) {
        outcome = { state: 'error', detail: '任务未返回有效结果，请查看 DeepSeek 页面。' };
      }
      var finalMessage = {
        type: MSG.CONTENT_RESULT,
        id: ctx.id,
        ok: outcome.state === 'sent',
        state: outcome.state === 'sent' ? 'sent' : 'error',
        detail: outcome.state === 'sent' ? '' : T.formatDetail(outcome.detail, '发送失败，请查看 DeepSeek 标签页。', TIMING.DETAIL_MAX_LENGTH),
        at: Date.now()
      };
      rememberRecent(finalMessage);
      activeTask = null;
      log('task finished', ctx.id, finalMessage.state, finalMessage.detail || '');
      await sendResultWithRetry(finalMessage);
    })();
  }

  function captureBefore(inputEl, text) {
    var before = {
      href: String(location.href),
      snippet: T.makePromptSnippet(text, 40),
      snippetCount: 0
    };
    if (before.snippet) {
      try {
        var body = document.body ? String(document.body.innerText || '') : '';
        before.snippetCount = T.countOccurrences(T.normalizeLoose(body), T.normalizeLoose(before.snippet));
      } catch (_err) { /* ignore */ }
    }
    return before;
  }

  /*
   * Evidence that the prompt was submitted:
   *   - composer became empty (DeepSeek clears it on send)
   *   - a new copy of the prompt text appeared in the page body
   *   - a stop-generating control appeared that was NOT there before the action
   * URL changes are recorded for diagnostics but not treated as proof on
   * their own (SPA redirects can happen for unrelated reasons).
   */
  function inspectEvidence(inputEl, before, actionCtx) {
    var raw = S.readComposerText(inputEl);
    var inputEmpty = T.normalizeTextForCompare(raw).length === 0;
    var stopVisible = !!S.findStopControl(document, inputEl);
    var newStop = !!(actionCtx && stopVisible && !actionCtx.stopBefore);
    var promptAppeared = false;
    if (before.snippet) {
      try {
        var body = document.body ? String(document.body.innerText || '') : '';
        var count = T.countOccurrences(T.normalizeLoose(body), T.normalizeLoose(before.snippet));
        promptAppeared = count > before.snippetCount;
      } catch (_err) { /* ignore */ }
    }
    return {
      raw: raw,
      inputEmpty: inputEmpty,
      stopVisible: stopVisible,
      newStop: newStop,
      promptAppeared: promptAppeared,
      urlChanged: String(location.href) !== before.href,
      sent: inputEmpty || promptAppeared || newStop
    };
  }

  /*
   * The main state machine after the prompt has been written & verified.
   * Returns {state:'sent'|'error', detail}. On error the prompt is left in the
   * composer (never cleared) so the user can send it manually.
   */
  async function sendAndConfirm(ctx, inputEl, text, env) {
    var before = captureBefore(inputEl, text);
    var hardDeadline = env.startedAt + TIMING.IDLE_WAIT_TIMEOUT_MS + 60000;
    var mode = 'auto';
    var resumeMode = 'enter';
    var nextActionAt = 0;
    var softNoEffect = 0;
    var clickTried = false;
    var structClickTried = false;
    var textRecovered = false;
    var avoidEnter = false;
    var actionCtx = null;
    var lastPhase = '';
    var disabledSendSince = 0;

    function setPhase(phase) {
      if (lastPhase === phase) return;
      lastPhase = phase;
      emitProgress(ctx.id, phase);
    }

    function fail(detail) {
      return { state: 'error', detail: detail };
    }

    while (Date.now() < hardDeadline) {
      /* Re-resolve the composer if React replaced the node while sending. */
      if (typeof inputEl.isConnected === 'boolean' && !inputEl.isConnected) {
        var live = S.findComposerInput(document);
        if (!live) {
          return fail('输入框在发送过程中消失，未能确认发送成功；请查看 DeepSeek 页面。');
        }
        inputEl = live.el;
      }

      /* 1) Evidence of success (only after an action has been performed). */
      var ev = inspectEvidence(inputEl, before, actionCtx);
      if (ev.sent) {
        return { state: 'sent', detail: '' };
      }

      /* 2) Text sanity: still fully present? */
      var current = S.readComposerText(inputEl);
      if (!T.normalizeTextForCompare(current)) {
        return fail('输入框已清空，但未能确认发送成功，请查看 DeepSeek 页面后手动确认。');
      }
      if (!T.textsMatch(text, current)) {
        if (textRecovered) {
          return fail('发送尝试后输入框内容发生变化，未能确认发送成功；当前已填内容已保留，请手动检查并发送。');
        }
        textRecovered = true;
        var refill = await W.fillPromptInput(inputEl, text, { confirmDelayMs: TIMING.FILL_CONFIRM_DELAY_MS });
        if (!refill.ok) {
          return fail('发送尝试改写了输入框内容，且未能恢复提示词；请手动检查输入框。');
        }
        /* Enter is what changed the text (e.g. it inserted a newline) — do not
           use Enter again; rely on a confidently identified button instead. */
        avoidEnter = true;
        mode = 'auto';
        actionCtx = null;
        nextActionAt = 0;
        softNoEffect = 0;
        continue;
      }

      /* 3) Busy? Never act while DeepSeek is generating.
         Strong signals: stop control / busy indicator. Weak signal: the send
         control is unavailable while the composer holds our prompt (DeepSeek
         disables/replaces send while generating). The weak signal gets a short
         grace period after our input event so a lagging React enable is not
         mistaken for “busy”. */
      var busy = S.detectBusy(document, inputEl, { ignoreDisabledSend: true });
      var sendCandidate = S.findSendButton(document, inputEl);
      var sendUnavailable = !!(sendCandidate && sendCandidate.disabled &&
        (sendCandidate.explicit || sendCandidate.isLastInRegion));
      var disabledBusy = false;
      if (!busy.busy && sendUnavailable) {
        if (!disabledSendSince) disabledSendSince = Date.now();
        if (Date.now() - disabledSendSince >= (TIMING.DISABLED_SEND_GRACE_MS || 900)) disabledBusy = true;
      } else if (!sendUnavailable) {
        disabledSendSince = 0;
      }

      if (busy.busy || disabledBusy) {
        ctx.emitQueued();
        if (mode !== 'waiting-busy') {
          if (mode === 'click-wait') resumeMode = 'enter';
          else if (mode === 'click-struct-wait') resumeMode = structClickTried ? 'fail-struct' : 'click-struct';
          else if (mode === 'waiting-busy') { /* keep resumeMode */ }
          else if (mode === 'auto' || mode === 'enter' || mode === 'enter-wait') resumeMode = avoidEnter ? 'click-struct' : 'enter';
          mode = 'waiting-busy';
        }
        actionCtx = null;
        setPhase('waiting-busy');
        await sleep(TIMING.IDLE_POLL_MS);
        env.heartbeat('waiting-busy');
        nextActionAt = 0;
        continue;
      }

      if (mode === 'waiting-busy') {
        /* Generation finished; resume where we left off. */
        if (resumeMode === 'fail-struct') {
          return fail('点击发送按钮后未能确认发送成功。提示词仍保留在输入框中，请在 DeepSeek 页面手动发送。');
        }
        mode = resumeMode || 'enter';
        nextActionAt = 0;
        actionCtx = null;
        continue;
      }

      if (Date.now() < nextActionAt) {
        await sleep(TIMING.EVIDENCE_POLL_MS);
        env.heartbeat(lastPhase || 'sending');
        continue;
      }

      if (sendUnavailable) {
        /* Inside the grace window: wait for the send control to become enabled
           before choosing an action (keeps mode=auto so a real explicit button
           is clicked once it enables). */
        await sleep(TIMING.EVIDENCE_POLL_MS);
        env.heartbeat(lastPhase || 'sending');
        continue;
      }

      /* 4) Choose an action. */
      if (mode === 'auto') {
        var explicit = S.findSendButton(document, inputEl, { explicitOnly: true });
        if (explicit && !explicit.disabled && !clickTried) {
          mode = 'click';
        } else if (avoidEnter) {
          mode = 'click-struct';
        } else {
          mode = 'enter';
        }
        nextActionAt = 0;
        continue;
      }

      if (mode === 'click') {
        var explicitBtn = S.findSendButton(document, inputEl, { explicitOnly: true });
        if (!explicitBtn || explicitBtn.disabled || clickTried) {
          mode = avoidEnter ? 'click-struct' : 'enter';
          continue;
        }
        var clickStopBefore = !!S.findStopControl(document, inputEl);
        var clicked = W.clickElement(explicitBtn.el);
        clickTried = true;
        if (!clicked) {
          mode = 'enter';
          continue;
        }
        actionCtx = { kind: 'click', at: Date.now(), stopBefore: clickStopBefore };
        mode = 'click-wait';
        nextActionAt = Date.now() + TIMING.CLICK_CONFIRM_WAIT_MS;
        setPhase('sending');
        continue;
      }

      if (mode === 'click-wait') {
        /* The click produced neither evidence nor a busy state: try Enter. */
        mode = avoidEnter ? 'click-struct' : 'enter';
        actionCtx = null;
        nextActionAt = 0;
        continue;
      }

      if (mode === 'click-struct') {
        var candidate = S.findSendButton(document, inputEl, { explicitOnly: false });
        if (!candidate || candidate.explicit || candidate.disabled || !candidate.isLastInRegion || structClickTried) {
          return fail('输入框未响应 Enter 发送，且未找到可用的发送按钮；提示词已保留在输入框中，请手动发送。');
        }
        if (S.findStopControl(document, inputEl)) {
          resumeMode = 'click-struct';
          mode = 'waiting-busy';
          ctx.emitQueued();
          continue;
        }
        var structStopBefore = !!S.findStopControl(document, inputEl);
        var structuralClicked = W.clickElement(candidate.el);
        structClickTried = true;
        if (!structuralClicked) {
          return fail('尝试点击发送按钮失败；提示词已保留在输入框中，请手动发送。');
        }
        actionCtx = { kind: 'click-struct', at: Date.now(), stopBefore: structStopBefore };
        mode = 'click-struct-wait';
        nextActionAt = Date.now() + TIMING.CLICK_CONFIRM_WAIT_MS;
        setPhase('sending');
        continue;
      }

      if (mode === 'click-struct-wait') {
        return fail('已把提示词写入输入框并尝试点击发送按钮，但未能确认发送成功。提示词仍保留在输入框中，请手动发送。');
      }

      if (mode === 'enter') {
        var enterStopBefore = !!S.findStopControl(document, inputEl);
        var enterResult = W.dispatchEnterKey(inputEl);
        if (!enterResult.dispatched) {
          return fail('无法向输入框派发 Enter 键事件；提示词已保留在输入框中，请手动发送。');
        }
        actionCtx = { kind: 'enter', at: Date.now(), stopBefore: enterStopBefore };
        mode = 'enter-wait';
        nextActionAt = Date.now() + TIMING.ENTER_CONFIRM_WAIT_MS;
        setPhase('sending');
        continue;
      }

      if (mode === 'enter-wait') {
        /* Enter produced no evidence, no busy state and left the text intact.
           This is what DeepSeek does while generating (onTryToSubmit refuses
           silently) or when a page ignores synthetic Enter. Wait, tell the
           assistant once via `queued`, then retry sparingly — never spam. */
        softNoEffect += 1;
        if (softNoEffect <= TIMING.MAX_SOFT_ENTER_NO_EFFECT) {
          ctx.emitQueued();
          setPhase('waiting-idle');
          mode = 'enter';
          actionCtx = null;
          var delays = TIMING.SOFT_RETRY_DELAYS_MS || [1200, 2000, 3000, 4000];
          nextActionAt = Date.now() + delays[Math.min(softNoEffect - 1, delays.length - 1)];
          env.heartbeat('waiting-idle');
          continue;
        }
        var lateBtn = S.findSendButton(document, inputEl, { explicitOnly: true });
        if (!clickTried && lateBtn && !lateBtn.disabled) {
          mode = 'click';
          nextActionAt = 0;
          actionCtx = null;
          continue;
        }
        return fail('已把提示词写入输入框，但未能确认发送成功（可能 DeepSeek 仍在生成或页面结构已变化）。提示词仍保留在输入框中，请在 DeepSeek 页面手动发送。');
      }

      return fail('发送流程进入未知状态；提示词已保留在输入框中，请手动发送。');
    }

    return fail('等待 DeepSeek 空闲/发送确认超时（10 分钟）。提示词仍保留在输入框中，请在 DeepSeek 页面手动发送。');
  }

  async function executePrompt(ctx) {
    var text = ctx.text;
    var startedAt = ctx.startedAt;
    var pageDeadline = startedAt + TIMING.PAGE_READY_TIMEOUT_MS;
    var idleDeadline = startedAt + TIMING.IDLE_WAIT_TIMEOUT_MS;
    var lastHeartbeatAt = Date.now();
    var lastPhase = '';

    function heartbeat(phase) {
      if (Date.now() - lastHeartbeatAt < TIMING.PROGRESS_HEARTBEAT_MS) return;
      lastHeartbeatAt = Date.now();
      emitProgress(ctx.id, phase || lastPhase || 'working', { heartbeat: true });
    }

    function setPhase(phase) {
      lastPhase = phase;
      lastHeartbeatAt = Date.now();
      emitProgress(ctx.id, phase);
    }

    /* ---- Stage 1: wait for a usable composer; queue while clearly busy. ---- */
    setPhase('waiting-page');
    var inputInfo = null;
    while (true) {
      var gate = S.detectAuthGate(document, location);
      if (gate && gate.blocked) return { state: 'error', detail: gate.message };

      var info = S.findComposerInput(document);
      if (!info) {
        if (Date.now() >= pageDeadline) {
          gate = S.detectAuthGate(document, location);
          if (gate && gate.blocked) return { state: 'error', detail: gate.message };
          return {
            state: 'error',
            detail: '在 DeepSeek 页面中未找到提示词输入框（可能仍在加载，或页面结构已变化）。请确认已打开 chat.deepseek.com 并已登录后重试。'
          };
        }
        heartbeat('waiting-page');
        await sleep(350);
        continue;
      }

      var busy = S.detectBusy(document, info.el);
      if (!busy.busy) {
        inputInfo = info;
        break;
      }

      ctx.emitQueued();
      if (lastPhase !== 'waiting-busy') {
        lastPhase = 'waiting-busy';
        lastHeartbeatAt = Date.now();
        emitProgress(ctx.id, 'waiting-busy');
      }
      if (Date.now() >= idleDeadline) {
        return {
          state: 'error',
          detail: '等待 DeepSeek 空闲超时（10 分钟），提示词尚未写入。请等当前回答结束后重试。'
        };
      }
      heartbeat('waiting-busy');
      await sleep(TIMING.IDLE_POLL_MS);
    }

    var inputEl = inputInfo.el;

    /* ---- Stage 2: write the prompt verbatim and verify it. ---- */
    setPhase('filling');
    var fill = await W.fillPromptInput(inputEl, text, { confirmDelayMs: TIMING.FILL_CONFIRM_DELAY_MS });
    if (!fill.ok) {
      return {
        state: 'error',
        detail: '未能把提示词完整写入输入框' + (fill.detail ? '（' + fill.detail + '）' : '') +
          '，未发送；已填入的内容已保留，请手动检查输入框。'
      };
    }
    log('prompt written', ctx.id, 'strategy=' + fill.strategy, 'exact=' + fill.exact);

    /* React may have replaced the node while handling the input event. */
    if (typeof inputEl.isConnected === 'boolean' && !inputEl.isConnected) {
      var again = S.findComposerInput(document);
      if (!again) {
        return { state: 'error', detail: '写入后输入框消失，未能确认提示词内容；请查看 DeepSeek 页面。' };
      }
      inputEl = again.el;
    }
    if (!T.textsMatch(text, S.readComposerText(inputEl))) {
      return { state: 'error', detail: '写入后输入框内容被页面改写，未能确认提示词完整；已填入的内容已保留，请手动检查。' };
    }

    /* ---- Stage 3: send (Enter primary, explicit/structural button fallback). ---- */
    setPhase('sending');
    return await sendAndConfirm(ctx, inputEl, text, {
      startedAt: startedAt,
      heartbeat: heartbeat
    });
  }

  log('content script ready', 'v' + VERSION);
})();
