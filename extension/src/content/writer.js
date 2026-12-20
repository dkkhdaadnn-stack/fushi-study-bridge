/*
 * Fushi Study Bridge — robust prompt insertion and send primitives.
 *
 * Textarea (DeepSeek's real composer):
 *   1. focus + HTMLTextAreaElement.prototype.value native setter (+ value
 *      tracker bypass) then a bubbling `input` event — the React-compatible way
 *   2. fallback: select all + document.execCommand('insertText')
 *   3. verify by reading the value back and comparing (whitespace-tolerant)
 *
 * contenteditable (future-proof fallback):
 *   1. select contents + document.execCommand('insertText')
 *   2. select + execCommand('delete') + insertText
 *   3. synthetic paste (DataTransfer)
 *   4. direct DOM text/br nodes + InputEvent (last resort)
 *   Each strategy is verified with innerText; on total failure the inserted
 *   content is left in place so the user can still send it manually.
 */
(function (root, factory) {
  'use strict';
  var base = root.FushiCore || {};
  var textApi = base.comparePromptText ? base : (typeof require === 'function' ? require('../shared/text.js') : {});
  var selApi = base.readComposerText ? base : (typeof require === 'function' ? require('./selectors.js') : {});
  var api = factory(textApi, selApi);
  root.FushiCore = Object.assign(root.FushiCore || {}, api);
  if (typeof module === 'object' && module.exports) module.exports = api;
})(typeof globalThis !== 'undefined' ? globalThis : this, function (T, S) {
  'use strict';

  function sleep(ms) {
    return new Promise(function (resolve) { setTimeout(resolve, ms); });
  }

  function tagNameOf(el) {
    return String((el && (el.tagName || el.nodeName)) || '').toUpperCase();
  }

  function getView(el) {
    var doc = el && el.ownerDocument;
    if (doc && doc.defaultView) return doc.defaultView;
    if (typeof window !== 'undefined' && window) return window;
    if (typeof globalThis !== 'undefined' && globalThis) return globalThis;
    return null;
  }

  function focusElement(el) {
    if (!el) return false;
    try {
      if (typeof el.focus === 'function') {
        try {
          el.focus({ preventScroll: false });
        } catch (_err) {
          el.focus();
        }
        return true;
      }
    } catch (_err) { /* ignore */ }
    return false;
  }

  function makeInputEvent(el, text) {
    var view = getView(el);
    try {
      if (view && typeof view.InputEvent === 'function') {
        return new view.InputEvent('input', {
          bubbles: true,
          cancelable: false,
          composed: true,
          inputType: 'insertText',
          data: text
        });
      }
    } catch (_err) { /* fall through */ }
    try {
      if (view && typeof view.Event === 'function') return new view.Event('input', { bubbles: true });
    } catch (_err) { /* ignore */ }
    return null;
  }

  /*
   * React-compatible textarea value update:
   * call the native prototype setter (bypassing React's instance value tracker)
   * and then dispatch a bubbling input event so React's onChange runs.
   */
  function setNativeValue(el, text) {
    var view = getView(el);
    var tag = tagNameOf(el);
    var proto = null;
    try {
      if (tag === 'TEXTAREA') proto = view.HTMLTextAreaElement && view.HTMLTextAreaElement.prototype;
      else if (tag === 'INPUT') proto = view.HTMLInputElement && view.HTMLInputElement.prototype;
    } catch (_err) { /* ignore */ }
    var setter = null;
    if (proto) {
      try {
        var desc = Object.getOwnPropertyDescriptor(proto, 'value');
        if (desc && typeof desc.set === 'function') setter = desc.set;
      } catch (_err) { /* ignore */ }
    }
    var usedNative = false;
    if (setter) {
      try {
        setter.call(el, text);
        usedNative = true;
      } catch (_err) { /* fall through */ }
    }
    if (!usedNative) {
      try { el.value = text; } catch (_err) { /* ignore */ }
    }
    var ev = makeInputEvent(el, text);
    if (ev) {
      try { el.dispatchEvent(ev); } catch (_err) { /* ignore */ }
    }
    return usedNative;
  }

  function textMatchesExpected(text, el) {
    var actual = S.readComposerText(el);
    var cmp = T.comparePromptText(text, actual);
    return { ok: !!cmp.match, exact: !!cmp.exact, actual: actual };
  }

  function safeExecCommand(doc, command, value) {
    try {
      if (doc && typeof doc.execCommand === 'function') return !!doc.execCommand(command, false, value);
    } catch (_err) { /* ignore */ }
    return false;
  }

  function selectAllTextarea(el) {
    try {
      if (typeof el.focus === 'function') el.focus();
      if (typeof el.select === 'function') {
        el.select();
        return true;
      }
      if (typeof el.setSelectionRange === 'function') {
        var len = typeof el.value === 'string' ? el.value.length : 0;
        el.setSelectionRange(0, len);
        return true;
      }
    } catch (_err) { /* ignore */ }
    return false;
  }

  function selectAllContent(el) {
    var doc = el && el.ownerDocument;
    var view = getView(el);
    try {
      var selection = view && typeof view.getSelection === 'function' ? view.getSelection() : (doc && doc.getSelection ? doc.getSelection() : null);
      if (!selection || !doc || typeof doc.createRange !== 'function') return false;
      var range = doc.createRange();
      range.selectNodeContents(el);
      selection.removeAllRanges();
      selection.addRange(range);
      return true;
    } catch (_err) {
      return false;
    }
  }

  function placeCaretAtEnd(el) {
    var doc = el && el.ownerDocument;
    var view = getView(el);
    try {
      var selection = view && typeof view.getSelection === 'function' ? view.getSelection() : (doc && doc.getSelection ? doc.getSelection() : null);
      if (!selection || !doc || typeof doc.createRange !== 'function') return false;
      var range = doc.createRange();
      range.selectNodeContents(el);
      range.collapse(false);
      selection.removeAllRanges();
      selection.addRange(range);
      return true;
    } catch (_err) {
      return false;
    }
  }

  function syntheticPaste(el, text) {
    var view = getView(el);
    if (!view) return false;
    try {
      if (typeof view.DataTransfer !== 'function' || typeof view.ClipboardEvent !== 'function') return false;
      var dt = new view.DataTransfer();
      dt.setData('text/plain', text);
      var ev = new view.ClipboardEvent('paste', { bubbles: true, cancelable: true, clipboardData: dt });
      el.dispatchEvent(ev);
      return true;
    } catch (_err) {
      return false;
    }
  }

  function replaceContentDom(el, text) {
    while (el.firstChild) el.removeChild(el.firstChild);
    var lines = String(text).split('\n');
    var doc = el.ownerDocument;
    for (var i = 0; i < lines.length; i += 1) {
      if (i > 0) el.appendChild(doc.createElement('br'));
      if (lines[i]) el.appendChild(doc.createTextNode(lines[i]));
    }
    var ev = null;
    var view = getView(el);
    try {
      if (view && typeof view.InputEvent === 'function') {
        ev = new view.InputEvent('input', { bubbles: true, cancelable: false, inputType: 'insertText', data: text });
      }
    } catch (_err) { /* ignore */ }
    if (!ev && view && typeof view.Event === 'function') {
      try { ev = new view.Event('input', { bubbles: true }); } catch (_err) { ev = null; }
    }
    if (ev) {
      try { el.dispatchEvent(ev); } catch (_err) { /* ignore */ }
    }
    return true;
  }

  /*
   * Write `text` into the composer input and verify it. Never throws on normal
   * DOM failures; returns a result object instead. On failure the last inserted
   * content is intentionally left in the input.
   *
   * Result: {ok, kind, strategy, exact, actual, tried[], detail?}
   */
  async function fillPromptInput(el, text, options) {
    var opts = options || {};
    var delay = typeof opts.confirmDelayMs === 'number' ? opts.confirmDelayMs : 70;
    var kind = tagNameOf(el) === 'TEXTAREA' ? 'textarea' : 'contenteditable';
    var doc = el.ownerDocument || (el.nodeType === 9 ? el : null);
    var tried = [];
    var last = { actual: '' };

    focusElement(el);

    if (kind === 'textarea') {
      /* Strategy 1: native setter + input event. */
      tried.push('native-setter+input');
      setNativeValue(el, text);
      await sleep(delay);
      last = textMatchesExpected(text, el);
      if (last.ok) {
        return { ok: true, kind: kind, strategy: 'native-setter+input', exact: last.exact, actual: last.actual, tried: tried };
      }

      /* Strategy 2: execCommand insertText over a full selection. */
      tried.push('execCommand-insertText');
      focusElement(el);
      selectAllTextarea(el);
      safeExecCommand(doc, 'insertText', text);
      await sleep(delay);
      last = textMatchesExpected(text, el);
      if (last.ok) {
        return { ok: true, kind: kind, strategy: 'execCommand-insertText', exact: last.exact, actual: last.actual, tried: tried };
      }

      /* Strategy 3: native setter again with a fresh focus + explicit selection at the end. */
      tried.push('native-setter-retry');
      focusElement(el);
      setNativeValue(el, text);
      try {
        if (typeof el.setSelectionRange === 'function') el.setSelectionRange(text.length, text.length);
      } catch (_err) { /* ignore */ }
      await sleep(Math.max(delay, 120));
      last = textMatchesExpected(text, el);
      if (last.ok) {
        return { ok: true, kind: kind, strategy: 'native-setter-retry', exact: last.exact, actual: last.actual, tried: tried };
      }
      return {
        ok: false,
        kind: kind,
        strategy: 'failed',
        exact: false,
        actual: last.actual,
        tried: tried,
        detail: '输入框内容与提示词不一致（可能被页面脚本重置）'
      };
    }

    /* contenteditable strategies */
    var ceStrategies = [
      {
        name: 'execCommand-insertText',
        run: function () {
          focusElement(el);
          selectAllContent(el);
          safeExecCommand(doc, 'insertText', text);
        }
      },
      {
        name: 'execCommand-delete+insertText',
        run: function () {
          focusElement(el);
          selectAllContent(el);
          safeExecCommand(doc, 'delete', null);
          safeExecCommand(doc, 'insertText', text);
        }
      },
      {
        name: 'paste-event',
        run: function () {
          focusElement(el);
          selectAllContent(el);
          syntheticPaste(el, text);
        }
      },
      {
        name: 'dom-text-nodes+input',
        run: function () {
          focusElement(el);
          replaceContentDom(el, text);
        }
      }
    ];

    for (var i = 0; i < ceStrategies.length; i += 1) {
      var strategy = ceStrategies[i];
      tried.push(strategy.name);
      try {
        strategy.run();
      } catch (_err) { /* try the next strategy */ }
      await sleep(delay);
      last = textMatchesExpected(text, el);
      if (last.ok) {
        return { ok: true, kind: kind, strategy: strategy.name, exact: last.exact, actual: last.actual, tried: tried };
      }
      /* If a strategy appended to existing text instead of replacing, try to
         clear via selection before the next one (each strategy selects all). */
    }
    return {
      ok: false,
      kind: kind,
      strategy: 'failed',
      exact: false,
      actual: last.actual,
      tried: tried,
      detail: 'contenteditable 输入框内容与提示词不一致'
    };
  }

  /* Real user-like click (React onClick handles untrusted click events). */
  function clickElement(el) {
    if (!el) return false;
    try {
      if (typeof el.scrollIntoView === 'function') el.scrollIntoView({ block: 'center', inline: 'nearest' });
    } catch (_err) { /* ignore */ }
    try {
      if (typeof el.focus === 'function') el.focus({ preventScroll: true });
    } catch (_err) { /* ignore */ }
    try {
      if (typeof el.click === 'function') {
        el.click();
        return true;
      }
    } catch (_err) { /* fall through */ }
    try {
      var view = getView(el);
      if (view && typeof view.MouseEvent === 'function') {
        el.dispatchEvent(new view.MouseEvent('click', { bubbles: true, cancelable: true, view: view }));
        return true;
      }
    } catch (_err) { /* ignore */ }
    return false;
  }

  /*
   * Dispatch a cancelable Enter keydown on the composer. DeepSeek's React
   * onKeyDown calls preventDefault() and submits (or refuses via onTryToSubmit
   * while generating — harmless, no navigation, no click).
   * Returns {dispatched, defaultPrevented}.
   */
  function dispatchEnterKey(el) {
    if (!el) return { dispatched: false, defaultPrevented: false };
    var view = getView(el);
    if (!view || typeof view.KeyboardEvent !== 'function') return { dispatched: false, defaultPrevented: false };
    focusElement(el);
    var ev = null;
    try {
      ev = new view.KeyboardEvent('keydown', {
        key: 'Enter',
        code: 'Enter',
        keyCode: 13,
        which: 13,
        charCode: 0,
        bubbles: true,
        cancelable: true,
        composed: true,
        view: view
      });
    } catch (_err) {
      try {
        ev = new view.KeyboardEvent('keydown', { key: 'Enter', code: 'Enter', bubbles: true, cancelable: true, composed: true });
      } catch (_err2) {
        return { dispatched: false, defaultPrevented: false };
      }
    }
    var notCancelled = true;
    try {
      notCancelled = el.dispatchEvent(ev);
    } catch (_err) { /* ignore */ }
    return { dispatched: true, defaultPrevented: !!ev.defaultPrevented, notCancelled: notCancelled };
  }

  return {
    sleep: sleep,
    focusElement: focusElement,
    setNativeValue: setNativeValue,
    selectAllTextarea: selectAllTextarea,
    selectAllContent: selectAllContent,
    fillPromptInput: fillPromptInput,
    clickElement: clickElement,
    dispatchEnterKey: dispatchEnterKey
  };
});
