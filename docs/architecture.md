# Fushi Study Bridge — 架构与安全边界

## 设计目标

在看 Fushi 视频时，按一次全局热键，把**当前正在显示的外挂字幕**连同必要的上下文
送到 DeepSeek 网页，自动请求日语精读分析（翻译、语法拆解、词汇、语感、例句）。

约束：**不改 Fushi、不破坏 Fushi 的数据、不预装或注入 Fushi 进程。**

## 总体结构

```text
┌──────────────────────── Windows 本机 ────────────────────────┐
│                                                              │
│  Fushi (未修改)                                               │
│    └─ libmpv 当前字幕 cue                                     │
│          │ read-only JSON                                     │
│          ▼                                                    │
│  fushi_cli.exe video player --json --no-launch               │
│          ▲ 子进程，按热键才调用                                  │
│          │                                                    │
│  FushiStudyBridge.exe（托盘助手）                                │
│    ├─ RegisterHotKey 全局热键                                  │
│    ├─ 字幕清洗 / SRT、ASS 前后句 / Prompt 模板                    │
│    └─ WebSocket server 127.0.0.1:47831（token 配对）           │
│                │                                             │
│                ▼                                             │
│  Edge / Chrome 扩展（Manifest V3）                             │
│    ├─ background：连接 WebSocket、选 DeepSeek 标签页              │
│    └─ content script（仅 chat.deepseek.com）：填输入框、点发送       │
│                │                                             │
└────────────────┼─────────────────────────────────────────────┘
                 ▼
        chat.deepseek.com（用户已登录的网页会话）
```

## 已核实的 Fushi 接入点

在 Fushi `3.4.2-debug.38242` 上实测：

```powershell
fushi_cli.exe video player --json --no-launch
```

在已选择外挂 `.ja.srt` 字幕、视频暂停时仍能返回：

```json
{
  "active": true,
  "ready": true,
  "bookUid": "…",
  "title": "…",
  "playing": false,
  "positionMs": 402269,
  "subtitle": "C:\\Fushi\\shujuku\\documents\\video_subtitles\\….ja.srt",
  "secondarySubtitle": null,
  "cue": "…当前显示的字幕…"
}
```

对应的只读操作是 `video.player.status`（`GET /api/admin/video/player`）。  
`--no-launch` 必须放在子命令之后，防止 Fushi 没运行时反而被助手启动。

## 写入边界

| 组件 | 可写 | 不可写 |
|---|---|---|
| 托盘助手 | 自己的 `%LOCALAPPDATA%\FushiStudyBridge\settings.json`、自己的日志 | Fushi 安装目录、`shujuku` 数据目录、`fushi.db`、字幕文件、Fushi 设置 |
| 浏览器扩展 | 自己的 `chrome.storage.local` | Cookie、密码、其他站点数据；只操作 `chat.deepseek.com` 的可见输入框 |
| 用户 | 自己按热键触发 | 助手不会定时自动发送字幕 |

助手只向 `fushi_cli.exe` 传入只读子命令：
`video player --json --no-launch`（必要时可退回 `play status --json --no-launch`）。
不打开 SQLite 文件，也不直接读取 Fushi 进程内存。

## 触发与数据流

1. 用户看 Fushi 视频，外挂字幕当前显示第 N 句。
2. 用户按 `Ctrl+Alt+G`（可改）。
3. 托盘助手启动 `fushi_cli.exe … --json --no-launch` 读回状态，超时则终止子进程。
4. 清洗 `cue`：去 bidi 控制字符和多余空白，保留日文标点与必要的换行。
5. 若启用上下文：只读 `subtitle` 文件，找当前句前后各 1 句，组成 `{{context}}`。
6. 套用 `promptTemplate`，生成完整提示词发给扩展。
7. 扩展把 `text` 写进 chat.deepseek.com 的输入框，确认写入后点“发送”。
8. 若没有扩展连接：助手把完整提示词放进剪贴板并托盘提示，绝不丢弃。

除第 7 步由用户热键触发外，没有后台轮询，也不会自动上传每一句字幕。

## 认证与网络

- WebSocket 只绑定 **127.0.0.1**，不暴露到局域网。
- 请求需要 `/ws?token=<随机 token>`；token 首次运行生成并只存在本机
  用户配置目录。托盘菜单“复制配对地址”用于把完整 URL 粘到扩展选项页。
- 扩展只申请 `https://chat.deepseek.com/*` 的站点权限（以及本地 loopback 的
  连接 CSP）。不读取 Cookie 或密码；若网页登录失效或要求人工验证，扩展只提示，
  不尝试绕过。
- 提示词通过本机 loopback WebSocket 从托盘传到扩展，再只发送到用户已登录的
  DeepSeek 网页，不经过开发者的任何服务器，也没有遥测。

## 失败语义

| 情况 | 行为 |
|---|---|
| Fushi 没运行 / 没有打开视频 | 托盘气泡提示，不发请求 |
| 当前没有字幕 / 是图形字幕 | 提示当前无文本 cue；图形字幕需先在 Fushi OCR |
| 找不到 `fushi_cli.exe` | 提示在设置里填写 `fushiCliPath` |
| 浏览器扩展没有连接 | 完整 prompt 复制到剪贴板，提示可手动粘贴 |
| DeepSeek 标签页不存在 | 扩展打开 chat.deepseek.com 后继续 |
| DeepSeek 正在生成 | 扩展排队，待发送按钮恢复后再发送 |
| 输入框/发送按钮找不到 | 保留已填文本并回传错误，不丢 prompt |
| Fushi 更新导致 JSON 形状变化 | 解析失败时提示，不尝试写数据库兜底 |

## 兼容性边界

- 支持：外挂 SRT/ASS、内封文本字幕、已 OCR/ASR 为文本的轨道（只要播放页的
  `cue` 有文字）。
- 不支持：未 OCR 的 PGS/VobSub 图形字幕、直接烧在画面里的硬字幕。
- DeepSeek 网页是第三方 UI，没有对外稳定 API；内容脚本用多组语义化选择器与
  可访问标签，网页大改版后可能需更新选择器。
- Fushi 的 `video player` JSON 也是本工具依赖；若未来 Fushi 改字段，助手会
  提示读取失败，不会破坏已有配置或 Fushi 数据。

## 提示词自定义

托盘的「自定义提示词…」打开 `PromptEditorDialog`：编辑 `promptTemplate`（提示词模板），
支持 `{{title}}` / `{{cue}}` / `{{context}}` / `{{position}}`，窗口用示例字幕预览并显示
字符数；「保存」后写回 `settings.json` 并立即对下一次热键生效（不重启、不重新配对）。

托盘的「自定义快捷键…」打开 `HotkeyEditorDialog`：按“录制…”后按下新组合键，
`HotkeySettingsValidator` 规范化并拒绝非法/重复组合；保存同样写回 `settings.json`
并立即 `HotkeyManager.Apply` 重新注册两个全局热键。清除输入框表示禁用该热键，
仍可用托盘菜单触发。修改快捷键不会改 Fushi 的设置或数据库。

两个快捷键输入框是 `HotkeyCaptureBox`（`TextBox` 子类）：录制期间在
`ProcessCmdKey` / `ProcessDialogKey` / `WndProc` 层提前接管按键，避免
`Ctrl+A/C/V/X/Z`、`Ctrl+Backspace` 等文本框编辑快捷键在 `KeyDown` 之前被吞掉，
从而支持只用一个 `Ctrl`（或 `Alt` / `Shift`）加其他键的组合。

## 二级对话框界面（0.4.0）

「自定义提示词…」「自定义快捷键…」「托盘设置…」三个窗口共用
`bridge/src/FushiStudyBridge.App/DialogUi.cs` 的外观与控件，只负责编辑和校验；
持久化仍由 `TrayApplicationContext` 在 `DialogResult.OK` 后完成。

- `DialogHeaderPanel` 绘制浅靛蓝渐变品牌横幅（应用图标、眉题、标题、说明）；
  `RoundedPanel` 是白底圆角卡片；`RoundedButton` 自绘主/次/Ghost 按钮并保留 `Button`
  的 `AcceptButton` / `CancelButton`、Tab、Space/Enter 与焦点环；`InputShell` 为内部原生
  `TextBox` 提供圆角外壳、聚焦描边与柔光环；`ToggleSwitch` 继承 `CheckBox`，保留
  `.Checked` 与空格切换语义。
- 提示词窗口的两个多行框是 `ScrollableTextBox`（`TextBox` 子类）配 `SlimScrollBar`：
  `ScrollBars=None` 避免系统经典滚动条，滚轮由控件自己转换成 `EM_LINESCROLL`，
  细滚动条通过 `EM_GETLINECOUNT` / `EM_GETFIRSTVISIBLELINE` 计算滑块并支持拖动、点击轨道；
  文本选择、复制、Tab、换行与 `MaxLength` 仍是原生 TextBox 行为。模板为空时只在帮助行
  就地提示并保持窗口打开，不弹 `MessageBox`；恢复默认模板或继续输入后复位。
- 快捷键窗口把两个录制输入框放进 `InputShell`，录制、清空、恢复默认、校验和保存逻辑不变；
  状态行位于「录制小贴士」卡片下方，不会因错误文案变长被裁切。`HotkeyCaptureBox` 仍在
  原生输入框内部负责提前接管按键。
- 三个窗口使用原生标题栏（统一应用图标）并设置 `AutoScaleDimensions = 96x96` +
  `AutoScaleMode.Dpi`；自绘圆角、描边、开关与滚动条按 `DeviceDpi` 缩放。已用
  PerMonitorV2 / 125% 逐张检查三窗口布局；未实现深色主题或主题切换。

## 右下角弹窗通知开关（托盘设置）

托盘右键菜单的 **「托盘设置…」** 打开 `TraySettingsDialog`
（`bridge/src/FushiStudyBridge.App/TraySettingsDialog.cs`），其中只有「显示右下角弹窗通知」药丸开关
与实时状态、说明文字（仍是单个 `showBalloonNotifications` 布尔值）。
保存时由 `TrayApplicationContext.ShowTraySettings()` 把 `showBalloonNotifications` 写入
`settings.json`、替换内存设置；`WinFormsUiBridge` 在调用 `NotifyIcon.ShowBalloonTip` 前读取该设置：
关闭时跳过气泡并写 DEBUG 日志（`右下角弹窗通知已关闭，跳过气泡通知。`），
日志、托盘菜单状态、扩展 popup 与「最近错误」不受影响。

该开关只属于托盘助手：不经过 WebSocket，不保存在扩展存储里，扩展设置页也不显示它。
托盘助手未运行或扩展未连接时仍按 `settings.json` 中的值工作；0.2.0 扩展可能仍会发送
`set-notifications`，0.3.0 助手按“未知 type 忽略”。
