'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const { createDocument, el, svgIcon } = require('./helpers/mini-dom.js');
const S = require('../src/content/selectors.js');

function primaryInput(doc, attrs) {
  return el(doc, 'textarea', Object.assign({ name: 'user query', placeholder: '给 DeepSeek 发送消息 ' }, attrs || {}));
}

function deepThinkButton(doc) {
  return el(doc, 'button', { type: 'button' }, '深度思考');
}
function webSearchButton(doc) {
  return el(doc, 'button', { type: 'button' }, '联网搜索');
}

function makePage(options) {
  const opts = options || {};
  const doc = createDocument({ title: opts.title || 'DeepSeek - Into the Unknown', url: opts.url });
  const input = opts.input || primaryInput(doc);
  const controls = opts.controls || [
    deepThinkButton(doc),
    webSearchButton(doc),
    el(doc, 'div', { role: 'button', 'aria-label': '发送' }, [svgIcon(doc)])
  ];
  const toolbar = el(doc, 'div', { class: 'toolbar' });
  for (const control of controls) toolbar.appendChild(control);
  const composer = el(doc, 'div', { class: 'chat-composer' }, [input, toolbar]);
  const main = el(doc, 'main', {}, [composer]);
  doc.body.appendChild(main);
  return { doc, input, toolbar, composer, main, controls };
}

function hide(el) { el.hidden = true; return el; }

/* ---------------- composer input ---------------- */

test('findComposerInput picks textarea[name="user query"] over search and decoy inputs', () => {
  const doc = createDocument();
  doc.body.appendChild(el(doc, 'header', {}, [
    el(doc, 'textarea', { placeholder: '搜索聊天记录', 'aria-label': '搜索' }),
    el(doc, 'div', { contenteditable: 'true', role: 'textbox', 'aria-label': '搜索' }, '')
  ]));
  const input = primaryInput(doc);
  doc.body.appendChild(el(doc, 'main', {}, [
    el(doc, 'div', { class: 'chat-composer' }, [
      el(doc, 'textarea', { placeholder: 'Message DeepSeek' }),
      input,
      deepThinkButton(doc),
      el(doc, 'div', { role: 'button', 'aria-label': '发送' }, [svgIcon(doc)])
    ])
  ]));

  const info = S.findComposerInput(doc);
  assert.ok(info);
  assert.equal(info.el, input);
  assert.equal(info.kind, 'textarea');
  assert.ok(info.reasons.includes('deepseek-textarea-name'));
  assert.ok(info.score > 200);
});

test('findComposerInput accepts the live DeepSeek composer named "search" if its placeholder is the chat prompt', () => {
  // Actual DOM observed on chat.deepseek.com on 2026-12-20:
  // <textarea name="search" placeholder="给 DeepSeek 发送消息 " rows="2" autocomplete="off"></textarea>
  // It has no aria-label/title. The old name="user query" assumption alone
  // must not hide the real composer behind the generic "search" penalty.
  const doc = createDocument();
  const headerSearch = el(doc, 'textarea', {
    name: 'search',
    placeholder: '搜索聊天记录',
    'aria-label': '搜索'
  });
  const liveComposer = el(doc, 'textarea', {
    class: '_27c9245 ds-scroll-area ds-scroll-area--show-on-focus-within ds-scroll-area--enabled d96f2d2a',
    placeholder: '给 DeepSeek 发送消息 ',
    rows: '2',
    autocomplete: 'off',
    name: 'search'
  });
  doc.body.appendChild(el(doc, 'header', {}, [headerSearch]));
  doc.body.appendChild(el(doc, 'main', {}, [
    el(doc, 'div', { class: 'chat-composer' }, [liveComposer])
  ]));

  const info = S.findComposerInput(doc);
  assert.ok(info);
  assert.equal(info.el, liveComposer);
  assert.equal(info.kind, 'textarea');
  assert.ok(info.score > 0);
  assert.ok(info.reasons.includes('deepseek-placeholder'));
  assert.ok(info.reasons.includes('deepseek-placeholder-overrides-search-name'));
});

test('findComposerInput falls back to a contenteditable textbox when the primary textarea is hidden', () => {
  const doc = createDocument();
  const hiddenPrimary = hide(primaryInput(doc));
  const editable = el(doc, 'div', {
    contenteditable: 'true',
    role: 'textbox',
    'aria-label': '给 DeepSeek 发送消息',
    'data-placeholder': '给 DeepSeek 发送消息'
  });
  doc.body.appendChild(el(doc, 'main', {}, [
    el(doc, 'div', { class: 'chat-composer' }, [hiddenPrimary, editable])
  ]));
  const info = S.findComposerInput(doc);
  assert.ok(info);
  assert.equal(info.el, editable);
  assert.equal(info.kind, 'contenteditable');
});

test('findComposerInput supports plaintext-only contenteditable and generic textarea fallbacks', () => {
  const doc1 = createDocument();
  const editable = el(doc1, 'div', { contenteditable: 'plaintext-only', role: 'textbox' }, '');
  doc1.body.appendChild(editable);
  assert.equal(S.findComposerInput(doc1).el, editable);
  assert.equal(S.findComposerInput(doc1).kind, 'contenteditable');

  const doc2 = createDocument();
  const generic = el(doc2, 'textarea', { rows: '3' });
  doc2.body.appendChild(generic);
  const info = S.findComposerInput(doc2);
  assert.ok(info);
  assert.equal(info.el, generic);
  assert.equal(info.kind, 'textarea');

  const doc3 = createDocument();
  const messageTa = el(doc3, 'textarea', { placeholder: 'Message DeepSeek' });
  doc3.body.appendChild(el(doc3, 'div', {}, [el(doc3, 'textarea', { rows: '2' }), messageTa]));
  assert.equal(S.findComposerInput(doc3).el, messageTa);
});

test('findComposerInput skips hidden, disabled, read-only and non-editable role=textbox nodes', () => {
  const doc = createDocument();
  const invisible = hide(primaryInput(doc));
  const displayNone = primaryInput(doc, { style: { display: 'none' } });
  const disabled = primaryInput(doc, { disabled: true });
  const readonly = primaryInput(doc, { readonly: true });
  const plainRoleTextbox = el(doc, 'div', { role: 'textbox', 'aria-label': '给 DeepSeek 发送消息' }, '');
  doc.body.appendChild(el(doc, 'div', {}, [invisible, displayNone, disabled, readonly, plainRoleTextbox]));
  assert.equal(S.findComposerInput(doc), null);

  const visible = primaryInput(doc);
  doc.body.appendChild(visible);
  assert.equal(S.findComposerInput(doc).el, visible);
});

test('findComposerInput ignores search-only textareas but accepts a generic visible textarea', () => {
  const doc = createDocument();
  doc.body.appendChild(el(doc, 'textarea', { placeholder: '搜索', 'aria-label': '搜索' }));
  assert.equal(S.findComposerInput(doc), null);

  const doc2 = createDocument();
  const search = el(doc2, 'textarea', { placeholder: '搜索', 'aria-label': '搜索' });
  const chat = el(doc2, 'textarea', {});
  doc2.body.appendChild(search);
  doc2.body.appendChild(chat);
  assert.equal(S.findComposerInput(doc2).el, chat);
});

test('findComposerInput penalizes inputs inside dialogs and password/rename fields', () => {
  const doc = createDocument();
  const dialog = el(doc, 'div', { role: 'dialog' }, [
    el(doc, 'input', { type: 'text', placeholder: '重命名对话' }),
    el(doc, 'textarea', { placeholder: '给 DeepSeek 发送消息' })
  ]);
  doc.body.appendChild(dialog);
  const info = S.findComposerInput(doc);
  assert.ok(info);
  assert.ok(info.reasons.includes('inside-dialog'));

  const doc2 = createDocument();
  doc2.body.appendChild(el(doc2, 'textarea', { placeholder: 'email 邮箱 password 密码' }));
  assert.equal(S.findComposerInput(doc2), null);
});

test('readComposerText reads textarea.value and contenteditable innerText', () => {
  const doc = createDocument();
  const ta = el(doc, 'textarea', { value: '第一行\n第二行' });
  assert.equal(S.readComposerText(ta), '第一行\n第二行');

  const editable = el(doc, 'div', { contenteditable: 'true' }, ['第一行', el(doc, 'br'), '第二行']);
  assert.equal(S.readComposerText(editable), '第一行\n第二行');
  assert.equal(S.readComposerText(null), '');
});

/* ---------------- visibility ---------------- */

test('isVisible respects hidden, display, opacity, aria-hidden ancestors and zero-size rects', () => {
  const doc = createDocument();
  const normal = el(doc, 'button', {}, 'ok');
  const hidden = el(doc, 'button', { hidden: true }, 'x');
  const displayNone = el(doc, 'button', { style: { display: 'none' } }, 'x');
  const opacityZero = el(doc, 'button', { style: { opacity: '0' } }, 'x');
  const zeroRect = el(doc, 'button', { rect: { width: 0, height: 0, top: 0, left: 0, right: 0, bottom: 0 } }, 'x');
  const ariaWrapper = el(doc, 'div', { 'aria-hidden': 'true' }, [el(doc, 'button', {}, 'x')]);
  const displayWrapper = el(doc, 'div', { style: { display: 'none' } }, [el(doc, 'button', {}, 'x')]);
  doc.body.appendChild(el(doc, 'div', {}, [normal, hidden, displayNone, opacityZero, zeroRect, ariaWrapper, displayWrapper]));

  assert.equal(S.isVisible(normal), true);
  assert.equal(S.isVisible(hidden), false);
  assert.equal(S.isVisible(displayNone), false);
  assert.equal(S.isVisible(opacityZero), false);
  assert.equal(S.isVisible(zeroRect), false);
  assert.equal(S.isVisible(ariaWrapper.children[0]), false);
  assert.equal(S.isVisible(displayWrapper.children[0]), false);
  assert.equal(S.isVisible(null), false);
});

/* ---------------- send button: explicit signals ---------------- */

test('findSendButton finds explicit send buttons by aria-label, title, text, testid, type=submit and icon', () => {
  const variants = [
    (doc) => el(doc, 'div', { role: 'button', 'aria-label': '发送' }, [svgIcon(doc)]),
    (doc) => el(doc, 'button', { title: 'Send message' }, [svgIcon(doc)]),
    (doc) => el(doc, 'button', { type: 'button' }, '发送'),
    (doc) => el(doc, 'div', { role: 'button', 'data-testid': 'send-button' }, [svgIcon(doc)]),
    (doc) => el(doc, 'input', { type: 'submit', value: '发送' }),
    (doc) => el(doc, 'button', { 'aria-label': 'Send prompt' }, [svgIcon(doc)]),
    (doc) => el(doc, 'button', {}, [svgIcon(doc, { icon: 'send' })]),
    (doc) => el(doc, 'button', { class: 'send-btn' }, [svgIcon(doc)])
  ];
  for (const build of variants) {
    const doc = createDocument();
    const input = primaryInput(doc);
    const send = build(doc);
    doc.body.appendChild(el(doc, 'main', {}, [
      el(doc, 'div', { class: 'chat-composer' }, [input, deepThinkButton(doc), send])
    ]));
    const found = S.findSendButton(doc, input);
    assert.ok(found, 'expected a candidate for variant: ' + send.tagName + ' ' + send.textContent);
    assert.equal(found.el, send);
    assert.equal(found.explicit, true);
    assert.equal(found.isLastInRegion, true);
    assert.equal(found.inRegion, true);
    assert.equal(found.disabled, false);
    assert.equal(S.findStopControl(doc, input), null);
  }
});

test('findSendButton never chooses the deep-think/search toggles and returns null when only toggles exist', () => {
  const page = makePage();
  const found = S.findSendButton(page.doc, page.input);
  assert.ok(found);
  assert.equal(found.el, page.controls[2]);
  assert.notEqual(found.el, page.controls[0]);
  assert.notEqual(found.el, page.controls[1]);

  const doc = createDocument();
  const input = primaryInput(doc);
  doc.body.appendChild(el(doc, 'main', {}, [
    el(doc, 'div', { class: 'chat-composer' }, [
      input,
      deepThinkButton(doc),
      webSearchButton(doc),
      el(doc, 'button', { title: '上传附件' }, [svgIcon(doc)]),
      el(doc, 'button', { title: '语音输入' }, [svgIcon(doc)])
    ])
  ]));
  assert.equal(S.findSendButton(doc, input), null);
});

test('findSendButton does not treat "发送反馈" or other unrelated buttons as send', () => {
  const doc = createDocument();
  const input = primaryInput(doc);
  const feedback = el(doc, 'button', {}, '发送反馈');
  doc.body.appendChild(el(doc, 'main', {}, [el(doc, 'div', { class: 'chat-composer' }, [input, feedback])]));
  assert.equal(S.findSendButton(doc, input), null);
});

/* ---------------- send button: structural fallback ---------------- */

test('findSendButton returns the icon-only last control in the composer as a non-explicit structural fallback', () => {
  const doc = createDocument();
  const input = primaryInput(doc);
  const arrow = el(doc, 'div', { role: 'button', class: 'icon-button' }, [svgIcon(doc)]);
  const attach = el(doc, 'button', { 'aria-label': '上传附件' }, [svgIcon(doc)]);
  doc.body.appendChild(el(doc, 'main', {}, [
    el(doc, 'div', { class: 'chat-composer' }, [
      input,
      el(doc, 'div', { class: 'toolbar' }, [
        deepThinkButton(doc), webSearchButton(doc), attach,
        el(doc, 'div', { role: 'button', title: '请输入你的问题', 'aria-disabled': 'true' }, [svgIcon(doc)]),
        arrow
      ])
    ])
  ]));
  const found = S.findSendButton(doc, input);
  assert.ok(found);
  assert.equal(found.el, arrow);
  assert.equal(found.explicit, false);
  assert.equal(found.isLastInRegion, true);
  assert.equal(found.disabled, false);
  assert.ok(found.reasons.includes('last-in-composer'));
  assert.ok(found.score >= 40);
});

test('findSendButton ignores unrelated unlabeled icon controls outside the last position', () => {
  const doc = createDocument();
  const input = primaryInput(doc);
  const attach = el(doc, 'div', { role: 'button' }, [svgIcon(doc)]);
  const toggle = el(doc, 'div', { role: 'button' }, [svgIcon(doc)]);
  doc.body.appendChild(el(doc, 'main', {}, [
    el(doc, 'div', { class: 'chat-composer' }, [input, el(doc, 'div', { class: 'toolbar' }, [attach, toggle])])
  ]));
  const found = S.findSendButton(doc, input);
  assert.ok(found);
  assert.equal(found.el, toggle); // only the last one is a structural candidate
  assert.equal(found.explicit, false);

  const doc2 = createDocument();
  const input2 = primaryInput(doc2);
  const attach2 = el(doc2, 'div', { role: 'button' }, [svgIcon(doc2)]);
  doc2.body.appendChild(el(doc2, 'main', {}, [
    el(doc2, 'div', { class: 'chat-composer' }, [input2, attach2, el(doc2, 'span', {}, '纯文本提示')])
  ]));
  const found2 = S.findSendButton(doc2, input2);
  assert.ok(found2);
  assert.equal(found2.el, attach2);
});

/* ---------------- stop detection / busy ---------------- */

test('a visible 停止生成 button is detected as busy and is never returned as the send button', () => {
  const doc = createDocument();
  const input = primaryInput(doc);
  const deepThink = deepThinkButton(doc);
  const stop = el(doc, 'div', { role: 'button', 'aria-label': '停止生成' }, [svgIcon(doc, { shape: 'rect' })]);
  doc.body.appendChild(el(doc, 'main', {}, [
    el(doc, 'div', { class: 'chat-composer' }, [input, deepThink, stop])
  ]));
  assert.equal(S.findStopControl(doc, input), stop);
  const busy = S.detectBusy(doc, input);
  assert.equal(busy.busy, true);
  assert.equal(busy.reason, 'stop-control');
  assert.equal(busy.el, stop);
  const send = S.findSendButton(doc, input);
  assert.ok(!send || send.el !== stop);
  assert.equal(send, null);
});

test('English Stop and stop-like labels are detected', () => {
  const labels = ['Stop', 'Stop generating', '停止回答', '停止输出', '停止思考'];
  for (const label of labels) {
    const doc = createDocument();
    const input = primaryInput(doc);
    const stop = el(doc, 'button', { title: label }, label);
    doc.body.appendChild(el(doc, 'div', { class: 'chat-composer' }, [input, deepThinkButton(doc), stop]));
    assert.equal(S.detectBusy(doc, input).busy, true, label);
    assert.notEqual(S.findSendButton(doc, input) && S.findSendButton(doc, input).el, stop, label);
  }
});

test('a stop tooltip on a wrapper element or a square-only SVG icon is detected', () => {
  const doc = createDocument();
  const input = primaryInput(doc);
  const tooltipWrapper = el(doc, 'div', { 'data-tooltip': '停止生成' }, [
    el(doc, 'div', { role: 'button' }, [svgIcon(doc, { shape: 'rect' })])
  ]);
  doc.body.appendChild(el(doc, 'main', {}, [el(doc, 'div', { class: 'chat-composer' }, [input, tooltipWrapper])]));
  assert.ok(S.findStopControl(doc, input));
  assert.equal(S.detectBusy(doc, input).busy, true);
  assert.equal(S.findSendButton(doc, input), null);

  const doc2 = createDocument();
  const input2 = primaryInput(doc2);
  const squareButton = el(doc2, 'div', { role: 'button' }, [svgIcon(doc2, { shape: 'rect' })]);
  doc2.body.appendChild(el(doc2, 'main', {}, [el(doc2, 'div', { class: 'chat-composer' }, [input2, squareButton])]));
  assert.equal(S.findStopControl(doc2, input2), squareButton);
  assert.equal(S.detectBusy(doc2, input2).busy, true);
  assert.equal(S.findSendButton(doc2, input2), null);
});

test('a send-tooltip-looking control with a stop label is classified as stop, not send', () => {
  const doc = createDocument();
  const input = primaryInput(doc);
  const tricky = el(doc, 'div', { role: 'button', class: 'send-btn', 'aria-label': '停止生成' }, [svgIcon(doc, { shape: 'rect' })]);
  doc.body.appendChild(el(doc, 'main', {}, [el(doc, 'div', { class: 'chat-composer' }, [input, tricky])]));
  const info = S.classifyStop(tricky);
  assert.equal(info.isStop, true);
  assert.equal(S.detectBusy(doc, input).busy, true);
  assert.equal(S.findSendButton(doc, input), null);
});

test('classifyStop / svgInfo: path icons are send-like, rect-only or data-icon=stop are stop-like', () => {
  const doc = createDocument();
  const arrow = el(doc, 'button', {}, [svgIcon(doc)]);
  const rect = el(doc, 'button', {}, [svgIcon(doc, { shape: 'rect' })]);
  const namedStop = el(doc, 'button', {}, [svgIcon(doc, { icon: 'stop' })]);
  const namedSend = el(doc, 'button', {}, [svgIcon(doc, { icon: 'send' })]);

  assert.equal(S.svgInfo(arrow).stopIcon, false);
  assert.equal(S.svgInfo(rect).stopIcon, true);
  assert.equal(S.svgInfo(namedStop).stopIcon, true);
  assert.equal(S.svgInfo(namedSend).stopIcon, false);

  assert.equal(S.classifyStop(arrow).isStop, false);
  assert.equal(S.classifyStop(rect).isStop, true);
  assert.equal(S.classifyStop(rect).strong, false);
  assert.equal(S.classifyStop(namedStop).isStop, true);
  assert.equal(S.classifyStop(namedStop).strong, true);
  assert.equal(S.classifyStop(namedSend).isStop, false);
  assert.equal(S.classifyStop(el(doc, 'button', {}, '继续')).isStop, false);
});

test('disabled send button + non-empty draft counts as busy; empty input does not', () => {
  const doc = createDocument();
  const input = primaryInput(doc, { value: '用户正在输入的草稿' });
  const send = el(doc, 'div', { role: 'button', title: '请输入你的问题', 'aria-disabled': 'true' }, [svgIcon(doc)]);
  doc.body.appendChild(el(doc, 'main', {}, [el(doc, 'div', { class: 'chat-composer' }, [input, deepThinkButton(doc), send])]));

  const found = S.findSendButton(doc, input);
  assert.ok(found);
  assert.equal(found.el, send);
  assert.equal(found.explicit, false);
  assert.equal(found.disabled, true);
  assert.equal(found.isLastInRegion, true);

  const busy = S.detectBusy(doc, input);
  assert.equal(busy.busy, true);
  assert.equal(busy.reason, 'send-disabled-with-text');

  input.value = '';
  assert.equal(S.detectBusy(doc, input).busy, false, 'empty composer with disabled send is the normal idle state');
  input.value = '有内容';
  assert.equal(S.detectBusy(doc, input, { ignoreDisabledSend: true }).busy, false);
});

test('an enabled send button or an empty composer is not busy', () => {
  const doc = createDocument();
  const input = primaryInput(doc, { value: '草稿' });
  const send = el(doc, 'button', { 'aria-label': '发送' }, [svgIcon(doc)]);
  doc.body.appendChild(el(doc, 'main', {}, [el(doc, 'div', { class: 'chat-composer' }, [input, send])]));
  assert.equal(S.detectBusy(doc, input).busy, false);

  const doc2 = createDocument();
  const empty = primaryInput(doc2, { value: '' });
  doc2.body.appendChild(el(doc2, 'main', {}, [el(doc2, 'div', { class: 'chat-composer' }, [empty, el(doc2, 'button', { 'aria-label': '发送' }, '发送')])]));
  assert.equal(S.detectBusy(doc2, empty).busy, false);
});

test('aria-busy indicators inside the composer region count as busy', () => {
  const doc = createDocument();
  const input = primaryInput(doc);
  const indicator = el(doc, 'div', { 'aria-busy': 'true', class: 'spinner' });
  doc.body.appendChild(el(doc, 'main', {}, [el(doc, 'div', { class: 'chat-composer' }, [input, indicator, deepThinkButton(doc)])]));
  const busy = S.detectBusy(doc, input);
  assert.equal(busy.busy, true);
  assert.equal(busy.reason, 'busy-indicator');

  indicator.hidden = true;
  assert.equal(S.detectBusy(doc, input).busy, false);
});

/* ---------------- composer region ---------------- */

test('findComposerRegion stays inside the composer instead of swallowing header/sidebar controls', () => {
  const doc = createDocument();
  const headerButtons = [];
  const header = el(doc, 'header');
  for (let i = 0; i < 20; i += 1) {
    const b = el(doc, 'button', {}, '菜单项 ' + i);
    headerButtons.push(b);
    header.appendChild(b);
  }
  const input = primaryInput(doc);
  const send = el(doc, 'button', { 'aria-label': '发送' }, [svgIcon(doc)]);
  const composer = el(doc, 'div', { class: 'chat-composer' }, [input, el(doc, 'div', { class: 'toolbar' }, [deepThinkButton(doc), send])]);
  const main = el(doc, 'main', {}, [composer]);
  doc.body.appendChild(header);
  doc.body.appendChild(main);

  const region = S.findComposerRegion(doc, input);
  assert.ok(region);
  assert.equal(region.contains(input), true);
  assert.equal(region.contains(send), true);
  assert.equal(region.contains(headerButtons[0]), false);

  const found = S.findSendButton(doc, input);
  assert.equal(found.el, send);
  assert.equal(found.inRegion, true);
  assert.equal(found.isLastInRegion, true);
});

test('findComposerRegion prefers an enclosing form and returns null when there are no controls', () => {
  const doc = createDocument();
  const input = primaryInput(doc);
  const send = el(doc, 'button', { 'aria-label': '发送' }, '发送');
  const form = el(doc, 'form', {}, [input, send]);
  doc.body.appendChild(form);
  assert.equal(S.findComposerRegion(doc, input), form);

  const doc2 = createDocument();
  const lonely = primaryInput(doc2);
  doc2.body.appendChild(lonely);
  assert.equal(S.findComposerRegion(doc2, lonely), null);
  assert.equal(S.findSendButton(doc2, lonely), null);
});

/* ---------------- auth walls ---------------- */

test('detectAuthGate returns null on a normal logged-in chat page even if messages mention 登录/验证码', () => {
  const page = makePage();
  page.doc.body.appendChild(el(page.doc, 'article', {}, '如何登录 DeepSeek？验证码又是什么？这篇文章解释登录流程。'));
  page.doc.body.appendChild(el(page.doc, 'div', { role: 'dialog', style: { display: 'none' } }, [
    el(page.doc, 'input', { type: 'password' }),
    el(page.doc, 'button', {}, '登录')
  ]));
  assert.equal(S.detectAuthGate(page.doc, { href: 'https://chat.deepseek.com/a/chat/s/abc' }), null);
});

test('detectAuthGate detects a visible password field and login URLs', () => {
  const doc = createDocument();
  doc.body.appendChild(el(doc, 'input', { type: 'password', placeholder: '密码' }));
  const gate = S.detectAuthGate(doc, { href: 'https://chat.deepseek.com/' });
  assert.equal(gate.blocked, true);
  assert.equal(gate.kind, 'login');
  assert.match(gate.message, /手动登录/);
  assert.match(gate.message, /Cookie/);
  assert.doesNotMatch(gate.message, /密码.*(读取|收集)/); // says it will NOT read the password

  const doc2 = createDocument();
  doc2.body.appendChild(primaryInput(doc2));
  for (const path of ['/sign_in', '/login', '/signup', '/register', '/sign-in']) {
    const g = S.detectAuthGate(doc2, 'https://chat.deepseek.com' + path + '?next=/');
    assert.equal(g && g.blocked, true, path);
    assert.equal(g.kind, 'login');
  }
  assert.equal(S.detectAuthGate(doc2, 'https://chat.deepseek.com/a/chat/s/sign_in'), null);
});

test('detectAuthGate detects captcha iframes, captcha containers and Cloudflare-style challenges', () => {
  const doc = createDocument();
  doc.body.appendChild(primaryInput(doc));
  doc.body.appendChild(el(doc, 'iframe', { src: 'https://challenges.cloudflare.com/turnstile/v0/api.js' }));
  const gate = S.detectAuthGate(doc, { href: 'https://chat.deepseek.com/' });
  assert.equal(gate.blocked, true);
  assert.equal(gate.kind, 'captcha');
  assert.match(gate.message, /手动完成验证/);

  const doc2 = createDocument();
  doc2.body.appendChild(el(doc2, 'div', { class: 'captcha-box' }, '请完成安全验证'));
  const g2 = S.detectAuthGate(doc2, { href: 'https://chat.deepseek.com/' });
  assert.equal(g2.blocked, true);
  assert.equal(g2.kind, 'captcha');

  const doc3 = createDocument({ title: 'Just a moment...' });
  doc3.body.appendChild(el(doc3, 'p', {}, 'Checking your browser before accessing'));
  const g3 = S.detectAuthGate(doc3, { href: 'https://chat.deepseek.com/' });
  assert.equal(g3.blocked, true);
  assert.ok(g3.kind === 'challenge' || g3.kind === 'captcha');

  const doc4 = createDocument();
  doc4.body.appendChild(el(doc4, 'p', {}, 'Verify you are human'));
  const g4 = S.detectAuthGate(doc4, { href: 'https://chat.deepseek.com/' });
  assert.equal(g4.blocked, true);
  assert.equal(g4.kind, 'challenge');
});

test('detectAuthGate detects a login dialog (email field) and a login-only landing page', () => {
  const doc = createDocument();
  doc.body.appendChild(el(doc, 'div', { role: 'dialog' }, [
    el(doc, 'h2', {}, '登录 DeepSeek'),
    el(doc, 'input', { type: 'email', placeholder: '邮箱' }),
    el(doc, 'button', {}, '登录')
  ]));
  const gate = S.detectAuthGate(doc, { href: 'https://chat.deepseek.com/' });
  assert.equal(gate.blocked, true);
  assert.equal(gate.kind, 'login');

  const doc2 = createDocument();
  doc2.body.appendChild(el(doc2, 'button', {}, '登录'));
  doc2.body.appendChild(el(doc2, 'button', {}, '注册'));
  const g2 = S.detectAuthGate(doc2, { href: 'https://chat.deepseek.com/' });
  assert.equal(g2.blocked, true);
  assert.equal(g2.kind, 'login');
});

test('detectAuthGate ignores hidden password fields and hidden login controls', () => {
  const doc = createDocument();
  doc.body.appendChild(primaryInput(doc));
  doc.body.appendChild(el(doc, 'input', { type: 'password', hidden: true }));
  doc.body.appendChild(el(doc, 'button', { style: { display: 'none' } }, '登录'));
  assert.equal(S.detectAuthGate(doc, { href: 'https://chat.deepseek.com/' }), null);

  const doc2 = createDocument();
  doc2.body.appendChild(el(doc2, 'button', { hidden: true }, '登录'));
  assert.equal(S.detectAuthGate(doc2, { href: 'https://chat.deepseek.com/' }), null);
});

test('isLoginUrl only recognizes login/signup paths', () => {
  const yes = ['https://chat.deepseek.com/sign_in', 'https://chat.deepseek.com/login', 'https://chat.deepseek.com/signup', 'https://chat.deepseek.com/register', 'https://chat.deepseek.com/sign-up'];
  for (const u of yes) assert.equal(S.isLoginUrl(u), true, u);
  const no = ['https://chat.deepseek.com/', 'https://chat.deepseek.com/a/chat/s/login', 'https://chat.deepseek.com/signin-help', '', null];
  for (const u of no) assert.equal(S.isLoginUrl(u), false, String(u));
});
