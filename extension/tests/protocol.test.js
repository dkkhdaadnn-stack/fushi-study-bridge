'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const P = require('../src/shared/protocol.js');
const C = require('../src/shared/constants.js');

const ID = '11111111-2222-4333-8444-555555555555';
const TEXT = '  请结合上一句，解释「浮世」在这里的含义。\n\n要求：\n- 用中文\n- 不超过 100 字  ';

test('parseIncoming accepts any JSON object with a string type; unknown types are allowed through', () => {
  const ok = P.parseIncoming(JSON.stringify({ type: 'ready', server: 'FushiStudyBridge', version: '0.2.0' }));
  assert.equal(ok.ok, true);
  assert.equal(ok.message.type, 'ready');

  const unknown = P.parseIncoming('{"type":"something-new","x":1}');
  assert.equal(unknown.ok, true);
  assert.equal(unknown.message.type, 'something-new');

  const trimmed = P.parseIncoming('  \n {"type":"pong"} \t');
  assert.equal(trimmed.ok, true);
  assert.equal(P.isPong(trimmed.message), true);
  assert.equal(P.isReady(trimmed.message), false);
  assert.equal(P.isReady({ type: 'ready' }), true);
});

test('parseIncoming rejects malformed or non-object frames', () => {
  const bad = [
    '', '   ', 'not json', 'null', '[]', '[{"type":"pong"}]', '"pong"', '42',
    '{}', '{"type":""}', '{"type":5}', '{"type":null}'
  ];
  for (const raw of bad) {
    const r = P.parseIncoming(raw);
    assert.equal(r.ok, false, raw);
    assert.ok(typeof r.error === 'string' && r.error.length > 0);
  }
  assert.equal(P.parseIncoming(null).ok, false);
  assert.equal(P.parseIncoming(undefined).ok, false);
  assert.equal(P.parseIncoming({ type: 'pong' }).ok, false);
});

test('buildHello / buildPing / buildAck match the protocol contract exactly', () => {
  assert.deepEqual(P.buildHello(), { type: 'hello', version: '0.2.0' });
  assert.deepEqual(P.buildHello('9.9.9'), { type: 'hello', version: '9.9.9' });
  assert.deepEqual(P.buildPing(), { type: 'ping' });
  assert.deepEqual(P.buildAck(ID), { type: 'ack', id: ID, kind: 'accepted' });
  assert.deepEqual(P.buildAck(123), { type: 'ack', id: '123', kind: 'accepted' });
  assert.deepEqual(Object.keys(P.buildAck(ID)).sort(), ['id', 'kind', 'type']);
});

test('buildSetNotifications sends the exact boolean switch expected by the assistant', () => {
  assert.deepEqual(P.buildSetNotifications(false), { type: 'set-notifications', enabled: false });
  assert.deepEqual(P.buildSetNotifications(true), { type: 'set-notifications', enabled: true });
  assert.deepEqual(P.buildSetNotifications(undefined), { type: 'set-notifications', enabled: false });
  assert.deepEqual(P.buildSetNotifications(1), { type: 'set-notifications', enabled: true });
  assert.deepEqual(Object.keys(P.buildSetNotifications(true)).sort(), ['enabled', 'type']);
});

test('buildResult: sent -> ok true, state sent, empty detail', () => {
  const frame = P.buildResult({ id: ID, state: 'sent', detail: 'ignored' });
  assert.deepEqual(frame, { type: 'result', id: ID, ok: true, state: 'sent', detail: '' });
  assert.deepEqual(Object.keys(frame).sort(), ['detail', 'id', 'ok', 'state', 'type']);
  // `ok` is derived from state; contradictory input cannot produce ok:false/sent.
  assert.deepEqual(P.buildResult({ id: ID, state: 'sent', ok: false }).ok, true);
});

test('buildResult: queued -> ok true, state queued, empty detail', () => {
  assert.deepEqual(P.buildResult({ id: ID, state: 'queued', detail: 'something' }), {
    type: 'result', id: ID, ok: true, state: 'queued', detail: ''
  });
});

test('buildResult: error -> ok false, short Chinese detail, normalized and bounded', () => {
  const frame = P.buildResult({ id: ID, state: 'error', detail: '  未找到\n输入框  ', ok: true });
  assert.deepEqual(frame, {
    type: 'result', id: ID, ok: false, state: 'error', detail: '未找到 输入框'
  });

  const fallback = P.buildResult({ id: ID, state: 'error' });
  assert.equal(fallback.ok, false);
  assert.equal(fallback.state, 'error');
  assert.ok(fallback.detail.length > 0);

  const long = P.buildResult({ id: ID, state: 'error', detail: '错'.repeat(600) });
  assert.equal(long.detail.length, C.TIMING.DETAIL_MAX_LENGTH);
  assert.ok(long.detail.endsWith('…'));

  const unknownState = P.buildResult({ id: ID, state: 'weird', detail: 'bad state' });
  assert.equal(unknownState.state, 'error');
  assert.equal(unknownState.ok, false);
});

test('normalizePrompt preserves the prompt text verbatim', () => {
  const message = {
    type: 'prompt', id: ID, text: TEXT,
    meta: { mode: 'context', title: '作品名 季集', cue: '当前字幕原文', positionMs: 400066, playbackMode: 'video' }
  };
  const result = P.normalizePrompt(message);
  assert.equal(result.ok, true);
  assert.equal(result.prompt.id, ID);
  assert.equal(result.prompt.text, TEXT); // exact equality, including whitespace/newlines
  assert.deepEqual(result.prompt.meta, message.meta);
  assert.deepEqual(Object.keys(result.prompt).sort(), ['id', 'meta', 'text']);
});

test('normalizePrompt accepts an empty meta, drops unknown fields, and sanitizes meta types', () => {
  const noMeta = P.normalizePrompt({ type: 'prompt', id: ID, text: 'hello' });
  assert.equal(noMeta.ok, true);
  assert.deepEqual(noMeta.prompt.meta, {});

  const weirdMeta = P.normalizePrompt({
    id: ID,
    text: 'hello',
    meta: {
      mode: 'current',
      title: 'x'.repeat(1000),
      cue: 123,
      positionMs: '400',
      playbackMode: 'video',
      injected: '<script>',
      extra: 'ignored'
    }
  });
  assert.equal(weirdMeta.ok, true);
  assert.equal(weirdMeta.prompt.meta.mode, 'current');
  assert.equal(weirdMeta.prompt.meta.title.length, 300);
  assert.equal('cue' in weirdMeta.prompt.meta, false);
  assert.equal('positionMs' in weirdMeta.prompt.meta, false);
  assert.equal(weirdMeta.prompt.meta.playbackMode, 'video');
  assert.equal('injected' in weirdMeta.prompt.meta, false);
  assert.equal('extra' in weirdMeta.prompt.meta, false);

  const nan = P.normalizePrompt({ id: ID, text: 'hello', meta: { positionMs: Infinity } });
  assert.deepEqual(nan.prompt.meta, {});
  const arrayMeta = P.normalizePrompt({ id: ID, text: 'hello', meta: ['x'] });
  assert.deepEqual(arrayMeta.prompt.meta, {});
});

test('normalizePrompt coerces numeric ids and rejects missing/invalid ids', () => {
  const numeric = P.normalizePrompt({ id: 42, text: 'hello' });
  assert.equal(numeric.ok, true);
  assert.equal(numeric.prompt.id, '42');

  for (const id of [undefined, null, '', '   ', {}, [], true, NaN, Infinity]) {
    const r = P.normalizePrompt({ id, text: 'hello' });
    assert.equal(r.ok, false, String(id));
    assert.match(r.error, /id/);
  }
  const longId = P.normalizePrompt({ id: 'x'.repeat(300), text: 'hello' });
  assert.equal(longId.ok, false);
  assert.match(longId.error, /id/);
});

test('normalizePrompt rejects empty, non-string, NUL, and over-long text', () => {
  for (const text of [undefined, null, 42, {}, [], true]) {
    const r = P.normalizePrompt({ id: ID, text });
    assert.equal(r.ok, false);
    assert.equal(r.id, ID);
    assert.match(r.error, /text/);
  }
  for (const text of ['', '   ', '\n\t  \r\n']) {
    const r = P.normalizePrompt({ id: ID, text });
    assert.equal(r.ok, false);
    assert.match(r.error, /为空/);
  }
  const nul = P.normalizePrompt({ id: ID, text: 'a\u0000b' });
  assert.equal(nul.ok, false);
  assert.match(nul.error, /空字符/);

  const max = C.TIMING.MAX_PROMPT_TEXT_LENGTH;
  assert.equal(P.normalizePrompt({ id: ID, text: 'a'.repeat(max) }).ok, true);
  const tooLong = P.normalizePrompt({ id: ID, text: 'a'.repeat(max + 1) });
  assert.equal(tooLong.ok, false);
  assert.equal(tooLong.id, ID);
  assert.match(tooLong.error, /过长/);
});

test('normalizePrompt keeps a prompt made only of punctuation or emoji', () => {
  for (const text of ['。', '🙂', 'a', '  question  ']) {
    const r = P.normalizePrompt({ id: ID, text });
    assert.equal(r.ok, true);
    assert.equal(r.prompt.text, text);
  }
});

test('normalizePrompt rejects non-object messages', () => {
  for (const raw of [null, undefined, 'x', 42, []]) {
    const r = P.normalizePrompt(raw);
    assert.equal(r.ok, false);
    assert.ok(r.error.length > 0);
  }
});
