# 合规、隐私与使用边界

> 最后更新：2026-12-21（v0.5.0）  
> 本文是 [README](../README.md) 与 [SECURITY.md](../SECURITY.md) 的补充；如有不一致，以 README 的许可声明与 MIT LICENSE 文本为准。

## 1. 项目定位

Fushi Study Bridge（下称“本项目”）是一个**非官方、个人学习用途的本地辅助工具**，包含：

- Windows 托盘助手（读取本机 Fushi 的只读播放状态，生成提示词）；
- Edge / Chromium 扩展（将提示词写入你已登录的 DeepSeek 网页输入框并发送）。

本项目与 **Fushi、DeepSeek、Microsoft Edge / Microsoft** 及其关联公司**没有任何关联**，未获其授权、赞助、认可或背书。Fushi、DeepSeek、Microsoft Edge 等名称、标识、界面及内容归各自权利人所有。

## 2. 不会做的事

- **不修改 Fushi**：不写 Fushi 安装目录、`shujuku`、`fushi.db`、字幕文件或设置；不注入代码、不替换文件、不控制 Fushi 播放器；只调用只读子命令 `fushi_cli.exe video player --json --no-launch`。
- **不绕过访问控制**：不读取、不填写、不提交账号、密码、验证码或 Cookie；不绕过登录、人机验证、付费墙、地区限制或频率限制；不直接调用 DeepSeek 的未公开接口，不伪造请求。
- **不批量/无人值守操作**：没有后台轮询；只有你按热键、点托盘菜单或扩展 popup 的按钮时，才读取当前字幕并发一条提示词。没有要你手动登录以外的自动登录机制。
- **不收集遥测**：不向作者、开发者或任何第三方服务器发送使用数据。助手与扩展之间只通过 `127.0.0.1` 回环 WebSocket 通信；唯一的内容接收方是你自己浏览器里已登录的 `chat.deepseek.com` 页面。
- **不随项目分发第三方内容**：仓库与 Release 不包含 Fushi 的程序、数据库、视频、字幕，也不包含 DeepSeek 的账号或回答；测试音视频/字幕均为合成 fixture 或已脱敏的统计输出。

## 3. 数据流与数据清单

| 数据 | 位置 | 说明 |
|---|---|---|
| 当前字幕与上下文 | 本机内存 | 由 Fushi 只读 CLI 返回的 `cue` 与字幕文件只读解析；按热键时才读取 |
| 拼好的提示词 | 本机内存 → 回环 WebSocket → 你已登录的 DeepSeek 页面 | 不会上传到作者或第三方服务器 |
| `settings.json`（port、配对 token、热键、提示词模板、弹窗通知总开关与五个分类开关等） | `%LOCALAPPDATA%\FushiStudyBridge\settings.json` | 只存在本机；请勿分享（token 是本地配对密钥） |
| 日志 | `%LOCALAPPDATA%\FushiStudyBridge\logs\bridge.log` | 不含字幕正文、prompt 正文和 token；可能包含字幕文件名与字符数等元数据。分享日志前请自行检查/脱敏 |
| 扩展的配对地址与设置 | `chrome.storage.local`（Edge 扩展隔离存储） | 包含回环配对地址（含 token）；不读取 Cookie/密码/浏览历史 |
| 弹窗通知开关（总开关 + 发送结果 / 操作成功提示 / 提醒与警告 / 失败与错误 / 启动提示） | 仅助手 `settings.json` 的 `showBalloonNotifications` 及五个 `showBalloon*` 分类布尔值 | 只在本机托盘菜单「弹窗设置」中修改与保存；只影响是否显示右下角气泡，不进入浏览器扩展、不经过 WebSocket，也不包含任何账号/字幕内容 |
| 剪贴板 | 本机 | 仅当你触发且扩展未连接时，把提示词放进剪贴板；以及“复制配对地址”菜单动作 |
| 公开测试证据 | 仓库 `*tests*`、`docs/` | 本机用户名、绝对路径和真实字幕文件名已用占位符替换；不含 token 或真实账号信息 |

## 4. 用户责任

使用本项目时，你应确保：

1. 你使用的是自己有权访问的 Fushi 安装、视频、字幕与 DeepSeek 账号；
2. 你遵守 Fushi、DeepSeek、Microsoft Edge 的服务条款、可接受使用政策以及你所在地区的法律法规；
3. 你不把本项目用于批量抓取、自动刷量、垃圾信息、绕过限制/付费墙、账号租售、传播侵权或违法内容等用途；
4. 你对发送给 DeepSeek 的内容负责——提示词会包含当前字幕与上下文，可能受版权保护；
5. 你理解 DeepSeek 生成的翻译、语法解释、例句可能不准确，需自行核对；AI 输出不构成专业建议。

本项目按“现状”提供，不提供任何明示或默示担保，详见 [LICENSE](../LICENSE)。如果所在平台或地区的规则不允许此类自动化辅助，请勿使用。

## 5. 版权与第三方商标

- 本项目原创源码与文档以 [MIT License](../LICENSE) 发布。
- 发布 exe 内含 .NET 6 运行时（Microsoft，MIT）；详见 [THIRD_PARTY_NOTICES.md](../THIRD_PARTY_NOTICES.md)。
- 界面图标使用运行时绘制的矢量图形或 Windows 自带的 Segoe Fluent Icons / Segoe MDL2 Assets 字形，**不随仓库分发字体文件**。
- 扩展没有第三方 npm 运行时依赖。
- 截图中的 UI 为本项目原创界面或本地 mock；不含 Fushi、DeepSeek 或第三方的专有素材。

## 6. 安全披露

请勿在公开 Issue 中粘贴 token、`settings.json` 原文、未脱敏日志、字幕正文或个人信息。发现安全问题请使用 GitHub 的私密漏洞报告（仓库 → Security → Report a vulnerability）；详见 [SECURITY.md](../SECURITY.md)。

## 7. 下架/更正请求

如果你是权利人并认为仓库中某段内容（名称、链接、截图或引用）需要更正或移除，请通过 GitHub Issue 或 Security 私密报告说明具体位置；我们会尽快核实处理。
