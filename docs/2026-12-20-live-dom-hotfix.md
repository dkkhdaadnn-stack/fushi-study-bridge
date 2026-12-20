# 2026-12-20 实机发送失败修复

## 现象

安装扩展、配对成功后，按 `Ctrl+Alt+G` 仍反复显示：

> 在 DeepSeek 页面中未找到提示词输入框（可能仍在加载，或页面结构已变化）。

桥日志显示 `ack` 收到，但约 30 秒后 `result ok=False state=error`。

## 根因

在已经登录的 `chat.deepseek.com` 标签页里用 DevTools 读取实际 DOM：

```html
<textarea
  class="_27c9245 ds-scroll-area ds-scroll-area--show-on-focus-within ds-scroll-area--enabled d96f2d2a"
  placeholder="给 DeepSeek 发送消息 "
  rows="2"
  autocomplete="off"
  name="search"></textarea>
```

- 实机聊天输入框的 `name` 是 **`search`**，而不是旧 bundle 里的 `user query`；
- 它没有 `aria-label` / `title`，但 placeholder 明确是聊天文案；
- 原 `scoreComposerInput` 把 `name` 里的 `search` 视为搜索框并扣 220 分，
  即使 placeholder 得到 +90 分，总分仍为负，`findComposerInput` 返回 `null`；
- 结果就是内容脚本连续等 30 秒仍“找不到输入框”。数据没有损坏；旧的 prompt 也已按错误路径清掉，没有发出。

同页确实也有搜索输入区域，所以**不能简单删除 `search` 负分规则**，否则可能把搜索框当聊天框。

## 修复

`extension/src/content/selectors.js` 的 `scoreComposerInput`：

1. 先识别明确的 DeepSeek 聊天 placeholder（`强信号`）；
2. 当 `SEARCH_INPUT` 命中 `name="search"` 等字段、但同时存在这个聊天 placeholder 时，
   取消搜索负分并记录 `deepseek-placeholder-overrides-search-name`；
3. 真正的搜索框（placeholder/aria 里是“搜索/search”）仍按原规则被排除。

同时：

- `extension/tests/selectors.test.js` 增加实机 DOM 的单元测试；
- `extension/tests/browser/mock-chat.page.js` 把默认输入框改成 `name="search"` 并去掉
  mock 里伪造的 `aria-label`，使隔离浏览器测试能捕捉该回归；
- `extension/tests/browser/run.mjs` 的调试摘要同步改为 `search`。

## 实况复验

2026-12-20 12:33（真实已登录的 Edge 标签页）：

- 复制新 `selectors.js` / `content.js` 到安装目录的扩展；
- 在 `edge://extensions` 点击 Fushi Study Bridge 的「重新加载」，回到 DeepSeek 标签页；
- 用托盘助手的隐藏窗口投递 `WM_HOTKEY id=1`（与 `Ctrl+Alt+G` 相同处理链）；
- 桥日志：
  - `12:33:45.681 收到触发：mode=context`
  - `12:33:45.749 prompt 已发送到扩展 ... id=3c318657-27a0-4d94-948e-e503e00c05c6`
  - `12:33:45.750 入站消息：ack ... kind=accepted`
  - `12:33:46.152 入站消息：result ... ok=True, state=sent`
- 页面输入框清空，DeepSeek 返回了包含「自然翻译」「语法拆解」的完整回答。

复验后的单元测试：扩展 **83/83**；更新 mock DOM 的隔离浏览器 suite：**24/24（--fast）**。
