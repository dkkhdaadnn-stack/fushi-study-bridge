// Joint end-to-end test: the published C# bridge <-> the unpacked browser extension.
//
//   node tests/joint/e2e.mjs
//
// Safety:
// - uses an isolated bridge data directory and a synthetic subtitle fixture;
// - uses the fake fushi_cli only to provide a deterministic "current cue";
// - uses headless Edge with a temp profile; CDP fulfils chat.deepseek.com with
//   a local mock page, so nothing is sent to the real DeepSeek service;
// - never reads or writes Fushi's real database / settings / subtitle files.
import assert from 'node:assert/strict';
import { spawn, spawnSync } from 'node:child_process';
import { readFileSync, writeFileSync, mkdirSync, rmSync, existsSync } from 'node:fs';
import { join, resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import { randomBytes } from 'node:crypto';
import { createServer } from 'node:net';
import { execFileSync } from 'node:child_process';

import {
  CdpConnection,
  BrowserCdp,
  findEdge,
  launchEdge,
  connectServiceWorker
} from '../../extension/tests/browser/cdp.mjs';
import { waitFor, sleep } from '../../extension/tests/browser/mock-ws-server.mjs';

const here = dirname(fileURLToPath(import.meta.url));
const projectRoot = resolve(here, '../..');
const extensionRoot = join(projectRoot, 'extension');
const artifactsDir = join(here, 'artifacts');
const tmpBase = join(here, '.tmp', 'run-' + randomBytes(4).toString('hex'));
const edgeProfile = join(tmpBase, 'edge-profile');
const bridgeDataDir = join(tmpBase, 'bridge-data');
const bundleBase = join(tmpBase, 'dotnet-bundle');
const settingsPath = join(bridgeDataDir, 'settings.json');
const bridgeLogPath = join(bridgeDataDir, 'logs', 'bridge.log');
const bridgeExe = join(projectRoot, 'bridge', 'publish', 'FushiStudyBridge.exe');
const fakeCliExe = join(projectRoot, 'bridge', 'tests', 'FakeFushiCli', 'bin', 'Release', 'net6.0', 'FakeFushiCli.exe');
const fixture = join(tmpBase, 'fixture.srt');
const postHotkeyScript = join(here, 'post-hotkey.ps1');

const checks = [];
function check(name, fn) {
  try {
    fn();
    checks.push({ name, ok: true });
    console.log('  PASS ', name);
  } catch (err) {
    checks.push({ name, ok: false, error: String((err && err.stack) || err) });
    console.log('  FAIL ', name, '\n', (err && err.stack) || err);
    throw err;
  }
}

async function freePort() {
  return await new Promise((resolvePort, reject) => {
    const s = createServer();
    s.on('error', reject);
    s.listen(0, '127.0.0.1', () => {
      const p = s.address().port;
      s.close(() => resolvePort(p));
    });
  });
}

function readBridgeLog() {
  try { return readFileSync(bridgeLogPath, 'utf8'); } catch (_e) { return ''; }
}

async function waitForLogText(text, timeout = 15000) {
  await waitFor(() => readBridgeLog().includes(text), { timeout, interval: 120, label: 'bridge log: ' + text });
}

function postHotkey(id, processId) {
  const r = spawnSync('powershell.exe', [
    '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', postHotkeyScript, String(id), String(processId)
  ], { encoding: 'utf8', timeout: 15000, windowsHide: true });
  if (r.status !== 0) {
    throw new Error('post-hotkey failed: ' + (r.stderr || r.stdout || ('exit ' + r.status)));
  }
  return (r.stdout || '').trim();
}

function killTree(pid) {
  try { execFileSync('taskkill', ['/PID', String(pid), '/T', '/F'], { stdio: 'ignore', windowsHide: true }); } catch (_e) { /* gone */ }
}

let edge = null;
let browserConn = null;
let sw = null;
let bridge = null;
let startedAt = new Date();
let bridgeStderr = '';
let browser = null;
let outcome = 'failed';
let primarySnapshot = null;
let currentSnapshot = null;

try {
  mkdirSync(artifactsDir, { recursive: true });
  mkdirSync(bridgeDataDir, { recursive: true });
  mkdirSync(bundleBase, { recursive: true });
  assert.ok(existsSync(bridgeExe), 'published bridge exe exists');
  assert.ok(existsSync(fakeCliExe), 'fake CLI exists (run bridge tests/build first)');
  const edgePath = findEdge();
  assert.ok(edgePath, 'Edge is installed');

  // Synthetic fixture with the same current sentence as FakeFushiCli's success scenario.
  writeFileSync(fixture, [
    '1',
    '00:00:39,000 --> 00:00:41,000',
    '前の文です。',
    '',
    '2',
    '00:00:41,000 --> 00:00:43,000',
    'これは テストの字幕です',
    '',
    '3',
    '00:00:43,000 --> 00:00:45,000',
    '次の文です。',
    ''
  ].join('\n'), 'utf8');

  const port = await freePort();
  const token = randomBytes(16).toString('hex');
  const bridgeUrl = `ws://127.0.0.1:${port}/ws?token=${token}`;
  writeFileSync(settingsPath, JSON.stringify({
    port,
    token,
    fushiCliPath: fakeCliExe,
    hotkey: 'Ctrl+Alt+Shift+F11',
    hotkeyCurrent: 'Ctrl+Alt+Shift+F12',
    includeContext: true,
    contextBefore: 1,
    contextAfter: 1
  }, null, 2), 'utf8');

  console.log('Start published bridge (isolated data dir, fake CLI fixture)');
  bridge = spawn(bridgeExe, [`--data-dir=${bridgeDataDir}`], {
    windowsHide: true,
    stdio: ['ignore', 'ignore', 'pipe'],
    env: {
      ...process.env,
      FAKE_FUSHI_SCENARIO: 'success',
      FAKE_FUSHI_SUBTITLE: fixture,
      DOTNET_BUNDLE_EXTRACT_BASE_DIR: bundleBase
    }
  });
  bridge.stderr.on('data', (d) => { bridgeStderr += d.toString(); });
  await waitForLogText('WebSocket 服务已监听');
  check('published bridge starts and listens on loopback with ephemeral port', () => {
    assert.equal(bridge.exitCode, null);
    assert.match(readBridgeLog(), new RegExp(`127\\.0\\.0\\.1:${port}`));
  });

  console.log('Launch isolated headless Edge with the unpacked extension');
  const html = readFileSync(join(extensionRoot, 'tests/browser/mock-chat.page.html'), 'utf8');
  const js = readFileSync(join(extensionRoot, 'tests/browser/mock-chat.page.js'), 'utf8');
  const mockHtml = html.replace('/* MOCK_SCRIPT_PLACEHOLDER */', () => js);

  edge = await launchEdge({ edgePath, extensionDir: extensionRoot, userDataDir: edgeProfile });
  browserConn = await new CdpConnection(edge.version.webSocketDebuggerUrl, 'browser').open();
  browser = new BrowserCdp(browserConn, { mockHtml });
  await browser.init();
  sw = await connectServiceWorker(edge.port, { timeout: 20000 });

  check('extension service worker loaded and reports its id', () => {
    assert.ok(sw.extensionId && sw.extensionId.length > 10);
  });
  // Runtime.evaluate can hit the fresh worker before Chrome injects its
  // extension bindings. Wait for `chrome` to exist instead of racing it.
  await waitFor(async () => {
    try { return (await sw.evaluate('typeof chrome')) === 'object'; } catch (_e) { return false; }
  }, { timeout: 15000, interval: 120, label: 'service worker chrome bindings ready' });

  console.log('Configure extension pairing URL + notification switch via chrome.storage.local');
  await sw.evaluate(`chrome.storage.local.set({bridgeUrl:${JSON.stringify(bridgeUrl)},fsbSettings:{focusDeepSeek:true,showBalloonNotifications:false}}).then(() => true)`);
  const connected = await waitFor(async () => {
    const st = await sw.evaluate("chrome.storage.session.get('fsbPublicState').then(x => x.fsbPublicState || null)");
    return st && st.connection && st.connection.status === 'connected' && st.connection.server === 'FushiStudyBridge' ? st : null;
  }, { timeout: 20000, interval: 150, label: 'extension connected to real bridge' });

  check('real bridge handshake: extension reaches connected state with server= FushiStudyBridge', () => {
    assert.equal(connected.connection.serverVersion, '0.2.0');
    assert.ok(String(connected.connection.urlMasked).includes('…'));
  });
  await waitForLogText('扩展已连接');
  check('bridge sees extension hello (real WebSocket, not mock)', () => {
    assert.match(readBridgeLog(), /扩展已连接/);
  });
  await waitForLogText('扩展更新通知偏好：右下角弹窗通知已关闭');
  check('real extension syncs notification switch off to real bridge (persisted in settings.json)', () => {
    assert.match(readBridgeLog(), /扩展更新通知偏好：右下角弹窗通知已关闭（saved=True）/);
    const saved = JSON.parse(readFileSync(settingsPath, 'utf8'));
    assert.equal(saved.showBalloonNotifications, false);
  });
  const badge = await sw.evaluate('chrome.action.getBadgeText({})');
  check('extension badge is ON', () => assert.equal(badge, 'ON'));

  console.log('Trigger bridge hotkey #1 through its own hidden window (context mode)');
  const posted1 = postHotkey(1, bridge.pid);
  check('WM_HOTKEY id=1 was posted to FushiStudyBridge.HotkeyWindow', () => assert.match(posted1, /posted WM_HOTKEY id=1/));

  await waitFor(async () => (await browser.mockPages()).length > 0, { timeout: 20000, interval: 150, label: 'mock DeepSeek page opened by extension' });
  const page = (await browser.mockPages())[0];
  await waitFor(async () => {
    const snap = await browser.evaluate(page.sessionId, 'window.__mock.snapshot()');
    return snap.sent.length >= 1 ? snap : null;
  }, { timeout: 25000, interval: 200, label: 'first prompt sent to mock DeepSeek page' });
  primarySnapshot = await browser.evaluate(page.sessionId, 'window.__mock.snapshot()');

  check('bridge → extension → mock DeepSeek: exactly one prompt sent', () => {
    assert.equal(primarySnapshot.sent.length, 1);
  });
  const sent1 = primarySnapshot.sent[0].text;
  check('sent prompt contains default teacher template and real-with-context content', () => {
    assert.match(sent1, /你是一位细致、耐心的日语精读老师/);
    assert.match(sent1, /【前文】[\s\S]*前の文です。/);
    assert.match(sent1, /【当前句】[\s\S]*これは テストの字幕です/);
    assert.match(sent1, /【后文】[\s\S]*次の文です。/);
    assert.ok(sent1.includes('テスト作品 S01E02「約束」'));
    assert.ok(!sent1.includes('{{'));
    assert.ok(!sent1.includes('\u200e'));
    assert.ok(!sent1.includes('附加检查'));
    assert.ok(sent1.length > 100);
  });
  check('mock composer was cleared after send and input was not polluted by direct writes', () => {
    assert.equal(primarySnapshot.stateValue, '');
    assert.equal(primarySnapshot.directWrites, 0);
    assert.ok(primarySnapshot.inputEvents >= 1);
    assert.equal(primarySnapshot.stopClicks, 0);
  });

  const stateAfter1 = await waitFor(async () => {
    const st = await sw.evaluate("chrome.storage.session.get('fsbPublicState').then(x => x.fsbPublicState || null)");
    return st && st.recentResults && st.recentResults.some((r) => r.state === 'sent' && r.ok) && st.pendingCount === 0 ? st : null;
  }, { timeout: 15000, interval: 150, label: 'extension recentResults has sent' });
  check('extension reports result state=sent and empty queue', () => {
    assert.ok(stateAfter1.recentResults.some((r) => r.state === 'sent' && r.ok === true));
    assert.equal(stateAfter1.pendingCount, 0);
  });
  await waitForLogText('右下角弹窗通知已关闭，跳过气泡通知');
  check('real bridge suppresses bottom-right result balloon while the switch is off', () => {
    assert.match(readBridgeLog(), /右下角弹窗通知已关闭，跳过气泡通知/);
  });

  // The bridge needs a moment to consume the result; then wait for the mock
  // page's short generation animation before exercising the second hotkey.
  await sleep(1300);
  console.log('Trigger bridge hotkey #2 (current-sentence-only mode)');
  const posted2 = postHotkey(2, bridge.pid);
  check('WM_HOTKEY id=2 was posted', () => assert.match(posted2, /posted WM_HOTKEY id=2/));
  await waitFor(async () => {
    const snap = await browser.evaluate(page.sessionId, 'window.__mock.snapshot()');
    return snap.sent.length >= 2 ? snap : null;
  }, { timeout: 25000, interval: 200, label: 'second prompt sent to mock DeepSeek page' });
  currentSnapshot = await browser.evaluate(page.sessionId, 'window.__mock.snapshot()');
  const sent2 = currentSnapshot.sent[1].text;
  check('current-only prompt omits context but keeps current sentence', () => {
    assert.equal(currentSnapshot.sent.length, 2);
    assert.ok(!sent2.includes('【前文】'));
    assert.ok(!sent2.includes('【后文】'));
    assert.match(sent2, /【当前句】[\s\S]*これは テストの字幕です/);
    assert.match(sent2, /你是一位细致、耐心的日语精读老师/);
    assert.ok(!sent2.includes('附加检查'));
  });
  check('bridge log has no prompt text or token', () => {
    const log = readBridgeLog();
    assert.ok(!log.includes('これは テストの字幕です'));
    assert.ok(!log.includes('前の文です。'));
    assert.ok(!log.includes(token));
  });

  // Optional artifact: screenshot proving the mock page received the prompt.
  try {
    await browser.screenshot(page.sessionId, join(artifactsDir, 'joint-mock-deepseek-after-send.png'), { width: 1280, height: 900 });
  } catch (err) {
    console.log('  (screenshot skipped:', String(err && err.message || err), ')');
  }

  // Capture non-sensitive evidence only (no prompt text).
  const summary = {
    ranAt: new Date().toISOString(),
    elapsedMs: Date.now() - startedAt.getTime(),
    bridge: 'published bridge/publish/FushiStudyBridge.exe (real process)',
    extension: 'extension/ loaded in isolated headless Edge',
    fushiCliFixture: 'fake CLI success scenario (synthetic cue/subtitle) + real bridge pipeline',
    deepSeekTarget: 'CDP mock page (not real DeepSeek)',
    checks,
    prompt1: { chars: sent1.length, hasContext: true, hasTemplate: true, sentCount: 1 },
    prompt2: { chars: sent2.length, hasContext: false, hasTemplate: true, sentCount: 2 }
  };
  writeFileSync(join(artifactsDir, 'summary.json'), JSON.stringify(summary, null, 2), 'utf8');
  writeFileSync(join(artifactsDir, 'bridge.log'), readBridgeLog(), 'utf8');
  outcome = 'passed';
  console.log('\nJOINT E2E PASSED:', checks.length, 'checks');
} catch (err) {
  console.error('\nJOINT E2E FAILED:', err && err.stack ? err.stack : err);
  try { console.error('bridge stderr:', bridgeStderr.slice(-2000)); } catch (_e) {}
  try { console.error('bridge log tail:', readBridgeLog().slice(-2000)); } catch (_e) {}
  try { writeFileSync(join(artifactsDir, 'failure-summary.json'), JSON.stringify({ ranAt: new Date().toISOString(), checks, error: String(err && err.stack || err) }, null, 2), 'utf8'); } catch (_e) {}
  process.exitCode = 1;
} finally {
  try { if (sw) sw.close(); } catch (_e) {}
  try { if (browserConn) browserConn.close(); } catch (_e) {}
  try { if (edge) await edge.close(); } catch (_e) {}
  try {
    if (bridge && bridge.exitCode === null) {
      try { bridge.kill(); } catch (_e) {}
      await sleep(300);
      try { killTree(bridge.pid); } catch (_e) {}
    }
  } catch (_e) {}
  await sleep(500);
  try { rmSync(tmpBase, { recursive: true, force: true, maxRetries: 5, retryDelay: 250 }); } catch (_e) {}
  // Don't leave temp Edge profile from a failed cleanup around.
  try { rmSync(edgeProfile, { recursive: true, force: true, maxRetries: 3, retryDelay: 200 }); } catch (_e) {}
}

if (outcome !== 'passed') process.exitCode = 1;
