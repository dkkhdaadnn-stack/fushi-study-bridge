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

托盘的「自定义提示词」打开 `PromptEditorDialog`：编辑 `promptTemplate`（提示词模板），
支持 `{{title}}` / `{{cue}}` / `{{context}}` / `{{position}}`，窗口用示例字幕预览并显示
字符数；「保存」后写回 `settings.json` 并立即对下一次热键生效（不重启、不重新配对）。

托盘的「自定义快捷键」打开 `HotkeyEditorDialog`：按“录制…”后按下新组合键，
`HotkeySettingsValidator` 规范化并拒绝非法/重复组合；保存同样写回 `settings.json`
并立即 `HotkeyManager.Apply` 重新注册两个全局热键。清除输入框表示禁用该热键，
仍可用托盘菜单触发。修改快捷键不会改 Fushi 的设置或数据库。

两个快捷键输入框是 `HotkeyCaptureBox`（`TextBox` 子类）：录制期间在
`ProcessCmdKey` / `ProcessDialogKey` / `WndProc` 层提前接管按键，避免
`Ctrl+A/C/V/X/Z`、`Ctrl+Backspace` 等文本框编辑快捷键在 `KeyDown` 之前被吞掉，
从而支持只用一个 `Ctrl`（或 `Alt` / `Shift`）加其他键的组合。

## 二级对话框界面（0.4.0 引入，0.4.1 细化）

「自定义提示词」「自定义快捷键」「弹窗设置」三个窗口共用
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
- 窗口外框细边（0.4.4 修复）：0.4.1–0.4.3 用 `DWMWA_BORDER_COLOR = DWMWA_COLOR_NONE`
  只是让 DWM 不再绘制 1px 边框，该 1px 边框区域变成透明；桌面/后方窗口的颜色会从外圈透出。
  0.4.4 起 `DialogUi.ApplyWindowChrome` 在 HandleCreated/Shown 时把 `DWMWA_BORDER_COLOR` 设为
  与对话框底色一致的不透明 COLORREF（`DialogUi.ToColorRef(form.BackColor)`：#F5F6FA →
  `0x00FAF6F5`），外圈 1px 与内容背景融为一体；`DWMWA_WINDOW_CORNER_PREFERENCE = DWMWCP_ROUND`
  保留圆角，原生标题栏/按钮/DWM 阴影不变。旧版 Windows 忽略该属性，保持默认边框。
- 品牌横幅暗边（0.4.5 修复，才是用户看到的「上面和左边的黑线」）：`DialogHeaderPanel.OnPaintBackground`
  以 18° 旋转的 `LinearGradientBrush` 填充 header 时原先处于 `SmoothingMode.AntiAlias`。GDI+ 会把
  旋转渐变矩形的**首行与首列**画成半透明抗锯齿边（约 53% 覆盖），叠在 WinForms 黑色双缓冲底上成为
  约 `(125,126,134)` 的深灰线：首行即标题栏正下方的横线，首列是 header 高度的左侧竖线。0.4.5 在
  `FillRectangle` 渐变时临时使用 `SmoothingMode.None`，填充后再恢复 `AntiAlias` 画圆形装饰与底部
  描边。真实桌面 `CopyFromScreen` 在 125% 下验证三个窗口 header 首行/首列与相邻行/列逐像素相等
  （最小通道和 728/735），外框四边仍为底色 `(245,246,250)`。固定集成测试 `header-edge-pixels`
  渲染真实 `DialogHeaderPanel` 防回退；`chrome-border-color` 防外框回退。
- 弹窗设置窗口用两列网格放五个分类开关，总开关关闭时分类开关 `Enabled=false` 但保留
  `.Checked`；`OnShown` 后按实际内容高度收缩窗口并把高度限制在工作区内，避免高 DPI
  固定高度留下大片空白。

## 弹窗通知分类与开关（弹窗设置，0.4.1）

托盘右键菜单的 **「弹窗设置」** 打开 `TraySettingsDialog`
（`bridge/src/FushiStudyBridge.App/TraySettingsDialog.cs`）：总开关「右下角弹窗通知」
（`showBalloonNotifications`）加五个分类开关（`showBalloonSendStatus` / `showBalloonActions` /
`showBalloonWarnings` / `showBalloonErrors` / `showBalloonStartup`，默认全部 `true`），
界面有实时状态、两列分类说明卡片与「关闭某类后仍会保留」提示。

`BridgeBalloonCategory`（`SendStatus` / `Action` / `Warning` / `Error` / `Startup`）在每次
`IBridgeUi.ShowBalloon` 调用时随之传入；发送与结果回调来自 `BridgeOrchestrator`，托盘操作、
设置保存、热键/保存失败与启动提示来自 `TrayApplicationContext`。启动时若同时有多条 startup
notes，先按各自分类过滤，再聚合显示；聚合气泡的分类取最高严重级别（`BridgeBalloonKind`）
对应那条 note 的分类。

`WinFormsUiBridge.ShowBalloon` 在投递后调用 `CheckBalloonAllowed(category)`：先读
`BridgeSettings.ShowBalloonNotifications`，再读 `BridgeSettings.IsBalloonCategoryEnabled(category)`
（总开关关闭则所有分类为 false）。不允许时只写 DEBUG 日志并返回，不调用 `ShowBalloonTip`：
总开关关闭写 `右下角弹窗通知已关闭，跳过气泡通知。`；分类关闭写
`弹窗设置中「<分类显示名>」已关闭，跳过气泡通知。`。被跳过的只是气泡；实际发送/复制提示词、
写日志、更新托盘菜单状态、扩展 popup 与「最近错误」都不受影响。

`TrayApplicationContext.ShowTraySettings()` 打开对话框时传入当前设置快照；确认后克隆设置、
写入六个布尔值，`SettingsStore.Save` 成功后替换内存中的 `_settings` 并立即生效；失败时只
气泡/日志告警且不改当前值。保存成功日志记录总开关与五个分类的开关状态及 `changed`。
分类与总开关只属于托盘助手：不经过 WebSocket，不保存在扩展存储里，扩展设置页也不显示它们。
托盘助手未运行或扩展未连接时仍按 `settings.json` 中的值工作；0.2.0 扩展可能仍会发送
`set-notifications`，0.3.0 起助手按“未知 type 忽略”。

## 扩展与助手版本不一致提示（0.4.3）

Edge 加载的是安装目录/解压目录里的扩展副本；替换安装目录里的文件后，已加载的扩展不会
自动热重载。`hello.version`（扩展版本）与 `ready.version`（助手版本）因此也被用于双向提示，
不新增消息类型、不拒绝握手、不阻塞收发。

- 助手侧：`BridgeWebSocketServer.HelloedClientVersions` 暴露已 hello 客户端的去重版本；
  `TrayApplicationContext.ComputeVersionMismatch` 用 `BridgeVersion.Compare`（三段数字，
  忽略 `-`/`+` 后缀）判断每个版本。旧扩展在托盘菜单状态行显示琥珀色的
  `已连接扩展 0.4.2 · 请重新加载扩展`，较新的扩展显示 `请升级托盘助手`；tooltip 同步提示。
  `MaybeAnnounceVersionMismatch` 在启动提示结束后按“扩展版本”去重：同一助手会话内每个
  不一致版本只写一次 WARN、弹一次「提醒与警告」气泡（若该分类或总开关关闭则只留状态行与日志）。
  版本对齐后状态行恢复，若之后又出现新的不一致版本仍会单独提示一次。
- 扩展侧：`status.js` 提供纯函数 `compareVersions` / `versionMismatchNotice`；弹窗与设置页
  在 connected 且有 `serverVersion` 时渲染黄色「版本不一致」提示条。扩展较旧时显示
  「重新加载扩展」按钮（调用 `chrome.runtime.reload()`）；扩展较新时提示升级托盘助手且不显示
  会误导的重新加载按钮；版本相同/尚未 ready/断开后自动隐藏。旧版扩展没有该 UI，但助手侧
  仍能提示。

## 断线重连与托盘重启（0.4.6）

- 扩展 `service-worker.js` 在 WebSocket 断开/心跳超时后按指数退避重连：`0.6s → 1.2s → 2.4s → 4s`
  （上限 4 秒，±15% 抖动，连接成功即重置）。0.4.5 及以前上限为 30 秒：退出托盘期间重试次数
  很快升到上限，再启动托盘时下一次重试可能还在近 27–30 秒后，用户会以为「一直正在重连」而
  手动点「重新连接」。
- 0.4.6 起 popup/设置页每秒轮询 `UI_GET_STATE` 时，如果当前断线且没有进行中的连接/退避定时器，
  worker 会立即 nudge 一次重连（`RECONNECT_UI_NUDGE_MIN_MS = 1200`，避免托盘未启动时空转）。
  于是重启托盘后打开弹窗通常 1–2 秒自动恢复；不打开弹窗时纯定时器也在 4 秒上限内重试。
  `chrome.alarms` 每 30 秒兜底、手动「重新连接」按钮与协议均不变。
- 回归：隔离 Edge E2E **T22** 把 mock 助手停到 `attempt≥6`（弹窗显示「未连接，自动重试中」），
  再在同一端口/令牌恢复，**不点任何按钮**，断言 6 秒内自动 `hello` 并回到「已连接」；0.4.6
  实测约 1.9 秒（0.4.5 探针约 26.9 秒）。隔离 Edge 套件 27 项。

## 鼠标侧键全局快捷键（0.5.0）

- 键盘热键仍走 `RegisterHotKey`；鼠标 `Mouse4`（XBUTTON1，后退侧键）/ `Mouse5`（XBUTTON2，前进侧键）
  由 `HotkeyManager` 安装的 `WH_MOUSE_LL` 低级鼠标钩子处理。`HotkeySpec` 增加 `MouseButton`
  （0=键盘，1/2=侧键）与 `IsMouse`，`HotkeyParser` 接受裸侧键或带任意修饰键的组合，并把
  `XButton1/2`、`MouseBack/Forward`、`MouseSide1/2`、`SideButton1/2`、`侧键1/2` 规范化为
  `Mouse4`/`Mouse5`；键盘热键「至少一个修饰键」规则不变。
- 钩子按「侧键 + 当时确切修饰键」匹配（`Mouse4` 与 `Ctrl+Mouse4` 是两个不同绑定）；命中时吞掉
  该次 XBUTTON 的 down 与 up（避免浏览器同时后退/前进），再 `PostMessage` 给隐藏热键窗口走原
  `Pressed → StartTrigger`；未绑定侧键或不匹配的修饰键原样透传。重复侧键绑定在对话框和
  `HotkeyManager.Apply` 双层拒绝；键盘与鼠标热键可共存。仅在有鼠标绑定或录制期间安装钩子，
  无绑定时自动卸载。
- 录制：`HotkeyEditorDialog` 开始录制时调用 `HotkeyManager.TryBeginMouseCapture`，钩子捕获下一次
  XBUTTON1/2（含当时 Ctrl/Alt/Shift/Win）并优先于已绑定热键——只录入、不触发；取消/失焦/清空/
  恢复默认/保存/关闭都会 `EndMouseCapture`。`HotkeyCaptureBox` 的键盘录制链路不变。
- 验证：单元测试覆盖解析/别名/组合/录制 helper/重复校验（共 97 项：95 passed + 2 skipped）；固定
  集成测试 `mouse-hotkey`（第 8 项）验证真实 `Apply` 注册、合成 XBUTTON1 调用真实钩子回调的吞键与
  触发、裸 Mouse4 透传、重复拒绝与录制钩子可用；本地 `HotkeyMouseProbe` 用 `SendInput` 注入真实
  XBUTTON1/2 + 第二个测试钩子观察透传，14/14 通过（含 Ctrl+Mouse4、录制 Mouse4 / Ctrl+Mouse5、
  取消/关闭后行为）。详见 `bridge/README.md` §4.2/§13.4 与 `bridge/tests/integration-evidence.txt`。

## 测试与持续集成

- **核心/单元测试**：`bridge/tests/FushiStudyBridge.Tests`（自包含运行器，零第三方依赖）；
  非 LIVE 时 97 项（95 passed + 2 skipped）；LIVE 只读测试需要 Fushi 正在播放带字幕的视频。
- **固定集成测试**：`bridge/tests/FushiStudyBridge.IntegrationTests`（WinForms + 真实
  `TrayApplicationContext`/WebSocket + 发布 exe/`FakeFushiCli`/`WM_HOTKEY`）：
  `version-compare` 版本比较；`chrome-border-color` 验证 DWM 边框色为 #F5F6FA 的 COLORREF
  而不是 `DWMWA_COLOR_NONE`；`header-edge-pixels` 渲染真实 `DialogHeaderPanel`，断言渐变首行/首列
  不暗且与第二行/列同色（防 0.4.4 及以前的抗锯齿暗线回归）；`mouse-hotkey` 验证 Mouse4/Ctrl+Mouse5
  注册、真实钩子回调吞 XBUTTON1 并触发、精确修饰键匹配、重复拒绝与录制捕获；`icon-assets` 检查 `extension/assets/icons` 与
  `TrayIconFactory.RenderBitmap` 逐像素一致；`version-mismatch-ui` 验证旧/同/新三种版本下的
  托盘状态行、tooltip、WARN 只提示一次；`popup-settings-save` 三轮真实保存与主/分类控件联动；
  `category-gates` 在发布 exe 上用 `WM_HOTKEY` 验证关闭发送结果/警告/错误/总开关时的跳过日志与
  实际行为。需先 publish exe，命令见 `bridge/README.md` §13.1。
- **扩展测试**：`tests/*.test.js` 纯 Node 单元/契约/静态测试（85 项）；`tests/browser/run.mjs` 在隔离
  Edge headless profile 中跑端到端（27 项，含 T21 版本不一致提示条/按钮/对齐后隐藏、T22 托盘重启
  自动重连）；`tools/package.mjs` 零依赖打包。
- **CI** `.github/workflows/ci.yml`：`bridge` 任务依次运行版本一致性检查、构建、核心测试、
  publish、固定集成测试与联合端到端；`extension` 任务运行语法/单元/契约测试、打包、校验 zip
  与源码逐文件 SHA-256 一致，并在解压后的包内运行完整隔离 Edge 套件。
- **版本维护**：`node scripts/version.mjs check` 校验代码、配置、测试与当前文档的版本引用；
  `node scripts/version.mjs set x.y.z` 批量更新当前版本号（历史 CHANGELOG、证据与
  `bridge/README.md` 人工核对）。CI 在构建前执行 `check`。
