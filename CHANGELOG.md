# Changelog

本项目遵循 [Semantic Versioning](https://semver.org/lang/zh-CN/)；日期使用本地日期。下载与校验和见 [Releases](https://github.com/dkkhdaadnn-stack/fushi-study-bridge/releases)。

## [0.3.0] - 2026-12-21

### 变更：通知开关迁移到托盘设置

- **「右下角弹窗通知」从浏览器扩展设置页迁移到托盘助手**：托盘右键菜单新增 **「托盘设置…」**，打开 `TraySettingsDialog`，其中可开启或关闭右下角气泡通知。
- 保存后写回本机 `settings.json` 的 `showBalloonNotifications`（默认 `true`）并立即生效；无需重启或重新配对。关闭时所有 `ShowBalloonTip` 气泡跳过，但日志、托盘菜单状态及扩展 popup / 设置页的「最近错误」仍保留。
- 扩展设置页恢复为只负责配对地址与「发送时切换到 DeepSeek 标签页」；不再显示、保存或发送通知选项。扩展协议删除 `set-notifications`，`fsbSettings.showBalloonNotifications` 不再被读取。
- 协议版本 0.3.0 仅保留 `hello` / `ping` / `pong` / `ack` / `result` / `prompt` / `ready`。0.3.0 助手收到 0.2.0 扩展遗留的 `set-notifications` 时按未知 `type` 忽略，不报错、不改变托盘设置。
- 0.2.0 已保存在 `settings.json` 的 `showBalloonNotifications` 会原样保留，升级后可在「托盘设置…」中修改。

### 升级说明

- 推荐下载 v0.3.0 完整包；或退出托盘助手 → 替换 exe 与 `extension/` → 启动助手 → 在 `edge://extensions` 重新加载扩展。
- 升级后扩展里不再有通知开关，请到托盘菜单 **「托盘设置…」** 修改；旧版 0.2.0 扩展连接 0.3.0 助手仍可用，但它发的通知偏好消息不会再被处理。

### 测试与验证

- 托盘助手：**96 项**中 94 passed + 2 skipped（未启用 `--live`；2 项 LIVE 只读测试需要 Fushi 正在播放视频，本次环境未播放），0 failed；新增托盘设置窗口 `TraySettingsProbe` 与更新后的托盘菜单/设置窗口截图。
- 扩展：**83 passed** 单元/契约/静态测试；隔离 Edge 浏览器测试 **25 passed**（通知开关相关 UI、存储与协议测试已随功能移除）。
- 联合端到端：**13 项检查全过**（真实 0.3.0 发布 exe + 0.3.0 扩展 + 本地 mock DeepSeek）。
- 发布物：exe `137,051,767` 字节，SHA-256 `23e11e394995a4fdfe9cf8b3ed1c11ae6edd052cd09aee593798990dd31918bd`；扩展 zip 更新为 `v0.3.0`；完整包与校验和见 Release 附件。

## [0.2.0] - 2026-12-21

### 新增

- **右下角弹窗通知开关**：扩展设置页新增「右下角弹窗通知」卡片，可开启或关闭托盘助手在屏幕右下角的 Windows 气泡提醒。
- 切换后立即保存，无需重新配对；桌面助手已连接时实时同步，未连接时在下次连接后自动同步。
- 托盘助手将偏好持久化到 `settings.json` 的 `showBalloonNotifications`（默认 `true`）；关闭后跳过所有 `ShowBalloonTip` 气泡，但日志、托盘菜单状态、扩展 popup 与本页「最近错误」仍然保留。
- 协议新增扩展 → 助手消息 `set-notifications`（`enabled: boolean`）；扩展每次（重）连接在 `hello` 后重发当前偏好，助手校验后写回设置。
- 设置页新增通知说明、权限文案和一条「按了热键但没有右下角弹窗提醒」的排障提示。

### 升级说明

- 从 v0.1.0 升级：推荐下载 v0.2.0 完整包；或替换 exe 与 `extension/` 后在 `edge://extensions` 点一次「重新加载扩展」。偏好默认开启，已有用户行为不变。
- 旧版扩展连接 v0.2.0 助手仍可正常使用（不发送该消息时保持助手 settings.json 中的值）；新版扩展连接旧版助手时，旧版会忽略未知的 `set-notifications`，开关会在升级助手后生效。

### 测试

- 托盘助手：**96 项**中 94 passed + 2 skipped（未启用 `--live`；2 项 LIVE 只读测试需要 Fushi 正在播放视频，本次环境未播放）。新增通知偏好设置测试与 WebSocket `set-notifications` 断言。
- 扩展：**84 passed** 单元/契约/静态测试；隔离 Edge 浏览器测试 **26 passed**（新增通知开关关/开、重连重发与 storage 保留断言）。
- 联合端到端：**15 项检查全过**（真实发布 exe + 真实扩展 + 本地 mock DeepSeek；新增“通知开关关闭真实同步并落盘”和“关闭时抑制结果气泡”检查）。
- 发布物：exe `137,049,207` 字节，SHA-256 `f09c183deb4e1a33024f0f6420cecf733703ffd3dbbf02790481f704a123796a`；扩展 zip 名称更新为 `v0.2.0`；完整包与校验和见 Release 附件。

## [0.1.0] - 2026-12-20

首个公开版本。

### 核心功能

- **Windows 托盘助手（.NET 6 自包含、win-x64）**：全局热键、单实例、只读 Fushi CLI、SRT/ASS 文本上下文、可自定义提示词模板、可录制快捷键、本地 WebSocket 服务、本地日志。
- **Edge / Chromium Manifest V3 扩展**：只连接 `127.0.0.1` 回环 WebSocket；把提示词写入已登录的 `chat.deepseek.com` 输入框并发送，串行排队、ack/result 回执与错误提示。
- **两种发送模式**：带前后文（默认 `Ctrl+Alt+G`）与仅当前句（默认 `Ctrl+Alt+Shift+G`）；支持从托盘菜单或扩展 popup 触发。
- **未连接扩展时**：完整提示词自动复制到剪贴板并给出提示，可直接手动粘贴到 DeepSeek。

### 界面与使用体验

- 自绘圆角托盘右键菜单：应用状态头（连接状态/版本）、矢量图标、热键徽标、悬停高亮、「退出」红色警示、↑/↓/Enter/Esc 键盘操作、点击外部关闭。
- 提示词编辑窗口：单一提示词模板输入框 + 示例数据实时预览 + 字符计数 + 恢复默认模板。
- 快捷键录制窗口：支持单修饰键与编辑类快捷键（如 `Ctrl+Z`），冲突或不生效时会提示。
- 自绘蓝底金环白 F 应用图标，同时用于托盘、exe 与快捷方式。
- 托盘图标会出现在 Windows 11 的 `^` 隐藏图标面板；安装说明中给出固定到任务栏的方法。

### 修复与健壮性

- 修复从低完整性/沙箱目录运行 exe 时日志不写、托盘图标不注册的问题说明与安装路径建议（请使用 `%LOCALAPPDATA%\Programs\FushiStudyBridge\` 的安装副本）。
- 移除“附加提示词”功能：提示词只由 `promptTemplate` 生成，减少重复配置；旧 `extraPrompt` 字段会被忽略并在下次保存时移除。
- 移除“打开设置文件夹”托盘菜单项；保存失败提示改为直接显示数据目录路径。
- 修复单个 `Ctrl`/`Alt`/`Shift` 与编辑快捷键在录制框中被提前吞掉的问题（详见 `docs/2026-12-20-hotkey-recording-fix.md`）。
- 针对真实 DeepSeek 输入框变为 `<textarea name="search">` 的 DOM 变化调整选择器与打分逻辑（详见 `docs/2026-12-20-live-dom-hotfix.md`）。
- 提示词单次占位符替换、CRLF/空行清理、12000 字符上限与安全截断；超长上下文优先丢弃，不拆 UTF-16 代理对。

### 测试与验证

- 托盘助手：**95 passed / 0 failed / 0 skipped**（`--live`，含 2 个只读 LIVE 测试）；不带 `--live` 为 93 passed + 2 skipped。
- 扩展：**83 passed** 单元/契约/静态测试；隔离 Edge 浏览器测试 **25 passed**。
- 联合端到端（真实发布 exe + 真实扩展 + 本地 mock DeepSeek）：**13 项检查全过**。
- 真实已登录 DeepSeek 网页完成过实况发送（`ack` → `result state=sent`，页面出现解析回答）；真实 Fushi `3.4.2` 只读 CLI 已实机验证。

### 发布与合规

- 新增 MIT [LICENSE](LICENSE)、[SECURITY.md](SECURITY.md)、[CONTRIBUTING.md](CONTRIBUTING.md)、[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) 与 [docs/compliance.md](docs/compliance.md)。
- 公开仓库及 Release 不含真实账号信息、token、字幕原文/真实字幕文件名、个人路径与用户设置；测试与日志中的本机信息已脱敏。
- Release 附件包含完整包、独立 exe、扩展 zip 与 `SHA256SUMS.txt`。
- README 精简为更易读的入门介绍，并在结尾加入对 Fushi 的致谢。

### 已知限制

见 [bridge/README.md](bridge/README.md)、[extension/README.md](extension/README.md) 的详细说明。

[Unreleased]: https://github.com/dkkhdaadnn-stack/fushi-study-bridge/compare/v0.3.0...HEAD
[0.3.0]: https://github.com/dkkhdaadnn-stack/fushi-study-bridge/releases/tag/v0.3.0
[0.2.0]: https://github.com/dkkhdaadnn-stack/fushi-study-bridge/releases/tag/v0.2.0
[0.1.0]: https://github.com/dkkhdaadnn-stack/fushi-study-bridge/releases/tag/v0.1.0
