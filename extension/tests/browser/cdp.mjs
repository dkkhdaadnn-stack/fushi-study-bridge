// Tiny Chrome DevTools Protocol driver for the isolated browser tests.
// Uses Node 24's built-in WebSocket and fetch; no npm dependencies.
import { spawn, execFileSync } from 'node:child_process';
import { existsSync, readFileSync, mkdirSync, writeFileSync, rmSync } from 'node:fs';
import { join } from 'node:path';
import { waitFor, sleep } from './mock-ws-server.mjs';

export class CdpConnection {
  constructor(wsUrl, label = 'cdp') {
    this.wsUrl = wsUrl;
    this.label = label;
    this.ws = null;
    this.nextId = 1;
    this.pending = new Map();
    this.listeners = new Map();
    this.closed = false;
  }

  async open() {
    await new Promise((resolve, reject) => {
      let settled = false;
      const ws = new WebSocket(this.wsUrl);
      this.ws = ws;
      const timer = setTimeout(() => {
        if (settled) return;
        settled = true;
        reject(new Error('CDP WebSocket connect timeout'));
      }, 12000);
      ws.addEventListener('open', () => {
        if (settled) return;
        settled = true;
        clearTimeout(timer);
        resolve();
      });
      ws.addEventListener('error', (ev) => {
        if (settled) return;
        settled = true;
        clearTimeout(timer);
        reject(new Error('CDP WebSocket error: ' + ((ev && ev.message) || 'unknown')));
      });
      ws.addEventListener('message', (ev) => this._onMessage(ev.data));
      ws.addEventListener('close', () => {
        this.closed = true;
        for (const entry of this.pending.values()) entry.reject(new Error('CDP closed during ' + entry.method));
        this.pending.clear();
      });
    });
    return this;
  }

  _onMessage(raw) {
    let msg;
    try {
      msg = JSON.parse(typeof raw === 'string' ? raw : String(raw));
    } catch (_err) {
      return;
    }
    if (msg.id) {
      const entry = this.pending.get(msg.id);
      if (!entry) return;
      this.pending.delete(msg.id);
      if (msg.error) {
        const err = new Error(`CDP ${entry.method} failed: ${msg.error.message}${msg.error.data ? ' ' + msg.error.data : ''}`);
        err.cdp = msg.error;
        entry.reject(err);
      } else {
        entry.resolve(msg.result || {});
      }
      return;
    }
    if (msg.method) {
      const handlers = this.listeners.get(msg.method);
      if (!handlers) return;
      for (const handler of Array.from(handlers)) {
        Promise.resolve()
          .then(() => handler(msg.params || {}, msg.sessionId))
          .catch((err) => {
            if (this.label === 'browser') console.error(`[cdp event ${msg.method}]`, err && err.message ? err.message : err);
          });
      }
    }
  }

  on(method, handler) {
    if (!this.listeners.has(method)) this.listeners.set(method, new Set());
    this.listeners.get(method).add(handler);
  }

  off(method, handler) {
    const set = this.listeners.get(method);
    if (set) set.delete(handler);
  }

  send(method, params = {}, sessionId) {
    if (this.closed) return Promise.reject(new Error('CDP connection closed'));
    const id = this.nextId++;
    return new Promise((resolve, reject) => {
      this.pending.set(id, { resolve, reject, method });
      const payload = { id, method, params };
      if (sessionId) payload.sessionId = sessionId;
      try {
        this.ws.send(JSON.stringify(payload));
      } catch (err) {
        this.pending.delete(id);
        reject(err);
      }
    });
  }

  close() {
    try { if (this.ws) this.ws.close(); } catch (_err) { /* ignore */ }
  }
}

/*
 * Browser-level CDP session with auto-attach for page targets and a Fetch
 * interception that fulfils every https://chat.deepseek.com/* request with the
 * local mock page. New tabs (opened by the extension) are paused before load
 * (waitForDebuggerOnStart), Fetch is enabled, then they are resumed — so no
 * real DeepSeek request is ever made (plus --host-resolver-rules blackholes
 * chat.deepseek.com as a second safety net).
 */
export class BrowserCdp {
  constructor(conn, options = {}) {
    this.conn = conn;
    this.mockHtml = options.mockHtml || '';
    this.sessions = new Map(); // sessionId -> session
    this.enableErrors = [];
    this.fulfilled = [];
    this.pausedBeforeEnable = [];
    this._attachedCount = 0;
    this.debug = process.env.FSB_CDP_DEBUG === '1';
    this._attaching = new Set();
    this.attachLog = [];
  }

  _dlog(...args) {
    if (this.debug) console.log('[cdp]', ...args);
  }

  async init() {
    this.conn.on('Fetch.requestPaused', (params, sessionId) => this._onRequestPaused(params, sessionId));
    this.conn.on('Target.attachedToTarget', (params) => this._onAttached(params));
    this.conn.on('Target.detachedFromTarget', (params) => {
      if (params && params.sessionId) this.sessions.delete(params.sessionId);
    });
    this.conn.on('Target.targetCreated', (params) => {
      if (params && params.targetInfo && params.targetInfo.type === 'page') {
        this._dlog('targetCreated page', params.targetInfo.targetId, params.targetInfo.url);
        this._attachTarget(params.targetInfo.targetId);
      }
    });
    this.conn.on('Target.targetInfoChanged', (params) => {
      if (this.debug && params && params.targetInfo && params.targetInfo.type === 'page') {
        this._dlog('targetInfoChanged', params.targetInfo.targetId, params.targetInfo.url);
      }
    });

    await this.conn.send('Target.setDiscoverTargets', { discover: true });
    await this.conn.send('Target.setAutoAttach', {
      autoAttach: true,
      waitForDebuggerOnStart: true,
      flatten: true,
      filter: [{ type: 'page' }]
    });
    const { targetInfos } = await this.conn.send('Target.getTargets');
    for (const info of targetInfos || []) {
      if (info.type !== 'page') continue;
      if (Array.from(this.sessions.values()).some((s) => s.targetId === info.targetId)) continue;
      await this._attachTarget(info.targetId, info);
    }
    return this;
  }

  async _attachTarget(targetId, info) {
    if (!targetId) return;
    if (this._attaching.has(targetId)) return;
    if (Array.from(this.sessions.values()).some((s) => s.targetId === targetId)) return;
    this._attaching.add(targetId);
    this._dlog('attachToTarget', targetId);
    try {
      const res = await this.conn.send('Target.attachToTarget', { targetId, flatten: true });
      if (res && res.sessionId) {
        let targetInfo = info;
        if (!targetInfo) {
          try {
            const got = await this.conn.send('Target.getTargetInfo', { targetId });
            targetInfo = got && got.targetInfo ? got.targetInfo : { targetId, type: 'page', url: '' };
          } catch (_err) { targetInfo = { targetId, type: 'page', url: '' }; }
        }
        await this._setupSession(res.sessionId, targetInfo);
      }
    } catch (err) {
      this._dlog('attachToTarget failed', targetId, String(err && err.message ? err.message : err));
    } finally {
      this._attaching.delete(targetId);
    }
  }

  async _onAttached(params) {
    if (!params || !params.sessionId) return;
    this._attachedCount += 1;
    const info = params.targetInfo || {};
    this._dlog('attachedToTarget', info.type, info.targetId, info.url, 'waiting=' + params.waitingForDebugger);
    try {
      if (info.type !== 'page') {
        // Do not swallow non-page auto-attached targets (workers etc.).
        try { await this.conn.send('Runtime.runIfWaitingForDebugger', {}, params.sessionId); } catch (_err) { /* ignore */ }
        return;
      }
      await this._setupSession(params.sessionId, info);
    } catch (err) {
      console.error('[cdp] attach setup failed:', err && err.message ? err.message : err);
    }
  }

  async _setupSession(sessionId, info) {
    if (!sessionId || this.sessions.has(sessionId)) return;
    const targetId = info && info.targetId;
    const existing = targetId ? Array.from(this.sessions.values()).find((s) => s.targetId === targetId) : null;
    if (existing) {
      /* Both auto-attach and manual attach can create a session for the same
         page target; keep one tool session (Fetch enabled once) and merely
         resume the duplicate so the page is not left waiting for the debugger. */
      this._dlog('duplicate session for target, resuming + skipping', targetId, sessionId);
      try { await this.conn.send('Runtime.runIfWaitingForDebugger', {}, sessionId); } catch (_err) { /* ignore */ }
      return;
    }
    const session = {
      sessionId,
      targetId: info && info.targetId,
      type: (info && info.type) || 'page',
      url: (info && info.url) || '',
      title: (info && info.title) || '',
      createdAt: Date.now()
    };
    this.sessions.set(sessionId, session);
    this.attachLog.push({ sessionId, targetId: session.targetId, url: session.url, type: session.type, at: Date.now() });
    try { await this.conn.send('Runtime.enable', {}, sessionId); } catch (_err) { /* ignore */ }
    try { await this.conn.send('Page.enable', {}, sessionId); } catch (_err) { /* ignore */ }
    try {
      await this.conn.send('Fetch.enable', {
        patterns: [{ urlPattern: 'https://chat.deepseek.com/*', requestStage: 'Request' }]
      }, sessionId);
      this._dlog('Fetch.enable OK for', sessionId, session.targetId);
    } catch (err) {
      this.enableErrors.push(String((err && err.message) || err));
      this._dlog('Fetch.enable FAILED for', sessionId, String(err && err.message ? err.message : err));
    }
    try { await this.conn.send('Runtime.runIfWaitingForDebugger', {}, sessionId); } catch (_err) { /* ignore */ }
  }

  async _onRequestPaused(params, sessionId) {
    try {
      const url = (params.request && params.request.url) || '';
      if (!url.startsWith('https://chat.deepseek.com/')) {
        await this.conn.send('Fetch.continueRequest', { requestId: params.requestId }, sessionId);
        return;
      }
      const isDocument = params.resourceType === 'Document';
      const body = isDocument ? this.mockHtml : '<!doctype html><meta charset="utf-8"><title>empty</title>';
      this.fulfilled.push({ url, resourceType: params.resourceType, sessionId, at: Date.now() });
      await this.conn.send('Fetch.fulfillRequest', {
        requestId: params.requestId,
        responseCode: 200,
        responsePhrase: 'OK',
        responseHeaders: [
          { name: 'Content-Type', value: isDocument ? 'text/html; charset=utf-8' : 'text/plain; charset=utf-8' },
          { name: 'Cache-Control', value: 'no-store' }
        ],
        body: Buffer.from(body, 'utf8').toString('base64')
      }, sessionId);
    } catch (err) {
      const msg = String((err && err.message) || err);
      if (!/Invalid InterceptionId|Invalid requestId|not found|Target closed/i.test(msg)) {
        console.error('[cdp] fulfil failed:', msg);
      }
    }
  }

  pageSessions() {
    return Array.from(this.sessions.values()).filter((s) => s.type === 'page');
  }

  async evaluate(sessionId, expression) {
    const res = await this.conn.send('Runtime.evaluate', {
      expression,
      awaitPromise: true,
      returnByValue: true,
      userGesture: false
    }, sessionId);
    if (res.exceptionDetails) {
      const details = res.exceptionDetails;
      const text = (details.exception && (details.exception.description || details.exception.value)) || details.text || 'unknown';
      throw new Error('page evaluate failed: ' + text);
    }
    return res.result ? res.result.value : undefined;
  }

  /* Find a page whose evaluate(predicateExpr) is truthy; predicateExpr is a JS expression. */
  async locatePage(predicateExpr, options = {}) {
    const { timeout = 12000, interval = 100, label = 'page' } = options;
    const expression = `(() => { try { return (${predicateExpr}); } catch (e) { return false; } })()`;
    return await waitFor(async () => {
      for (const session of this.pageSessions()) {
        try {
          const value = await this.evaluate(session.sessionId, expression);
          if (value) return { session, value };
        } catch (_err) { /* navigation in progress etc. */ }
      }
      return null;
    }, { timeout, interval, label });
  }

  async waitForMock(scenario, options = {}) {
    const { timeout = 15000, excludeSessions = [] } = options;
    const exclude = new Set(excludeSessions);
    const found = await this.locatePage(
      `!!window.__mock && window.__mock.ready === true && window.__mock.scenario === ${JSON.stringify(scenario)}`,
      { timeout, label: `mock page scenario=${scenario}` }
    );
    if (!found) return null;
    return { session: found.session, sessionId: found.session.sessionId, targetId: found.session.targetId };
  }

  /* Snapshot of all currently attached mock pages. */
  async mockPages() {
    const result = [];
    for (const session of this.pageSessions()) {
      try {
        const value = await this.evaluate(session.sessionId, 'window.__mock && window.__mock.ready ? { scenario: window.__mock.scenario, href: location.href } : null');
        if (value) result.push({ session, sessionId: session.sessionId, scenario: value.scenario, href: value.href });
      } catch (_err) { /* ignore */ }
    }
    return result;
  }

  async mockSnapshot(sessionId) {
    return await this.evaluate(sessionId, 'window.__mock.snapshot()');
  }

  async navigate(sessionId, url) {
    await this.conn.send('Page.navigate', { url }, sessionId);
  }

  async screenshot(sessionId, filePath, options = {}) {
    const { width = 1280, height = 900, fullPage = false } = options;
    try {
      await this.conn.send('Emulation.setDeviceMetricsOverride', {
        width, height, deviceScaleFactor: 1, mobile: false
      }, sessionId);
      await sleep(150);
    } catch (_err) { /* ignore */ }
    const shot = await this.conn.send('Page.captureScreenshot', { format: 'png', captureBeyondViewport: !!fullPage }, sessionId);
    mkdirSync(join(filePath, '..'), { recursive: true });
    writeFileSync(filePath, Buffer.from(shot.data, 'base64'));
    try { await this.conn.send('Emulation.clearDeviceMetricsOverride', {}, sessionId); } catch (_err) { /* ignore */ }
    return filePath;
  }
}

/* ---------------- Edge launch / service worker helpers ---------------- */

export function findEdge() {
  const candidates = [
    'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe',
    'C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe'
  ];
  for (const candidate of candidates) {
    if (existsSync(candidate)) return candidate;
  }
  return null;
}

export async function launchEdge({ edgePath, extensionDir, userDataDir, browserArgs = [], env = process.env }) {
  mkdirSync(userDataDir, { recursive: true });
  const args = [
    '--headless=new',
    '--remote-debugging-port=0',
    `--user-data-dir=${userDataDir}`,
    `--disable-extensions-except=${extensionDir}`,
    `--load-extension=${extensionDir}`,
    '--no-first-run',
    '--no-default-browser-check',
    '--disable-sync',
    '--disable-background-networking',
    '--disable-component-update',
    '--disable-default-apps',
    '--disable-features=Translate,msEdgeTranslate',
    /* Safety net: if Fetch interception ever misses a DeepSeek navigation the
       request goes to a dead local proxy port instead of the real internet.
       Loopback (mock assistant WS, CDP) is explicitly bypassed. */
    '--proxy-server=http://127.0.0.1:9',
    '--proxy-bypass-list=127.0.0.1;localhost',
    '--host-resolver-rules=MAP chat.deepseek.com 127.0.0.1',
    '--window-size=1280,900',
    '--lang=zh-CN',
    ...browserArgs,
    'about:blank'
  ];
  const child = spawn(edgePath, args, { stdio: ['ignore', 'pipe', 'pipe'], windowsHide: true, env });
  let stderr = '';
  let stdout = '';
  child.stdout.on('data', (d) => { stdout = (stdout + d.toString()).slice(-20000); });
  child.stderr.on('data', (d) => { stderr = (stderr + d.toString()).slice(-20000); });

  const portFile = join(userDataDir, 'DevToolsActivePort');
  let port = 0;
  await waitFor(() => {
    if (!existsSync(portFile)) return false;
    const text = readFileSync(portFile, 'utf8').trim();
    const first = text.split(/\r?\n/)[0];
    const value = Number(first);
    if (!value) return false;
    port = value;
    return true;
  }, { timeout: 20000, interval: 120, label: 'Edge DevToolsActivePort' });

  let version = null;
  await waitFor(async () => {
    try {
      const res = await fetch(`http://127.0.0.1:${port}/json/version`);
      if (!res.ok) return false;
      version = await res.json();
      return true;
    } catch (_err) { return false; }
  }, { timeout: 15000, interval: 150, label: 'Edge /json/version' });

  return {
    child,
    port,
    version,
    getStderr: () => stderr,
    getStdout: () => stdout,
    async close() {
      try {
        const conn = await new CdpConnection(version.webSocketDebuggerUrl, 'closer').open();
        await conn.send('Browser.close').catch(() => {});
        conn.close();
      } catch (_err) { /* ignore */ }
      await sleep(500);
      try { child.kill(); } catch (_err) { /* ignore */ }
      await sleep(200);
      if (process.platform === 'win32' && child.pid) {
        try { execFileSync('taskkill', ['/PID', String(child.pid), '/T', '/F'], { stdio: 'ignore', windowsHide: true }); } catch (_err) { /* already gone */ }
      }
      await sleep(250);
      for (let attempt = 0; attempt < 4; attempt += 1) {
        try {
          rmSync(userDataDir, { recursive: true, force: true, maxRetries: 2, retryDelay: 200 });
          break;
        } catch (_err) { await sleep(300); }
      }
    }
  };
}

export async function listTargets(port) {
  const res = await fetch(`http://127.0.0.1:${port}/json/list`);
  if (!res.ok) throw new Error('/json/list HTTP ' + res.status);
  return await res.json();
}

/*
 * Connect directly to the extension's service worker target (identified by its
 * unique /service-worker.js path) and expose a Runtime.evaluate helper.
 */
export async function connectServiceWorker(port, options = {}) {
  const { timeout = 20000 } = options;
  let target = null;
  await waitFor(async () => {
    const list = await listTargets(port);
    target = list.find((t) => t.type === 'service_worker' && /\/service-worker\.js(?:\?|$)/.test(t.url || '')) || null;
    return target;
  }, { timeout, interval: 150, label: 'extension service worker target' });
  const conn = await new CdpConnection(target.webSocketDebuggerUrl, 'sw').open();
  const evaluate = async (expression) => {
    const res = await conn.send('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true });
    if (res.exceptionDetails) {
      const details = res.exceptionDetails;
      const text = (details.exception && (details.exception.description || details.exception.value)) || details.text || 'unknown';
      throw new Error('service worker evaluate failed: ' + text);
    }
    return res.result ? res.result.value : undefined;
  };
  const extensionId = new URL(target.url).hostname;
  return { target, conn, evaluate, extensionId, close() { conn.close(); } };
}
