# Fushi Study Bridge — 本地通信协议

版本：0.4.6  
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
{"type":"ready","server":"FushiStudyBridge","version":"0.4.6"}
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
{"type":"hello","version":"0.4.6"}
```

#### 版本字段与不一致提示（0.4.6）

`hello.version`（扩展版本）与 `ready.version`（助手版本）仅用于显示与升级提示，**不用于拒绝握手或阻塞消息**：

- 助手比较每个已 hello 连接上报的扩展版本与自身版本；不一致时托盘菜单状态行与 tooltip 显示对应提示，并在该助手会话内对每个不一致版本只写一次 WARN、弹一次「提醒与警告」气泡（仍受弹窗设置分类/总开关控制）。收发与配对行为不变。
- 扩展比较自身 manifest 版本与 `ready.version`；弹窗与设置页显示黄色「版本不一致」提示条。扩展较旧时显示「重新加载扩展」按钮；扩展较新时提示升级托盘助手；版本相同或尚未收到 `ready.version` 时不显示。
- 比较规则：按 `major.minor.patch` 三段数字比较（忽略 `-`/`+` 后缀）；缺省、非三段式或无法解析时按“不一致但无法比较”提示，不提供重新加载动作。
- 旧版扩展不会显示新提示条，但助手侧仍按 `hello.version` 提示；因此史低版本扩展也建议按助手提示重新加载一次。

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
9. 扩展设置只负责配对地址与「发送时切换到 DeepSeek 标签页」选项；右下角弹窗通知由托盘助手的「弹窗设置」管理，不通过 WebSocket 同步，也不保存在扩展存储里。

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
  "showBalloonNotifications": true,
  "showBalloonSendStatus": true,
  "showBalloonActions": true,
  "showBalloonWarnings": true,
  "showBalloonErrors": true,
  "showBalloonStartup": true,
  "promptTemplate": "……"
}
```

`fushiCliPath` 为空时自动查找 `fushi_cli.exe`。调用读取命令时必须带 `--no-launch`，
且只允许调用 `play status --json` / `video player --json` 这类只读操作。

`focusDeepSeek` 暂时作为扩展选项，不在助手配置中强制使用。

弹窗通知由下面六个 Boolean 字段控制，全部缺省 `true`，由托盘菜单 **「弹窗设置」** 窗口统一管理：

| 字段 | 含义 |
|---|---|
| `showBalloonNotifications` | 总开关；关闭后跳过所有 `ShowBalloonTip` 气泡 |
| `showBalloonSendStatus` | 分类「发送结果」：已发送、正忙已排队、扩展已处理、未连接时提示词已复制 |
| `showBalloonActions` | 分类「操作成功提示」：提示词/快捷键/弹窗设置已保存、配对地址已复制、设置已重新加载 |
| `showBalloonWarnings` | 分类「提醒与警告」：没有字幕、Fushi 未运行/未就绪、超时、快捷键部分未生效、服务未启动、启动/重载提醒 |
| `showBalloonErrors` | 分类「失败与错误」：发送失败、剪贴板/读取/保存失败、服务启动失败、意外错误、启动/重载错误 |
| `showBalloonStartup` | 分类「启动提示」：首次启动的配对与使用引导 |

保存后写入本机 `settings.json` 并立即生效。显示前助手同时检查总开关与该分类开关；只跳过对应的右下角
气泡，实际发送/复制、日志、托盘菜单状态、扩展 popup 与「最近错误」仍保留。旧版 `settings.json`
缺少任一字段时按 `true` 处理并自动补写；非布尔值按默认 `true` 处理并逐字段给出警告。这些字段只存在于
托盘助手，不进入扩展存储，也不通过 WebSocket 传输。

> 兼容性：0.2.0 的扩展曾通过 `set-notifications` 消息同步总开关；0.3.0 起助手不再处理此消息，按“未知 `type` 忽略”。0.4.1 起新增五个分类字段，旧配置缺省全部开启；0.4.6 起新增版本不一致提示（复用 `hello.version` 与 `ready.version`，无新消息类型）；升级后通知开关只以弹窗设置中的值为准。
