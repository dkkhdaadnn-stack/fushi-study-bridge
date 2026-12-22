// Isolated end-to-end browser validation for Fushi Study Bridge.
//
//   node tests/browser/run.mjs [--only=<substring>] [--fast]
//
// - launches a PRIVATE headless Microsoft Edge with its own temp user-data-dir
//   (never the user's profile), loading the unpacked extension with
//   --load-extension
// - intercepts https://chat.deepseek.com/* via CDP Fetch and serves a local
//   mock chat page (plus --host-resolver-rules blackholes the real host)
// - runs a local mock Fushi Study Bridge WebSocket assistant
// - sends prompts through the real protocol and asserts on protocol frames,
//   DOM state, queued behaviour, error handling, popup/options UI and badge
//
// No real DeepSeek message is ever sent; no real bridge is required.
import assert from 'node:assert/strict';
import { readFileSync, writeFileSync, mkdirSync, rmSync, existsSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { tmpdir } from 'node:os';
import { createRequire } from 'node:module';
import { randomBytes } from 'node:crypto';

import { MockWsServer, waitFor, sleep } from './mock-ws-server.mjs';
import {
  CdpConnection,
  BrowserCdp,
  launchEdge,
  findEdge,
  connectServiceWorker,
  listTargets
} from './cdp.mjs';

const require = createRequire(import.meta.url);
const { normalizeTextForCompare, comparePromptText} = require('../../src/shared/text.js');
const { parseBridgeUrl } = require('../../src/shared/url.js');

const here = dirname(fileURLToPath(import.meta.url));
/* Overridable so the packaged zip can be extracted elsewhere and validated as-is:
   FSB_EXTENSION_DIR=<unpacked extension folder>  FSB_ARTIFACTS_DIR=<output dir> */
const extensionRoot = process.env.FSB_EXTENSION_DIR ? resolve(process.env.FSB_EXTENSION_DIR) : resolve(here, '../..');
const artifactsDir = process.env.FSB_ARTIFACTS_DIR ? resolve(process.env.FSB_ARTIFACTS_DIR) : join(here, 'artifacts');
const ONLY = (process.argv.find((a) => a.startsWith('--only=')) || '').slice('--only='.length);
const FAST = process.argv.includes('--fast');

const results = [];
const ctx = {
  serverA: null,
  serverB: null,
  edge: null,
  browserConn: null,
  browser: null,
  sw: null,
  extensionId: '',
  options: null,
  mock: null,
  popup: null,
  tabs: null
};

/* ---------------- assertions & tiny test runner ---------------- */

async function step(name, fn) {
  if (ONLY && !name.includes(ONLY)) {
    console.log(`\n↷ SKIP ${name}`);
    results.push({ name, ok: true, skipped: true, ms: 0 });
    return false;
  }
  const started = Date.now();
  console.log(`\n▶ ${name}`);
  try {
    await fn();
    const ms = Date.now() - started;
    results.push({ name, ok: true, ms });
    console.log(`  ✅ PASS (${ms} ms)`);
    return true;
  } catch (err) {
    const ms = Date.now() - started;
    results.push({ name, ok: false, ms, error: String((err && err.stack) || err) });
    console.log(`  ❌ FAIL (${ms} ms): ${(err && err.stack) || err}`);
    return false;
  }
}

function log(...args) {
  console.log('   ', ...args);
}

/* ---------------- SW / options / mock helpers ---------------- */

async function getPublicState() {
  return await ctx.sw.evaluate("chrome.storage.session.get('fsbPublicState').then((x) => x.fsbPublicState || null)");
}

async function getBadgeText() {
  return await ctx.sw.evaluate('chrome.action.getBadgeText({})');
}

async function getStoredBridgeUrl() {
  return await ctx.sw.evaluate("chrome.storage.local.get(['bridgeUrl']).then((x) => x.bridgeUrl || '')");
}

async function swTabs() {
  return await ctx.sw.evaluate("chrome.tabs.query({}).then((ts) => ts.map((t) => ({ id: t.id, url: t.url || t.pendingUrl || '', active: !!t.active, windowId: t.windowId, title: t.title || '' })))");
}

async function waitForPublic(predicate, { timeout = 12000, label = 'public state' } = {}) {
  let last = null;
  try {
    await waitFor(async () => {
      last = await getPublicState();
      return last && predicate(last);
    }, { timeout, interval: 100, label });
    return last;
  } catch (err) {
    console.error('    [publicState last]', JSON.stringify(last && {
      connection: last.connection,
      activeTask: last.activeTask,
      queue: last.queue,
      lastError: last.lastError
    }));
    throw err;
  }
}

async function waitForBadge(expected, { timeout = 8000 } = {}) {
  let last = null;
  await waitFor(async () => {
    last = await getBadgeText();
    return last === expected;
  }, { timeout, interval: 80, label: `badge ${JSON.stringify(expected)}` }).catch((err) => {
    throw new Error(`${err.message} (last badge=${JSON.stringify(last)})`);
  });
  return last;
}

async function findOptionsSession() {
  const found = await ctx.browser.locatePage(
    "location.protocol === 'chrome-extension:' && location.pathname === '/options/options.html' && document.readyState === 'complete' && !!document.getElementById('bridgeUrlInput')",
    { timeout: 12000, label: 'options page' }
  );
  return found.session.sessionId;
}

async function optionsFill(url) {
  await ctx.browser.evaluate(ctx.options.sessionId, `(() => {
    const input = document.getElementById('bridgeUrlInput');
    input.focus();
    input.value = ${JSON.stringify(url)};
    input.dispatchEvent(new Event('input', { bubbles: true }));
    return input.value;
  })()`);
}

async function optionsClick(buttonId) {
  await ctx.browser.evaluate(ctx.options.sessionId, `(() => { document.getElementById(${JSON.stringify(buttonId)}).click(); return true; })()`);
}

async function optionsUi() {
  return await ctx.browser.evaluate(ctx.options.sessionId, `(() => {
    const el = (id) => document.getElementById(id);
    return {
      status: el('statusLabel').textContent,
      detail: el('connectionDetail').textContent,
      maskedUrl: el('maskedUrl').textContent,
      pillClass: el('statusPill').className,
      fieldError: el('fieldError').hidden ? '' : el('fieldError').textContent,
      fieldErrorHidden: el('fieldError').hidden,
      warnings: el('fieldWarnings').hidden ? '' : el('fieldWarnings').textContent,
      saveState: el('saveState').textContent,
      inputValue: el('bridgeUrlInput').value,
      inputType: el('bridgeUrlInput').type,
      focusChecked: el('focusDeepSeek').checked,
      statusErrorHidden: el('statusError').hidden,
      statusErrorText: el('statusErrorText').textContent,
      versionHintVisible: !el('versionHint').hidden,
      versionHintText: el('versionHintText').textContent,
      reloadHidden: el('reloadExtension').hidden
    };
  })()`);
}

async function ensureOptionsPage() {
  try {
    await optionsUi();
    return;
  } catch (_err) {
    /* extension reload in T19 may have closed the original options tab */
  }
  await ctx.sw.evaluate('chrome.runtime.openOptionsPage(); true');
  ctx.options = { sessionId: await findOptionsSession() };
}

async function waitForOptionsStatus(statusText, { timeout = 8000 } = {}) {
  let last = null;
  await waitFor(async () => {
    last = await optionsUi();
    return last.status === statusText;
  }, { timeout, interval: 100, label: `options status ${statusText}` }).catch((err) => {
    throw new Error(`${err.message} (last=${JSON.stringify(last)})`);
  });
  return last;
}

async function openPopupPage() {
  const existing = await ctx.browser.locatePage(
    "location.protocol === 'chrome-extension:' && location.pathname === '/popup/popup.html' && document.readyState === 'complete' && !!document.getElementById('statusLabel')",
    { timeout: 1200, label: 'popup page (existing)' }
  ).catch(() => null);
  if (existing) {
    ctx.popup = { session: existing.session, sessionId: existing.session.sessionId, targetId: existing.session.targetId };
    return ctx.popup;
  }
  const created = await ctx.browser.conn.send('Target.createTarget', { url: `chrome-extension://${ctx.extensionId}/popup/popup.html` });
  const found = await ctx.browser.locatePage(
    "location.protocol === 'chrome-extension:' && location.pathname === '/popup/popup.html' && document.readyState === 'complete' && !!document.getElementById('statusLabel')",
    { timeout: 12000, label: 'popup page' }
  );
  ctx.popup = { session: found.session, sessionId: found.session.sessionId, targetId: found.session.targetId, cdpTargetId: created.targetId };
  return ctx.popup;
}

async function popupUi() {
  return await ctx.browser.evaluate(ctx.popup.sessionId, `(() => {
    const el = (id) => document.getElementById(id);
    const visible = (id) => { const n = el(id); return !!n && !n.hidden; };
    return {
      text: document.body.innerText,
      status: el('statusLabel').textContent,
      pillClass: el('statusPill').className,
      detail: el('connectionDetail').textContent,
      bridgeUrl: el('bridgeUrl').textContent,
      pendingCount: el('pendingCount').textContent,
      serverInfo: el('serverInfo').textContent,
      lastResult: el('lastResult').textContent,
      setupHintVisible: visible('setupHint'),
      taskVisible: visible('taskCard'),
      taskPhase: el('taskPhase').textContent,
      taskPreview: el('taskPreview').textContent,
      errorVisible: visible('errorCard'),
      errorText: el('errorText').textContent,
      errorTime: el('errorTime').textContent,
      openDeepSeekText: el('openDeepSeek').textContent,
      reconnectText: el('reconnect').textContent,
      optionsText: el('openOptions').textContent,
      versionHintVisible: visible('versionHint'),
      versionHintText: el('versionHintText').textContent,
      reloadHidden: el('reloadExtension').hidden
    };
  })()`);
}

async function mockSnapshot(sessionId) {
  return await ctx.browser.mockSnapshot(sessionId || ctx.mock.sessionId);
}

async function navigateMock(scenario, params = '') {
  const query = '?scenario=' + encodeURIComponent(scenario) + (params ? '&' + params : '');
  const url = 'https://chat.deepseek.com/' + query;
  const old = ctx.mock;
  if (old && old.sessionId) {
    try { await ctx.browser.navigate(old.sessionId, url); } catch (_err) { /* ignore */ }
  } else {
    throw new Error('no mock session to navigate');
  }
  const found = await ctx.browser.waitForMock(scenario, { timeout: 15000 });
  ctx.mock = { session: found.session, sessionId: found.session.sessionId, targetId: found.session.targetId, scenario };
  // Give the manifest content script a moment to install at document_idle;
  // background dispatch retries anyway if it is not there yet.
  await sleep(120);
  return ctx.mock;
}

function messagesFor(id) {
  return ctx.serverA.messages().filter((m) => m.id === id);
}

async function promptAndWait(id, text, expectedState = 'sent', options = {}) {
  const fromIndex = ctx.serverA.markIndex();
  ctx.serverA.sendPrompt(id, text, options.meta);
  try {
    return await ctx.serverA.waitForMessage(
      (m) => m.type === 'result' && m.id === id && m.state === expectedState,
      { timeout: options.timeout || 30000, fromIndex, label: `result state=${expectedState} for ${id}` }
    );
  } catch (err) {
    const recent = ctx.serverA.messages().slice(fromIndex);
    console.error('    [WS messages since prompt]', JSON.stringify(recent, null, 2));
    if (ctx.mock && ctx.mock.sessionId) {
      try { console.error('    [mock snapshot]', JSON.stringify(await mockSnapshot(), null, 2)); } catch (_e) { /* ignore */ }
    }
    try {
      const pages = await ctx.browser.mockPages();
      console.error('    [mock pages]', JSON.stringify(pages.map((p) => ({ scenario: p.scenario, href: p.href, sessionId: p.sessionId }))));
      for (const p of pages) {
        try {
          const info = await ctx.browser.evaluate(p.sessionId, "({ title: document.title, text: document.body ? document.body.innerText.slice(0, 600) : '', hasInput: !!document.querySelector('textarea[name=\"search\"]') })");
          console.error('    [page ' + p.scenario + ']', JSON.stringify(info));
        } catch (_e) { /* ignore */ }
      }
      console.error('    [tabs]', JSON.stringify(await deepSeekTabs()));
      const st = await getPublicState();
      console.error('    [state]', JSON.stringify(st && { conn: st.connection, active: st.activeTask, queue: st.queue, error: st.lastError }));
    } catch (_e) { /* ignore */ }
    throw err;
  }
}

async function deepSeekTabs() {
  return (await swTabs()).filter((t) => t.url.startsWith('https://chat.deepseek.com/'));
}

/* ---------------- main ---------------- */

async function main() {
  mkdirSync(artifactsDir, { recursive: true });
  const edgePath = findEdge();
  if (!edgePath) throw new Error('Microsoft Edge not found; cannot run browser validation.');

  const pageHtml = readFileSync(join(here, 'mock-chat.page.html'), 'utf8');
  const pageJs = readFileSync(join(here, 'mock-chat.page.js'), 'utf8');
  const mockHtml = pageHtml.replace('/* MOCK_SCRIPT_PLACEHOLDER */', () => pageJs);

  console.log('Fushi Study Bridge — isolated browser validation');
  console.log('Edge:', edgePath);
  console.log('Extension:', extensionRoot);

  ctx.serverA = await new MockWsServer({ name: 'bridge-A' }).start();
  ctx.serverB = await new MockWsServer({ name: 'bridge-B' }).start();
  log('mock assistant A:', ctx.serverA.url.replace(/token=.*/, 'token=…'));
  log('mock assistant B:', ctx.serverB.url.replace(/token=.*/, 'token=…'));

  const userDataDir = join(tmpdir(), 'fsb-edge-test-' + randomBytes(4).toString('hex'));
  ctx.userDataDir = userDataDir;
  ctx.edge = await launchEdge({ edgePath, extensionDir: extensionRoot, userDataDir });
  log('Edge:', ctx.edge.version.Browser, '| profile:', userDataDir);

  const wsUrl = ctx.edge.version.webSocketDebuggerUrl;
  ctx.browserConn = await new CdpConnection(wsUrl, 'browser').open();
  ctx.browser = new BrowserCdp(ctx.browserConn, { mockHtml });
  await ctx.browser.init();

  ctx.sw = await connectServiceWorker(ctx.edge.port, { timeout: 20000 });
  ctx.extensionId = ctx.sw.extensionId;
  log('extension id:', ctx.extensionId, '| SW target:', ctx.sw.target.url);

  try {
    await runSuite();
  } finally {
    await cleanup();
  }

  const failed = results.filter((r) => !r.ok);
  const skipped = results.filter((r) => r.skipped);
  const passed = results.filter((r) => r.ok && !r.skipped);
  console.log('\n================ SUMMARY ================');
  for (const r of results) {
    console.log(`${r.skipped ? 'SKIP' : r.ok ? 'PASS' : 'FAIL'}  ${r.name}${r.ok ? '' : '  → ' + String(r.error || '').split('\n')[0]}`);
  }
  const summary = {
    ranAt: new Date().toISOString(),
    edge: ctx.edge ? ctx.edge.version.Browser : null,
    extensionId: ctx.extensionId,
    passed: passed.length,
    failed: failed.length,
    skipped: skipped.length,
    results
  };
  writeFileSync(join(artifactsDir, 'summary.json'), JSON.stringify(summary, null, 2));
  console.log(`\n${passed.length} passed, ${failed.length} failed, ${skipped.length} skipped. Summary → tests/browser/artifacts/summary.json`);
  if (failed.length) process.exitCode = 1;
}

async function cleanup() {
  try { if (ctx.sw && ctx.sw.conn) ctx.sw.close(); } catch (_err) { /* ignore */ }
  try { if (ctx.browserConn) ctx.browserConn.close(); } catch (_err) { /* ignore */ }
  try { if (ctx.serverA) await ctx.serverA.close(); } catch (_err) { /* ignore */ }
  try { if (ctx.serverB) await ctx.serverB.close(); } catch (_err) { /* ignore */ }
  try { if (ctx.edge) await ctx.edge.close(); } catch (_err) { /* ignore */ }
}

/* ---------------- test suite ---------------- */

async function runSuite() {
  /* T0: fresh install state */
  await step('T0 fresh install: unconfigured state, empty badge, options page auto-opened', async () => {
    // onInstalled opens the options page; attach/locate it.
    ctx.options = { sessionId: await findOptionsSession() };
    const state = await getPublicState();
    assert.ok(state, 'public state should be published in chrome.storage.session');
    assert.equal(state.connection.status, 'unconfigured');
    assert.equal(state.pendingCount, 0);
    assert.equal(state.activeTask, null);
    assert.equal(await getBadgeText(), '');
    const alarm = await ctx.sw.evaluate("chrome.alarms.get('fsb-keepalive').then((a) => (a ? { name: a.name, period: a.periodInMinutes } : null))");
    assert.ok(alarm, 'the chrome.alarms keepalive fallback should be registered');
    assert.equal(alarm.name, 'fsb-keepalive');
    assert.equal(alarm.period, 0.5, 'alarm should fire every 30 s as an MV3 wake-up fallback');
    const ui = await optionsUi();
    assert.equal(ui.status, '尚未配置');
    assert.equal(ui.inputValue, '');
    assert.equal(ui.focusChecked, true);
    assert.equal(ui.fieldErrorHidden, true);
    log('options page shows:', JSON.stringify({ status: ui.status, detail: ui.detail }));
  });

  /* T1: options rejects an invalid pairing URL without saving */
  await step('T1 options: invalid URL is rejected inline and nothing is stored', async () => {
    await optionsFill('http://127.0.0.1:47831/ws?token=' + 'ab'.repeat(16));
    await optionsClick('saveButton');
    await sleep(250);
    const ui = await optionsUi();
    assert.equal(ui.fieldErrorHidden, false, 'field error should be visible');
    assert.match(ui.fieldError, /ws:\/\//);
    assert.match(ui.saveState, /未保存/);
    assert.equal(ui.inputValue, 'http://127.0.0.1:47831/ws?token=' + 'ab'.repeat(16));
    assert.equal(await getStoredBridgeUrl(), '');
    assert.equal(ctx.serverA.connections.length, 0);
    assert.equal((await getPublicState()).connection.status, 'unconfigured');

    // non-loopback addresses must also be refused (token leak protection)
    await optionsFill('ws://example.com:47831/ws?token=' + 'ab'.repeat(16));
    await optionsClick('saveButton');
    await sleep(250);
    const ui2 = await optionsUi();
    assert.equal(ui2.fieldErrorHidden, false);
    assert.match(ui2.fieldError, /回环|127\.0\.0\.1/);
    assert.equal(await getStoredBridgeUrl(), '');
    assert.equal(ctx.serverA.connections.length, 0);
  });

  /* T2: saving a valid URL connects immediately */
  await step('T2 options: save valid pairing URL → normalizes, stores, connects, hello + ready, badge ON', async () => {
    const padded = '  ' + ctx.serverA.url + '\n';
    await optionsFill(padded);
    await optionsClick('saveButton');
    await waitFor(() => ctx.serverA.helloCount >= 1, { timeout: 12000, label: 'hello after options save' });
    const client = ctx.serverA.connections[ctx.serverA.connections.length - 1];
    assert.equal(client.hello.type, 'hello');
    assert.equal(client.hello.version, '0.4.6');
    assert.equal(client.messages[0].type, 'hello', 'hello must be the first frame after connect');
    assert.equal(await getStoredBridgeUrl(), ctx.serverA.url, 'stored URL should be trimmed/normalized');
    assert.equal(parseBridgeUrl(await getStoredBridgeUrl()).ok, true);

    const state = await waitForPublic((s) => s.connection.status === 'connected' && s.connection.server === 'FushiStudyBridge', { timeout: 8000, label: 'connected + ready' });
    assert.equal(state.connection.serverVersion, '0.4.6');
    assert.equal(state.connection.urlMasked.includes('…'), true, 'masked URL must hide the token');
    assert.equal(state.connection.urlMasked.includes(ctx.serverA.token), false);
    assert.equal(await getBadgeText(), 'ON');

    const ui = await waitForOptionsStatus('已连接', { timeout: 5000 });
    assert.match(ui.detail, /FushiStudyBridge/);
    assert.equal(ui.saveState, '已保存，并已连接桌面助手。');
    assert.equal(ui.inputValue, ctx.serverA.url);
    assert.equal(ui.fieldErrorHidden, true);
    log('connected; masked URL:', state.connection.urlMasked);
    await ctx.browser.screenshot(ctx.options.sessionId, join(artifactsDir, 'options-connected.png'), { width: 1120, height: 1500, fullPage: true });
  });

  /* T2b: saving a different URL reconnects immediately to the new assistant */
  await step('T2b options: save a different port → old socket closes, connects to new assistant; save back restores', async () => {
    const oldClient = ctx.serverA.connections[ctx.serverA.connections.length - 1];
    await optionsFill(ctx.serverB.url);
    await optionsClick('saveButton');
    await waitFor(() => ctx.serverB.helloCount >= 1, { timeout: 12000, label: 'hello on assistant B' });
    await waitFor(() => !oldClient.open, { timeout: 5000, label: 'old assistant A socket closed' });
    const stateB = await waitForPublic((s) => s.connection.status === 'connected' && s.connection.urlMasked.includes(':' + ctx.serverB.port + '/'), { timeout: 8000 });
    assert.equal(stateB.connection.urlMasked.includes(':' + ctx.serverA.port + '/'), false);
    assert.equal(await getBadgeText(), 'ON');
    const uiB = await waitForOptionsStatus('已连接', { timeout: 5000 });
    assert.equal(uiB.inputValue, ctx.serverB.url);

    // back to assistant A
    const countA = ctx.serverA.helloCount;
    await optionsFill(ctx.serverA.url);
    await optionsClick('saveButton');
    await waitFor(() => ctx.serverA.helloCount >= countA + 1, { timeout: 12000, label: 'fresh hello on assistant A' });
    await waitForPublic((s) => s.connection.status === 'connected' && s.connection.urlMasked.includes(':' + ctx.serverA.port + '/'), { timeout: 8000 });
    await waitForOptionsStatus('已连接', { timeout: 5000 });
    assert.equal(await getBadgeText(), 'ON');
    log('fresh server A connection:', ctx.serverA.connections[ctx.serverA.connections.length - 1].id);
  });

  /* T3: popup shows connected state, masked URL, no error, screenshot */
  await step('T3 popup: renders connected status, masked token, controls; screenshot saved', async () => {
    ctx.popup = await openPopupPage();
    let ui = null;
    await waitFor(async () => {
      ui = await popupUi();
      return ui.status === '已连接' && ui.bridgeUrl.length > 0;
    }, { timeout: 8000, interval: 150, label: 'popup connected render' });
    assert.equal(ui.setupHintVisible, false);
    assert.equal(ui.errorVisible, false);
    assert.equal(ui.taskVisible, false);
    assert.ok(ui.bridgeUrl.includes('…'), 'popup must mask the token');
    assert.equal(ui.bridgeUrl.includes(ctx.serverA.token), false);
    assert.ok(ui.bridgeUrl.includes(':' + ctx.serverA.port + '/ws?token='));
    assert.match(ui.serverInfo, /FushiStudyBridge/);
    assert.equal(ui.openDeepSeekText, '打开 DeepSeek');
    assert.equal(ui.reconnectText, '重新连接');
    assert.equal(ui.optionsText, '设置');
    assert.ok(ui.text.includes('怎么用'));
    assert.equal(ui.versionHintVisible, false, 'matching versions must not show a version hint');
    assert.equal(await ctx.browser.screenshot(ctx.popup.sessionId, join(artifactsDir, 'popup-connected.png'), { width: 388, height: 640 }), join(artifactsDir, 'popup-connected.png'));
  });

  /* T4: no DeepSeek tab → auto-open + write + Enter + verify; protocol frames */
  await step('T4 no DeepSeek tab yet: prompt → ack → auto-open mock tab → native setter + Enter → sent (verbatim multi-line text)', async () => {
    const beforeTabs = await deepSeekTabs();
    assert.equal(beforeTabs.length, 0, 'there should be no DeepSeek tab before this test');

    const promptText = '  请结合上一句，解释「浮世」在这里的含义。\n\n要求：\n1. 用中文回答；\n2. 分三点说明。\n\n（保留这段英文：Hello, world! 🎭）  ';
    const id = 'test-normal-0001';
    const fromIndex = ctx.serverA.markIndex();
    const sent = await promptAndWait(id, promptText, 'sent', { timeout: 30000 });
    assert.deepEqual(Object.keys(sent).sort(), ['detail', 'id', 'ok', 'state', 'type']);
    assert.equal(sent.ok, true);
    assert.equal(sent.state, 'sent');
    assert.equal(sent.detail, '');

    const msgs = ctx.serverA.messages().slice(fromIndex);
    const ackIdx = msgs.findIndex((m) => m.type === 'ack' && m.id === id);
    const resultIdx = msgs.findIndex((m) => m.type === 'result' && m.id === id);
    assert.ok(ackIdx !== -1, 'ack must be sent');
    assert.deepEqual(msgs[ackIdx], { type: 'ack', id, kind: 'accepted' });
    assert.ok(resultIdx > ackIdx, 'result must come after ack');
    assert.equal(msgs.filter((m) => m.type === 'result' && m.id === id && m.state === 'queued').length, 0, 'idle prompt must not be marked queued');

    const found = await ctx.browser.waitForMock('normal', { timeout: 12000 });
    ctx.mock = { session: found.session, sessionId: found.session.sessionId, targetId: found.session.targetId, scenario: 'normal' };
    const snap = await mockSnapshot();
    assert.equal(snap.scenario, 'normal');
    assert.equal(snap.sent.length, 1, 'exactly one message sent');
    assert.equal(snap.sent[0].text, promptText, 'prompt text must be written verbatim (leading/trailing whitespace, blank lines, emoji)');
    assert.equal(snap.sent[0].source, 'enter', 'DeepSeek-like input should be submitted via the Enter keydown path');
    assert.equal(snap.sendClicks, 0, 'Enter must be primary on the unlabeled-button page');
    assert.equal(snap.stopClicks, 0, 'must never click the stop button');
    assert.equal(snap.directWrites, 0, 'must use the native value setter, not el.value = ...');
    assert.ok(snap.inputEvents >= 1, 'a bubbling input event must reach the page');
    assert.ok(snap.enterKeydowns >= 1, 'a cancelable Enter keydown must be dispatched');
    assert.equal(snap.submitCount, 1);
    assert.equal(normalizeTextForCompare(snap.stateValue), '', 'composer should be empty after sending');
    assert.match(snap.href, /\/a\/chat\/s\/mock-1$/, 'mock performs SPA history navigation like DeepSeek');

    const tabs = await deepSeekTabs();
    assert.equal(tabs.length, 1, 'extension should have opened one DeepSeek tab');
    log('auto-opened tab:', tabs[0].id, tabs[0].url, '| sent chars:', promptText.length);
    assert.ok(ctx.browser.fulfilled.some((r) => r.resourceType === 'Document' && r.url.startsWith('https://chat.deepseek.com/')), 'Fetch interception served the mock document');

    const state = await waitForPublic((s) => s.activeTask === null && s.recentResults[0] && s.recentResults[0].id === id && s.recentResults[0].state === 'sent');
    assert.equal(state.lastError, null);
    assert.equal(state.pendingCount, 0);
    await ctx.browser.screenshot(ctx.mock.sessionId, join(artifactsDir, 'mock-chat-after-send.png'), { width: 1200, height: 800 });
  });

  /* T5: popup shows the last result; "打开 DeepSeek" focuses existing tab */
  await step('T5 popup after send: last result 已发送; 打开 DeepSeek focuses the existing tab; screenshot', async () => {
    let ui = null;
    await waitFor(async () => {
      ui = await popupUi();
      return ui.lastResult.includes('已发送');
    }, { timeout: 5000, interval: 150, label: 'popup lastResult 已发送' });
    assert.equal(ui.status, '已连接');
    assert.equal(ui.errorVisible, false);
    assert.match(ui.lastResult, /已发送/);
    await ctx.browser.screenshot(ctx.popup.sessionId, join(artifactsDir, 'popup-after-send.png'), { width: 388, height: 640 });

    // Make another tab active first so the click really has to bring DeepSeek forward.
    const allTabs = await swTabs();
    const other = allTabs.find((t) => !t.url.startsWith('https://chat.deepseek.com/'));
    if (other) {
      await ctx.sw.evaluate(`chrome.tabs.update(${other.id}, { active: true }).then(() => true)`);
      await sleep(200);
    }
    await ctx.browser.evaluate(ctx.popup.sessionId, "document.getElementById('openDeepSeek').click(); true");
    await waitFor(async () => {
      const tabs = await deepSeekTabs();
      return tabs.length === 1 && tabs[0].active === true;
    }, { timeout: 5000, label: 'DeepSeek tab focused by popup button' });
    const snap = await mockSnapshot();
    assert.equal(snap.sent.length, 1, 'opening/focusing DeepSeek must not send anything');
    await sleep(300);
    log('popup lastResult:', ui.lastResult, '| serverInfo:', ui.serverInfo);
  });

  /* T4b: unknown protocol types are ignored; malformed prompts get an error result without ack */
  await step('T4b protocol robustness: unknown type ignored; empty prompt → error result (no ack, no tab action)', async () => {
    const before = ctx.serverA.messages().length;
    ctx.serverA.sendToLatest({ type: 'totally-unknown-future-type', id: 'unknown-1', payload: { x: 1 } });
    await sleep(300);
    const afterUnknown = ctx.serverA.messages().slice(before);
    assert.equal(afterUnknown.filter((m) => m.type === 'ack' || m.type === 'result').length, 0, 'unknown types must not produce ack/result');
    assert.equal((await getPublicState()).connection.status, 'connected');

    const invalidId = 'test-invalid-empty';
    const before2 = ctx.serverA.messages().length;
    ctx.serverA.sendToLatest({ type: 'prompt', id: invalidId, text: '   \n  ' });
    const bad = await ctx.serverA.waitForMessage((m) => m.type === 'result' && m.id === invalidId, { fromIndex: before2, timeout: 5000, label: 'error result for empty prompt' });
    assert.equal(bad.ok, false);
    assert.equal(bad.state, 'error');
    assert.match(bad.detail, /为空/);
    assert.ok(bad.detail.length <= 240);
    const frames = ctx.serverA.messages().slice(before2).filter((m) => m.id === invalidId);
    assert.equal(frames.filter((m) => m.type === 'ack').length, 0, 'invalid prompt must not be acked');
    assert.equal((await getPublicState()).activeTask, null);
    const snap = await mockSnapshot();
    assert.equal(snap.sent.length, 1, 'invalid prompt must not reach the tab');
  });

  /* T4c: duplicate prompt id is deduped (re-ack + replay result, no second send) */
  await step('T4c duplicate prompt id: re-ack + replay last result without touching the composer again', async () => {
    const id = 'test-normal-0001';
    const beforeIdx = ctx.serverA.markIndex();
    const snapBefore = await mockSnapshot();
    ctx.serverA.sendToLatest({ type: 'prompt', id, text: 'duplicate-with-different-text', meta: {} });
    await ctx.serverA.waitForMessage((m) => m.type === 'result' && m.id === id, { fromIndex: beforeIdx, timeout: 5000, label: 'replayed result for duplicate id' });
    await sleep(250);
    const frames = ctx.serverA.messages().slice(beforeIdx).filter((m) => m.id === id);
    assert.equal(frames.filter((m) => m.type === 'ack').length, 1, 'duplicate prompt should be re-acked');
    assert.equal(frames.filter((m) => m.type === 'result').length, 1);
    assert.equal(frames.find((m) => m.type === 'result').state, 'sent');
    const snapAfter = await mockSnapshot();
    assert.equal(snapAfter.sent.length, snapBefore.sent.length, 'duplicate must not be sent again');
    assert.equal(snapAfter.inputEvents, snapBefore.inputEvents, 'duplicate must not rewrite the composer');
  });

  /* T6: busy-then-idle queueing */
  await step('T6 busy-then-idle: one queued result, composer untouched while generating, then sent via Enter after idle', async () => {
    await navigateMock('busy-then-idle', 'busy=5200&generate=700');
    const before = await mockSnapshot();
    assert.equal(before.generating, true, 'mock should start busy');
    assert.equal(before.stopClicks, 0);

    const id = 'test-busy-0002';
    const text = '第二段测试：请解释「橋」的意象，并联系上一句。';
    const from = ctx.serverA.markIndex();
    ctx.serverA.sendPrompt(id, text, { mode: 'context', title: '测试作品 第1集', cue: '字幕', positionMs: 1000, playbackMode: 'video' });

    const queued = await ctx.serverA.waitForMessage((m) => m.type === 'result' && m.id === id && m.state === 'queued', { timeout: 10000, fromIndex: from, label: 'queued result for busy prompt' });
    assert.deepEqual(Object.keys(queued).sort(), ['detail', 'id', 'ok', 'state', 'type']);
    assert.equal(queued.ok, true, 'queued is a non-error interim state (ok:true)');
    assert.equal(queued.state, 'queued');
    assert.equal(queued.detail, '');

    const during = await mockSnapshot();
    assert.equal(during.generating, true, 'still generating at queued time');
    assert.equal(during.sent.length, 0, 'nothing may be sent while generating');
    assert.equal(during.inputEvents, 0, 'composer must not be filled while clearly busy');
    assert.equal(during.stopClicks, 0);
    assert.equal(normalizeTextForCompare(during.stateValue), '', 'composer stays empty while waiting');

    let frames = messagesFor(id);
    assert.ok(frames.some((m) => m.type === 'ack' && m.kind === 'accepted'), 'ack should already be present at queued time');

    const sent = await ctx.serverA.waitForMessage((m) => m.type === 'result' && m.id === id && m.state === 'sent', { timeout: 15000, fromIndex: from, label: 'sent after busy ends' });
    assert.equal(sent.ok, true);
    const snap = await mockSnapshot();
    assert.equal(snap.sent.length, 1);
    assert.equal(snap.sent[0].text, text);
    assert.equal(snap.sent[0].source, 'enter');
    assert.equal(snap.stopClicks, 0, 'stop button must never be clicked');
    assert.equal(snap.sendClicks, 0);
    assert.ok(snap.enterKeydowns >= 1);

    frames = messagesFor(id);
    assert.equal(frames.filter((m) => m.type === 'ack').length, 1);
    assert.equal(frames.filter((m) => m.type === 'result' && m.state === 'queued').length, 1, 'queued must be sent exactly once');
    assert.equal(frames.filter((m) => m.type === 'result' && m.state === 'sent').length, 1);
    assert.deepEqual(frames.map((m) => (m.type === 'result' ? m.state : m.type)), ['ack', 'queued', 'sent']);

    const idleEv = snap.events.find((e) => e.name === 'idle' && e.initial === true);
    const inputEv = snap.events.find((e) => e.name === 'input');
    assert.ok(idleEv && inputEv, 'mock should record idle + input events');
    assert.ok(inputEv.t >= idleEv.t, `composer filled only after idle (idle=${idleEv.t}ms, input=${inputEv.t}ms)`);
    log('frames:', frames.map((m) => (m.type === 'result' ? 'result:' + m.state : m.type)).join(' → '), '| idle at', idleEv.t, 'ms, input at', inputEv.t, 'ms');
  });

  /* T7: busy detection via square-only SVG icon (no labels) */
  await step('T7 busy-opaque: unlabeled square-icon stop control still detected as busy → queued once → sent via Enter', async () => {
    await navigateMock('busy-opaque', 'busy=5000&generate=600');
    const before = await mockSnapshot();
    assert.equal(before.generating, true);
    const id = 'test-busy-opaque-0003';
    const text = '无标签停止按钮场景：请解释这段台词。';
    const from = ctx.serverA.markIndex();
    ctx.serverA.sendPrompt(id, text);
    const queued = await ctx.serverA.waitForMessage((m) => m.type === 'result' && m.id === id && m.state === 'queued', { timeout: 10000, fromIndex: from, label: 'queued for opaque busy page' });
    assert.equal(queued.ok, true);
    const during = await mockSnapshot();
    assert.equal(during.sent.length, 0);
    assert.equal(during.inputEvents, 0, 'must wait instead of filling while the opaque stop icon is visible');
    assert.equal(during.stopClicks, 0);
    const sent = await ctx.serverA.waitForMessage((m) => m.type === 'result' && m.id === id && m.state === 'sent', { timeout: 15000, fromIndex: from, label: 'sent after opaque busy' });
    assert.equal(sent.ok, true);
    const snap = await mockSnapshot();
    assert.equal(snap.sent.length, 1);
    assert.equal(snap.sent[0].text, text);
    assert.equal(snap.sent[0].source, 'enter');
    assert.equal(snap.stopClicks, 0, 'square stop icon must never be clicked');
    assert.equal(snap.sendClicks, 0);
    const frames = messagesFor(id);
    assert.equal(frames.filter((m) => m.type === 'result' && m.state === 'queued').length, 1);
  });

  /* T8: contenteditable + explicit send button click */
  await step('T8 contenteditable composer: execCommand insertText + explicit 发送 button click → sent, verified', async () => {
    await navigateMock('contenteditable', 'generate=600');
    const id = 'test-ce-0004';
    const text = '第一行：浮世绘\n第二行：桥与旅人\n\n第三行：end';
    const sent = await promptAndWait(id, text, 'sent', { timeout: 20000 });
    assert.equal(sent.ok, true);
    const snap = await mockSnapshot();
    assert.equal(snap.sent.length, 1, 'contenteditable mock should have one sent message');
    const cmp = comparePromptText(text, snap.sent[0].text);
    assert.equal(cmp.match, true, 'contenteditable text should match the prompt; got: ' + JSON.stringify(snap.sent[0].text));
    assert.equal(snap.sent[0].source, 'click', 'explicit 发送 button should be clicked');
    assert.equal(snap.sendClicks, 1);
    assert.equal(snap.stopClicks, 0);
    assert.equal(snap.directWrites, 0);
    assert.ok(snap.inputEvents >= 1, 'input event should have been fired into the editor');
    assert.equal(normalizeTextForCompare(snap.stateValue), '', 'editor should be empty after send');
    log('contenteditable sent text exact=' + cmp.exact + ':', JSON.stringify(snap.sent[0].text));
  });

  /* T9: contenteditable + Enter submit */
  await step('T9 contenteditable composer with Enter-to-send: Enter keydown submits; no send-button click', async () => {
    await navigateMock('contenteditable-enter', 'generate=500');
    const id = 'test-ce-enter-0005';
    const text = 'contenteditable 回车提交：请说明这句台词的作用。';
    const sent = await promptAndWait(id, text, 'sent', { timeout: 20000 });
    assert.equal(sent.ok, true);
    const snap = await mockSnapshot();
    assert.equal(snap.sent.length, 1);
    assert.equal(comparePromptText(text, snap.sent[0].text).match, true, 'sent text: ' + JSON.stringify(snap.sent[0].text));
    assert.equal(snap.sent[0].source, 'enter');
    assert.equal(snap.sendClicks, 0);
    assert.equal(snap.stopClicks, 0);
    assert.ok(snap.enterKeydowns >= 1);
    assert.equal(normalizeTextForCompare(snap.stateValue), '');
  });

  /* T10: Enter inserts a newline on a non-DeepSeek textarea → refill + structural last-button click */
  await step('T10 Enter inserts newline instead of sending → refill + click last unlabeled icon button (structural fallback) → sent', async () => {
    await navigateMock('newline-enter-unlabeled', 'generate=500');
    const id = 'test-struct-0006';
    const text = '请解释这句台词的意思并说明理由。';
    const sent = await promptAndWait(id, text, 'sent', { timeout: 20000 });
    assert.equal(sent.ok, true);
    const snap = await mockSnapshot();
    assert.equal(snap.sent.length, 1, 'structural fallback should send the prompt');
    assert.equal(snap.sent[0].text, text, 'after refill the sent prompt must be verbatim again (no extra newline)');
    assert.equal(snap.sent[0].source, 'click');
    assert.equal(snap.sendClicks, 1, 'at most one structural button click');
    assert.equal(snap.stopClicks, 0);
    assert.ok(snap.enterKeydowns >= 1, 'Enter was attempted first');
    assert.ok(snap.inputEvents >= 2, 'refill after the newline should produce a second input event');
    assert.equal(snap.directWrites, 0);
    const frames = messagesFor(id);
    assert.equal(frames.filter((m) => m.type === 'result' && m.state === 'queued').length, 0, 'immediate recovery after newline needs no queued result');
    log('fallback: enter attempts=' + snap.enterKeydowns + ', clicks=' + snap.sendClicks + ', inputs=' + snap.inputEvents);
  });

  /* T11: busy inferred from disabled send button + existing draft */
  await step('T11 disabled send button + existing draft → busy/queued → enabled → prompt replaces draft and sends via click', async () => {
    await navigateMock('disabled-send-busy', 'disabled=2600&generate=500');
    const before = await mockSnapshot();
    assert.ok(before.stateValue.startsWith('旧草稿'), 'mock starts with an existing draft');
    const id = 'test-disabled-0007';
    const text = '请用一句话概括这段台词。';
    const from = ctx.serverA.markIndex();
    ctx.serverA.sendPrompt(id, text);

    const queued = await ctx.serverA.waitForMessage((m) => m.type === 'result' && m.id === id && m.state === 'queued', { timeout: 8000, fromIndex: from, label: 'queued (disabled send + draft)' });
    assert.equal(queued.ok, true);
    const during = await mockSnapshot();
    assert.equal(during.sent.length, 0);
    assert.ok(during.stateValue.startsWith('旧草稿'), 'existing draft must stay untouched while busy');
    assert.equal(during.inputEvents, 0, 'must not overwrite the composer before the send button is available');

    const sent = await ctx.serverA.waitForMessage((m) => m.type === 'result' && m.id === id && m.state === 'sent', { timeout: 12000, fromIndex: from, label: 'sent after send button enabled' });
    assert.equal(sent.ok, true);
    const snap = await mockSnapshot();
    assert.equal(snap.sent.length, 1);
    assert.equal(snap.sent[0].text, text, 'prompt must replace the old draft verbatim');
    assert.equal(snap.sent[0].source, 'click');
    assert.equal(snap.sendClicks, 1);
    assert.equal(snap.stopClicks, 0);
    const frames = messagesFor(id);
    assert.deepEqual(frames.map((m) => (m.type === 'result' ? m.state : m.type)), ['ack', 'queued', 'sent']);
    log('draft replaced and sent; frames:', frames.map((m) => (m.type === 'result' ? 'result:' + m.state : m.type)).join(' → '));
  });

  /* T11b: busy via unavailable send button (no stop label) */
  await step('T11b generating + no stop label but send disabled: waits via disabled-send busy, queued once, sends after it enables, no Enter spam', async () => {
    await navigateMock('disabled-send-generating', 'busy=5200&generate=500');
    const before = await mockSnapshot();
    assert.equal(before.generating, true, 'mock should start generating');
    const id = 'test-disabled-generating-0013';
    const text = '生成中发送按钮不可用：请解释这句台词。';
    const from = ctx.serverA.markIndex();
    ctx.serverA.sendPrompt(id, text);

    const queued = await ctx.serverA.waitForMessage((m) => m.type === 'result' && m.id === id && m.state === 'queued', { timeout: 10000, fromIndex: from, label: 'queued for disabled-send generating' });
    assert.equal(queued.ok, true);
    const during = await mockSnapshot();
    assert.equal(during.generating, true, 'should still be generating when queued arrives');
    assert.equal(during.sent.length, 0);
    assert.equal(during.sendClicks, 0, 'must not click the disabled send button');
    assert.equal(during.stopClicks, 0);
    assert.equal(during.enterKeydowns, 0, 'must wait for the unavailable send control instead of spamming Enter');
    assert.equal(during.stateValue, text, 'the prompt may sit in the composer while queued');

    const sent = await ctx.serverA.waitForMessage((m) => m.type === 'result' && m.id === id && m.state === 'sent', { timeout: 15000, fromIndex: from, label: 'sent after disabled send becomes available' });
    assert.equal(sent.ok, true);
    const snap = await mockSnapshot();
    assert.equal(snap.sent.length, 1);
    assert.equal(snap.sent[0].text, text);
    assert.equal(snap.stopClicks, 0);
    assert.ok(snap.sendClicks <= 1);
    const frames = messagesFor(id);
    assert.equal(frames.filter((m) => m.type === 'result' && m.state === 'queued').length, 1);
    assert.deepEqual(frames.map((m) => (m.type === 'result' ? m.state : m.type)), ['ack', 'queued', 'sent']);
    log('disabled-send busy wait ok; sent source=' + snap.sent[0].source + ', enterKeydowns=' + snap.enterKeydowns + ', sendClicks=' + snap.sendClicks);
  });

  /* T12: failure keeps the prompt in the composer and reports error; no spam clicks */
  await step('T12 send has no effect: result error, prompt kept verbatim in composer, button clicked once, Enter retried sparingly, queued once', async () => {
    await navigateMock('send-noop');
    const id = 'test-noop-0008';
    const text = '这条提示词不应丢失：请解释「浮世」的含义。';
    const from = ctx.serverA.markIndex();
    ctx.serverA.sendPrompt(id, text);

    const queued = await ctx.serverA.waitForMessage((m) => m.type === 'result' && m.id === id && m.state === 'queued', { timeout: 12000, fromIndex: from, label: 'queued while waiting for send confirmation' });
    assert.equal(queued.ok, true);

    const errResult = await ctx.serverA.waitForMessage((m) => m.type === 'result' && m.id === id && m.state === 'error', { timeout: 26000, fromIndex: from, label: 'final error result for no-op send' });
    assert.equal(errResult.ok, false);
    assert.equal(errResult.state, 'error');
    assert.match(errResult.detail, /保留/, 'detail should say the prompt is kept');
    assert.match(errResult.detail, /手动/, 'detail should tell the user to send manually');
    assert.ok(errResult.detail.length <= 240);

    const snap = await mockSnapshot();
    assert.equal(snap.sent.length, 0, 'nothing was sent');
    assert.equal(snap.stateValue, text, 'the full prompt must still be in the composer after the error');
    assert.equal(snap.rawValue, text, 'the raw DOM value should still hold the prompt');
    assert.equal(snap.stopClicks, 0);
    assert.equal(snap.sendClicks, 1, 'explicit send button must only be clicked once');
    assert.ok(snap.enterKeydowns >= 1, 'Enter fallback must have been attempted');
    assert.ok(snap.enterKeydowns <= 4, 'Enter retries must be bounded (no spam), got ' + snap.enterKeydowns);
    assert.equal(snap.generating, false);

    const frames = messagesFor(id);
    assert.equal(frames.filter((m) => m.type === 'ack').length, 1);
    assert.equal(frames.filter((m) => m.type === 'result' && m.state === 'queued').length, 1, 'queued exactly once');
    assert.equal(frames.filter((m) => m.type === 'result' && m.state === 'error').length, 1);
    assert.deepEqual(frames.map((m) => (m.type === 'result' ? m.state : m.type)), ['ack', 'queued', 'error']);

    const state = await waitForPublic((s) => s.activeTask === null && s.lastError && s.lastError.source === 'task');
    assert.equal(state.lastError.message, errResult.detail);
    assert.equal(await getBadgeText(), 'ON', 'a task error must not break the connected badge');
    log('error detail:', errResult.detail);
    log('sendClicks=' + snap.sendClicks + ', enterKeydowns=' + snap.enterKeydowns + ', prompt kept in composer');
  });

  /* T13: login wall → clear error, no fill/click */
  await step('T13 login wall: error asks the user to log in manually; no input/click occurs', async () => {
    await navigateMock('login');
    const id = 'test-login-0009';
    const from = ctx.serverA.markIndex();
    ctx.serverA.sendPrompt(id, '不应发送给登录页的提示词');
    const res = await ctx.serverA.waitForMessage((m) => m.type === 'result' && m.id === id, { timeout: 10000, fromIndex: from, label: 'login wall error result' });
    assert.equal(res.ok, false);
    assert.equal(res.state, 'error');
    assert.match(res.detail, /登录/);
    assert.match(res.detail, /手动/);
    assert.match(res.detail, /Cookie|密码/);
    const snap = await mockSnapshot();
    assert.equal(snap.sent.length, 0);
    assert.equal(snap.inputEvents, 0);
    assert.equal(snap.sendClicks, 0);
    assert.equal(snap.stopClicks, 0);
    log('login gate detail:', res.detail);
  });

  /* T14: captcha wall → clear error, no fill/click */
  await step('T14 captcha wall: error asks the user to complete verification manually; no input/click occurs', async () => {
    await navigateMock('captcha');
    const id = 'test-captcha-0010';
    const from = ctx.serverA.markIndex();
    ctx.serverA.sendPrompt(id, '不应发送给验证码页面的提示词');
    const res = await ctx.serverA.waitForMessage((m) => m.type === 'result' && m.id === id, { timeout: 10000, fromIndex: from, label: 'captcha wall error result' });
    assert.equal(res.ok, false);
    assert.equal(res.state, 'error');
    assert.match(res.detail, /验证/);
    assert.match(res.detail, /手动/);
    const snap = await mockSnapshot();
    assert.equal(snap.sent.length, 0);
    assert.equal(snap.inputEvents, 0);
    assert.equal(snap.sendClicks, 0);
    assert.equal(snap.stopClicks, 0);
    log('captcha gate detail:', res.detail);
  });

  /* T15: popup shows the recent error + clear button; error screenshot */
  await step('T15 popup: shows recent task error while connection stays 已连接; 清除 dismisses it; screenshot', async () => {
    await openPopupPage();
    let ui = null;
    await waitFor(async () => {
      ui = await popupUi();
      return ui.errorVisible && ui.status === '已连接';
    }, { timeout: 7000, interval: 150, label: 'popup error card' });
    assert.match(ui.errorText, /验证/);
    assert.match(ui.errorTime, /发送/);
    assert.equal(ui.status, '已连接');
    assert.equal(ui.pillClass.includes('pill-connected'), true);
    assert.equal(ui.setupHintVisible, false);
    await ctx.browser.screenshot(ctx.popup.sessionId, join(artifactsDir, 'popup-error.png'), { width: 388, height: 760 });

    await ctx.browser.evaluate(ctx.popup.sessionId, "document.getElementById('clearError').click(); true");
    await waitFor(async () => {
      const s = await getPublicState();
      return s && s.lastError === null;
    }, { timeout: 4000, label: 'lastError cleared in SW state' });
    await waitFor(async () => {
      const u = await popupUi();
      return !u.errorVisible;
    }, { timeout: 4000, interval: 150, label: 'popup error card hidden' });
    assert.equal(await getBadgeText(), 'ON');
  });

  /* T16: multiple DeepSeek tabs — active / last-used preference */
  await step('T16 multi-tab: active DeepSeek tab wins; after switching to a non-DeepSeek tab the last used DeepSeek tab wins; active A wins again when re-activated', async () => {
    // Existing tab becomes A (scenario tab-b); create tab B (scenario normal).
    await navigateMock('tab-b', 'tab=A');
    const mockA = { session: ctx.mock.session, sessionId: ctx.mock.sessionId, targetId: ctx.mock.targetId, scenario: 'tab-b' };
    const urlB = 'https://chat.deepseek.com/?scenario=normal&tab=B';
    const created = await ctx.sw.evaluate(`chrome.tabs.create({ url: ${JSON.stringify(urlB)}, active: true }).then((t) => ({ id: t.id, windowId: t.windowId }))`);
    const foundB = await ctx.browser.waitForMock('normal', { timeout: 15000 });
    const mockB = { session: foundB.session, sessionId: foundB.sessionId, targetId: foundB.targetId, scenario: 'normal' };
    await sleep(400);

    let tabs = await deepSeekTabs();
    const tabA = tabs.find((t) => t.url.includes('tab=A'));
    const tabB = tabs.find((t) => t.url.includes('tab=B') || t.id === created.id);
    assert.ok(tabA, 'tab A should be listed');
    assert.ok(tabB, 'tab B should be listed');
    assert.equal(tabB.active, true, 'newly created tab B should be active');

    // 1) B is active DeepSeek tab → B receives.
    await ctx.sw.evaluate(`chrome.tabs.update(${tabB.id}, { active: true }).then(() => true)`);
    await sleep(300);
    let res = await promptAndWait('test-multi-B1', '多标签测试 B1：请解释这句台词。', 'sent', { timeout: 15000 });
    assert.equal(res.ok, true);
    let snapA = await ctx.browser.mockSnapshot(mockA.sessionId);
    let snapB = await ctx.browser.mockSnapshot(mockB.sessionId);
    assert.equal(snapB.sent.length, 1, 'active tab B should receive the prompt');
    assert.equal(snapA.sent.length, 0, 'inactive tab A must not receive it');
    assert.equal(snapB.sent[0].text, '多标签测试 B1：请解释这句台词。');

    // 2) Activate a non-DeepSeek tab → last used DeepSeek tab B receives.
    tabs = await swTabs();
    const other = tabs.find((t) => !t.url.startsWith('https://chat.deepseek.com/') && t.id !== tabA.id);
    let createdOther = null;
    let otherId = other ? other.id : null;
    if (otherId == null) {
      createdOther = await ctx.sw.evaluate("chrome.tabs.create({ url: 'about:blank', active: true }).then((t) => t.id)");
      otherId = createdOther;
    }
    await ctx.sw.evaluate(`chrome.tabs.update(${otherId}, { active: true }).then(() => true)`);
    await sleep(350);
    res = await promptAndWait('test-multi-B2', '多标签测试 B2：上一句里的「橋」指什么？', 'sent', { timeout: 15000 });
    assert.equal(res.ok, true);
    snapA = await ctx.browser.mockSnapshot(mockA.sessionId);
    snapB = await ctx.browser.mockSnapshot(mockB.sessionId);
    assert.equal(snapB.sent.length, 2, 'last used DeepSeek tab B should receive the prompt when the active tab is not DeepSeek');
    assert.equal(snapA.sent.length, 0, 'tab A must still be untouched');
    assert.equal(snapB.sent[1].text, '多标签测试 B2：上一句里的「橋」指什么？');

    // 3) Activate DeepSeek tab A → active A wins over last used B.
    await ctx.sw.evaluate(`chrome.tabs.update(${tabA.id}, { active: true }).then(() => true)`);
    await sleep(350);
    res = await promptAndWait('test-multi-A1', '多标签测试 A1：请解释这句台词。', 'sent', { timeout: 15000 });
    assert.equal(res.ok, true);
    snapA = await ctx.browser.mockSnapshot(mockA.sessionId);
    snapB = await ctx.browser.mockSnapshot(mockB.sessionId);
    assert.equal(snapA.sent.length, 1, 're-activated DeepSeek tab A should receive the prompt');
    assert.equal(snapB.sent.length, 2, 'tab B must not receive it while A is active');
    assert.equal(snapA.sent[0].source, 'enter');
    assert.equal(snapA.sent[0].text, '多标签测试 A1：请解释这句台词。');

    // Cleanup: close tab B and the helper blank tab; A stays for the remaining tests.
    await ctx.sw.evaluate(`chrome.tabs.remove(${tabB.id}).then(() => true)`).catch(() => {});
    if (createdOther != null) await ctx.sw.evaluate(`chrome.tabs.remove(${createdOther}).then(() => true)`).catch(() => {});
    await sleep(350);
    ctx.mock = { ...mockA };
    ctx.mocks = { A: { mock: mockA, tabId: tabA.id }, B: { mock: mockB, tabId: tabB.id } };
    log('multi-tab preference verified: active B → lastUsed B → active A');
  });

  /* T17: 20s ping → pong keepalive */
  await step('T17 20 s ping → pong keepalive: ping frames observed, connection stays connected & badge ON', async () => {
    if (ctx.serverA.pingCount < 1) {
      await waitFor(() => ctx.serverA.pingCount >= 1, { timeout: 26000, interval: 200, label: 'first ping frame (20 s interval)' });
    }
    assert.ok(ctx.serverA.pingCount >= 1, 'the extension must send ping frames');
    const pings = ctx.serverA.allMessages().filter((x) => x.message.type === 'ping');
    assert.ok(pings.length >= 1);
    assert.deepEqual(pings[0].message, { type: 'ping' });
    const uptime = Date.now() - ctx.serverA.latest.connectedAt;
    assert.ok(uptime >= 19500, 'ping should not arrive before the 20 s interval (uptime=' + uptime + 'ms)');
    await sleep(500);
    const state = await getPublicState();
    assert.equal(state.connection.status, 'connected', 'connection must remain connected after pong');
    assert.equal(await getBadgeText(), 'ON');
    log('ping frames so far:', ctx.serverA.pingCount, '| connection uptime:', Math.round(uptime / 1000) + 's');
  });

  /* T18: abrupt disconnection → automatic reconnect without user action */
  await step('T18 auto-reconnect: abrupt socket drop → badge leaves ON → new hello/ready → badge ON again', async () => {
    const hellosBefore = ctx.serverA.helloCount;
    const connsBefore = ctx.serverA.connections.length;
    const badgesSeen = new Set();
    let polling = true;
    const badgeWatcher = (async () => {
      while (polling) {
        try { badgesSeen.add(await getBadgeText()); } catch (_err) { /* ignore */ }
        await sleep(35);
      }
    })();
    ctx.serverA.closeClients();
    await waitFor(() => ctx.serverA.helloCount >= hellosBefore + 1, { timeout: 12000, interval: 100, label: 'new hello after abrupt disconnect' });
    await waitForBadge('ON', { timeout: 6000 });
    await waitForPublic((s) => s.connection.status === 'connected', { timeout: 6000 });
    polling = false;
    await badgeWatcher;
    assert.ok(ctx.serverA.connections.length > connsBefore, 'a fresh connection should exist');
    const client = ctx.serverA.latest;
    assert.equal(client.hello.type, 'hello');
    assert.equal(client.hello.version, '0.4.6');
    assert.equal(client.messages[0].type, 'hello');
    assert.ok(badgesSeen.has('!') || badgesSeen.has('…'), 'badge should briefly show a non-ON reconnect state; saw: ' + Array.from(badgesSeen).join(','));
    log('badge values seen during reconnect:', Array.from(badgesSeen).join(' '));
  });

  /* T19: content script missing (extension reloaded while DeepSeek tab stays open) → inject + retry */
  await step('T19 content script missing: reload extension with DeepSeek tab open → SW reconnects → prompt injected via chrome.scripting → sent', async () => {
    const mockA = ctx.mock;
    const before = await ctx.browser.mockSnapshot(mockA.sessionId);
    const hellosBefore = ctx.serverA.helloCount;
    try { await ctx.sw.evaluate('setTimeout(() => chrome.runtime.reload(), 20); true'); } catch (_err) { /* SW dies */ }
    try { ctx.sw.close(); } catch (_err) { /* ignore */ }
    await sleep(700);
    await waitFor(() => ctx.serverA.helloCount >= hellosBefore + 1, { timeout: 20000, interval: 150, label: 'reconnected hello after extension reload' });
    ctx.sw = await connectServiceWorker(ctx.edge.port, { timeout: 20000 });
    assert.equal(ctx.sw.extensionId, ctx.extensionId, 'extension id should be stable for an unpacked extension path');
    await waitForPublic((s) => s.connection.status === 'connected', { timeout: 10000 });

    const id = 'test-inject-0011';
    const text = '重载后补注入内容脚本：请解释这句台词。';
    const res = await promptAndWait(id, text, 'sent', { timeout: 25000 });
    assert.equal(res.ok, true);
    const snap = await ctx.browser.mockSnapshot(mockA.sessionId);
    assert.equal(snap.sent.length, before.sent.length + 1, 'prompt must arrive through the freshly injected content script');
    assert.equal(snap.sent[snap.sent.length - 1].text, text);
    assert.equal(snap.sent[snap.sent.length - 1].source, 'enter');
    assert.equal(snap.stopClicks, 0);
    assert.equal(await getBadgeText(), 'ON');
    log('injection path succeeded after reload; tab URL:', (await deepSeekTabs()).map((t) => t.url).join(', '));
  });

  /* T20: no composer at all → timeout error after PAGE_READY_TIMEOUT_MS (30 s) */
  if (!FAST) {
    await step('T20 no composer on page: waits up to 30 s then returns clear error, no crash, connection intact', async () => {
      const old = ctx.mock;
      await ctx.browser.navigate(old.sessionId, 'https://chat.deepseek.com/?scenario=no-input');
      const found = await ctx.browser.waitForMock('no-input', { timeout: 15000 });
      ctx.mock = { session: found.session, sessionId: found.sessionId, targetId: found.targetId, scenario: 'no-input' };
      const id = 'test-noinput-0012';
      const started = Date.now();
      const from = ctx.serverA.markIndex();
      ctx.serverA.sendPrompt(id, '在找不到输入框的页面上不应丢失提示词。');
      const res = await ctx.serverA.waitForMessage((m) => m.type === 'result' && m.id === id, { timeout: 45000, fromIndex: from, label: 'no-input error result' });
      const elapsed = Date.now() - started;
      assert.equal(res.ok, false);
      assert.equal(res.state, 'error');
      assert.match(res.detail, /未找到|输入框/);
      assert.ok(res.detail.length <= 240);
      assert.ok(elapsed >= 29000, 'should wait for the page-ready timeout before giving up (elapsed=' + elapsed + 'ms)');
      const snap = await mockSnapshot();
      assert.equal(snap.sent.length, 0);
      assert.equal(snap.sendClicks, 0);
      assert.equal(snap.stopClicks, 0);
      assert.equal(await getBadgeText(), 'ON');
      assert.equal((await getPublicState()).connection.status, 'connected');
      log('no-input error after', Math.round(elapsed / 1000) + 's:', res.detail);
    });
  } else {
    console.log('\n↷ SKIP T20 no composer timeout test (--fast)');
  }

  /* T21: version mismatch hints in popup/options (extension older ↔ helper older) */
  await step('T21 version mismatch: older extension shows reload hint + button; older helper tells user to upgrade; matching hides hint', async () => {
    const before = await getPublicState();
    assert.equal(before.connection.serverVersion, '0.4.6');

    async function reconnectWithHelperVersion(version) {
      ctx.serverA.readyVersion = version;
      const hellos = ctx.serverA.helloCount;
      ctx.serverA.closeClients();
      await waitFor(() => ctx.serverA.helloCount >= hellos + 1, { timeout: 15000, interval: 120, label: 'reconnect for ready version ' + version });
      await waitForPublic((s) => s.connection.status === 'connected' && s.connection.serverVersion === version, { timeout: 9000, label: 'connected with helper ' + version });
    }

    // 1) helper newer than extension → extension must be reloaded
    await reconnectWithHelperVersion('99.0.0');
    ctx.popup = await openPopupPage();
    await waitFor(() => ctx.serverA.helloCount > 0, { timeout: 3000 }).catch(() => {});
    let popup = await waitFor(async () => {
      const ui = await popupUi();
      return ui.versionHintVisible && /旧/.test(ui.versionHintText) ? ui : null;
    }, { timeout: 9000, interval: 120, label: 'popup extension-older hint' });
    assert.match(popup.versionHintText, /当前扩展 \d+\.\d+\.\d+ 比托盘助手 99\.0\.0 旧/);
    assert.match(popup.versionHintText, /重新加载扩展/);
    assert.equal(popup.reloadHidden, false, 'reload button should be offered when the extension is older');
    await ensureOptionsPage();
    let options = await waitFor(async () => {
      const ui = await optionsUi();
      return ui.versionHintVisible && /旧/.test(ui.versionHintText) ? ui : null;
    }, { timeout: 6000, interval: 120, label: 'options extension-older hint' });
    assert.equal(options.reloadHidden, false);
    await ctx.browser.screenshot(ctx.popup.sessionId, join(artifactsDir, 'popup-version-mismatch.png'), { width: 388, height: 720 });
    await ctx.browser.screenshot(ctx.options.sessionId, join(artifactsDir, 'options-version-mismatch.png'), { width: 1200, height: 900 });
    log('older extension hint:', popup.versionHintText);

    // 2) helper older than extension → user must upgrade the helper; no misleading reload button
    await reconnectWithHelperVersion('0.0.1');
    popup = await waitFor(async () => {
      const ui = await popupUi();
      return ui.versionHintVisible && /新/.test(ui.versionHintText) ? ui : null;
    }, { timeout: 9000, interval: 120, label: 'popup extension-newer hint' });
    assert.match(popup.versionHintText, /当前扩展 \d+\.\d+\.\d+ 比托盘助手 0\.0\.1 新/);
    assert.match(popup.versionHintText, /托盘助手/);
    assert.equal(popup.reloadHidden, true, 'reloading an already-newer extension would not help');
    options = await waitFor(async () => {
      const ui = await optionsUi();
      return ui.versionHintVisible && /新/.test(ui.versionHintText) ? ui : null;
    }, { timeout: 6000, interval: 120, label: 'options extension-newer hint' });
    assert.equal(options.reloadHidden, true);
    log('older helper hint:', popup.versionHintText);

    // 3) back to matching versions → hint disappears again
    await reconnectWithHelperVersion('0.4.6');
    await waitFor(async () => {
      const ui = await popupUi();
      return ui.versionHintVisible === false ? ui : null;
    }, { timeout: 9000, interval: 120, label: 'popup hint hidden after matching versions' });
    await waitFor(async () => {
      const ui = await optionsUi();
      return ui.versionHintVisible === false ? ui : null;
    }, { timeout: 6000, interval: 120, label: 'options hint hidden after matching versions' });
  });

  /* T22: tray quit → tray restart → automatic reconnect without clicking 重新连接 */
  await step('T22 tray restart auto-reconnect: after backoff saturates and tray returns, popup auto-reconnects within 6 s without clicking 重新连接', async () => {
    ctx.popup = await openPopupPage();
    await waitForPublic((s) => s.connection.status === 'connected', { timeout: 9000, label: 'connected before tray quit' });
    const hellosBefore = ctx.serverA.helloCount;
    await ctx.serverA.close();
    log('tray quit: mock assistant stopped on port', ctx.serverA.port);
    await waitFor(async () => {
      const s = await getPublicState();
      return s && s.connection.status === 'error' && s.connection.attempt >= 6 ? s : null;
    }, { timeout: 22000, interval: 150, label: 'reconnect backoff attempts while tray is down' });
    const down = await getPublicState();
    assert.equal(down.connection.status, 'error');
    const uiDown = await waitFor(async () => {
      const ui = await popupUi();
      return ui.status === '未连接，自动重试中' ? ui : null;
    }, { timeout: 3000, interval: 100, label: 'popup shows retry state while tray is down' });
    assert.match(uiDown.detail, /正在自动重连/);

    const tRestart = Date.now();
    await ctx.serverA.start();
    await waitFor(() => ctx.serverA.helloCount >= hellosBefore + 1, {
      timeout: 6000, interval: 80, label: 'auto hello after tray restart (no reconnect click)'
    });
    const elapsed = Date.now() - tRestart;
    await waitForPublic((s) => s.connection.status === 'connected' && s.connection.serverVersion === '0.4.6', {
      timeout: 5000, label: 'connected after tray restart'
    });
    const uiUp = await waitFor(async () => {
      const ui = await popupUi();
      return ui.status === '已连接' ? ui : null;
    }, { timeout: 5000, interval: 100, label: 'popup connected after tray restart without click' });
    assert.equal(uiUp.errorVisible, false, 'connection error card should clear after automatic reconnect');
    assert.ok(elapsed <= 6000, 'automatic reconnect after tray restart should finish within 6 s; took ' + elapsed + ' ms');
    log('auto reconnect after tray restart:', elapsed + ' ms; popup status:', uiUp.status);
  });
}

main().catch(async (err) => {
  console.error('\nFATAL:', err && err.stack || err);
  try { await cleanup(); } catch (_err) { /* ignore */ }
  process.exitCode = 2;
});
