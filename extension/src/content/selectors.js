/*
 * Fushi Study Bridge — DeepSeek page heuristics (DOM in, decisions out).
 *
 * Current DeepSeek knowledge (public bundle + live DOM, 2026-12-20):
 *   - composer: <textarea name="search" placeholder="给 DeepSeek 发送消息 ">
 *     (older bundle builds used name="user query"; both are accepted)
 *   - its React onKeyDown handles Enter itself (preventDefault + submit);
 *     while generating onTryToSubmit() refuses to send (harmless).
 *   - there is no stable aria-label/title/data-testid for the send button and
 *     hashed class names must not be relied on. Tooltip text is dynamic:
 *     “停止生成”/“Stop” while generating, “请输入你的问题”/“Message is empty”
 *     when empty. The send/stop control is usually the last button in the
 *     composer.
 *
 * Therefore send-button lookup here is multi-signal and conservative:
 *   - explicit send semantics (label/title/text/testid/icon/type=submit)
 *   - structural: visible icon-only control that is the LAST control in the
 *     composer region, never anything that looks like “停止/Stop”.
 * The content script only clicks a structural (non-explicit) candidate as a
 * last-resort fallback after Enter has demonstrably inserted text instead of
 * submitting (i.e. it is not DeepSeek's Enter-to-send textarea), and never
 * while any stop/busy signal is present.
 */
(function (root, factory) {
  'use strict';
  var base = root.FushiCore || {};
  var textApi = base.normalizeTextForCompare ? base : (typeof require === 'function' ? require('../shared/text.js') : {});
  var api = factory(textApi);
  root.FushiCore = Object.assign(root.FushiCore || {}, api);
  if (typeof module === 'object' && module.exports) module.exports = api;
})(typeof globalThis !== 'undefined' ? globalThis : this, function (T) {
  'use strict';

  var SELECTORS = {
    INPUTS: 'textarea, [contenteditable], [role="textbox"]',
    CONTROLS: 'button, [role="button"], input[type="submit"], input[type="button"]',
    HINT_ELEMENTS: '[data-tooltip], [data-title], [aria-label], [title]',
    DIALOGS: '[role="dialog"], [role="alertdialog"]',
    BUSY_INDICATORS: '[aria-busy="true"], [data-loading="true"], [data-generating="true"]'
  };

  var RE = {
    STOP_STRONG: /停止生成|停止回答|停止输出|停止思考|停止响应|停止推理|stop\s*(?:generating|responding|streaming|response|output|now)|^stop$/i,
    STOP_ANY: /停止|\bstop\b|\babort\b|\bcancel\s*generat/i,
    STOP_ATTR: /(^|[^a-z0-9])(stop|abort)([^a-z0-9]|$)|stop(generating|button|btn|stream|response)/i,
    SEND_STRONG: /^(发送|发送消息|发送问题|发送内容|提交|提交消息|send|send message|send prompt|send now|submit)\s*(?:[（(].*)?$/i,
    SEND_SOFT: /发送|send/i,
    EMPTY_TOOLTIP: /请输入你的问题|message is empty|请输入内容|type a message|send a message/i,
    SEND_ATTR: /(^|[^a-z0-9])(send|submit)([-_ ]?(button|btn|message|prompt|action))?([^a-z0-9]|$)|sendbutton|sendbtn|btn[-_]?send/i,
    SEND_ICON: /send|arrow[-_]?up|arrowup|paper[-_]?plane|submit/i,
    NEGATIVE_INTENT: /深度思考|联网搜索|搜索|上传|附件|文件|图片|语音|麦克风|通话|新对话|新建对话|开启新对话|设置|登录|登陆|注册|分享|更多|菜单|复制|重试|重新生成|编辑|删除|关闭|取消|下载|朗读|点赞|点踩|反馈|举报|attach|upload|file|image|voice|microphone|\bmic\b|search|deepthink|deep think|new chat|settings|login|log in|sign in|sign up|register|share|\bmore\b|\bmenu\b|copy|retry|regenerate|edit|delete|close|download|read aloud|feedback|report|like|dislike/i,
    SEARCH_INPUT: /搜索|search|filter|过滤|筛选|email|邮箱|e-mail|password|密码|phone|手机|验证码|verification code|rename|重命名|反馈|feedback/i,
    CHAT_INPUT_ATTR: /chat[-_ ]?input|chatinput|composer|prompt[-_ ]?input|message[-_ ]?input|user[-_ ]?query|chat[-_ ]?box|ask[-_ ]?input/i,
    COMPOSER_ICON_ATTR: /send|arrow[-_]?up|arrowup|paper[-_]?plane|submit/i
  };

  function tagNameOf(el) {
    return String((el && (el.tagName || el.nodeName)) || '').toUpperCase();
  }

  function getAttr(el, name) {
    if (!el || typeof el.getAttribute !== 'function') return null;
    try {
      return el.getAttribute(name);
    } catch (_err) {
      return null;
    }
  }

  function hasAttr(el, name) {
    if (!el || typeof el.hasAttribute !== 'function') return false;
    try {
      return el.hasAttribute(name);
    } catch (_err) {
      return false;
    }
  }

  function classString(el) {
    if (!el) return '';
    if (typeof el.className === 'string') return el.className;
    var attr = getAttr(el, 'class');
    return typeof attr === 'string' ? attr : '';
  }

  function norm(value) {
    return String(value == null ? '' : value).replace(/\s+/g, ' ').trim();
  }

  function lower(value) {
    return norm(value).toLowerCase();
  }

  function queryAll(root, selector) {
    if (!root || typeof root.querySelectorAll !== 'function') return [];
    try {
      return Array.prototype.slice.call(root.querySelectorAll(selector));
    } catch (_err) {
      return [];
    }
  }

  function getView(el) {
    var doc = el && el.ownerDocument;
    if (doc && doc.defaultView) return doc.defaultView;
    if (typeof window !== 'undefined' && window) return window;
    if (typeof globalThis !== 'undefined' && globalThis) return globalThis;
    return null;
  }

  function getStyle(el) {
    var view = getView(el);
    if (view && typeof view.getComputedStyle === 'function') {
      try {
        return view.getComputedStyle(el);
      } catch (_err) { /* fall through */ }
    }
    return (el && el.style) || {};
  }

  /* Visible = rendered, not hidden via display/visibility/opacity/hidden/aria-hidden. */
  function isVisible(el) {
    if (!el || el.nodeType === 9) return false;
    if (el.hidden === true || hasAttr(el, 'hidden')) return false;
    var style = getStyle(el) || {};
    if (style.display === 'none' || style.visibility === 'hidden' || style.visibility === 'collapse') return false;
    if (style.opacity === '0' || style.opacity === 0) return false;
    try {
      if (typeof el.closest === 'function' && el.closest('[aria-hidden="true"]')) return false;
    } catch (_err) { /* ignore */ }
    try {
      if (typeof el.getClientRects === 'function') {
        var rects = el.getClientRects();
        if (!rects || rects.length === 0) return false;
        /* Elements collapsed to 0x0 (e.g. empty inline nodes, display:contents
           wrappers) are not clickable/typable, so treat them as invisible. */
        var hasArea = false;
        for (var r = 0; r < rects.length; r += 1) {
          if (rects[r] && (rects[r].width > 0 || rects[r].height > 0)) { hasArea = true; break; }
        }
        if (!hasArea) return false;
      } else if (typeof el.getBoundingClientRect === 'function') {
        var rect = el.getBoundingClientRect();
        if (rect && rect.width === 0 && rect.height === 0) return false;
      }
    } catch (_err) { /* ignore */ }
    return true;
  }

  function isDisabled(el) {
    if (!el) return true;
    if (el.disabled === true) return true;
    if (hasAttr(el, 'disabled')) return true;
    var aria = getAttr(el, 'aria-disabled');
    if (aria === 'true' || aria === '1') return true;
    var data = getAttr(el, 'data-disabled');
    if (data === 'true' || data === '1') return true;
    try {
      if (typeof el.matches === 'function' && el.matches(':disabled')) return true;
    } catch (_err) { /* ignore */ }
    if (/(^|[\s_-])(is-)?disabled([\s_-]|$)/i.test(classString(el))) return true;
    var style = getStyle(el) || {};
    if (style.pointerEvents === 'none') return true;
    return false;
  }

  function isReadOnly(el) {
    if (!el) return false;
    if (el.readOnly === true) return true;
    if (hasAttr(el, 'readonly')) return true;
    var aria = getAttr(el, 'aria-readonly');
    if (aria === 'true') return true;
    return false;
  }

  function isContentEditableElement(el) {
    if (!el) return false;
    var value = getAttr(el, 'contenteditable');
    if (value === null) return el.isContentEditable === true;
    var v = String(value).toLowerCase();
    return v === '' || v === 'true' || v === 'plaintext-only';
  }

  /* Inner text of a control (buttons are short; innerText respects line breaks). */
  function visibleTextOf(el) {
    if (!el) return '';
    var inner = typeof el.innerText === 'string' ? el.innerText : '';
    if (inner && inner.trim()) return norm(inner).slice(0, 160);
    var tc = typeof el.textContent === 'string' ? el.textContent : '';
    if (tc && tc.trim()) return norm(tc).slice(0, 160);
    /* <input type="submit|button" value="发送"> has no text nodes. */
    var tag = tagNameOf(el);
    if (tag === 'INPUT' && typeof el.value === 'string' && el.value.trim()) return norm(el.value).slice(0, 160);
    return '';
  }

  function getAccessibleHints(el) {
    return {
      aria: lower(getAttr(el, 'aria-label')),
      title: lower(getAttr(el, 'title')),
      tooltip: lower(getAttr(el, 'data-tooltip') || getAttr(el, 'data-title') || getAttr(el, 'data-original-title')),
      testid: lower(getAttr(el, 'data-testid')),
      id: lower(el && el.id ? el.id : ''),
      name: lower(getAttr(el, 'name')),
      cls: lower(classString(el)),
      type: lower(getAttr(el, 'type')),
      text: lower(visibleTextOf(el)),
      placeholder: lower(getAttr(el, 'placeholder') || getAttr(el, 'data-placeholder') || '')
    };
  }

  function svgInfo(el) {
    var info = { hasSvg: false, iconAttrs: '', rects: 0, paths: 0, circles: 0, polygons: 0, stopIcon: false };
    if (!el || typeof el.querySelector !== 'function') return info;
    var svg = null;
    try {
      svg = el.querySelector('svg');
    } catch (_err) { /* ignore */ }
    if (!svg) return info;
    info.hasSvg = true;
    var parts = [getAttr(svg, 'data-icon'), getAttr(svg, 'class'), getAttr(svg, 'aria-label'), getAttr(svg, 'id')];
    var uses = queryAll(svg, 'use');
    for (var u = 0; u < uses.length; u += 1) {
      parts.push(getAttr(uses[u], 'href'), getAttr(uses[u], 'xlink:href'));
    }
    info.iconAttrs = lower(parts.join(' '));
    info.rects = queryAll(svg, 'rect').length;
    info.paths = queryAll(svg, 'path').length;
    info.circles = queryAll(svg, 'circle').length;
    info.polygons = queryAll(svg, 'polygon').length;
    var namedStop = /(^|[^a-z])(stop|pause)([^a-z]|$)|stopicon|stopfill|icon[-_]?stop/i.test(info.iconAttrs);
    var squareOnly = info.rects > 0 && info.paths === 0 && info.polygons === 0 && info.circles === 0;
    info.stopIcon = namedStop || squareOnly;
    return info;
  }

  /*
   * Does this control look like a “stop generating” button?
   * Returns {isStop, strong, kinds[], svg}. Stop detection is deliberately
   * eager: a false positive only means we wait; a false negative could click
   * “stop generating”.
   */
  function classifyStop(el) {
    var hints = getAccessibleHints(el);
    var svg = svgInfo(el);
    var kinds = [];
    var labelText = [hints.aria, hints.title, hints.tooltip, hints.text].filter(Boolean).join(' | ');
    var attrText = [hints.testid, hints.id, hints.name, hints.cls].filter(Boolean).join(' ');
    var strong = false;
    if (labelText && RE.STOP_STRONG.test(labelText)) {
      kinds.push('stop-label-strong');
      strong = true;
    } else if (labelText && RE.STOP_ANY.test(labelText)) {
      kinds.push('stop-label');
    }
    if (attrText && RE.STOP_ATTR.test(attrText)) {
      kinds.push('stop-attr');
      if (hints.testid && RE.STOP_ATTR.test(hints.testid)) strong = true;
    }
    if (svg.stopIcon) {
      kinds.push('stop-icon');
      if (/(^|[^a-z])(stop|pause)([^a-z]|$)|stopicon|stopfill|icon[-_]?stop/i.test(svg.iconAttrs)) strong = true;
    }
    var isStop = kinds.length > 0;
    /* A control with explicit send intent must not be misread as a stop button
       just because some wrapper class contains "stop". Explicit stop labels win. */
    if (isStop && (hints.aria === '发送' || hints.title === '发送' || hints.text === '发送' || hints.testid === 'send-button')) {
      if (kinds.indexOf('stop-label-strong') === -1 && kinds.indexOf('stop-label') === -1 && kinds.indexOf('stop-icon') === -1) isStop = false;
    }
    return { isStop: isStop, strong: strong, kinds: kinds, svg: svg, hints: hints };
  }

  /* All button-like controls in document order. */
  function collectControlCandidates(root) {
    return queryAll(root, SELECTORS.CONTROLS);
  }

  /*
   * The "composer region": the highest ancestor around the input that still
   * holds at most 16 visible controls (or the enclosing <form>). This keeps
   * sidebar/header buttons out when scoring “last button in the composer”.
   */
  function findComposerRegion(root, inputEl) {
    if (!inputEl) return null;
    var node = inputEl;
    var candidate = null;
    for (var depth = 0; depth < 12 && node; depth += 1) {
      var tag = tagNameOf(node);
      if (tag === 'FORM') return node;
      if (tag === 'BODY' || tag === 'HTML') break;
      var controls = collectControlCandidates(node).filter(isVisible);
      if (controls.length > 0) {
        if (controls.length > 16) break;
        candidate = node;
      }
      node = node.parentElement || null;
    }
    if (candidate) return candidate;
    try {
      if (typeof inputEl.closest === 'function') return inputEl.closest('form');
    } catch (_err) { /* ignore */ }
    return null;
  }

  function contains(container, el) {
    if (!container || !el) return false;
    try {
      if (typeof container.contains === 'function') return container.contains(el);
    } catch (_err) { /* ignore */ }
    return false;
  }

  function scoreComposerInput(el, root) {
    var tag = tagNameOf(el);
    var hints = getAccessibleHints(el);
    var reasons = [];
    var score = 0;
    /* DeepSeek's live composer currently has name="search" even though it is
       the chat input. Its visible chat placeholder is the stronger signal.
       (Observed on chat.deepseek.com, 2026-12-20.) */
    var strongChatPlaceholder = /deepseek|发送消息|给\s*deepseek|message deepseek|输入你的问题|有什么可以帮/.test(hints.placeholder);

    if (tag === 'TEXTAREA') {
      score += 20;
      reasons.push('generic-textarea');
      if (hints.name === 'user query') {
        score += 220;
        reasons.push('deepseek-textarea-name');
      } else if (/user query|query|prompt|message|chat/.test(hints.name)) {
        score += 50;
        reasons.push('input-name');
      }
      if (strongChatPlaceholder) {
        score += 90;
        reasons.push('deepseek-placeholder');
      } else if (hints.placeholder) {
        score += 10;
        reasons.push('has-placeholder');
      }
      if (/消息|message|prompt|chat|提问|问题/.test(hints.aria)) {
        score += 50;
        reasons.push('input-aria');
      }
      var attrText = [hints.testid, hints.id, hints.name, hints.cls].join(' ');
      if (RE.CHAT_INPUT_ATTR.test(attrText)) {
        score += 45;
        reasons.push('input-attr');
      }
      if (hasAttr(el, 'autofocus')) {
        score += 5;
        reasons.push('autofocus');
      }
      if (lower(getAttr(el, 'aria-multiline')) === 'true') {
        score += 10;
        reasons.push('multiline');
      }
      if (el.rows && Number(el.rows) >= 2) {
        score += 3;
        reasons.push('rows');
      }
    } else {
      /* contenteditable / role=textbox */
      score += 10;
      reasons.push('generic-contenteditable');
      if (lower(getAttr(el, 'role')) === 'textbox') {
        score += 25;
        reasons.push('role-textbox');
      }
      if (/消息|message|prompt|chat|提问|问题/.test(hints.aria)) {
        score += 40;
        reasons.push('input-aria');
      }
      if (strongChatPlaceholder) {
        score += 80;
        reasons.push('deepseek-placeholder');
      }
      var ceAttrs = [hints.testid, hints.id, hints.cls, hints.name].join(' ');
      if (RE.CHAT_INPUT_ATTR.test(ceAttrs) || /prosemirror|lexical|slate|editor[-_]?input|rich[-_]?text/i.test(ceAttrs)) {
        score += 35;
        reasons.push('editor-attr');
      }
      if (hasAttr(el, 'data-lexical-editor') || hasAttr(el, 'data-slate-editor')) {
        score += 25;
        reasons.push('editor-framework');
      }
    }

    /* Negative intent: search boxes, login fields, rename dialogs, feedback forms. */
    var negativeText = [hints.placeholder, hints.aria, hints.title, hints.name, hints.id, hints.testid].join(' ');
    var searchIntent = RE.SEARCH_INPUT.test(negativeText);
    if (searchIntent && strongChatPlaceholder) {
      /* Current DeepSeek DOM: <textarea name="search" placeholder="给 DeepSeek
         发送消息 ">. The name is a generic legacy/search field name, while the
         visible placeholder explicitly identifies the chat composer. Without
         this override the -220 search penalty makes the real composer score
         negative and no input is found at all. */
      searchIntent = false;
      reasons.push('deepseek-placeholder-overrides-search-name');
    }
    if (searchIntent) {
      score -= 220;
      reasons.push('negative-input-intent');
    }
    try {
      if (typeof el.closest === 'function' && el.closest(SELECTORS.DIALOGS)) {
        score -= 35;
        reasons.push('inside-dialog');
      }
    } catch (_err) { /* ignore */ }

    /* Composer sits at the bottom of chat UIs; mild positional bonus when layout info exists. */
    if (typeof el.getBoundingClientRect === 'function') {
      try {
        var rect = el.getBoundingClientRect();
        var view = getView(el);
        var vh = view && Number(view.innerHeight) ? Number(view.innerHeight) : 0;
        if (rect && vh > 0) {
          if (rect.top > vh * 0.45) {
            score += 20;
            reasons.push('lower-viewport');
          }
          if (rect.bottom > vh + 800) {
            score -= 30;
            reasons.push('far-below-viewport');
          }
        }
        if (rect && rect.width > 0 && rect.width < 30) {
          score -= 20;
          reasons.push('too-narrow');
        }
      } catch (_err) { /* ignore */ }
    }

    return { score: score, reasons: reasons };
  }

  /*
   * Locate the chat composer input (visible + writable).
   * Returns {el, kind:'textarea'|'contenteditable', score, reasons} or null.
   */
  function findComposerInput(root) {
    if (!root) return null;
    var nodes = queryAll(root, SELECTORS.INPUTS);
    var seen = [];
    var best = null;
    for (var i = 0; i < nodes.length; i += 1) {
      var el = nodes[i];
      if (seen.indexOf(el) !== -1) continue;
      seen.push(el);
      var tag = tagNameOf(el);
      var isTextarea = tag === 'TEXTAREA';
      if (!isTextarea && !isContentEditableElement(el)) continue;
      if (!isVisible(el)) continue;
      if (isDisabled(el) || isReadOnly(el)) continue;
      if (isTextarea && lower(getAttr(el, 'type')) === 'hidden') continue;
      var scored = scoreComposerInput(el, root);
      if (scored.score <= 0) continue;
      if (!best || scored.score > best.score) {
        best = {
          el: el,
          kind: isTextarea ? 'textarea' : 'contenteditable',
          score: scored.score,
          reasons: scored.reasons
        };
      }
    }
    return best;
  }

  /* Read the current text of a composer input (textarea value or contenteditable text). */
  function readComposerText(el) {
    if (!el) return '';
    var tag = tagNameOf(el);
    if (tag === 'TEXTAREA' || tag === 'INPUT') return typeof el.value === 'string' ? el.value : '';
    if (typeof el.innerText === 'string') return el.innerText;
    if (typeof el.textContent === 'string') return el.textContent;
    return '';
  }

  /*
   * Score a control as the send button. Explicit send semantics score high;
   * an icon-only last-in-composer control scores just enough to be a fallback
   * candidate (explicit=false). Negative intents (deep-think toggle, upload,
   * etc.) and stop-like controls are scored out / excluded.
   */
  function scoreSendCandidate(el, ctx) {
    var hints = getAccessibleHints(el);
    var svg = svgInfo(el);
    var reasons = [];
    var score = 0;
    var explicit = false;
    var labelFields = [hints.aria, hints.title, hints.tooltip].filter(Boolean);
    var negativeFields = [hints.text, hints.aria, hints.title, hints.tooltip, hints.testid, hints.id, hints.name].filter(Boolean);
    if (negativeFields.length && RE.NEGATIVE_INTENT.test(negativeFields.join(' | '))) {
      score -= 200;
      reasons.push('negative-intent');
    }
    var strongLabel = false;
    for (var i = 0; i < labelFields.length; i += 1) {
      if (RE.SEND_STRONG.test(labelFields[i])) { strongLabel = true; break; }
    }
    if (!strongLabel && hints.text && RE.SEND_STRONG.test(hints.text)) strongLabel = true;
    if (strongLabel) {
      score += 130;
      explicit = true;
      reasons.push('send-label');
    } else {
      var softFields = labelFields.concat(hints.text ? [hints.text] : []);
      for (var j = 0; j < softFields.length; j += 1) {
        if (RE.SEND_SOFT.test(softFields[j]) && !RE.NEGATIVE_INTENT.test(softFields[j])) {
          score += 70;
          explicit = true;
          reasons.push('send-label-soft');
          break;
        }
      }
    }
    var attrText = [hints.testid, hints.id, hints.name, hints.cls].join(' ');
    if (RE.SEND_ATTR.test(attrText) && !RE.NEGATIVE_INTENT.test([hints.testid, hints.id, hints.name].join(' '))) {
      score += 90;
      explicit = true;
      reasons.push('send-attr');
    }
    if (hints.type === 'submit') {
      score += 55;
      explicit = true;
      reasons.push('type-submit');
    }
    if (svg.hasSvg && RE.SEND_ICON.test(svg.iconAttrs) && !svg.stopIcon) {
      score += 60;
      explicit = true;
      reasons.push('send-icon');
    }
    if (RE.EMPTY_TOOLTIP.test([hints.aria, hints.title, hints.tooltip].join(' '))) {
      /* The empty-input state of the send button. It tells us this IS the send
         control, but it is not clickable until text is present. */
      score += 30;
      reasons.push('empty-input-tooltip');
    }
    if (ctx && ctx.inRegion) {
      score += 25;
      reasons.push('in-composer');
    }
    if (ctx && ctx.isLastInRegion) {
      score += 20;
      reasons.push('last-in-composer');
    }
    if (ctx && ctx.inForm) {
      score += 20;
      reasons.push('in-form');
    }
    if (!hints.text && !hints.aria && !hints.title && svg.hasSvg) {
      score += 5;
      reasons.push('icon-only');
    }
    if (!explicit && !(ctx && ctx.isLastInRegion)) {
      score -= 40;
      reasons.push('not-explicit-not-last');
    }
    if (!explicit && hints.text) {
      score -= 30;
      reasons.push('text-without-send-intent');
    }
    if (!ctx || !ctx.inRegion) {
      if (!explicit) score -= 60;
    }
    return {
      score: score,
      reasons: reasons,
      explicit: explicit,
      disabled: isDisabled(el),
      svg: svg,
      hints: hints
    };
  }

  /*
   * Find the best send-button candidate. Returns null when nothing credible
   * exists. Result: {el, score, explicit, disabled, inRegion, isLastInRegion,
   * reasons, hints, svg}. Stop-like controls are never returned.
   */
  function findSendButton(root, inputEl, options) {
    if (!root) return null;
    var opts = options || {};
    var region = inputEl ? findComposerRegion(root, inputEl) : null;
    var controls = collectControlCandidates(root).filter(isVisible);
    var regionControls = region ? controls.filter(function (el) { return contains(region, el); }) : [];
    var lastInRegion = regionControls.length ? regionControls[regionControls.length - 1] : null;
    var form = null;
    try {
      if (inputEl && typeof inputEl.closest === 'function') form = inputEl.closest('form');
    } catch (_err) { /* ignore */ }
    var best = null;
    for (var i = 0; i < controls.length; i += 1) {
      var el = controls[i];
      var stopInfo = classifyStop(el);
      if (stopInfo.isStop) continue;
      var inRegion = !!region && contains(region, el);
      var ctx = {
        inRegion: inRegion,
        isLastInRegion: el === lastInRegion,
        inForm: !!(form && contains(form, el))
      };
      var scored = scoreSendCandidate(el, ctx);
      if (!scored.explicit && !opts.includeStructural) {
        /* still allow structural fallback; kept for clarity */
      }
      if (opts.explicitOnly && !scored.explicit) continue;
      if (scored.score < 40) continue;
      if (!best || scored.score > best.score) {
        best = {
          el: el,
          score: scored.score,
          explicit: scored.explicit,
          disabled: scored.disabled,
          inRegion: inRegion,
          isLastInRegion: el === lastInRegion,
          reasons: scored.reasons,
          hints: scored.hints,
          svg: scored.svg
        };
      }
    }
    return best;
  }

  /*
   * Find a visible “stop generating” control. Checks button-like controls
   * (label/tooltip/testid/class/SVG square icon) and other elements carrying a
   * stop tooltip/title/aria-label. Inside the composer any stop-ish signal is
   * enough; outside it we require a strong “停止生成 / Stop generating” label.
   */
  function findStopControl(root, inputEl) {
    if (!root) return null;
    var region = inputEl ? findComposerRegion(root, inputEl) : null;
    var controls = collectControlCandidates(root);
    var i;
    for (i = 0; i < controls.length; i += 1) {
      var el = controls[i];
      if (!isVisible(el)) continue;
      var info = classifyStop(el);
      if (!info.isStop) continue;
      if (info.strong || (region && contains(region, el))) return el;
    }
    var hinted = queryAll(root, SELECTORS.HINT_ELEMENTS);
    for (i = 0; i < hinted.length; i += 1) {
      var node = hinted[i];
      if (controls.indexOf(node) !== -1) continue;
      if (!isVisible(node)) continue;
      var h = getAccessibleHints(node);
      var labelText = [h.aria, h.title, h.tooltip].filter(Boolean).join(' | ');
      if (!labelText) continue;
      var strong = RE.STOP_STRONG.test(labelText);
      var any = RE.STOP_ANY.test(labelText);
      if (!strong && !any) continue;
      if (!strong && !(region && contains(region, node))) continue;
      var control = null;
      try {
        if (typeof node.closest === 'function') control = node.closest(SELECTORS.CONTROLS);
      } catch (_err) { /* ignore */ }
      return control && isVisible(control) && !isDisabled(control) ? control : node;
    }
    return null;
  }

  /*
   * Is DeepSeek currently generating? Signals:
   *   - a visible stop-generating control / tooltip anywhere relevant
   *   - a busy indicator inside the composer region
   *   - the send button is disabled while the composer already contains text
   *     (an empty composer normally disables send too, which is NOT busy)
   * Options: {ignoreDisabledSend:true} is used right after we wrote the prompt
   * (React may take a moment to enable the button; that is not "generating").
   */
  function detectBusy(root, inputEl, options) {
    var opts = options || {};
    var stopEl = findStopControl(root, inputEl);
    if (stopEl) return { busy: true, reason: 'stop-control', el: stopEl };
    if (inputEl) {
      var region = findComposerRegion(root, inputEl);
      if (region) {
        var indicators = queryAll(region, SELECTORS.BUSY_INDICATORS);
        for (var i = 0; i < indicators.length; i += 1) {
          if (isVisible(indicators[i])) return { busy: true, reason: 'busy-indicator', el: indicators[i] };
        }
      }
      if (!opts.ignoreDisabledSend) {
        var send = findSendButton(root, inputEl);
        if (send && send.disabled && (send.explicit || send.isLastInRegion)) {
          var hasText = T.normalizeTextForCompare(readComposerText(inputEl)).length > 0;
          if (hasText) return { busy: true, reason: 'send-disabled-with-text', el: send.el };
        }
      }
    }
    return { busy: false, reason: '', el: null };
  }

  function isLoginUrl(url) {
    if (!url) return false;
    try {
      var u = new URL(String(url));
      return /^\/(sign[_-]?in|sign[_-]?up|login|register)(?:\/|$)/i.test(u.pathname || '');
    } catch (_err) {
      return false;
    }
  }

  /*
   * Detect a login / captcha / Cloudflare challenge wall.
   * Returns null when the chat page looks usable, otherwise
   * {blocked:true, kind:'login'|'captcha'|'challenge', message}.
   * Never attempts to read credentials or bypass the wall.
   */
  function detectAuthGate(root, urlOrLocation) {
    if (!root) return null;
    var doc = root.nodeType === 9 ? root : (root.ownerDocument || root);
    var href = typeof urlOrLocation === 'string' ? urlOrLocation : ((urlOrLocation && urlOrLocation.href) || '');
    var title = norm(doc && doc.title);
    var loginMessage = 'DeepSeek 需要登录：请先在 DeepSeek 标签页手动登录，然后重新触发提示词。扩展不会读取你的密码或 Cookie。';
    var captchaMessage = 'DeepSeek 要求人机验证：请在 DeepSeek 标签页手动完成验证，然后重新触发提示词。';

    if (isLoginUrl(href)) return { blocked: true, kind: 'login', message: loginMessage };
    if (/just a moment|attention required|security check|verify you are human|checking your browser|验证码|安全验证|人机验证/i.test(title)) {
      return { blocked: true, kind: 'challenge', message: captchaMessage };
    }

    var iframes = queryAll(root, 'iframe');
    for (var i = 0; i < iframes.length; i += 1) {
      if (!isVisible(iframes[i])) continue;
      var src = lower(getAttr(iframes[i], 'src'));
      if (/captcha|challenges\.cloudflare\.com|recaptcha|hcaptcha|turnstile|geetest|verify/.test(src)) {
        return { blocked: true, kind: 'captcha', message: captchaMessage };
      }
    }

    var passwords = queryAll(root, 'input[type="password"]');
    for (var p = 0; p < passwords.length; p += 1) {
      if (isVisible(passwords[p])) return { blocked: true, kind: 'login', message: loginMessage };
    }

    var captchaNodes = queryAll(root, '[class*="captcha"], [id*="captcha"], [data-testid*="captcha"]');
    for (var c = 0; c < captchaNodes.length; c += 1) {
      if (isVisible(captchaNodes[c])) {
        var captchaText = visibleTextOf(captchaNodes[c]);
        if (/验证码|captcha|安全验证|人机验证|verify/i.test(captchaText + ' ' + getAttr(captchaNodes[c], 'class') + ' ' + getAttr(captchaNodes[c], 'id'))) {
          return { blocked: true, kind: 'captcha', message: captchaMessage };
        }
      }
    }

    var dialogs = queryAll(root, SELECTORS.DIALOGS);
    for (var d = 0; d < dialogs.length; d += 1) {
      var dialog = dialogs[d];
      if (!isVisible(dialog)) continue;
      var dtext = visibleTextOf(dialog);
      if (/验证码|安全验证|人机验证|verify|verify you are human|captcha/i.test(dtext)) {
        return { blocked: true, kind: 'captcha', message: captchaMessage };
      }
      var hasCredentialField = queryAll(dialog, 'input[type="password"], input[type="email"], input[type="tel"]').some(isVisible);
      if (hasCredentialField && /登录|登陆|注册|log in|sign in|sign up|login/i.test(dtext)) {
        return { blocked: true, kind: 'login', message: loginMessage };
      }
    }

    var composer = findComposerInput(root);
    if (composer) return null;

    /* No usable composer: a visible login/register control means a login wall. */
    var controls = queryAll(root, 'button, a, [role="button"], [role="link"]');
    for (var k = 0; k < controls.length; k += 1) {
      if (!isVisible(controls[k])) continue;
      var label = lower(visibleTextOf(controls[k]) || getAttr(controls[k], 'aria-label'));
      if (/^(登录|登陆|立即登录|去登录|log ?in|sign ?in|注册|sign ?up)$/i.test(label)) {
        return { blocked: true, kind: 'login', message: loginMessage };
      }
    }

    /* Challenge walls often only expose text while blocking the app. */
    var bodyText = '';
    try {
      bodyText = doc && doc.body ? String(doc.body.innerText || doc.body.textContent || '') : '';
    } catch (_err) { /* ignore */ }
    if (/verify you are human|确认您是真人|请完成安全验证|请完成人机验证|checking your browser|just a moment|attention required/i.test(bodyText)) {
      return { blocked: true, kind: 'challenge', message: captchaMessage };
    }
    return null;
  }

  return {
    SELECTORS: SELECTORS,
    RE: RE,
    isVisible: isVisible,
    isDisabled: isDisabled,
    isReadOnly: isReadOnly,
    isContentEditableElement: isContentEditableElement,
    getAccessibleHints: getAccessibleHints,
    svgInfo: svgInfo,
    classifyStop: classifyStop,
    collectControlCandidates: collectControlCandidates,
    findComposerRegion: findComposerRegion,
    findComposerInput: findComposerInput,
    readComposerText: readComposerText,
    scoreSendCandidate: scoreSendCandidate,
    findSendButton: findSendButton,
    findStopControl: findStopControl,
    detectBusy: detectBusy,
    detectAuthGate: detectAuthGate,
    isLoginUrl: isLoginUrl
  };
});
