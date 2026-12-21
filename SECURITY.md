# Security Policy

## Supported versions

| Version | Supported |
|---|---|
| 0.4.x | ✅ |
| < 0.4.1 | 建议升级（不再单独维护） |

## Reporting a vulnerability

请不要在公开 Issue 中粘贴任何敏感信息：配对 token、`settings.json` 原文、未脱敏的 `bridge.log`、字幕正文、DeepSeek 账号信息或带个人路径的截图。

请优先使用 GitHub 的私密漏洞报告：

1. 打开本仓库的 **Security** 标签页；
2. 点击 **Report a vulnerability**（GitHub Security Advisories）；
3. 描述复现步骤、影响范围与版本（当前 `v0.4.1`）。

如果私密报告不可用，可以开一个**不含敏感信息**的 Issue，仅说明“存在安全问题，需要私密联系渠道”。请给我们合理的时间在公开细节前修复。

## Scope

本项目安全相关的关注点：

- 回环 WebSocket（仅 `127.0.0.1`、带随机 token）的认证/握手与边界；
- 扩展权限与最小权限（`storage`, `tabs`, `alarms`, `scripting`；host 仅 `https://chat.deepseek.com/*`）；
- 不读取 Cookie/密码/历史，不绕过登录或验证码；
- 日志不写入字幕正文、提示词正文或 token；
- 发布包与校验和、依赖与压缩包完整性；
- 任何可能把本地数据发送到非预期地址的问题。

## Local data handling

- 设置、配对 token 与日志保存在 `%LOCALAPPDATA%\FushiStudyBridge\`；扩展配置保存在浏览器扩展隔离存储。
- 助手↔扩展只通过 `127.0.0.1` 回环 WebSocket 通信；没有遥测。
- 更多数据流说明见 [docs/compliance.md](docs/compliance.md)。
- 公开仓库中的日志/测试输出已做脱敏（本机用户名、绝对路径与真实字幕文件名替换为占位符）。

## Disclosure

修复后会发布新版本，并在 Release Notes/CHANGELOG 中致谢（如你愿意）。感谢负责任的披露。
