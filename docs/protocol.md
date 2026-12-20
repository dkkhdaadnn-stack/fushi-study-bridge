# Fushi Study Bridge — 本地通信协议

版本：0.1.0  
传输：WebSocket（仅监听 `127.0.0.1`，不监听对外网卡）

## 端点

默认监听端口 **47831**。完整配对地址形如：

```text
ws://127.0.0.1:47831/ws?token=<token>
```

- `<token>` 由托盘助手首次运行时生成（至少 32 个十六进制字符），保存在
  `%LOCALAPPDATA%\FushiStudyBridge\settings.json` 的 `token` 字段。
- 托盘的“复制配对地址”会复制上述完整 URL。
- 浏览器扩展把该 URL 保存到 `chrome.storage.local` 的 `bridgeUrl` 字段。
- 助手只接受 `GET /ws?...`、`Upgrade: websocket` 且 token 匹配的连接。
- 任何 JSON 文本帧都必须是 UTF-8 对象。未知 `type` 应忽略。

## 消息

### 助手 → 扩展

#### `ready`

WebSocket 握手通过后立即发送：

```json
{"type":"ready","server":"FushiStudyBridge","version":"0.1.0"}
```

#### `prompt`

按下热键且有可读字幕时发送。`text` 是完整提示词，扩展只需要原样填入输入框并发送。

```json
{
  "type": "prompt",
  "id": "a-uuid-or-guid",
  "text": "完整提示词……",
  "meta": {
    "mode": "context",
    "title": "作品名 季集",
    "cue": "当前字幕原文",
    "positionMs": 400066,
    "playbackMode": "video"
  }
}
```

- `meta` 只用于扩展显示提示，不得代替 `text`。
- `mode`：`context`（带上下文）或 `current`（仅当前句）。
- 如果没有扩展连接，助手**不得**排队发送；应把 `text` 放进剪贴板并通知用户。

#### `pong`

回复扩展的 `ping`：

```json
{"type":"pong"}
```

### 扩展 → 助手

#### `hello`

连接打开后立即发送：

```json
{"type":"hello","version":"0.1.0"}
```

#### `ping`

扩展每 20 秒发一次，用于确认连接并维持 MV3 service worker 活跃。助手回复 `pong`。

```json
{"type":"ping"}
```

#### `ack`

DeepSeek 标签页中的 content script 已接收该任务：

```json
{"type":"ack","id":"...","kind":"accepted"}
```

#### `result`

最终结果（成功发送、失败或需要用户处理）：

```json
{"type":"result","id":"...","ok":true,"state":"sent","detail":""}
```

`state` 可取：

- `sent`：已在 chat.deepseek.com 的输入框写入并点击发送。
- `queued`：DeepSeek 正忙，已在本扩展内排队，稍后自动发送。
- `error`：失败；`detail` 是给用户看的一小段中文说明。

## 浏览器扩展行为约定

1. 仅匹配 `https://chat.deepseek.com/*`。
2. 连接地址从 `chrome.storage.local.bridgeUrl` 读取，用户可在选项页修改。
3. 无人为操作时不得自动发送任何内容；只有 `prompt` 才触发。
4. 如果输入框或发送按钮找不到：返回 `error`，**不得**清空或丢弃提示词。
5. 如果 DeepSeek 正在生成（发送按钮不可用）：等待并排队，不连续点击。
6. 不使用 Cookie、密码、token 读取 API；只用页面自身已经登录的会话。
7. 连接状态用 `chrome.action.setBadgeText` 表示（如 `ON` / `!`），并在 popup 展示。
8. 如果页面要求登录/验证码：返回 `error`，文案提示用户手动完成。

## 助手配置

`%LOCALAPPDATA%\FushiStudyBridge\settings.json`（UTF-8 JSON）。字段：

```json
{
  "port": 47831,
  "token": "自动生成",
  "fushiCliPath": "",
  "hotkey": "Ctrl+Alt+G",
  "hotkeyCurrent": "Ctrl+Alt+Shift+G",
  "includeContext": true,
  "contextBefore": 1,
  "contextAfter": 1,
  "focusDeepSeek": false,
  "promptTemplate": "……"
}
```

`fushiCliPath` 为空时自动查找 `fushi_cli.exe`。调用读取命令时必须带 `--no-launch`，
且只允许调用 `play status --json` / `video player --json` 这类只读操作。

`focusDeepSeek` 暂时作为扩展选项，不在助手配置中强制使用。
