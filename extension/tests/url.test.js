'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const url = require('../src/shared/url.js');

const TOKEN = '0123456789abcdef'.repeat(4); // 64 hex chars
const GOOD = 'ws://127.0.0.1:47831/ws?token=' + TOKEN;

test('parseBridgeUrl accepts the canonical pairing address', () => {
  const result = url.parseBridgeUrl(GOOD);
  assert.equal(result.ok, true);
  assert.equal(result.url, GOOD);
  assert.equal(result.host, '127.0.0.1');
  assert.equal(result.port, 47831);
  assert.equal(result.token, TOKEN);
  assert.deepEqual(result.warnings, []);
  assert.equal(url.isValidBridgeUrl(GOOD), true);
});

test('parseBridgeUrl trims surrounding whitespace/newlines from a pasted address', () => {
  const result = url.parseBridgeUrl('  \n' + GOOD + '\r\n\t');
  assert.equal(result.ok, true);
  assert.equal(result.url, GOOD);
});

test('parseBridgeUrl accepts a custom port and strips extra params/hash', () => {
  const raw = 'ws://127.0.0.1:50001/ws?foo=bar&token=' + TOKEN + '&x=1#frag';
  const result = url.parseBridgeUrl(raw);
  assert.equal(result.ok, true);
  assert.equal(result.url, 'ws://127.0.0.1:50001/ws?token=' + TOKEN);
  assert.equal(result.port, 50001);
});

test('parseBridgeUrl accepts localhost with a warning and normalizes the host', () => {
  const result = url.parseBridgeUrl('ws://LOCALHOST:47831/ws?token=' + TOKEN);
  assert.equal(result.ok, true);
  assert.equal(result.host, 'localhost');
  assert.equal(result.url, 'ws://localhost:47831/ws?token=' + TOKEN);
  assert.equal(result.warnings.length, 1);
  assert.match(result.warnings[0], /127\.0\.0\.1/);
});

test('parseBridgeUrl accepts a 32-char hex token and warns on weak tokens', () => {
  const shortResult = url.parseBridgeUrl('ws://127.0.0.1:47831/ws?token=' + 'ab'.repeat(16));
  assert.equal(shortResult.ok, true);
  assert.deepEqual(shortResult.warnings, []);

  const weak = url.parseBridgeUrl('ws://127.0.0.1:47831/ws?token=not-hex-token');
  assert.equal(weak.ok, true);
  assert.equal(weak.url, 'ws://127.0.0.1:47831/ws?token=not-hex-token');
  assert.equal(weak.warnings.length, 1);
  assert.match(weak.warnings[0], /token/);
});

test('parseBridgeUrl rejects empty, malformed, and non-ws schemes', () => {
  const empties = ['', '   ', '\n', null, undefined, 123];
  for (const raw of empties) {
    const r = url.parseBridgeUrl(raw);
    assert.equal(r.ok, false);
    assert.ok(r.error.length > 0);
  }
  const cases = [
    ['not a url', /格式无效/],
    ['http://127.0.0.1:47831/ws?token=' + TOKEN, /ws:\/\//],
    ['https://127.0.0.1:47831/ws?token=' + TOKEN, /ws:\/\//],
    ['wss://127.0.0.1:47831/ws?token=' + TOKEN, /ws:\/\//],
    ['file:///etc/passwd', /ws:\/\//]
  ];
  for (const [raw, pattern] of cases) {
    const r = url.parseBridgeUrl(raw);
    assert.equal(r.ok, false, raw);
    assert.match(r.error, pattern);
  }
});

test('parseBridgeUrl refuses non-loopback hosts so the token cannot leak', () => {
  const hosts = [
    'ws://example.com:47831/ws?token=' + TOKEN,
    'ws://192.168.1.20:47831/ws?token=' + TOKEN,
    'ws://10.0.0.5:47831/ws?token=' + TOKEN,
    'ws://127.0.0.1.evil.example:47831/ws?token=' + TOKEN,
    'ws://evil-127.0.0.1:47831/ws?token=' + TOKEN,
    'ws://[::1]:47831/ws?token=' + TOKEN,
    'ws://user:pass@127.0.0.1:47831/ws?token=' + TOKEN,
    'ws://127.0.0.1@evil.example:47831/ws?token=' + TOKEN
  ];
  for (const raw of hosts) {
    const r = url.parseBridgeUrl(raw);
    assert.equal(r.ok, false, raw);
    assert.ok(r.error.length > 0);
  }
  assert.equal(url.isLoopbackHost('127.0.0.1'), true);
  assert.equal(url.isLoopbackHost('localhost'), true);
  assert.equal(url.isLoopbackHost('127.0.0.2'), false);
  assert.equal(url.isLoopbackHost('example.com'), false);
  assert.equal(url.isLoopbackHost(null), false);
});

test('parseBridgeUrl validates port, path and token presence', () => {
  const missingPort = url.parseBridgeUrl('ws://127.0.0.1/ws?token=' + TOKEN);
  assert.equal(missingPort.ok, false);
  assert.match(missingPort.error, /端口/);

  for (const path of ['/', '/ws/', '/wsx', '/api/ws', '/WS']) {
    const r = url.parseBridgeUrl('ws://127.0.0.1:47831' + path + '?token=' + TOKEN);
    assert.equal(r.ok, false, path);
    assert.match(r.error, /\/ws/);
  }
  for (const query of ['', '?token=', '?token=%20%20', '?foo=bar']) {
    const r = url.parseBridgeUrl('ws://127.0.0.1:47831/ws' + query);
    assert.equal(r.ok, false, query);
    assert.match(r.error, /token/);
  }
});

test('parseBridgeUrl re-encodes a token with special characters', () => {
  const r = url.parseBridgeUrl('ws://127.0.0.1:47831/ws?token=' + encodeURIComponent('a b+c/d='));
  assert.equal(r.ok, true);
  assert.equal(r.token, 'a b+c/d=');
  assert.equal(r.url, 'ws://127.0.0.1:47831/ws?token=' + encodeURIComponent('a b+c/d='));
});

test('maskToken and maskBridgeUrl never expose the full token', () => {
  const masked = url.maskToken(TOKEN);
  assert.equal(masked, '0123…cdef');
  assert.ok(!masked.includes(TOKEN));
  assert.equal(url.maskToken('short'), '••••••');
  assert.equal(url.maskToken(''), '');
  assert.equal(url.maskToken(null), '');

  const maskedUrl = url.maskBridgeUrl(GOOD);
  assert.equal(maskedUrl, 'ws://127.0.0.1:47831/ws?token=0123…cdef');
  assert.ok(!maskedUrl.includes(TOKEN));
  assert.equal(url.maskBridgeUrl('not a url'), '');
  assert.equal(url.maskBridgeUrl(''), '');
});

test('describeCloseEvent gives actionable Chinese messages without secrets', () => {
  const refused = url.describeCloseEvent(1006, '', false);
  assert.match(refused, /无法连接桌面助手/);
  assert.match(refused, /托盘助手/);

  const dropped = url.describeCloseEvent(1006, '', true);
  assert.match(dropped, /中断/);
  assert.match(dropped, /重连/);

  for (const code of [1003, 1008]) {
    const denied = url.describeCloseEvent(code, 'policy', true);
    assert.match(denied, /令牌/);
    assert.match(denied, /配对/);
  }
  assert.match(url.describeCloseEvent(1000, '', true), /重连/);
  assert.match(url.describeCloseEvent(1001, '', true), /重连/);
  assert.match(url.describeCloseEvent(1011, '', true), /重连/);
  assert.match(url.describeCloseEvent(1013, '', true), /重连/);
  const custom = url.describeCloseEvent(4000, '  weird   reason\nwith newline  ', false);
  assert.match(custom, /weird reason with newline/);
  assert.match(custom, /重连/);
  const longReason = url.describeCloseEvent(4000, 'x'.repeat(500), false);
  assert.ok(longReason.length < 220);
});
