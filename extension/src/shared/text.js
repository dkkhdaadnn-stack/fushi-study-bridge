/*
 * Fushi Study Bridge — pure text helpers shared by background, content and tests.
 */
(function (root, factory) {
  'use strict';
  var api = factory();
  root.FushiCore = Object.assign(root.FushiCore || {}, api);
  if (typeof module === 'object' && module.exports) module.exports = api;
})(typeof globalThis !== 'undefined' ? globalThis : this, function () {
  'use strict';

  var ZERO_WIDTH_RE = /[\u200b\u200c\u200d\ufeff]/g;

  function normalizeNewlines(value) {
    return String(value == null ? '' : value).replace(/\r\n?/g, '\n');
  }

  /*
   * Normalize text as it appears in a chat input for the purpose of comparing
   * "did the whole prompt make it in?". Never use this to alter the prompt that
   * is actually written into DeepSeek — the original string is written verbatim.
   *
   * - CRLF -> LF, NBSP -> space, zero-width chars dropped
   * - trailing spaces on each line and trailing blank lines are ignored
   * - leading/trailing whitespace is trimmed (contenteditable inputs often
   *   cannot represent a trailing newline or leading blank lines faithfully)
   */
  function normalizeTextForCompare(value) {
    var s = normalizeNewlines(value).replace(/\u00a0/g, ' ').replace(ZERO_WIDTH_RE, '');
    s = s.replace(/[ \t]+$/gm, '').replace(/\n+$/, '');
    return s.trim();
  }

  function normalizeLoose(value) {
    return normalizeTextForCompare(value).replace(/\s+/g, ' ').trim();
  }

  /*
   * Returns {match, exact}. `match` also accepts whitespace-relaxed equality
   * (contenteditable editors sometimes turn blank lines into single breaks).
   */
  function comparePromptText(expected, actual) {
    var e = normalizeTextForCompare(expected);
    var a = normalizeTextForCompare(actual);
    if (e === a) return { match: true, exact: true };
    if (e && normalizeLoose(expected) === normalizeLoose(actual)) {
      return { match: true, exact: false };
    }
    return { match: false, exact: false };
  }

  function textsMatch(expected, actual) {
    return comparePromptText(expected, actual).match;
  }

  /* One-line, bounded preview used in popup / logs / error details. */
  function previewText(text, max) {
    var limit = typeof max === 'number' && max > 0 ? max : 80;
    var s = normalizeNewlines(text).replace(/\s+/g, ' ').trim();
    if (!s) return '';
    return s.length <= limit ? s : s.slice(0, Math.max(1, limit - 1)) + '…';
  }

  /* A short, human-readable Chinese error detail for protocol `result.detail`. */
  function formatDetail(text, fallback, max) {
    var limit = typeof max === 'number' && max > 0 ? max : 240;
    var s = normalizeNewlines(text).replace(/\s+/g, ' ').trim();
    if (!s) s = String(fallback == null ? '' : fallback).trim() || '未知错误';
    if (s.length > limit) s = s.slice(0, Math.max(1, limit - 1)) + '…';
    return s;
  }

  /*
   * Prefix used to detect that a new chat message appeared after sending.
   * Very short prompts ("hi", "好") are too ambiguous for substring matching,
   * so an empty string is returned and only other evidence is used.
   */
  function makePromptSnippet(text, max) {
    var limit = typeof max === 'number' && max > 0 ? max : 40;
    var s = normalizeNewlines(text).replace(/\s+/g, ' ').trim();
    if (s.length < 6) return '';
    return s.slice(0, limit);
  }

  function countOccurrences(haystack, needle) {
    if (!needle) return 0;
    var h = normalizeNewlines(haystack);
    var n = normalizeNewlines(needle);
    var count = 0;
    var index = 0;
    while (true) {
      var found = h.indexOf(n, index);
      if (found === -1) break;
      count += 1;
      index = found + Math.max(1, n.length);
    }
    return count;
  }

  return {
    normalizeNewlines: normalizeNewlines,
    normalizeTextForCompare: normalizeTextForCompare,
    normalizeLoose: normalizeLoose,
    comparePromptText: comparePromptText,
    textsMatch: textsMatch,
    previewText: previewText,
    formatDetail: formatDetail,
    makePromptSnippet: makePromptSnippet,
    countOccurrences: countOccurrences
  };
});
