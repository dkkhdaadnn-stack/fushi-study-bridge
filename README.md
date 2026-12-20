# Fushi Study Bridge

[![Latest release](https://img.shields.io/github/v/release/dkkhdaadnn-stack/fushi-study-bridge?label=release&color=2f527a)](https://github.com/dkkhdaadnn-stack/fushi-study-bridge/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-2f527a.svg)](LICENSE)
![Platform: Windows x64](https://img.shields.io/badge/platform-Windows%20x64-2f527a)
![.NET 6 self-contained](https://img.shields.io/badge/.NET-6%20self--contained-2f527a)
![Edge Manifest V3](https://img.shields.io/badge/Edge-Manifest%20V3-2f527a)

**在 Fushi 里看日语视频时，按一次热键，把当前字幕（默认带前后各一句）变成日语精读提示词，自动送进已登录的 DeepSeek 网页——翻译、语法拆解、词汇、语感、例句一次到位。**

Windows 托盘助手 + Edge/Chromium 扩展。**只读 Fushi、只在本机通信、只在按热键时触发**；不修改 Fushi 本体、书库、设置或字幕文件。

[⬇️ 下载最新 Release](https://github.com/dkkhdaadnn-stack/fushi-study-bridge/releases/latest) · [最快上手](#1-最快上手) · [工作原理](#3-为什么不修改-fushi-也能做到) · [配置](#4-配置) · [测试与证据](#5-测试结果与证据) · [合规与使用边界](#8-合规与使用边界) · [English](#english)

> **非官方项目**，与 Fushi、DeepSeek、Microsoft 无关联，也未获其背书。请仅用于个人学习，并遵守相关服务条款与版权规定；使用前请读[合规与使用边界](#8-合规与使用边界)。

![托盘右键菜单（悬停状态）](bridge/tests/TrayMenuProbe/tray-menu-preview-hover.png)

## 下载与版本

- 当前版本 **v0.1.0**（2026-12-20）；Windows 10/11 x64（在 Windows 11 上实测）。
- [Releases](https://github.com/dkkhdaadnn-stack/fushi-study-bridge/releases/latest) 提供：
  - **`fushi-study-bridge-v0.1.0.zip`** — 完整包（托盘助手 exe、扩展、文档、源码、测试；推荐）
  - **`FushiStudyBridge.exe`** — 单独的托盘助手（.NET 6 自包含单文件，约 130.7 MiB，无需另装 .NET）
  - **`fushi-study-bridge-extension-v0.1.0.zip`** — 单独的 Edge 扩展
  - **`SHA256SUMS.txt`** — 以上文件的 SHA-256 校验和
- 仓库保存源码、文档、测试证据与小体积扩展 zip；约 131 MiB 的 exe 超出 GitHub 普通 Git 的 100 MiB 单文件限制，只放在 Release 附件中。
- 已验证：托盘助手 **95/95** 测试、扩展 **83/83** 单元测试 + **25/25** 隔离浏览器测试、联合端到端 **13/13**；并在已登录的真实 DeepSeek 网页完成过实况发送。

> 版本验证基于 Windows 11 x64、.NET 6、Edge 159、Fushi 3.4.2（只读 CLI）。真实 DeepSeek DOM 可能改版；自动化测试默认使用本地 mock 页面。

---

## 1. 最快上手

### A. 安装托盘助手

1. 到 [Releases](https://github.com/dkkhdaadnn-stack/fushi-study-bridge/releases/latest) 下载
   **`fushi-study-bridge-v0.1.0.zip`**（完整包）并解压到任意普通目录，例如
   `C:\path\to\fushi-study-bridge`。也可以只下载 `FushiStudyBridge.exe` 和扩展 zip。
2. 在解压后的根目录打开 PowerShell，执行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\install.ps1
```

脚本会：

1. 把 `FushiStudyBridge.exe` 和扩展源码复制到
   `%LOCALAPPDATA%\Programs\FushiStudyBridge\`；
2. 启动托盘助手（托盘出现蓝底金环 + 白色 F 图标）。

- **从源码运行**：先在 `bridge` 目录构建并 publish（见[开发/重新构建](#开发重新构建)），
  生成 `bridge\publish\FushiStudyBridge.exe`，再运行上面的安装脚本。仓库本身不存放
  约 131 MiB 的 exe，请从 Release 下载或自行构建。
- **不要从低完整性目录直接运行**：如果 exe 所在目录带有低完整性标签（某些代理/沙箱
  工作区，`icacls` 显示 `Low Mandatory Level`），Windows 会以低完整性级别启动它，
  导致无法写入 `%LOCALAPPDATA%` 日志、也无法注册托盘图标（表现是进程在运行但托盘
  没有图标、日志不更新）。请使用 `install.ps1` 安装后的
  `%LOCALAPPDATA%\Programs\FushiStudyBridge\FushiStudyBridge.exe`，或把 exe 复制到
  桌面/下载等普通目录后再运行。

### B. 加载浏览器扩展（需要手动做一次）

1. 把 `extension/dist/fushi-study-bridge-extension-v0.1.0.zip` 解压
   （zip 顶层是 `fushi-study-bridge-extension/`，`manifest.json` 在它里面）。
   `install.ps1` 也会把可加载的扩展目录复制到
   `%LOCALAPPDATA%\Programs\FushiStudyBridge\extension\`，可以直接用这份。
2. Edge 地址栏打开 `edge://extensions` → 打开「开发人员模式」。
3. 点「加载解压缩的扩展」→ 选择 `fushi-study-bridge-extension` 文件夹。
4. 首次安装会自动打开扩展设置页；没有弹出就点工具栏的扩展图标 →「设置」。

### C. 配对

1. 在任务栏右下角点 **`^`**（显示隐藏的图标），右键 Fushi Study Bridge 的 F 图标
   → **复制配对地址**，得到：
   ```text
   ws://127.0.0.1:47831/ws?token=<随机 token>
   ```
2. 在扩展设置页把地址粘贴到「配对地址」→ 点 **保存并重连**。
3. 扩展工具栏角标变成绿色 **`ON`**，托盘菜单顶部状态显示 **已连接扩展**。
4. 在 Edge 打开 `https://chat.deepseek.com` 并确认已经登录（登录、验证码由你本人完成）。

### D. 开始使用

在 Fushi 中打开带外挂文本字幕的视频，让字幕显示出来，按：

| 快捷键（默认，可在托盘「自定义快捷键…」改） | 作用 |
|---|---|
| `Ctrl+Alt+G` | 当前句 + 前/后各 1 句上下文，自动发到 DeepSeek |
| `Ctrl+Alt+Shift+G` | 只发当前句，不带上下文 |

也可以右键托盘图标，用菜单手动触发这两种发送。

> 如果扩展没有连接，托盘助手会把**完整提示词复制到剪贴板**并气泡提示，
> 可以手动粘贴到 DeepSeek 网页输入框。

---

## 2. 它会发给 DeepSeek 什么？

默认模板如下。**右键托盘图标 →「自定义提示词…」** 可直接在界面里编辑提示词模板。

```text
你是一位细致、耐心的日语精读老师。请结合字幕语境，带我吃透下面这句日语。

作品：{{title}}
播放位置：{{position}}

{{context}}
【当前句】
{{cue}}

请用中文按以下结构讲解：
1. 自然翻译：给出贴合当前语境的自然中文翻译，不要生硬直译。
2. 语法拆解：说明句子结构、词形变化、助词与省略成分。
3. 重点词汇与表达：挑出值得记的单词和固定搭配，标注读音与含义。
4. 易错点与语感：指出容易误解的地方、语气强弱与使用场景。
5. 同类例句：给 2～3 个语感相近的日语例句，并附中文翻译。

如果上面提供了前文或后文，只把它们当作理解当前句的线索，讲解重点始终放在【当前句】上。
```

- `{{title}}` 作品标题；`{{cue}}` 清洗后的当前字幕；`{{position}}` 当前/总时长。
- `{{context}}` 由字幕文件解析的前文/后文块；无上下文时自动省略。
- 当前句始终用 Fushi 返回的 `cue`；上下文仅从 `subtitle` 指向的外挂 SRT/ASS 文件**只读**解析。
- 如果字幕有延迟、时间轴对不上，会按文本匹配最靠近 `positionMs` 的 cue（有测试覆盖）。

### 自定义提示词

托盘菜单里的 **「自定义提示词…」** 会打开一个编辑窗口：

- **提示词模板**：完整控制给 DeepSeek 的提示词，可直接按自己的讲解习惯改写。
- 模板支持 `{{title}}` `{{cue}}` `{{context}}` `{{position}}`；
  窗口下方会用示例字幕实时预览最终提示词、显示字符数。
- 「保存」后**立即生效**，不需要重新配对或重启；「恢复默认模板」会恢复内置模板。
- 也可编辑 `settings.json` 的 `promptTemplate` 后点「重新加载设置」。
- 提示词总长仍受 12000 字符上限保护（超长时自动安全截断）。

![自定义提示词窗口（实际 WinForms 对话框截图）](bridge/tests/PromptDialogProbe/dialog-preview.png)

### 自定义快捷键

托盘菜单的 **「自定义快捷键…」** 会打开快捷键编辑窗口：

- 点「发送当前字幕（带上下文）」或「仅当前句」旁的 **录制…**（或直接点输入框），
  然后按下新的组合键。显示为规范格式（如 `Ctrl+Alt+K`）后点击 **保存** 即可，
  两个热键会立即注销并重新注册生效；不用重启或重新配对。
- 录制至少需要一个 `Ctrl` / `Alt` / `Shift` 修饰键（Win 组合可在 `settings.json` 手写）；
  **单个修饰键也可以**，包括 `Ctrl+K`、`Ctrl+Shift+K`、`Alt+K` 等。`Ctrl+A` / `Ctrl+C` /
  `Ctrl+V` / `Ctrl+X` / `Ctrl+Z` / `Ctrl+Backspace` 等编辑快捷键也能正常录制。
  支持字母、数字、F1–F24、Space、方向键及常用符号键。
- 被 Windows 或输入法全局占用的组合（例如 `Win+L`、`Ctrl+Alt+Del`、`Ctrl+Shift+Esc`、
  `Ctrl+Space` 等）不会到达对话框；遇到这种组合请换一个。
- **清除（禁用）** 或录制时按 Backspace / Delete 可把某个动作留空（禁用），
  仍可用托盘菜单手动触发；两个动作不能使用同一个快捷键。
- **恢复默认快捷键** 还原 `Ctrl+Alt+G` / `Ctrl+Alt+Shift+G`（点击保存后生效）。
- 如果新的组合键已被其他程序占用，会保存设置但气泡提示未生效的项，换一个组合键即可。

![自定义快捷键窗口（实际 WinForms 对话框截图）](bridge/tests/HotkeyDialogProbe/hotkey-dialog-preview.png)

本次修复（单个 Ctrl + 编辑快捷键无法录制）的根因与对照测试见
[`docs/2026-12-20-hotkey-recording-fix.md`](docs/2026-12-20-hotkey-recording-fix.md)。

### 支持范围

支持：外挂 SRT/ASS、内封文本字幕、已在 Fushi 中 OCR / ASR 成文本的字幕。

不支持：未 OCR 的 PGS / VobSub 图形字幕、直接烧进画面的硬字幕（没有可读文本）。

---

## 3. 为什么不修改 Fushi 也能做到

```text
Fushi 视频播放页（外挂字幕正显示当前句）
        │  只读 JSON
        ▼
fushi_cli.exe video player --json --no-launch
        ▲  按热键才启动的短命只读子进程
        │
FushiStudyBridge.exe（托盘助手）
  全局热键 · 字幕清洗 · SRT/ASS 上下文 · PromptBuilder
  WebSocket server: 127.0.0.1:<port>/ws?token=…（仅回环）
        │
        ▼
Edge / Chrome 扩展（Manifest V3）
  background: 连接 WebSocket，选择 chat.deepseek.com 标签页
  content script: 填聊天 textarea（实机为 name="search"）→ Enter / 发送 → 确认已清空
        │
        ▼
已登录的 chat.deepseek.com
```

实机 Fushi `3.4.2-debug.38242` 上验证过：
`video player --json --no-launch` 在选中外挂 `.ja.srt` 时返回
`active / ready / title / positionMs / subtitle / cue`；暂停时也能拿到当前 cue。

### 安全/数据边界

- **只读 Fushi**：只调用 `fushi_cli.exe video player --json --no-launch`；绝不带
  `launch`，不调用任何写入/控制类子命令。
- 不打开或写 `fushi.db`，不写 `shujuku`、字幕文件、Fushi 设置；
  不替换 `app.so`，不注入 DLL，不修改 Fushi 内存。
- 托盘助手只写自己目录 `%LOCALAPPDATA%\FushiStudyBridge\` 的
  `settings.json` 与 `logs\bridge.log`。
- 只在**按热键时**读取并发送一条；没有后台轮询、没有自动上传整集字幕、没有遥测。
- WebSocket 只绑定 `127.0.0.1`，需要随机 token；token 相当于配对密钥，不要外发。
- 扩展权限仅：`storage, tabs, alarms, scripting` + `https://chat.deepseek.com/*`。
  不读 Cookie / 密码 / 剪贴板 / 浏览历史，没有远程网络请求；只通过回环 WebSocket 和
  DeepSeek 标签页 DOM 工作。
- 日志不写字幕正文、prompt 正文、token；只写字符数、文件名等元数据。

更详细的设计见 [`docs/architecture.md`](docs/architecture.md) 与
[`docs/protocol.md`](docs/protocol.md)。

---

## 4. 配置

设置文件默认在 `%LOCALAPPDATA%\FushiStudyBridge\settings.json`，首次启动自动生成：

| 字段 | 默认 | 说明 |
|---|---|---|
| `port` | `47831` | 本机 WebSocket 端口（仅 127.0.0.1） |
| `token` | 随机 32 位 hex | 配对 token，自动生成；如重置需在扩展重新粘贴地址 |
| `fushiCliPath` | `""` | `fushi_cli.exe` 或所在目录；空=自动查找（注册表卸载项等） |
| `hotkey` | `Ctrl+Alt+G` | 带上下文热键；空=禁用 |
| `hotkeyCurrent` | `Ctrl+Alt+Shift+G` | 仅当前句热键；空=禁用 |
| `includeContext` | `true` | 带上下文热键是否真的带前后句；false 时等同仅当前句 |
| `contextBefore` / `contextAfter` | `1` / `1` | 前/后各取几条，0–10 |
| `promptTemplate` | 见上 | 支持 `{{title}}` `{{cue}}` `{{context}}` `{{position}}` |
| `focusDeepSeek` | `false` | 历史保留字段（实际切换行为在扩展设置页里），助手不使用 |

修改设置后在托盘菜单点 **重新加载设置**，不用重启。`fushiCliPath` 为空时助手会按
“显式配置 → 环境变量 → 注册表卸载项 → 常见目录 → PATH”自动查找 `fushi_cli.exe`；
如果自动查找失败，在 `settings.json` 里填入它的完整路径即可。

扩展还有一个选项「发送时切换到 DeepSeek 标签页」（默认开启）。关闭后面板在后台
标签页发送，某些系统可能限制后台焦点，此时可能提示失败但会保留输入框里的提示词。

### 托盘菜单

右键 `^` 展开面板里的 F 图标会打开自绘的圆角菜单：顶部显示应用图标、连接状态（`已连接扩展` / `等待扩展连接` / `服务未启动`）与版本号；发送项右侧显示当前热键徽标，悬停有浅蓝高亮；支持 `↑`/`↓`/`Enter`/`Esc` 键盘操作，点击菜单外自动关闭。

- 发送当前字幕（带上下文）
- 仅当前句
- 复制配对地址
- 重新加载设置
- 自定义提示词…
- 自定义快捷键…
- 退出

![托盘右键菜单（已连接扩展状态）](bridge/tests/TrayMenuProbe/tray-menu-preview.png)

悬停状态与等待扩展连接状态分别见 [`tray-menu-preview-hover.png`](bridge/tests/TrayMenuProbe/tray-menu-preview-hover.png)、[`tray-menu-preview-waiting.png`](bridge/tests/TrayMenuProbe/tray-menu-preview-waiting.png)。

热键冲突/注册失败会写日志并气泡提示，不影响另一个热键和托盘菜单。
同一个热键不会因为按住连发而发送多次（`MOD_NOREPEAT` + 400ms 去抖）。

### 卸载

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\uninstall.ps1
```

只停止/删除助手安装目录。若还想删除 `settings.json`、日志、扩展副本，加 `-PurgeData`；
然后在 `edge://extensions` 手动移除扩展。**不要**对 Fushi 目录做任何卸载。

---

## 5. 测试结果与证据

公开版本验证记录（2026-12-20）：

| 项目 | 结果 | 证据 |
|---|---|---|
| 托盘助手单元/集成测试（含 2 个 LIVE 只读测试） | **95 passed, 0 failed** | [`bridge/tests/test-results.txt`](bridge/tests/test-results.txt) |
| 托盘助手发布 exe 冒烟（真实 exe + WM_HOTKEY 路径） | **ALL CHECKS PASSED** | [`bridge/tests/smoke-results.txt`](bridge/tests/smoke-results.txt) |
| 扩展单元/契约/静态测试 | **83 passed, 0 failed** | 运行：`node --test "tests/*.test.js"` |
| 扩展隔离浏览器测试（Edge 159 headless，25 项） | **25 passed, 0 failed** | [`extension/tests/browser/artifacts/summary.json`](extension/tests/browser/artifacts/summary.json) |
| **联合端到端**（真实发布 exe + 真实扩展 + mock DeepSeek 页面） | **13 项检查全过** | [`tests/joint/artifacts/summary.json`](tests/joint/artifacts/summary.json) |
| 真实已登录 DeepSeek 实况（2026-12-20 12:33） | **ack → result state=sent，收到完整解析回答** | [`docs/2026-12-20-live-dom-hotfix.md`](docs/2026-12-20-live-dom-hotfix.md) |

> 公开仓库中的日志与测试输出已脱敏：本机用户名、绝对路径和真实字幕文件名已替换为占位符，测试计数与断言保持原样。仓库不包含 `settings.json`、配对 token、字幕原文或真实账号信息。

联合端到端验证的实际链路：

```text
发布的 FushiStudyBridge.exe（隔离数据目录 → 临时端口）
  ← 扩展通过 WebSocket 完成 ready / hello
  ← 向隐藏热键窗口发 WM_HOTKEY（走真实热键处理链）
  → 读 fake CLI fixture 的合成字幕 SRT（3 条：前/当前/后）
  → 真实 PromptBuilder → WebSocket → 真实扩展
  → headless Edge 里被 CDP 拦截的 mock chat.deepseek.com 页面
  → 出现第一条 context prompt、又发第二条仅当前句 prompt
```

联调截图（mock 页面，不是真实 DeepSeek）：
[joint-mock-deepseek-after-send.png](tests/joint/artifacts/joint-mock-deepseek-after-send.png)。

复现命令：

```powershell
cd C:\path\to\fushi-study-bridge

# 1. 托盘助手（95 项，包含真实 Fushi CLI 只读 live 测试）
dotnet run --project bridge\tests\FushiStudyBridge.Tests\FushiStudyBridge.Tests.csproj -c Release -- --live

# 2. 扩展单元/契约/语法
cd extension
node --test "tests/*.test.js"
node tests/check-syntax.mjs
node tests/browser/run.mjs

# 3. 联合端到端（需先构建/发布 bridge，见 bridge/README.md）
cd ..
node tests\joint\e2e.mjs
```

**验证边界**：其它自动化浏览器测试与联合测试都在临时 profile 的 headless Edge 中，
用 CDP 拦截出的本地 mock 页面验证；另外在 2026-12-20 12:33 对**真实已登录的
DeepSeek 标签页**做过一次实况热键发送（result state=sent，页面出现解析回答）。
真实 Fushi 的 read-only CLI 已实机验证；联合测试用 fake CLI 固定字幕内容以便可重复。
真实 DeepSeek 页面如果 DOM 再变化，需要更新 `extension/src/content/selectors.js`。

---

## 6. 目录与文档

```text
fushi-study-bridge/
├─ README.md                  ← 本文件
├─ LICENSE                    MIT
├─ SECURITY.md                安全披露与数据边界
├─ CONTRIBUTING.md            贡献指南
├─ CHANGELOG.md               更新记录
├─ THIRD_PARTY_NOTICES.md     第三方组件与商标声明
├─ docs/
│  ├─ architecture.md        架构、数据流、安全边界、失败语义
│  ├─ protocol.md            托盘助手 ↔ 扩展的 WebSocket 协议契约
│  ├─ compliance.md          合规、隐私与使用边界
│  ├─ 2026-12-20-live-dom-hotfix.md   实机 DeepSeek DOM 变化导致的发送失败修复记录
│  └─ 2026-12-20-hotkey-recording-fix.md  单修饰键快捷键录制修复记录
├─ bridge/
│  ├─ publish/                    本地构建输出；exe 走 Release 附件，不入库
│  ├─ src/FushiStudyBridge.Core/    设置、CLI 读取、字幕解析、Prompt、WebSocket、Orchestrator
│  ├─ src/FushiStudyBridge.App/     WinForms 托盘、全局热键、自绘托盘菜单、气泡、剪贴板
│  ├─ tests/                        自包含 Console 测试、冒烟脚本与测试结果记录
│  └─ README.md                     构建、配置、全部字段、限制细节
├─ extension/
│  ├─ manifest.json, service-worker.js, content/, src/, popup/, options/
│  ├─ dist/fushi-study-bridge-extension-v0.1.0.zip  加载用 zip
│  ├─ tests/                        83 个单元/契约测试 + 25 个隔离浏览器测试 + mock
│  └─ README.md                     安装、DOM 策略、权限、测试详情
├─ tests/joint/               真实的 bridge↔扩展联合端到端测试 + 证据
├─ scripts/                   install.ps1 / uninstall.ps1
└─ .github/ISSUE_TEMPLATE/    Issue 模板（隐私提醒）
```

### 开发/重新构建

```powershell
cd C:\path\to\fushi-study-bridge\bridge
dotnet build FushiStudyBridge.sln -c Release
dotnet publish src\FushiStudyBridge.App\FushiStudyBridge.App.csproj -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:DebugType=None -p:DebugSymbols=false -o publish

cd ..\extension
node tools\package.mjs      # 重新生成 dist zip + SHA256SUMS
```

---

## 7. 已知限制与排障

- 真实 DeepSeek 网页已做 live 发送验证（2026-12-20 12:33）；如果以后输入框里出现
  完整提示词但没有发出，可手动按回车，并在扩展 popup 看“最近错误”。
- 必须保持 Edge（加载着扩展）和一个已登录的 DeepSeek 网页可用。没有连接时助手会
  复制 prompt 到剪贴板并提示。
- 选中 **先等待字幕有文字** 再按热键；如果此刻字幕为空/是图形字幕，将弹出
  “当前时刻没有字幕…”提示，不会发送。
- 首次启用后如扩展角标不是 `ON`：打开托盘菜单 → 复制配对地址 → 扩展设置重新粘贴
  保存；看 `%LOCALAPPDATA%\FushiStudyBridge\logs\bridge.log`。
- 想改快捷键：右键托盘图标 →「自定义快捷键…」→ 点「录制…」后按组合键 → 保存。
  也可编辑 `settings.json` 的 `hotkey` / `hotkeyCurrent` 后点「重新加载设置」。
  单个 Ctrl 组合（包括 `Ctrl+A/C/V/X/Z`、`Ctrl+Backspace` 等编辑快捷键）现已可录制；
  `Win+L`、`Ctrl+Space` 等被系统/输入法全局占用的组合无法到达对话框，请换一个。
- **托盘里看不到图标**：先确认运行的是安装后的
  `%LOCALAPPDATA%\Programs\FushiStudyBridge\FushiStudyBridge.exe`，而不是从低完整性/
  沙箱目录直接运行的 exe（低完整性进程无法注册托盘图标）。另外 Windows 11 默认会把新图标
  收进任务栏右下角的 **`^`**（显示隐藏的图标）：点开 `^` 把 Fushi Study Bridge 拖到
  任务栏，或在「设置 → 个性化 → 任务栏 → 其他系统托盘图标」中打开它。
- 扩展队列最多串行；DeepSeek 正在生成时会在扩展里排队等它空闲，不会连点。
  当前不支持取消已排队任务。
- 扩展在 `contenteditable` 兜底路径上对行尾空白的匹配比较宽松；真实 DeepSeek
  现在的聊天 textarea 路径（实机 `name="search"`，旧版也有 `name="user query"`）
  是逐字精确校验。
- 发送失败不会清空输入框，提示词会留在里面，避免丢内容。
- 本版本没有自动更新、开机自启、完整设置页面编辑器（提示词与快捷键有对话框）、遥测或云同步。

详细排障与所有实现细节见 [`bridge/README.md`](bridge/README.md) 和
[`extension/README.md`](extension/README.md)。

---

## 8. 合规与使用边界

**请在使用前阅读。使用本项目即表示你理解并同意以下边界；更完整说明见 [`docs/compliance.md`](docs/compliance.md)。**

- **非官方、无关联**：本项目是个人学习辅助工具，与 **Fushi、DeepSeek、Microsoft Edge / Microsoft** 及其权利人没有任何关联，也未获授权、赞助或背书。相关名称、商标、界面与内容归各自权利人所有。
- **只做本地辅助，不绕过任何访问控制**：只读取本机 Fushi 的只读播放状态与字幕文件，只操作你本人已登录的 DeepSeek 网页输入框；不读取或提交账号密码/Cookie，不绕过登录、验证码、付费墙、地区限制或访问频率限制；不直接调用未公开 API，不做批量抓取、刷量或无人值守发送。
- **只在你的操作下工作**：没有后台轮询；没有遥测，不向作者或第三方服务器上传数据。助手与扩展之间只走 `127.0.0.1` 回环 WebSocket，唯一的内容接收方是你自己的 DeepSeek 网页会话。
- **数据与隐私**：`settings.json`、配对 token 与日志只在本机；token 是本地配对密钥，请勿分享。公开仓库与 Release 不包含用户设置、token、日志原文、字幕或个人信息；测试证据中的本机路径/真实字幕文件名已脱敏。详见 [SECURITY.md](SECURITY.md) 与 [docs/compliance.md](docs/compliance.md)。
- **内容与版权**：请只处理你有权访问的字幕与内容；不要用本项目传播侵权内容、绕过付费内容保护或违反 Fushi、DeepSeek、Edge 的服务条款。Fushi 的视频/字幕、DeepSeek 的回答及任何第三方内容不属于本项目，也不随项目分发。
- **AI 输出仅供参考**：DeepSeek 生成的翻译、语法解释与例句可能有误，请自行核对；不构成专业建议。
- **按“现状”提供**：不提供任何明示或默示担保；因使用或无法使用本项目造成的损失，作者不承担责任。完整条款见 [LICENSE](LICENSE)。
- **不建议的用途**：自动批量发送、账号共享/租售、抓取或出售数据、绕过限制、发布色情/违法内容等。
- 如果你认为某处内容或用法不符合规则，请通过 Issue 或私密安全报告告知，我们会尽快处理。

---

## 9. 许可证与第三方声明

- 本项目原创代码与文档以 **MIT License** 发布，见 [LICENSE](LICENSE)。
- 发布 exe 内含 **.NET 6 Runtime**（Microsoft，MIT 许可）。界面图标为运行时绘制或使用 Windows 自带的 Segoe Fluent Icons / Segoe MDL2 Assets 字形，不随仓库分发字体文件；扩展没有第三方 npm 运行时依赖。
- 完整清单见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
- Fushi、DeepSeek、Microsoft Edge 等名称与商标归其各自权利人；本项目为独立非官方项目。

---

## English

Fushi Study Bridge is an **unofficial** Windows tray app + Edge/Chromium extension that turns the subtitle currently shown in Fushi (with optional surrounding lines) into a Japanese intensive-reading prompt and sends it to your already logged-in DeepSeek chat tab.

- **Read-only on Fushi; loopback-only bridge ↔ extension transport; hotkey-triggered; no telemetry.**
- Download from the [latest release](https://github.com/dkkhdaadnn-stack/fushi-study-bridge/releases/latest) (`fushi-study-bridge-v0.1.0.zip` is the full package).
- The full setup, architecture, tests and compliance notes are in the Chinese README above; start at [Quick start](#1-最快上手) or [docs/architecture.md](docs/architecture.md).
- **Not affiliated with Fushi, DeepSeek, or Microsoft.** Use only with content you are allowed to access and in accordance with the relevant terms and laws.
