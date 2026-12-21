'use strict';

/*
 * Static contract / security / packaging checks for the unpacked extension.
 * These run in Node (no browser needed) and guard the things a reviewer or the
 * browser would otherwise have to verify by hand: MV3 manifest shape, minimal
 * permissions, CSP, content-script file sync, popup/options CSP-friendliness,
 * asset presence, and a basic "no cookie / clipboard / eval" source scan.
 */

const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const C = require('../src/shared/constants.js');

const ROOT = path.resolve(__dirname, '..');
const manifest = JSON.parse(fs.readFileSync(path.join(ROOT, 'manifest.json'), 'utf8'));
const pkg = JSON.parse(fs.readFileSync(path.join(ROOT, 'package.json'), 'utf8'));

function read(rel) {
  return fs.readFileSync(path.join(ROOT, rel), 'utf8');
}

function exists(rel) {
  return fs.existsSync(path.join(ROOT, rel));
}

function walk(dir, out) {
  for (const name of fs.readdirSync(path.join(ROOT, dir))) {
    const rel = path.posix.join(dir, name);
    const stat = fs.statSync(path.join(ROOT, rel));
    if (stat.isDirectory()) {
      if (['node_modules', 'dist', 'artifacts', '.git'].includes(name)) continue;
      walk(rel, out);
    } else {
      out.push(rel);
    }
  }
  return out;
}

function pngSize(rel) {
  const bytes = fs.readFileSync(path.join(ROOT, rel));
  assert.deepEqual(Array.from(bytes.subarray(0, 8)), [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a], rel + ' must be a PNG');
  return { width: bytes.readUInt32BE(16), height: bytes.readUInt32BE(20) };
}

test('manifest is Manifest V3, Chinese, and versions agree across manifest/constants/package', () => {
  assert.equal(manifest.manifest_version, 3);
  assert.equal(manifest.name, 'Fushi Study Bridge');
  assert.equal(manifest.version, '0.4.3');
  assert.equal(manifest.version, C.VERSION);
  assert.equal(manifest.version, pkg.version);
  assert.ok(typeof manifest.description === 'string' && manifest.description.length > 10);
  assert.equal(manifest.minimum_chrome_version, '116');
  assert.equal(manifest.background.service_worker, 'service-worker.js');
  assert.equal(manifest.action.default_popup, 'popup/popup.html');
  assert.equal(manifest.options_ui.page, 'options/options.html');
  assert.equal(manifest.options_ui.open_in_tab, true);
});

test('permissions and host permissions are minimal (no cookies, webRequest, debugger, clipboard, login APIs)', () => {
  assert.deepEqual(manifest.permissions.slice().sort(), ['alarms', 'scripting', 'storage', 'tabs']);
  assert.deepEqual(manifest.host_permissions, ['https://chat.deepseek.com/*']);
  assert.equal(manifest.optional_permissions, undefined);
  assert.equal(manifest.optional_host_permissions, undefined);
  assert.equal(manifest.externally_connectable, undefined);
  assert.equal(manifest.web_accessible_resources, undefined);
  assert.equal(manifest.content_scripts.length, 1);
  assert.equal(manifest.declarative_net_request, undefined);

  const forbidden = [
    'cookies', 'webRequest', 'webRequestBlocking', 'webRequestAuthProvider', 'debugger',
    'clipboardRead', 'clipboardWrite', 'identity', 'management', 'nativeMessaging',
    'proxy', 'privacy', 'contentSettings', 'history', 'downloads', 'bookmarks',
    'declarativeNetRequest', 'userScripts', 'activeTab', 'geolocation', 'notifications'
  ];
  for (const permission of forbidden) {
    assert.equal(manifest.permissions.includes(permission), false, 'forbidden permission: ' + permission);
    assert.equal((manifest.host_permissions || []).some((h) => h.includes(permission)), false);
  }
  assert.equal(manifest.host_permissions.some((h) => h.includes('*://*/*') || h === '<all_urls>'), false);
});

test('CSP is MV3-safe: self-only scripts, no unsafe-inline/eval, loopback WebSocket allowed', () => {
  const csp = manifest.content_security_policy && manifest.content_security_policy.extension_pages;
  assert.ok(typeof csp === 'string' && csp.length > 0);
  assert.match(csp, /script-src 'self'/);
  assert.match(csp, /object-src 'self'/);
  assert.doesNotMatch(csp, /unsafe-inline|unsafe-eval|wasm-unsafe-eval/i);
  assert.doesNotMatch(csp, /script-src[^;]*https?:/i);
  const connect = /connect-src ([^;]+)/.exec(csp);
  assert.ok(connect, 'connect-src directive should be explicit');
  assert.ok(connect[1].split(/\s+/).includes("'self'"));
  assert.ok(connect[1].split(/\s+/).includes('ws://127.0.0.1:*'), 'must allow loopback WebSocket on any loopback port');
  assert.ok(connect[1].split(/\s+/).includes('ws://localhost:*'));
  assert.doesNotMatch(connect[1], /wss:\/\/|\*\./);
});

test('content script matches only https://chat.deepseek.com/* and its file list matches service-worker injection list', () => {
  const cs = manifest.content_scripts[0];
  assert.deepEqual(cs.matches, ['https://chat.deepseek.com/*']);
  assert.equal(cs.all_frames, undefined);
  assert.equal(cs.run_at, 'document_idle');
  assert.equal(cs.css, undefined);
  assert.equal(cs.world, undefined);
  assert.deepEqual(cs.js, [
    'src/shared/constants.js',
    'src/shared/text.js',
    'src/content/selectors.js',
    'src/content/writer.js',
    'content/content.js'
  ]);
  for (const file of cs.js) assert.ok(exists(file), 'content script file missing: ' + file);

  const sw = read('service-worker.js');
  const match = /const CONTENT_SCRIPT_FILES = \[([\s\S]*?)\];/.exec(sw);
  assert.ok(match, 'service-worker.js should declare CONTENT_SCRIPT_FILES');
  const injectionList = Array.from(match[1].matchAll(/'([^']+)'/g)).map((m) => m[1]);
  assert.deepEqual(injectionList, cs.js, 'programmatic injection list must stay in sync with manifest content_scripts');

  // importScripts files must exist too.
  const imports = /importScripts\(([\s\S]*?)\);/.exec(sw);
  assert.ok(imports);
  for (const m of imports[1].matchAll(/'([^']+)'/g)) assert.ok(exists(m[1]), 'importScripts file missing: ' + m[1]);
});

test('declared pages, scripts, styles and icons all exist; PNG sizes are correct', () => {
  for (const rel of [
    'service-worker.js', 'popup/popup.html', 'popup/popup.css', 'popup/popup.js',
    'options/options.html', 'options/options.css', 'options/options.js',
    'content/content.js', 'README.md', 'src/shared/constants.js', 'src/shared/text.js',
    'src/shared/url.js', 'src/shared/tabs.js', 'src/shared/status.js', 'src/shared/protocol.js'
  ]) {
    assert.ok(exists(rel), 'missing file: ' + rel);
  }
  for (const size of ['16', '32', '48', '128']) {
    const rel = manifest.icons[size];
    assert.equal(rel, `assets/icons/icon${size}.png`);
    const dims = pngSize(rel);
    assert.deepEqual(dims, { width: Number(size), height: Number(size) }, rel + ' dimensions');
  }
  for (const size of ['16', '32', '48']) {
    assert.equal(manifest.action.default_icon[size], manifest.icons[size]);
  }
  assert.ok(manifest.action.default_icon['128'] === undefined);
});

test('popup/options pages use external scripts only (no inline scripts or inline event handlers)', () => {
  for (const page of ['popup/popup.html', 'options/options.html']) {
    const html = read(page);
    assert.equal(/<script\b(?![^>]*\bsrc=)/i.test(html), false, page + ' contains an inline <script>');
    assert.equal(/\son[a-z]+\s*=\s*["']/i.test(html), false, page + ' contains an inline event handler');
    assert.equal(/javascript:/i.test(html), false, page + ' contains javascript: URL');
    assert.equal(/<style\b/i.test(html), false, page + ' should use an external stylesheet');
    const refs = Array.from(html.matchAll(/(?:src|href)="([^"]+)"/g)).map((m) => m[1]);
    assert.ok(refs.length > 0);
    for (const ref of refs) {
      if (/^(https?:|data:|#)/.test(ref)) continue;
      const resolved = path.posix.normalize(path.posix.join(path.posix.dirname(page), ref));
      assert.ok(exists(resolved), `${page} references missing file ${ref} → ${resolved}`);
    }
    const localScripts = Array.from(html.matchAll(/<script\b[^>]*\bsrc="([^"]+)"/g)).map((m) => m[1]);
    assert.ok(localScripts.length >= 2, page + ' should load its JS via external files');
    assert.ok(localScripts.some((s) => s.endsWith('.js')));
  }
});

test('runtime JavaScript contains no cookie/password reading, clipboard APIs, remote code or extra network APIs', () => {
  const runtimeFiles = [
    'service-worker.js', 'content/content.js', 'popup/popup.js', 'options/options.js',
    ...walk('src', []).filter((f) => f.endsWith('.js'))
  ];
  const all = runtimeFiles.map((f) => ({ file: f, source: read(f) }));
  const forbiddenPatterns = [
    [/document\s*\.\s*cookie\b/, 'document.cookie'],
    [/chrome\s*\.\s*cookies\b/, 'chrome.cookies'],
    [/chrome\s*\.\s*webRequest\b/, 'chrome.webRequest'],
    [/\bclipboard(?:Read|Write)\b/, 'clipboard permission/API'],
    [/\bnavigator\s*\.\s*clipboard\b/, 'navigator.clipboard'],
    [/\bXMLHttpRequest\b/, 'XMLHttpRequest'],
    [/\bfetch\s*\(/, 'fetch()'],
    [/\beval\s*\(/, 'eval()'],
    [/\bnew\s+Function\s*\(/, 'new Function()'],
    [/import\s*\(/, 'dynamic import()'],
    [/chrome\s*\.\s*identity\b/, 'chrome.identity'],
    [/chrome\s*\.\s*debugger\b/, 'chrome.debugger'],
    [/<all_urls>/, '<all_urls>']
  ];
  for (const { file, source } of all) {
    for (const [pattern, label] of forbiddenPatterns) {
      assert.equal(pattern.test(source), false, `${file} must not contain ${label}`);
    }
  }
  // Only the service worker may open network connections (the loopback WebSocket).
  for (const { file, source } of all) {
    if (file !== 'service-worker.js') {
      assert.equal(/\bnew\s+WebSocket\b/.test(source), false, file + ' must not open WebSockets directly');
    }
  }
  // The pairing token must never be logged or placed in a URL other than the stored bridgeUrl.
  const sw = read('service-worker.js');
  assert.equal(/console\.(?:log|info|warn|error)\([^)]*parsed\.url/.test(sw), false);
  assert.equal(/\btoken\s*:/.test(sw), false, 'service worker should not add token fields to protocol frames');
});

test('protocol source contains every message type required by docs/protocol.md', () => {
  const protocol = read('src/shared/protocol.js');
  for (const type of ['hello', 'ping', 'pong', 'ack', 'result', 'ready', 'prompt']) {
    assert.ok(protocol.includes("'" + type + "'"), 'protocol.js should know type ' + type);
  }
  assert.ok(protocol.includes("kind: 'accepted'"));
  for (const state of ['sent', 'queued', 'error']) {
    assert.ok(protocol.includes("'" + state + "'"));
  }
  const constants = read('src/shared/constants.js');
  for (const key of ['bridgeUrl', 'ws://127.0.0.1', '47831']) {
    assert.ok(constants.includes(key) || read('src/shared/url.js').includes(key), 'missing contract literal: ' + key);
  }
});

test('package.json exposes the documented test commands (no runtime dependencies)', () => {
  assert.equal(pkg.dependencies, undefined);
  assert.equal(pkg.devDependencies, undefined);
  assert.ok(pkg.scripts.test.includes('node --test'));
  assert.ok(pkg.scripts.check.includes('check-syntax'));
  assert.ok(pkg.scripts['test:browser'].includes('tests/browser/run.mjs'));
});
