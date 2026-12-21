'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const tabs = require('../src/shared/tabs.js');
const status = require('../src/shared/status.js');

test('isDeepSeekUrl only accepts https://chat.deepseek.com', () => {
  const good = [
    'https://chat.deepseek.com/',
    'https://chat.deepseek.com',
    'https://chat.deepseek.com/a/chat/s/abc-123',
    'https://chat.deepseek.com/?foo=bar#x',
    'https://CHAT.DEEPSEEK.COM/a/chat',
    'https://chat.deepseek.com:443/a/chat'
  ];
  for (const value of good) assert.equal(tabs.isDeepSeekUrl(value), true, value);

  const bad = [
    'http://chat.deepseek.com/',
    'https://chat.deepseek.com.evil.example/',
    'https://evilchat.deepseek.com/',
    'https://chat.deepseek.co/',
    'https://chat.deepseek.com@evil.example/',
    'https://chat.deepseek.com:8443/',
    'wss://chat.deepseek.com/',
    'about:blank',
    'chrome://extensions/',
    '',
    null,
    undefined,
    42
  ];
  for (const value of bad) assert.equal(tabs.isDeepSeekUrl(value), false, String(value));
});

function tab(id, extra) {
  return Object.assign({ id, windowId: 1, index: id, active: false, url: 'https://chat.deepseek.com/a/chat/s/' + id }, extra || {});
}

test('chooseDeepSeekTab returns null when no DeepSeek tab is open', () => {
  assert.equal(tabs.chooseDeepSeekTab([], {}), null);
  assert.equal(tabs.chooseDeepSeekTab(null, {}), null);
  assert.equal(tabs.chooseDeepSeekTab([
    { id: 1, windowId: 1, active: true, url: 'https://example.com/' },
    { id: 2, windowId: 1, active: false, url: 'chrome://extensions/' }
  ], {}), null);
});

test('chooseDeepSeekTab prefers the active DeepSeek tab in the focused window', () => {
  const a = tab(1);
  const b = tab(2, { active: true });
  const c = tab(3);
  const chosen = tabs.chooseDeepSeekTab([a, b, c], { lastUsedTabId: 1, lastFocusedWindowId: 1 });
  assert.equal(chosen, b);
  assert.equal(chosen.id, 2);
});

test('chooseDeepSeekTab falls back to the last used tab when the active tab is not DeepSeek', () => {
  const a = tab(1);
  const b = tab(2);
  const chosen = tabs.chooseDeepSeekTab([a, b], { lastUsedTabId: 2 });
  assert.equal(chosen, b);
  assert.equal(chosen.id, 2);
});

test('chooseDeepSeekTab ignores a stale lastUsedTabId and tab order breaks ties', () => {
  const a = tab(1);
  const b = tab(2);
  assert.equal(tabs.chooseDeepSeekTab([a, b], { lastUsedTabId: 999 }), a);
  assert.equal(tabs.chooseDeepSeekTab([a, b], { lastUsedTabId: null }), a);
});

test('chooseDeepSeekTab: active tab in another window still beats an ordinary tab', () => {
  const otherWindowActive = tab(1, { windowId: 2, active: true });
  const focusedWindowTab = tab(2, { windowId: 1 });
  const chosen = tabs.chooseDeepSeekTab([focusedWindowTab, otherWindowActive], { lastFocusedWindowId: 1 });
  assert.equal(chosen, otherWindowActive);
});

test('chooseDeepSeekTab: last-used tab in the focused window beats an active tab in another window', () => {
  const activeOther = tab(1, { windowId: 2, active: true });
  const lastUsedFocused = tab(2, { windowId: 1, active: false });
  const chosen = tabs.chooseDeepSeekTab([activeOther, lastUsedFocused], {
    lastFocusedWindowId: 1,
    lastUsedTabId: 2
  });
  assert.equal(chosen, lastUsedFocused);
});

test('chooseDeepSeekTab: active DeepSeek in the focused window wins over last-used elsewhere', () => {
  const activeFocused = tab(1, { windowId: 1, active: true });
  const lastUsedOther = tab(2, { windowId: 2 });
  const chosen = tabs.chooseDeepSeekTab([lastUsedOther, activeFocused], {
    lastFocusedWindowId: 1,
    lastUsedTabId: 2
  });
  assert.equal(chosen, activeFocused);
});

test('chooseDeepSeekTab considers pendingUrl, tolerates discarded tabs and prefers complete non-discarded tabs', () => {
  const pending = tab(1, { url: undefined, pendingUrl: 'https://chat.deepseek.com/' });
  assert.equal(candidatesFirst(pending), pending);

  const discarded = tab(2, { discarded: true, active: true });
  const loaded = tab(1, { active: false });
  assert.equal(tabs.chooseDeepSeekTab([discarded, loaded], {}), discarded); // active still wins

  const oddDiscarded = tab(1, { status: 'complete', discarded: true });
  const oddLoaded = tab(2, { status: 'complete' });
  assert.equal(tabs.chooseDeepSeekTab([oddDiscarded, oddLoaded], {}), oddLoaded);
});

function candidatesFirst(single) {
  return tabs.chooseDeepSeekTab([single], {});
}

test('sortDeepSeekTabs filters non-DeepSeek tabs and does not mutate the input array', () => {
  const list = [
    tab(3),
    { id: 9, windowId: 1, active: true, url: 'https://example.com/' },
    tab(1)
  ];
  const snapshot = list.slice();
  const sorted = tabs.sortDeepSeekTabs(list, {});
  assert.deepEqual(sorted.map((t) => t.id), [3, 1]);
  assert.deepEqual(list, snapshot);
  assert.equal(sorted[0], list[0]);
});

test('connectionLabel and badgeForConnection cover every status', () => {
  assert.equal(status.connectionLabel('connected'), '已连接');
  assert.match(status.connectionLabel('connecting'), /连接/);
  assert.match(status.connectionLabel('error'), /重试/);
  assert.match(status.connectionLabel('unconfigured'), /尚未配置/);
  assert.ok(typeof status.connectionLabel('weird-status') === 'string');

  assert.equal(status.badgeForConnection('connected').text, 'ON');
  assert.equal(status.badgeForConnection('connecting').text, '…');
  assert.equal(status.badgeForConnection('error').text, '!');
  assert.equal(status.badgeForConnection('unconfigured').text, '');
  for (const s of ['connected', 'connecting', 'error', 'unconfigured']) {
    const badge = status.badgeForConnection(s);
    assert.ok(badge.text.length <= 4);
    assert.match(badge.color, /^#[0-9a-f]{6}$/i);
    assert.ok(badge.title.startsWith('Fushi Study Bridge'));
  }
  assert.equal(status.badgeForConnection('connected').color, status.BADGE_COLORS.connected);
});

test('compareVersions compares three-part semantic versions and rejects foreign formats', () => {
  assert.equal(status.compareVersions('1.4.2', '1.4.2'), 0);
  assert.equal(status.compareVersions('1.4.2', '1.4.3'), -1);
  assert.equal(status.compareVersions('1.4.3', '1.4.2'), 1);
  assert.equal(status.compareVersions('1.10.0', '1.9.9'), 1);
  assert.equal(status.compareVersions('2.0.0', '1.99.99'), 1);
  assert.equal(status.compareVersions('1.4.3-beta', '1.4.3'), 0);
  assert.equal(status.compareVersions('1.4', '1.4.3'), null);
  assert.equal(status.compareVersions('v1.4.3', '1.4.3'), null);
  assert.equal(status.compareVersions('', '1.4.3'), null);
  assert.equal(status.compareVersions(null, '1.4.3'), null);
});

test('versionMismatchNotice tells which side is older and who should reload or upgrade', () => {
  assert.equal(status.versionMismatchNotice('1.4.3', '1.4.3'), null, 'matching versions need no notice');
  assert.equal(status.versionMismatchNotice('1.4.3', ''), null, 'waiting for helper ready version needs no notice');
  assert.equal(status.versionMismatchNotice(undefined, '1.4.3'), null);

  const oldExt = status.versionMismatchNotice('1.4.2', '1.4.3');
  assert.equal(oldExt.kind, 'extension-older');
  assert.equal(oldExt.canReload, true);
  assert.match(oldExt.text, /扩展 1\.4\.2/);
  assert.match(oldExt.text, /托盘助手 1\.4\.3/);
  assert.match(oldExt.text, /重新加载扩展/);

  const newExt = status.versionMismatchNotice('1.5.0', '1.4.3');
  assert.equal(newExt.kind, 'extension-newer');
  assert.equal(newExt.canReload, false);
  assert.match(newExt.text, /升级托盘助手|安装新版托盘助手/);
  assert.match(newExt.text, /1\.5\.0/);

  const odd = status.versionMismatchNotice('dev-build', '1.4.3');
  assert.equal(odd.kind, 'unknown');
  assert.equal(odd.canReload, false);
  assert.match(odd.text, /版本不一致/);
  assert.match(odd.text, /dev-build/);
});
