'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const T = require('../src/shared/text.js');

test('normalizeTextForCompare handles CRLF, NBSP, zero-width chars and trailing whitespace', () => {
  const messy = '\u200b  Hello\u00a0world  \r\nline 2\t\r\n\r\n';
  assert.equal(T.normalizeTextForCompare(messy), 'Hello world\nline 2');
  assert.equal(T.normalizeTextForCompare('a\r\nb\rc'), 'a\nb\nc');
  assert.equal(T.normalizeTextForCompare('   '), '');
  assert.equal(T.normalizeTextForCompare(null), '');
  assert.equal(T.normalizeTextForCompare(undefined), '');
});

test('normalizeTextForCompare preserves internal blank lines', () => {
  assert.equal(T.normalizeTextForCompare('a\n\n\nb'), 'a\n\n\nb');
  assert.equal(T.normalizeTextForCompare('  a\n  b  '), 'a\n  b');
});

test('comparePromptText reports exact matches', () => {
  const text = '第一段\n\n第二段：hello world';
  const exact = T.comparePromptText(text, text);
  assert.deepEqual(exact, { match: true, exact: true });
  assert.equal(T.textsMatch(text, '第一段\r\n\r\n第二段：hello world\r\n'), true);
  assert.equal(T.textsMatch(text, '第一段\n\n第二段：hello\u00a0world'), true);
});

test('comparePromptText accepts whitespace-relaxed matches but flags them as non-exact', () => {
  const expected = '第一段\n\n第二段：hello world';
  const actual = '第一段\n第二段：hello world';
  assert.deepEqual(T.comparePromptText(expected, actual), { match: true, exact: false });
  assert.equal(T.textsMatch('a  b', 'a b'), true);
  assert.equal(T.textsMatch('line one\nline two', 'line one line two'), true);
});

test('comparePromptText rejects truncation, additions, and substitutions', () => {
  const expected = '完整的提示词：请解释这段台词。';
  assert.equal(T.textsMatch(expected, '完整的提示词'), false);
  assert.equal(T.textsMatch(expected, expected + ' extra'), false);
  assert.equal(T.textsMatch(expected, '完整的提示词：请解释这段台词！'), false);
  assert.equal(T.textsMatch('', ''), true);
  assert.equal(T.textsMatch('abc', ''), false);
  assert.equal(T.textsMatch('', 'abc'), false);
});

test('comparePromptText relaxed mode tolerates indentation/blank-line collapse but is reported as non-exact', () => {
  // Strict comparison still notices the difference; relaxed contenteditable-style
  // whitespace collapse is accepted as a (non-exact) match.
  assert.deepEqual(T.comparePromptText('a\n  b', 'a\nb'), { match: true, exact: false });
  assert.notEqual(T.normalizeTextForCompare('a\n  b'), T.normalizeTextForCompare('a\nb'));
  assert.equal(T.comparePromptText('a\n  b', 'a\nc').match, false);
});

test('previewText collapses whitespace, bounds output and appends an ellipsis', () => {
  assert.equal(T.previewText('  a\n\t b   c  '), 'a b c');
  assert.equal(T.previewText('', 10), '');
  const long = T.previewText('x'.repeat(100), 20);
  assert.equal(long.length, 20);
  assert.ok(long.endsWith('…'));
  assert.equal(long.slice(0, -1), 'x'.repeat(19));
  assert.equal(T.previewText('abcdefghij', 5), 'abcd…');
});

test('formatDetail collapses whitespace, applies fallback and truncates', () => {
  assert.equal(T.formatDetail('  出错了\n请重试  ', 'fallback', 240), '出错了 请重试');
  assert.equal(T.formatDetail('   ', '备用说明', 240), '备用说明');
  assert.equal(T.formatDetail('', '', 240), '未知错误');
  const detail = T.formatDetail('长'.repeat(500), 'x', 240);
  assert.equal(detail.length, 240);
  assert.ok(detail.endsWith('…'));
  assert.equal(T.formatDetail('short', 'x', 10), 'short');
});

test('makePromptSnippet skips short prompts and bounds long ones', () => {
  assert.equal(T.makePromptSnippet('hi'), '');
  assert.equal(T.makePromptSnippet('好'), '');
  assert.equal(T.makePromptSnippet('   a b   '), '');
  assert.equal(T.makePromptSnippet('abcdef'), 'abcdef');
  const snippet = T.makePromptSnippet('a'.repeat(100) + '\n\nmore', 40);
  assert.equal(snippet.length, 40);
  assert.equal(snippet, 'a'.repeat(40));
  assert.equal(T.makePromptSnippet('line one\nline two'), 'line one line two');
});

test('countOccurrences counts non-overlapping occurrences', () => {
  assert.equal(T.countOccurrences('abc abc abc', 'abc'), 3);
  assert.equal(T.countOccurrences('aaaa', 'aa'), 2);
  assert.equal(T.countOccurrences('abc', 'zzz'), 0);
  assert.equal(T.countOccurrences('abc', ''), 0);
  assert.equal(T.countOccurrences('a\r\nb a\nb', 'a\nb'), 2);
});
