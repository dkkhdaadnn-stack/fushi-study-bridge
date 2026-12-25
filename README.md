# Fushi Study Bridge

[![Latest release](https://img.shields.io/github/v/release/dkkhdaadnn-stack/fushi-study-bridge?label=release&color=2f527a)](https://github.com/dkkhdaadnn-stack/fushi-study-bridge/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-2f527a.svg)](LICENSE)
![Platform: Windows x64](https://img.shields.io/badge/platform-Windows%20x64-2f527a)

**在 Fushi 里看日语视频时，按一下热键，当前字幕和上下文就变成一份日语精读提示词，自动发给 DeepSeek 网页版。**

它会请 DeepSeek 做翻译、语法拆解、词汇讲解、语感说明，并给出同类例句——你继续看视频，它负责把这一句讲透。

Windows 托盘助手 + Edge 浏览器扩展。只读 Fushi、只在本机通信、只在你按热键时工作；不会修改 Fushi 的书库、设置或字幕文件。

> 非官方项目，与 Fushi、DeepSeek、Microsoft 无关联。请只处理你有权访问的内容，并遵守相关服务条款。

![托盘右键菜单](bridge/tests/TrayMenuProbe/tray-menu-preview-hover.png)

## 它能做什么

- **一键送字幕**：`Ctrl+Alt+G` 发送当前句 + 前后各一句；`Ctrl+Alt+Shift+G` 只发当前句。
- **提示词自己定**：托盘菜单「自定义提示词」里可以改模板，并用示例字幕实时预览。
- **快捷键自己定**：可直接录制组合键；`Ctrl+Z` 这类编辑快捷键也可以。
- **鼠标侧键也能当快捷键**：`Mouse4`（后退侧键）与 `Mouse5`（前进侧键）可分别绑定两个动作，可单独使用或搭配 Ctrl / Alt / Shift；在「自定义快捷键」里点「录制…」后直接按侧键即可录制。绑定后按侧键会发送对应字幕，并不会同时触发浏览器的后退/前进；未绑定的侧键照常使用（0.5.0）。
- **三个窗口一套清爽界面**：自定义提示词、自定义快捷键、弹窗设置都使用圆角卡片、品牌横幅和清晰的保存/提示状态；提示词为空时就地提醒，长文本可拖动细滚动条或滚轮查看，高 DPI 下布局完整；窗口四周、标题栏下方与品牌横幅左侧都不再有深色细线（0.4.4 修外框、0.4.5 修渐变横幅首行/首列抗锯齿暗边）。
- **图标统一**：浏览器扩展的弹窗、设置页和工具栏图标，与托盘助手、对话框标题栏共用同一枚「深蓝圆底 + 金环 + 白色 F」徽标；由助手同一套绘制代码导出，不再使用早期的蓝紫上传箭头方块图标。
- **版本不一致会提醒**：Edge 不会自动刷新已加载的扩展时，助手会从握手版本发现不一致——托盘菜单状态行变琥珀色、tooltip 说明、首次弹一次提醒气泡；扩展弹窗与设置页也会显示黄色「版本不一致」条，扩展较旧时可直接点「重新加载扩展」，扩展较新时则提示升级托盘助手。
- **通知可以关，也能按类型细化**：托盘菜单「弹窗设置」里有总开关，以及「发送结果」「操作成功提示」「提醒与警告」「失败与错误」「启动提示」五个分类开关；保存后立即生效。关闭某类只跳过该类右下角气泡，实际发送/复制、日志与配对不受影响。这些设置只待在托盘助手里，不放进浏览器扩展。
- **不掉链子**：扩展没连上时，完整提示词会自动复制到剪贴板，可手动粘贴。
- **退出托盘再启动会自动连回**：断线重试上限缩短为 4 秒；打开扩展弹窗/设置页时若仍断线会立刻触发一次重试（每 1.2 秒最多一次）。重启托盘后约 1–2 秒自动恢复「已连接」，不用再手动点「重新连接」（0.4.6）。
- **安静、本地**：没有遥测，没有后台轮询；不读 Cookie / 密码，不绕过登录或验证码。

![自定义提示词窗口](bridge/tests/PromptDialogProbe/dialog-preview.png)

![自定义快捷键窗口](bridge/tests/HotkeyDialogProbe/hotkey-dialog-preview.png)

![弹窗设置（总开关 + 按通知类型开关）](bridge/tests/TraySettingsProbe/tray-settings-preview.png)

![浏览器扩展弹窗（与托盘统一的 F 徽标）](extension/tests/browser/artifacts/popup-connected.png)

![版本不一致提示（扩展较旧时显示重新加载扩展按钮）](extension/tests/browser/artifacts/popup-version-mismatch.png)

## 下载

从 [Releases](https://github.com/dkkhdaadnn-stack/fushi-study-bridge/releases/latest) 下载：

| 文件 | 说明 |
|---|---|
| **`fushi-study-bridge-v0.5.0.zip`** | 完整包（推荐）：托盘助手、扩展、文档和源码 |
| `FushiStudyBridge.exe` | 只想要托盘助手：.NET 6 自包含单文件（Windows x64，约 131 MiB，无需另装 .NET） |
| `fushi-study-bridge-extension-v0.5.0.zip` | 只要 Edge 扩展 |
| `SHA256SUMS.txt` | 上述文件的 SHA-256 校验和 |

> 托盘助手 exe 超过 GitHub 普通仓库 100 MiB 的单文件上限，所以只放在 Release 附件里；仓库里是源码、文档和测试。

## 快速开始

### 1. 安装托盘助手

解压完整包，在解压后的根目录打开 PowerShell：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\install.ps1
```

脚本会把程序装到 `%LOCALAPPDATA%\Programs\FushiStudyBridge\` 并启动它。如果只下载了 exe，也可以把它放到桌面/下载这类普通目录直接运行；**不要**从低完整性/沙箱目录直接运行。

> Windows 11 可能把新图标收进任务栏右下角的 `^` 面板里，点开就能看到 F 图标。

### 2. 加载 Edge 扩展

打开 `edge://extensions` → 开启「开发人员模式」→「加载解压缩的扩展」→ 选择安装目录里的 `extension\` 文件夹。

### 3. 配对

点任务栏 `^` → 右键 F 图标 →「复制配对地址」→ 粘贴到扩展设置页 →「保存并重连」。扩展角标变成 `ON` 就好了。托盘右键菜单里的「弹窗设置」可以开关右下角通知，并按发送结果、操作成功、提醒/警告、失败/错误、启动提示分别选择是否弹出气泡。

### 4. 开始使用

在 Edge 打开并登录 `https://chat.deepseek.com`；在 Fushi 里打开带文本字幕的视频，让字幕显示出来，然后按：

| 快捷键 | 作用 |
|---|---|
| `Ctrl+Alt+G` | 当前句 + 前/后各 1 句 |
| `Ctrl+Alt+Shift+G` | 仅当前句 |

也可以在托盘菜单里手动触发，或者到「自定义快捷键」里换一个顺手的组合。

> 支持外挂 SRT/ASS、内封文本字幕，以及 Fushi 中已 OCR/ASR 成文本的字幕；不支持未 OCR 的图形字幕和硬字幕。

## 环境要求

- Windows 10 / 11 x64（在 Windows 11 上实测）
- Microsoft Edge 或 Chromium 内核浏览器（Manifest V3；已验证 Edge 159）
- Fushi（已验证 3.4.2 的只读 CLI）
- 一个你自己登录的 DeepSeek 网页账号

## 安全与合规

- **只读 Fushi**：只调用 `fushi_cli.exe video player --json --no-launch`，不写 Fushi 的数据、设置或字幕文件。
- **只在本机通信**：托盘助手和扩展走 `127.0.0.1` 回环 WebSocket，用随机 token 配对；只有你按热键时才读取并发送当前字幕。
- **不绕过限制**：不读取账号密码或 Cookie，不绕过登录、验证码、付费墙或频率限制，不做批量抓取或刷量。
- **不收集数据**：没有遥测，不向作者或第三方服务器上传数据；日志不写字幕正文、提示词正文或 token（可能含字幕文件名，分享前请检查）。
- 请仅用于个人学习，遵守 Fushi、DeepSeek、Edge 的服务条款与当地法律；DeepSeek 的回答仅供参考。

更完整的说明见 [合规、隐私与使用边界](docs/compliance.md) 和 [SECURITY.md](SECURITY.md)。发现问题请通过仓库的 Security → Report a vulnerability 私密报告；**不要在公开 Issue 里粘贴 token、日志原文或字幕内容**。

## 测试与文档

- 测试与 CI：托盘助手 **95 passed + 2 skipped**（97 项，LIVE 只读测试需 Fushi 正在播放视频）、固定集成测试 **8 项**（版本比较、DWM 边框底色、横幅首行/首列像素、鼠标侧键热键、版本提示、弹窗保存三轮、分类门控、图标逐像素同源）、扩展 **85/85** 单元/契约测试 + **27/27** 隔离浏览器测试（含 T22 托盘重启自动重连）、联合端到端 **13/13**。`.github/workflows/ci.yml` 每次推送/PR 自动运行构建、版本一致性检查、上述测试、扩展打包校验与解压后浏览器套件。测试输出与证据已脱敏，保存在 `bridge/tests/`、`extension/tests/` 和 `tests/joint/`。
- 托盘助手细节（构建、设置、字幕、协议）：[bridge/README.md](bridge/README.md)
- 扩展安装、DOM 策略与权限：[extension/README.md](extension/README.md)
- 架构与通信协议：[docs/architecture.md](docs/architecture.md) · [docs/protocol.md](docs/protocol.md)
- 更新记录：[CHANGELOG.md](CHANGELOG.md) · 参与贡献：[CONTRIBUTING.md](CONTRIBUTING.md) · 第三方声明：[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)
- 从源码构建：见 [bridge/README.md「3. 构建与发布」](bridge/README.md#3-构建与发布)。仓库不提交 exe，`bridge/publish/` 是本地构建输出。

## License

本项目原创代码与文档以 [MIT License](LICENSE) 发布。第三方组件与商标归各自权利人，详见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。

## 致谢

感谢 **Fushi** 日语学习工具，全平台沉浸式语言学习平台https://github.com/hajisensai/Fushi
