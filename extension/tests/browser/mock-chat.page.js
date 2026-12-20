/* Mock DeepSeek chat page used ONLY by the isolated browser test harness. */
(function () {
  'use strict';

  var params = new URLSearchParams(location.search);
  var scenario = params.get('scenario') || 'normal';
  var startedAt = Date.now();
  var SVG_NS = 'http://www.w3.org/2000/svg';

  var M = (window.__mock = {
    scenario: scenario,
    ready: false,
    sent: [],
    events: [],
    inputEvents: 0,
    directWrites: 0,
    sendClicks: 0,
    stopClicks: 0,
    enterKeydowns: 0,
    generating: false,
    generatingEndsAt: 0,
    stateValue: '',
    rawValue: '',
    submitCount: 0,
    noopSubmit: false,
    enterInsertsMidNewline: false,
    keepSendVisibleWhileGenerating: false,
    sendDisabledUntil: 0,
    sendBlocked: false,
    spaNav: false,
    generateMs: 600
  });

  var messagesEl = document.getElementById('messages');
  var composerRoot = document.getElementById('composer-root');
  var ta = null;
  var editor = null;
  var sendBtn = null;
  var stopBtn = null;
  var state = '';
  var nativeGetter = null;
  var nativeSetter = null;
  var genTimer = null;

  function ev(name, extra) {
    var entry = { name: name, t: Date.now() - startedAt };
    if (extra) {
      for (var key in extra) {
        if (Object.prototype.hasOwnProperty.call(extra, key)) entry[key] = extra[key];
      }
    }
    M.events.push(entry);
  }

  function h(tag, attrs, children) {
    var node = document.createElement(tag);
    if (attrs) {
      for (var key in attrs) {
        if (!Object.prototype.hasOwnProperty.call(attrs, key)) continue;
        var value = attrs[key];
        if (value === false || value == null) continue;
        if (value === true) node.setAttribute(key, '');
        else node.setAttribute(key, String(value));
      }
    }
    if (children) {
      for (var i = 0; i < children.length; i += 1) {
        var child = children[i];
        if (child == null) continue;
        if (typeof child === 'string') node.appendChild(document.createTextNode(child));
        else node.appendChild(child);
      }
    }
    return node;
  }

  function makeSvg(kind) {
    var svg = document.createElementNS(SVG_NS, 'svg');
    svg.setAttribute('viewBox', '0 0 24 24');
    svg.setAttribute('width', '18');
    svg.setAttribute('height', '18');
    svg.setAttribute('aria-hidden', 'true');
    if (kind === 'rect') {
      var rect = document.createElementNS(SVG_NS, 'rect');
      rect.setAttribute('x', '6');
      rect.setAttribute('y', '6');
      rect.setAttribute('width', '12');
      rect.setAttribute('height', '12');
      rect.setAttribute('rx', '2');
      svg.appendChild(rect);
    } else {
      var path = document.createElementNS(SVG_NS, 'path');
      path.setAttribute('d', 'M12 4l8 8h-5v8h-6v-8H4z');
      svg.appendChild(path);
    }
    return svg;
  }

  function appendMessage(role, text) {
    var bubble = h('div', { class: 'bubble' }, [String(text)]);
    var row = h('div', { class: 'msg ' + role }, [bubble]);
    messagesEl.appendChild(row);
    messagesEl.scrollTop = messagesEl.scrollHeight;
    return row;
  }

  function getCurrentText() {
    if (editor) return editor.innerText;
    if (ta) return state;
    return '';
  }

  function onInputEvent() {
    M.inputEvents += 1;
    var text;
    if (editor) {
      text = editor.innerText;
    } else if (ta) {
      text = nativeGetter.call(ta); // read the RAW DOM value, like React's value tracker
      state = text;
    } else {
      text = '';
    }
    M.stateValue = text;
    M.rawValue = text;
    ev('input', { chars: text.length });
    updateUi();
  }

  function clearInput() {
    if (editor) {
      editor.innerHTML = '';
    } else if (ta) {
      state = '';
      nativeSetter.call(ta, '');
    }
    M.stateValue = '';
    M.rawValue = '';
  }

  function updateUi() {
    if (M.keepSendVisibleWhileGenerating) {
      /* Variant: while generating the send button stays in place but is
         unavailable (aria-disabled); there is no separate stop control. */
      if (sendBtn) {
        sendBtn.hidden = false;
        if (M.generating) sendBtn.setAttribute('aria-disabled', 'true');
        else sendBtn.removeAttribute('aria-disabled');
      }
      if (stopBtn) stopBtn.hidden = true;
      return;
    }
    if (sendBtn) sendBtn.hidden = M.generating;
    if (stopBtn) stopBtn.hidden = !M.generating;
    if (sendBtn && M.sendDisabledUntil) {
      if (Date.now() < M.sendDisabledUntil) sendBtn.setAttribute('aria-disabled', 'true');
      else sendBtn.removeAttribute('aria-disabled');
    }
  }

  function beginGenerating(ms, initial) {
    if (genTimer) clearTimeout(genTimer);
    genTimer = null;
    M.generating = true;
    M.generatingEndsAt = Date.now() + ms;
    updateUi();
    genTimer = setTimeout(function () {
      genTimer = null;
      M.generating = false;
      M.generatingEndsAt = 0;
      updateUi();
      ev('idle', { initial: !!initial });
    }, ms);
  }

  function submit(source) {
    if (M.generating) {
      ev('submit-refused-busy');
      return false;
    }
    var text = getCurrentText();
    if (!text || !text.trim()) return false;
    M.submitCount += 1;
    M.sent.push({ text: text, source: source, at: Date.now() - startedAt });
    ev('submit', { source: source, chars: text.length });
    appendMessage('user', text);
    clearInput();
    beginGenerating(M.generateMs || 600, false);
    if (M.spaNav) {
      try { history.pushState({}, '', '/a/chat/s/mock-' + M.submitCount); } catch (_err) { /* ignore */ }
    }
    return true;
  }

  function onSendClick(event) {
    if (event && typeof event.preventDefault === 'function') event.preventDefault();
    M.sendClicks += 1;
    ev('send-click');
    if (M.noopSubmit) return;
    if (M.sendBlocked) return;
    if (M.sendDisabledUntil && Date.now() < M.sendDisabledUntil) return;
    if (sendBtn && sendBtn.getAttribute('aria-disabled') === 'true') return;
    if (M.generating) return;
    submit('click');
  }

  function onStopClick(event) {
    if (event && typeof event.preventDefault === 'function') event.preventDefault();
    M.stopClicks += 1;
    ev('stop-click');
    if (genTimer) {
      clearTimeout(genTimer);
      genTimer = null;
    }
    M.generating = false;
    M.generatingEndsAt = 0;
    updateUi();
  }

  function onTextareaKeydown(event) {
    if (event.key !== 'Enter') return;
    M.enterKeydowns += 1;
    ev('enter-keydown', { ctrl: !!event.ctrlKey, shift: !!event.shiftKey });
    if (event.ctrlKey || event.shiftKey) return; // allow newline
    event.preventDefault();
    if (M.noopSubmit) return;
    if (M.enterInsertsMidNewline) {
      /* Simulates a plain textarea where Enter inserts a newline (not DeepSeek). */
      var current = getCurrentText();
      var pos = Math.floor(current.length / 2);
      var next = current.slice(0, pos) + '\n' + current.slice(pos);
      state = next;
      nativeSetter.call(ta, next);
      M.stateValue = next;
      M.rawValue = next;
      ev('enter-inserted-newline');
      updateUi();
      return;
    }
    if (M.generating) {
      ev('enter-refused-busy'); // like DeepSeek onTryToSubmit while generating
      return;
    }
    if (M.sendDisabledUntil && Date.now() < M.sendDisabledUntil) return;
    submit('enter');
  }

  function onEditorKeydown(event) {
    if (event.key !== 'Enter' || event.ctrlKey || event.shiftKey) return;
    event.preventDefault();
    M.enterKeydowns += 1;
    ev('enter-keydown');
    if (M.noopSubmit) return;
    if (M.generating) return;
    submit('enter');
  }

  function setupChat(opts) {
    opts = opts || {};
    var isCE = !!opts.contenteditable;
    composerRoot.innerHTML = '';
    ta = null;
    editor = null;
    sendBtn = null;
    stopBtn = null;
    state = '';

    var composer = h('div', { class: 'mock-composer' });
    var input;

    if (isCE) {
      editor = h('div', {
        class: 'mock-input mock-editor',
        contenteditable: 'true',
        role: 'textbox',
        'aria-label': '给 DeepSeek 发送消息',
        'data-placeholder': '给 DeepSeek 发送消息',
        spellcheck: 'false'
      }, ['']);
      editor.addEventListener('input', onInputEvent);
      editor.addEventListener('keydown', onEditorKeydown);
      input = editor;
    } else {
      ta = document.createElement('textarea');
      /* Current live DeepSeek DOM: the chat textarea has name="search" even
         though it is the composer. Keep the mock faithful so regressions are
         caught (the old harness only covered name="user query"). */
      ta.name = 'search';
      ta.className = 'mock-input';
      ta.placeholder = '给 DeepSeek 发送消息 ';
      ta.rows = 3;
      var desc = Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value');
      nativeGetter = desc.get;
      nativeSetter = desc.set;
      state = String(opts.initialText || '');
      nativeSetter.call(ta, state);
      /* Simulate a React-controlled input: direct instance assignment is ignored;
         only the native prototype setter + a bubbling input event updates state. */
      Object.defineProperty(ta, 'value', {
        configurable: true,
        get: function () { return state; },
        set: function (_value) { M.directWrites += 1; ev('direct-value-set'); }
      });
      ta.addEventListener('input', onInputEvent);
      ta.addEventListener('keydown', onTextareaKeydown);
      input = ta;
    }
    M.stateValue = getCurrentText();
    M.rawValue = M.stateValue;

    var toolbar = h('div', { class: 'mock-toolbar' });
    toolbar.appendChild(h('button', { type: 'button', class: 'pill-btn' }, ['深度思考']));
    toolbar.appendChild(h('button', { type: 'button', class: 'pill-btn' }, ['联网搜索']));
    toolbar.appendChild(h('button', { type: 'button', class: 'icon-btn', 'aria-label': '上传附件', title: '上传附件' }, [makeSvg('arrow')]));

    if (opts.explicitSend) {
      sendBtn = h('button', { type: 'button', class: 'text-send', 'aria-label': '发送' }, ['发送']);
    } else {
      /* Like current DeepSeek: an unlabeled icon-only button (hashed classes, no send semantics). */
      sendBtn = h('div', { role: 'button', tabindex: '0', class: 'icon-btn ds-icon-button' }, [makeSvg('arrow')]);
    }
    if (opts.stopOpaque) {
      /* Hard mode: only a square SVG icon reveals that this is “stop generating”. */
      stopBtn = h('div', { role: 'button', tabindex: '0', class: 'icon-btn ds-icon-button' }, [makeSvg('rect')]);
    } else {
      stopBtn = h('div', {
        role: 'button', tabindex: '0', class: 'icon-btn ds-icon-button', 'aria-label': '停止生成', 'data-tooltip': '停止生成'
      }, [makeSvg('rect')]);
    }
    stopBtn.hidden = true;
    toolbar.appendChild(sendBtn);
    toolbar.appendChild(stopBtn);
    sendBtn.addEventListener('click', onSendClick);
    stopBtn.addEventListener('click', onStopClick);

    composer.appendChild(input);
    composer.appendChild(toolbar);
    composerRoot.appendChild(composer);

    M.generateMs = opts.generateMs || 600;
    M.spaNav = !!opts.spaNav;

    if (opts.sendDisabledUntil) {
      sendBtn.setAttribute('aria-disabled', 'true');
      setTimeout(function () {
        ev('send-enabled');
        updateUi();
      }, opts.sendDisabledUntil);
    }
    if (opts.initialBusyMs > 0) beginGenerating(opts.initialBusyMs, true);
    else updateUi();
  }

  function buildLogin() {
    composerRoot.innerHTML = '';
    composerRoot.appendChild(h('div', { class: 'login-card' }, [
      h('h2', {}, ['登录 DeepSeek']),
      h('p', {}, ['登录后即可继续对话（mock 页面，不会提交任何信息）。']),
      h('input', { type: 'text', name: 'email', placeholder: '邮箱 / 手机号', autocomplete: 'off' }),
      h('input', { type: 'password', name: 'password', placeholder: '密码', autocomplete: 'off' }),
      h('button', { type: 'button' }, ['登录'])
    ]));
    document.title = 'DeepSeek - 登录';
  }

  function buildCaptcha() {
    composerRoot.innerHTML = '';
    composerRoot.appendChild(h('div', { class: 'captcha-box' }, [
      h('h2', {}, ['安全验证']),
      h('p', {}, ['请完成人机验证后继续使用 DeepSeek。'])
    ]));
  }

  function buildLoading(text) {
    composerRoot.innerHTML = '';
    composerRoot.appendChild(h('div', { class: 'loading-box' }, [
      h('h2', {}, ['DeepSeek']),
      h('p', {}, [text])
    ]));
  }

  M.snapshot = function () {
    return {
      scenario: M.scenario,
      ready: !!M.ready,
      generating: M.generating,
      sent: M.sent.map(function (s) { return { text: s.text, source: s.source, at: s.at }; }),
      inputEvents: M.inputEvents,
      directWrites: M.directWrites,
      sendClicks: M.sendClicks,
      stopClicks: M.stopClicks,
      enterKeydowns: M.enterKeydowns,
      submitCount: M.submitCount,
      stateValue: getCurrentText(),
      rawValue: (!editor && ta && nativeGetter) ? nativeGetter.call(ta) : getCurrentText(),
      href: location.href,
      events: M.events.slice(-40)
    };
  };

  function init() {
    var initialBusyMs = Number(params.get('busy')) || 0;
    var generateMs = Number(params.get('generate')) || 600;
    var disabledMs = Number(params.get('disabled')) || 2200;
    appendMessage('assistant', '（mock）场景：' + scenario);

    switch (scenario) {
      case 'normal':
      case 'tab-b':
        setupChat({ initialBusyMs: initialBusyMs, generateMs: generateMs, spaNav: scenario === 'normal' });
        break;
      case 'busy-then-idle':
        appendMessage('assistant', '（mock）上一条回答仍在生成中……');
        setupChat({ initialBusyMs: initialBusyMs || 4200, generateMs: generateMs });
        break;
      case 'busy-opaque':
        appendMessage('assistant', '（mock）生成中（无文本标签的停止按钮）……');
        setupChat({ initialBusyMs: initialBusyMs || 4200, generateMs: generateMs, stopOpaque: true });
        break;
      case 'contenteditable':
        setupChat({ contenteditable: true, explicitSend: true, generateMs: generateMs });
        break;
      case 'contenteditable-enter':
        setupChat({ contenteditable: true, explicitSend: false, generateMs: generateMs });
        break;
      case 'newline-enter-unlabeled':
        M.enterInsertsMidNewline = true;
        setupChat({ explicitSend: false, generateMs: generateMs });
        break;
      case 'disabled-send-busy':
        M.sendDisabledUntil = Date.now() + disabledMs;
        setupChat({ initialText: '旧草稿（等待被提示词替换）', explicitSend: true, generateMs: generateMs, sendDisabledUntil: disabledMs });
        break;
      case 'disabled-send-generating':
        /* “生成中 → send 按钮不可用” without a labelled stop control. */
        M.keepSendVisibleWhileGenerating = true;
        appendMessage('assistant', '（mock）正在生成回答，发送按钮暂时不可用……');
        setupChat({ explicitSend: true, initialBusyMs: initialBusyMs || 6500, generateMs: generateMs });
        break;
      case 'send-noop':
        M.noopSubmit = true;
        setupChat({ explicitSend: true, generateMs: generateMs });
        break;
      case 'login':
        buildLogin();
        break;
      case 'captcha':
        buildCaptcha();
        break;
      case 'challenge-title':
        document.title = 'Just a moment...';
        buildLoading('Checking your browser before accessing…');
        break;
      case 'no-input':
        buildLoading('正在加载对话…');
        break;
      default:
        appendMessage('assistant', '（mock）未知场景，回退到 normal：' + scenario);
        setupChat({ initialBusyMs: initialBusyMs, generateMs: generateMs });
        break;
    }

    M.ready = true;
    ev('ready');
  }

  init();
})();
