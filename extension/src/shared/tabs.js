/*
 * Fushi Study Bridge — DeepSeek tab selection heuristics (pure, testable).
 */
(function (root, factory) {
  'use strict';
  var api = factory();
  root.FushiCore = Object.assign(root.FushiCore || {}, api);
  if (typeof module === 'object' && module.exports) module.exports = api;
})(typeof globalThis !== 'undefined' ? globalThis : this, function () {
  'use strict';

  var DEEPSEEK_HOST = 'chat.deepseek.com';

  function isDeepSeekUrl(value) {
    if (typeof value !== 'string' || !value) return false;
    try {
      var u = new URL(value);
      if (u.protocol !== 'https:') return false;
      if (u.hostname.toLowerCase() !== DEEPSEEK_HOST) return false;
      if (u.port && u.port !== '443') return false;
      return true;
    } catch (_err) {
      return false;
    }
  }

  /*
   * Rank open DeepSeek tabs. Preference order (highest first):
   *   1. the active DeepSeek tab (especially in the last focused window)
   *   2. the tab that was last activated/used for a prompt
   *   3. a tab in the last focused window
   *   4. tabs that are not discarded
   *   5. browser tab order (stable)
   *
   * `tabs` is the plain array returned by chrome.tabs.query. `opts`:
   *   { lastUsedTabId, lastFocusedWindowId }
   * Returns an array of candidate tab objects (original references), best first.
   */
  function sortDeepSeekTabs(tabs, opts) {
    var options = opts || {};
    var lastUsed = options.lastUsedTabId == null ? null : Number(options.lastUsedTabId);
    var lastWindow = options.lastFocusedWindowId == null ? null : Number(options.lastFocusedWindowId);
    var list = Array.isArray(tabs) ? tabs : [];
    var scored = [];
    for (var i = 0; i < list.length; i += 1) {
      var tab = list[i];
      if (!tab || typeof tab !== 'object') continue;
      var targetUrl = tab.url || tab.pendingUrl || '';
      if (!isDeepSeekUrl(targetUrl)) continue;
      var score = 0;
      var id = tab.id == null ? null : Number(tab.id);
      if (tab.active) score += 40;
      if (lastUsed != null && id === lastUsed) score += 35;
      if (tab.windowId != null && lastWindow != null && Number(tab.windowId) === lastWindow) score += 10;
      if (tab.discarded) score -= 5;
      if (tab.status === 'complete') score += 1;
      scored.push({ tab: tab, score: score, index: i });
    }
    scored.sort(function (a, b) {
      if (b.score !== a.score) return b.score - a.score;
      return a.index - b.index;
    });
    return scored.map(function (entry) {
      return entry.tab;
    });
  }

  /* Choose the best DeepSeek tab to receive a prompt, or null when none is open. */
  function chooseDeepSeekTab(tabs, opts) {
    var ordered = sortDeepSeekTabs(tabs, opts);
    return ordered.length ? ordered[0] : null;
  }

  return {
    isDeepSeekUrl: isDeepSeekUrl,
    sortDeepSeekTabs: sortDeepSeekTabs,
    chooseDeepSeekTab: chooseDeepSeekTab
  };
});
