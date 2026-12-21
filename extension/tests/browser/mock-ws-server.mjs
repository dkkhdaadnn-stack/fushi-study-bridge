// Minimal RFC 6455 WebSocket server + mock Fushi Study Bridge assistant.
// Zero dependencies; used only by the isolated browser test harness.
import http from 'node:http';
import crypto from 'node:crypto';
import { EventEmitter } from 'node:events';

const WS_GUID = '258EAFA5-E914-47DA-95CA-C5AB0DC85B11';

export function waitFor(predicate, { timeout = 15000, interval = 25, label = 'condition' } = {}) {
  return new Promise((resolve, reject) => {
    const started = Date.now();
    let timer = null;
    let finished = false;
    const finish = (fn, value) => {
      if (finished) return;
      finished = true;
      if (timer) clearTimeout(timer);
      fn(value);
    };
    const tick = async () => {
      if (finished) return;
      try {
        const value = await predicate();
        if (value) return finish(resolve, value);
      } catch (err) {
        // keep polling; callers can inspect the timeout message if it never succeeds
        if (Date.now() - started > timeout) {
          return finish(reject, new Error(`Timed out waiting for ${label}: ${err && err.message ? err.message : err}`));
        }
      }
      if (Date.now() - started > timeout) {
        return finish(reject, new Error(`Timed out after ${timeout}ms waiting for ${label}`));
      }
      timer = setTimeout(tick, interval);
    };
    tick();
  });
}

export function sleep(ms) {
  return new Promise((resolve) => setTimeout(resolve, ms));
}

export class MockWsServer extends EventEmitter {
  constructor({ token = crypto.randomBytes(32).toString('hex'), port = 0, name = 'mock-bridge', readyVersion = '0.4.3' } = {}) {
    super();
    this.token = token;
    this.name = name;
    this.port = port;
    this.readyVersion = readyVersion;
    this.connectionSeq = 0;
    this.connections = [];
    this.pingCount = 0;
    this.helloCount = 0;
    this.httpServer = http.createServer((req, res) => {
      res.writeHead(404, { 'Content-Type': 'text/plain; charset=utf-8' });
      res.end('Fushi Study Bridge mock WebSocket server. Use /ws?token=...');
    });
    this.httpServer.on('upgrade', (req, socket) => this._onUpgrade(req, socket));
  }

  async start() {
    await new Promise((resolve, reject) => {
      this.httpServer.once('error', reject);
      this.httpServer.listen(this.port, '127.0.0.1', () => {
        this.port = this.httpServer.address().port;
        resolve();
      });
    });
    return this;
  }

  get url() {
    return `ws://127.0.0.1:${this.port}/ws?token=${this.token}`;
  }

  get latest() {
    for (let i = this.connections.length - 1; i >= 0; i -= 1) {
      if (this.connections[i].open) return this.connections[i];
    }
    return null;
  }

  _onUpgrade(req, socket) {
    let parsed = null;
    try {
      parsed = new URL(req.url, 'http://127.0.0.1');
    } catch (_err) { /* ignore */ }
    const key = req.headers['sec-websocket-key'];
    const valid = parsed && parsed.pathname === '/ws' && parsed.searchParams.get('token') === this.token && key;
    if (!valid) {
      try {
        socket.write('HTTP/1.1 401 Unauthorized\r\nConnection: close\r\nContent-Length: 0\r\n\r\n');
      } catch (_err) { /* ignore */ }
      socket.destroy();
      this.emit('rejected', { url: req.url });
      return;
    }
    const accept = crypto.createHash('sha1').update(String(key) + WS_GUID).digest('base64');
    socket.setNoDelay(true);
    socket.write(
      'HTTP/1.1 101 Switching Protocols\r\n' +
      'Upgrade: websocket\r\n' +
      'Connection: Upgrade\r\n' +
      'Sec-WebSocket-Accept: ' + accept + '\r\n\r\n'
    );
    const client = {
      id: ++this.connectionSeq,
      socket,
      buffer: Buffer.alloc(0),
      fragments: [],
      hello: null,
      messages: [],
      connectedAt: Date.now(),
      open: true
    };
    this.connections.push(client);
    socket.on('data', (chunk) => {
      client.buffer = Buffer.concat([client.buffer, chunk]);
      try {
        this._drainFrames(client);
      } catch (err) {
        this.emit('protocol-error', err);
        try { socket.destroy(); } catch (_err) { /* ignore */ }
      }
    });
    socket.on('close', () => {
      client.open = false;
      this.emit('disconnect', client);
    });
    socket.on('error', () => {
      client.open = false;
      try { socket.destroy(); } catch (_err) { /* ignore */ }
    });
    this.emit('connection', client);
  }

  _drainFrames(client) {
    while (client.buffer.length >= 2) {
      const b0 = client.buffer[0];
      const b1 = client.buffer[1];
      const fin = (b0 & 0x80) !== 0;
      const opcode = b0 & 0x0f;
      const masked = (b1 & 0x80) !== 0;
      let len = b1 & 0x7f;
      let offset = 2;
      if (len === 126) {
        if (client.buffer.length < 4) return;
        len = client.buffer.readUInt16BE(2);
        offset = 4;
      } else if (len === 127) {
        if (client.buffer.length < 10) return;
        const big = client.buffer.readBigUInt64BE(2);
        if (big > BigInt(4 * 1024 * 1024)) throw new Error('frame too large');
        len = Number(big);
        offset = 10;
      }
      let mask = null;
      if (masked) {
        if (client.buffer.length < offset + 4) return;
        mask = client.buffer.subarray(offset, offset + 4);
        offset += 4;
      }
      if (client.buffer.length < offset + len) return;
      const payload = Buffer.from(client.buffer.subarray(offset, offset + len));
      if (mask) {
        for (let i = 0; i < payload.length; i += 1) payload[i] ^= mask[i & 3];
      }
      client.buffer = client.buffer.subarray(offset + len);

      if (opcode === 0x8) {
        this._sendFrame(client, 0x8, payload.subarray(0, 2));
        try { client.socket.end(); } catch (_err) { /* ignore */ }
        return;
      }
      if (opcode === 0x9) {
        this._sendFrame(client, 0xa, payload);
        continue;
      }
      if (opcode === 0xa) continue;
      if (opcode === 0x1 || opcode === 0x2 || opcode === 0x0) {
        client.fragments.push(payload);
        if (!fin) continue;
        const full = Buffer.concat(client.fragments);
        client.fragments = [];
        if (opcode === 0x2 || (b0 & 0x0f) === 0x2) continue;
        this._handleText(client, full.toString('utf8'));
        continue;
      }
      /* unknown opcode: ignore */
    }
  }

  _handleText(client, text) {
    let message;
    try {
      message = JSON.parse(text);
    } catch (_err) {
      this.emit('invalid-message', { client, text });
      return;
    }
    if (!message || typeof message !== 'object') return;
    client.messages.push(message);
    this.emit('message', client, message);
    if (message.type === 'hello') {
      client.hello = message;
      this.helloCount += 1;
      this.emit('hello', client, message);
      this.sendObj(client, { type: 'ready', server: 'FushiStudyBridge', version: this.readyVersion });
    } else if (message.type === 'ping') {
      this.pingCount += 1;
      this.sendObj(client, { type: 'pong' });
    }
  }

  _sendFrame(client, opcode, payload) {
    if (!client || !client.socket || client.socket.destroyed) return false;
    const data = Buffer.isBuffer(payload) ? payload : Buffer.from(String(payload), 'utf8');
    const len = data.length;
    let header;
    if (len < 126) {
      header = Buffer.from([0x80 | opcode, len]);
    } else if (len < 65536) {
      header = Buffer.alloc(4);
      header[0] = 0x80 | opcode;
      header[1] = 126;
      header.writeUInt16BE(len, 2);
    } else {
      header = Buffer.alloc(10);
      header[0] = 0x80 | opcode;
      header[1] = 127;
      header.writeBigUInt64BE(BigInt(len), 2);
    }
    try {
      client.socket.write(Buffer.concat([header, data]));
      return true;
    } catch (_err) {
      return false;
    }
  }

  sendObj(client, obj) {
    return this._sendFrame(client, 0x1, JSON.stringify(obj));
  }

  sendToLatest(obj) {
    const client = this.latest;
    if (!client) throw new Error(`[${this.name}] no open mock connection`);
    return this.sendObj(client, obj);
  }

  broadcast(obj) {
    for (const client of this.connections) {
      if (client.open) this.sendObj(client, obj);
    }
  }

  sendPrompt(id, text, meta, client) {
    const target = client || this.latest;
    if (!target) throw new Error(`[${this.name}] no open mock connection to send prompt ${id}`);
    this.sendObj(target, { type: 'prompt', id, text, meta: meta || { mode: 'context', title: '测试作品', cue: '测试字幕', positionMs: 1234, playbackMode: 'video' } });
  }

  allMessages() {
    const out = [];
    for (const client of this.connections) {
      for (const message of client.messages) out.push({ connectionId: client.id, message, at: client.connectedAt });
    }
    return out;
  }

  /** Messages received on the most recent still-open (or last) connection. */
  messages() {
    const client = this.latest || this.connections[this.connections.length - 1];
    return client ? client.messages.slice() : [];
  }

  /** Wait for a protocol message on the current/latest connection. */
  waitForMessage(predicate, options = {}) {
    const { timeout = 15000, label = 'websocket message', fromIndex = 0 } = options;
    return waitFor(() => {
      const list = this.messages();
      for (let i = fromIndex; i < list.length; i += 1) {
        if (predicate(list[i])) return list[i];
      }
      return null;
    }, { timeout, label });
  }

  markIndex() {
    return this.messages().length;
  }

  closeClients() {
    for (const client of this.connections) {
      if (!client.open) continue;
      client.open = false;
      try { client.socket.destroy(); } catch (_err) { /* ignore */ }
    }
  }

  async close() {
    this.closeClients();
    await new Promise((resolve) => {
      try {
        this.httpServer.close(() => resolve());
      } catch (_err) { resolve(); }
      setTimeout(resolve, 1000);
    });
  }
}
