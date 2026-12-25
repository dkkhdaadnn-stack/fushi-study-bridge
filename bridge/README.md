# Fushi Study Bridge — Windows 托盘助手与核心库

看 Fushi 视频时按一次全局热键，把当前外挂字幕（可选前后各 N 条）整理成中文日语精读提示词，
通过本机回环 WebSocket 交给 DeepSeek 浏览器扩展自动填入；扩展未连接时把完整提示词复制到剪贴板并气泡提示。

- 通信契约：[`../docs/protocol.md`](../docs/protocol.md)
- 架构与安全边界：[`../docs/architecture.md`](../docs/architecture.md)
- 合规与隐私边界：[`../docs/compliance.md`](../docs/compliance.md)
- 本目录只做只读 Fushi 访问；不写 Fushi 安装目录 / `shujuku` / `fushi.db` / 字幕文件 / Fushi 设置，
  不启动额外 Fushi，不写注册表 Run，不常驻开机，不安装服务。

---

## 1. 交付物

| 路径 | 说明 |
|---|---|
| `publish/FushiStudyBridge.exe` | **最终产物**：.NET 6 自包含单文件 WinExe（win-x64，0.5.0 为 137,098,359 字节，SHA-256 `99d13218a892e6cbecb2f9da4e3cc26a962d242639e342efed5266bbe73642a7`），目标机无需安装 .NET；通过 `ApplicationIcon` 内嵌 `Assets/FushiStudyBridge.ico` |
| `src/FushiStudyBridge.Core/` | 核心类库（net6.0，无第三方 NuGet 依赖）：设置、CLI 发现/读取、字幕解析/上下文、Prompt、热键解析、WebSocket 服务、Orchestrator、日志 |
| `src/FushiStudyBridge.App/` | WinForms 托盘应用（net6.0-windows）：NotifyIcon、菜单、全局热键、剪贴板、气泡、单实例 |
| `tests/FushiStudyBridge.Tests/` | 无外部测试框架的自包含 Console 测试运行器（97 个用例，含 2 个可选实况测试） |
| `tests/FakeFushiCli/` | 测试用假 `fushi_cli`（环境变量切换成功/各类失败/超时/参数回显） |
| `tests/smoke.ps1` | 对**发布产物**的端到端冒烟脚本（Windows PowerShell 5.1+） |
| `tests/test-results.txt` | 0.5.0 非 LIVE 测试输出（95 passed / 0 failed / 2 skipped；LIVE 需 Fushi 正在播放视频） |
| `tests/smoke-results.txt` | v0.1.0 发布产物实机冒烟输出（ALL CHECKS PASSED） |
| `tests/smoke-bridge.log` | 冒烟时应用写出的真实日志（已核对不含字幕原文/token） |
| `tests/smoke-hotkey-conflict.log` | 冒烟第 10 步“重复热键 → 1409 警告但不崩溃”的真实日志 |

> `publish/FushiStudyBridge.exe` 约 131 MiB，超过 GitHub 普通 Git 的 100 MiB 单文件限制：它不随源码仓库提交，请从 [Release](https://github.com/dkkhdaadnn-stack/fushi-study-bridge/releases/latest) 下载，或按下面的“构建与发布”在本地生成。

---

## 2. 环境要求

- Windows 10/11 x64（使用 WinForms + `RegisterHotKey` P/Invoke；`publish` 为 win-x64）。
- 构建：**.NET SDK 6.0.4xx**（本机 6.0.428）。项目 `TargetFramework` 为 `net6.0` / `net6.0-windows`，不使用 net8+，不依赖任何第三方 NuGet 包。
- 运行：自包含发布不需要目标机安装 .NET 6；若改用框架依赖发布，需要 .NET 6 Desktop Runtime。
- Fushi 已安装且正在运行、已打开带字幕的视频（`fushi_cli.exe` 可在安装目录下；例如 `C:\Fushi\fushi_cli.exe`，实际路径因安装位置而异，也可在设置里手动填写）。
- 浏览器扩展使用 [`../extension/`](../extension/)（协议见 `docs/protocol.md`）。

---

## 3. 构建与发布

```powershell
cd C:\path\to\fushi-study-bridge\bridge

# 构建（Core + App + 测试 + FakeFushiCli）
dotnet build FushiStudyBridge.sln -c Release

# 自包含单文件发布（本次成功；会从 NuGet 下载 .NET 6 runtime pack）
dotnet publish src\FushiStudyBridge.App\FushiStudyBridge.App.csproj -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:DebugType=None -p:DebugSymbols=false -o publish
```

本次结果：

- `dotnet build -c Release`：**0 个警告，0 个错误**。
- 自包含单文件发布：**成功**，`publish\FushiStudyBridge.exe`（约 130.7 MiB），只需分发这一个文件。
  - 发布时 NuGet 连通正常，runtime pack 下载成功，因此**没有退回**框架依赖发布。
  - 若在离线环境 runtime pack 不可用，可退回框架依赖发布（目标机需安装 .NET 6 Desktop Runtime）：
    ```powershell
    dotnet publish src\FushiStudyBridge.App\FushiStudyBridge.App.csproj -c Release -r win-x64 `
      --self-contained false -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o publish\framework-dependent
    ```
- `publish/` 下只有 `FushiStudyBridge.exe`（`PublishSingleFile` + `IncludeNativeLibrariesForSelfExtract`）。

> 单文件发布首次启动会把 native 库自解压到 `%TEMP%\.net\...`。受限环境可用标准环境变量
> `DOTNET_BUNDLE_EXTRACT_BASE_DIR` 改到可写目录（普通桌面无需设置）。

---

## 4. 运行

双击 `publish\FushiStudyBridge.exe`。无控制台窗口；托盘出现“蓝底金环 + 白色 F”图标。
第一次启动会生成设置文件、在通知区域显示启动提示（默认热键与配对方式）。

- 默认数据目录：`%LOCALAPPDATA%\FushiStudyBridge\`
  - `settings.json`（UTF-8 无 BOM）
  - `logs\bridge.log`、滚动文件 `logs\bridge.log.1`
- 隔离 / 便携运行（优先级：`--data-dir` > 环境变量 > 默认目录）：
  ```powershell
  FushiStudyBridge.exe --data-dir "D:\some\isolated-dir"
  FushiStudyBridge.exe --data-dir=D:\some\isolated-dir
  $env:FUSHI_STUDY_BRIDGE_DATA_DIR = "D:\some\isolated-dir"; FushiStudyBridge.exe
  ```
- **单实例**：每个数据目录一个 `Local\FushiStudyBridge-<hash>` Mutex（不同数据目录可并行，便于隔离测试）。
  同目录重复启动会提示“已在运行”并退出。
- 不自动开机、不写 `Run` 注册表项、不创建计划任务/服务；退出时注销热键并停止本地服务。

### 4.1 托盘菜单

| 菜单项 | 行为 |
|---|---|
| 顶部状态头（不可点） | 应用图标 + `Fushi Study Bridge` + 版本号；`● 已连接扩展` / `● 等待扩展连接` / `● 服务未启动 · 请查看日志`；扩展版本与助手不一致时变为琥珀色的 `已连接扩展 0.4.2 · 请重新加载扩展` / `已连接扩展 9.9.9 · 请升级托盘助手`，tooltip 同步提示；详见 §4.1.3 |
| 发送当前字幕（带上下文） | 默认 `Ctrl+Alt+G`；`includeContext=false` 时实际只发当前句（`mode=current`） |
| 仅当前句 | 默认 `Ctrl+Alt+Shift+G`；不读字幕文件、不带上下文 |
| 复制配对地址 | 复制 `ws://127.0.0.1:<port>/ws?token=<token>` 到剪贴板并气泡提示；服务未启动时仍复制但提醒 |
| 重新加载设置 | 重新读取 `settings.json`，重新注册热键；port/token 变化或服务未启动时重启 WebSocket 服务；结果气泡提示 |
| 自定义提示词 | 打开编辑器修改提示词模板（预览、保存、恢复默认模板）；保存立即生效 |
| 自定义快捷键 | 打开快捷键编辑器：点击「录制」后直接按组合键，可清除（禁用）、恢复默认；保存后立即重新注册 |
| 弹窗设置 | 打开 `TraySettingsDialog`：右下角弹窗通知总开关 + 「发送结果」「操作成功提示」「提醒与警告」「失败与错误」「启动提示」五个分类开关；保存后写回 `settings.json` 并立即生效 |
| 退出 | 注销两个热键 → 停止 WebSocket 服务 → 隐藏托盘图标 → 写日志退出 |

菜单是自绘的无边框圆角浮层（`TrayMenu.cs`）：顶部状态头带应用图标、状态圆点与版本号；每个动作带矢量图标，发送项右侧显示当前热键徽标；悬停行浅蓝高亮（退出为浅红），支持 `↑`/`↓`/`Enter`/`Esc` 键盘操作，点击外部自动关闭。右键托盘图标（`^` 隐藏图标面板里的 F）弹出；菜单靠近光标并自动避开屏幕边缘。二级入口文字固定为 **自定义提示词 / 自定义快捷键 / 弹窗设置**，均不带省略号。

![托盘右键菜单（已连接扩展状态）](tests/TrayMenuProbe/tray-menu-preview.png)

悬停与等待状态的截图：`tests/TrayMenuProbe/tray-menu-preview-hover.png`、`tests/TrayMenuProbe/tray-menu-preview-waiting.png`（`TrayMenuProbe` 离屏渲染真实 `TrayMenu`，不依赖桌面交互）。

热键/CLI 读取/网络发送都在后台线程完成，不阻塞 UI 消息循环。

### 4.1.1 三个二级对话框的统一界面（0.4.0 引入，0.4.1 细化）

托盘菜单里的三个二级窗口共用 `DialogUi.cs` 的控件与配色，和托盘菜单、扩展设置页保持同一套浅色靛蓝视觉：

- 原生标题栏保留标准最小化/关闭/任务栏行为并显示应用图标；窗口内部是浅靛蓝渐变品牌横幅（应用图标 + `FUSHI STUDY BRIDGE` 眉题 + 标题 + 一句说明）。
- 内容放在白底圆角卡片（`RoundedPanel`）中；输入框是圆角外壳（`InputShell`，聚焦时靛蓝描边 + 柔光环）；按钮为自绘圆角按钮（`RoundedButton`：靛蓝渐变主按钮、白底描边次按钮、Ghost 文字按钮，保留键盘 Tab/Enter/Space/焦点环）；开关是自绘药丸开关（`ToggleSwitch`，继承 `CheckBox`）。
- `DialogUi.ApplyWindowIcon` 统一标题栏/任务栏图标；`AutoScaleDimensions = 96x96` + `AutoScaleMode.Dpi` 让三个窗口按系统 DPI 放大；绘制时按 `DeviceDpi` 缩放圆角、描边与开关。
- 窗口外框（0.4.4）与品牌横幅暗边（0.4.5，用户看到的「上面和左边的黑线」）：0.4.1–0.4.3 的 `DWMWA_COLOR_NONE` 留下 1px 透明框区，0.4.4 改为把 `DWMWA_BORDER_COLOR` 设成与对话框底色一致的不透明 COLORREF（`ToColorRef(form.BackColor)`：#F5F6FA → `0x00FAF6F5`），外框与背景无缝融合，并保留 ROUND 圆角、原生标题栏/按钮/阴影。但用户 0.4.4 截图显示黑线在窗口**内部**：标题栏正下方一整行 `(122,122,128)`、品牌横幅左侧一整列 `(119,121,128)`。根因是 `DialogHeaderPanel.OnPaintBackground` 用 18° 旋转 `LinearGradientBrush` 且处于 `SmoothingMode.AntiAlias`，GDI+ 把矩形首行/首列画成半透明抗锯齿暗边叠在黑色缓冲上。0.4.5 在渐变填充时临时 `SmoothingMode.None`，填完恢复 `AntiAlias` 画装饰；三个窗口真实桌面截屏验证 header 首行/首列与相邻行/列逐像素一致（见 §13.4 与 `tests/dialog-ui-evidence.txt` F/H 节）。
- 三个窗口的行为、控件 `Name`、保存路径与校验规则保持不变；扩展不参与这些界面。

| 窗口 | 界面要点 | 截图 / 证据 |
|---|---|---|
| **自定义提示词**（`PromptEditorDialog`） | 默认客户区 1020×760，可调整大小（最小 900×700）。上半为「提示词模板」卡片（占位符提示、聚焦描边、下方帮助行），下半为「预览（示例数据）」卡片；底部左侧显示模板/预览字符数与上限，右侧为「恢复默认模板」「取消」「保存」。多行输入改用自绘细滚动条（`ScrollableTextBox` + `SlimScrollBar`）：滚轮、拖动滑块、点击轨道都可用。模板为空时**不再弹系统 MessageBox**，而在帮助行就地显示红色提示并保持窗口打开；点「恢复默认模板」或继续输入后提示复位。预览仍按 120ms 去抖实时刷新。 | `tests/PromptDialogProbe/dialog-preview.png`；`tests/dialog-ui-evidence.txt` A 节（滚动、空模板校验、复位）；`PromptDialogProbe` 同时断言预览含当前句且保存返回 OK |
| **自定义快捷键**（`HotkeyEditorDialog`） | 默认客户区 920×632，固定窗口。两张白底卡片分别是「发送当前字幕（带上下文）」与「仅当前句」：圆角快捷键输入框 +「录制…」+「清除（禁用）」；下方为浅灰「录制小贴士」卡片（0.5.0 起 3 行，含鼠标侧键 Mouse4 后退 / Mouse5 前进、可单独或搭配修饰键的说明），状态行（默认提示/正在录制/已录制/已取消/校验错误）独立放在卡片下方，不会因长文案被裁切。录制链路与 §4.2 一致（`HotkeyCaptureBox` 仍在输入框内部并保留原 `Name`；鼠标侧键由 `HotkeyManager` 的全局钩子捕获并写入同一输入框）。 | `tests/HotkeyDialogProbe/hotkey-dialog-preview.png`；`tests/dialog-ui-evidence.txt` B/C/I 节；`HotkeyInputProbe` 17/17 + `--cmdkey` 16/16；`HotkeyMouseProbe` 14/14 通过 |
| **弹窗设置**（`TraySettingsDialog`） | 默认宽 900，高度按实际内容自适应（96 dpi 约 900×669；限制在工作区内），固定窗口。主卡片：总开关「右下角弹窗通知」+ 实时状态「● 已开启 / ○ 已关闭」+ 说明；下方「按通知类型显示」卡片用两列网格列出五个分类药丸开关和说明（发送结果、操作成功提示、提醒与警告、失败与错误、启动提示），右下为「关闭某类后仍会保留」提示块。总开关关闭时五个分类开关即时禁用但保留勾选值，重新开启后恢复；保存写回总开关与五个分类布尔值并立即生效；只保存本机、不写扩展。 | `tests/TraySettingsProbe/tray-settings-preview.png`；`tests/tray-settings-evidence.txt`（三轮真实 `ShowTraySettings` 保存 + 分类门控）；`TraySettingsProbe` 验证初始快照、总开关禁用/恢复、分类独立切换 |

高 DPI 检查（PerMonitorV2，dpi=120 即 125%）：提示词窗口 form 1293×997（client 1275×950）、快捷键窗口 1168×837（client 1150×790）、弹窗设置窗口 1143×762（client 1125×715，内容自适应高度）；三者经 `DrawToBitmap` 渲染并逐张检查，无卡片/提示文字裁切、无底栏重叠。详见 `tests/dialog-ui-evidence.txt` D/F 节。

**通知分类与开关（0.4.1）**

`BridgeBalloonCategory` 把每次气泡调用归入唯一分类；`WinFormsUiBridge` 在显示前同时检查总开关与该分类开关。旧版 `settings.json` 缺少新字段时全部按 `true` 处理并自动补写。

| 分类（界面名称） | 设置字段（默认 true） | 包含的弹窗 |
|---|---|---|
| 总开关 | `showBalloonNotifications` | 关闭后不弹任何气泡；日志、托盘菜单状态、扩展 popup 与「最近错误」仍保留 |
| 发送结果 | `showBalloonSendStatus` | 已发送到 DeepSeek、DeepSeek 正忙已排队、扩展已处理、未连接时「提示词已复制」 |
| 操作成功提示 | `showBalloonActions` | 提示词 / 快捷键 / 弹窗设置已保存、配对地址已复制、设置已重新加载 |
| 提醒与警告 | `showBalloonWarnings` | 当前没有字幕、Fushi 未运行或未就绪、读取超时、快捷键部分未生效、服务未启动、启动/重载时的提醒 |
| 失败与错误 | `showBalloonErrors` | 发送失败、剪贴板 / 读取 / 保存失败、服务启动失败、意外错误、启动/重载时的错误 |
| 启动提示 | `showBalloonStartup` | 首次启动的配对与使用引导（启动检查中的警告、错误分别归入上面两类） |

跳过时写 DEBUG 日志：总开关关闭为 `右下角弹窗通知已关闭，跳过气泡通知。`；分类关闭为 `弹窗设置中「<分类名>」已关闭，跳过气泡通知。`。被跳过的只是气泡，提示词仍会发送/复制到剪贴板，设置仍会保存，日志仍会记录。

### 4.1.2 与浏览器扩展统一的图标（0.4.2）

- 托盘图标与扩展图标现在共用 **`TrayIconFactory.RenderBitmap(size)`**：透明背景上绘制深蓝圆底（`#254E7E`，直径 30/32）、金色圆环（`#F5D778`）与 `Segoe UI Bold` 白色 `F`。托盘 `Create(size)` 仍从该位图生成 `Icon`，外观与之前一致。
- 新增 `tests/TrayIconExportProbe`：通过反射调用同一 `RenderBitmap`，导出 `icon16.png`、`icon32.png`、`icon48.png`、`icon128.png`、`icon-1024.png` 到 `extension/assets/icons/`。浏览器扩展的弹窗（40×40）、设置页（56×56）、工具栏 `default_icon` 16/32/48 与扩展管理图标 16/32/48/128 全部使用这套 PNG。
- `extension/popup/popup.css` 的 `.brand-icon` 与 `extension/options/options.css` 的 `.hero-icon` 改为 50% 圆形（`border-radius: 50%`）与深蓝阴影，避免旧版方形圆角的阴影露在圆形徽标外。
- 证据：`bridge/tests/icon-evidence.txt`；扩展浏览器测试重新生成 `extension/tests/browser/artifacts/popup-*.png`（弹窗头部已是蓝底金环 F）与 `options-connected.png`（设置页 hero 同款徽标），`manifest.test.js` 仍校验 16/32/48/128 PNG 尺寸与 `default_icon` 映射。

### 4.1.3 扩展与助手版本不一致提示（0.4.3）

Edge 从安装目录加载的是扩展文件副本，升级助手/替换安装目录不会自动刷新浏览器里已加载的扩展。0.4.3 在握手已有的 `hello.version` 与 `ready.version` 上增加双向提示（不新增消息类型，不改变协议）：

| 场景 | 托盘助手（旧扩展也能看到） | 扩展弹窗 / 设置页（0.4.3+） |
|---|---|---|
| 扩展较旧（如扩展 `0.4.2`，助手 `0.4.3`） | 状态行琥珀色 `已连接扩展 0.4.2 · 请重新加载扩展`；tooltip `扩展 0.4.2 较旧，请重新加载扩展`；首次出现写 WARN 日志并弹一次提醒气泡 | 黄色「版本不一致」提示条说明哪个更旧；显示 **重新加载扩展** 按钮（点击调用 `chrome.runtime.reload()`） |
| 扩展较新（助手未更新） | 状态行 `已连接扩展 0.5.0 · 请升级托盘助手`；tooltip `扩展 0.5.0 较新，请升级助手`；WARN + 一次提醒气泡 | 提示条说明扩展较新，应安装新版托盘助手；不显示容易误导的重新加载按钮 |
| 版本相同 / 尚未收到 ready 的版本 | 正常 `已连接扩展`，无提示 | 无提示条 |
| 非三段式版本 | 状态行 `版本与助手不一致`，提示同步更新 | 提示“版本不一致”，不提供重新加载按钮 |

- 版本比较：.NET `BridgeVersion.Compare`（`Core/BridgeVersion.cs`）与 JS `compareVersions`（`extension/src/shared/status.js`）都只比较 `major.minor.patch`，忽略 `-`/`+` 后缀；不可解析时按“不一致但无法比较”处理。
- “只提示一次”：`TrayApplicationContext` 以扩展版本为 key，同一助手会话内每个不一致的扩展版本只写一次 WARN、弹一次提醒气泡；重复重连不重复弹。托盘菜单状态行在失配期间持续显示；提示气泡仍受「提醒与警告」分类与总开关控制，关掉气泡后状态行和 WARN 日志仍在。
- 扩展侧提示条每次渲染都根据 `state.version` 与 `connection.serverVersion` 计算，版本对齐或断开后自动隐藏；旧版扩展没有这个 UI，但助手侧仍会提示。`popup.js` / `options.js` 的重新加载按钮对旧版扩展无效时不会显示。
- 验证：`bridge/tests/FushiStudyBridge.IntegrationTests` 的 `version-mismatch-ui` 用真实 `TrayApplicationContext` + 真实 WebSocket 服务 + 测试客户端验证旧/同/新三种状态、状态行、tooltip 与 WARN 次数；扩展浏览器测试 T21 在隔离 Edge 中验证弹窗与设置页的黄条、按钮显示与版本对齐后自动消失，并生成 `extension/tests/browser/artifacts/popup-version-mismatch.png`、`options-version-mismatch.png`。

### 4.2 热键语法与行为

- 默认：`Ctrl+Alt+G` = 带上下文；`Ctrl+Alt+Shift+G` = 仅当前句（均可在设置中修改）。
- 修饰键（大小写不敏感、顺序任意）：`Ctrl`/`Control`、`Alt`、`Shift`、`Win`/`Windows`（键盘热键至少一个；鼠标侧键可省略）。
- 按键（必须写在最后）：`A`–`Z`、`0`–`9`、`F1`–`F24`、`Space`、`Enter`/`Return`、`Tab`、`Esc`/`Escape`、
  `Backspace`、`Delete`/`Del`、`Insert`/`Ins`、`Home`、`End`、`PageUp`/`PgUp`、`PageDown`/`PgDn`、
  `Left`/`Up`/`Right`/`Down`、`Minus`、`Equals`、`Comma`、`Period`、`Slash`、`Backquote`、
  `LeftBracket`、`Backslash`、`RightBracket`、`Quote`、`Semicolon`。
- 鼠标侧键（0.5.0，可单独使用或搭配任意修饰键）：`Mouse4`（后退侧键 / XBUTTON1）、`Mouse5`（前进侧键 / XBUTTON2）；
  别名 `XButton1`/`XButton2`、`MouseBack`/`MouseForward`、`MouseSide1`/`MouseSide2`、`SideButton1`/`SideButton2`、
  `侧键1`/`侧键2` 都规范化为 `Mouse4`/`Mouse5`。例：`hotkey: "Mouse4"`、`hotkeyCurrent: "Ctrl+Mouse5"`。
- `hotkey` / `hotkeyCurrent` 设为空字符串 = 禁用该热键（仍可用托盘菜单）。
- 键盘热键注册走隐藏 `NativeWindow` + `RegisterHotKey`（带 `MOD_NOREPEAT`），退出 `UnregisterHotKey`。
- 鼠标侧键走 `WH_MOUSE_LL` 低级鼠标钩子（仅在至少绑定一个侧键或录制期间安装）：按「侧键 + 当前确切修饰键」
  匹配（`Mouse4` 与 `Ctrl+Mouse4` 是不同绑定；`Ctrl`/`Alt`/`Shift`/`Win` 由 `GetAsyncKeyState` 读取）。
  命中时**同时吞掉该次按下的 XBUTTON down 与 up**，避免浏览器同时后退/前进，再 `PostMessage` 给隐藏热键窗口
  走原有触发路径；未绑定的侧键完全透传。侧键重复绑定（两个动作同一组合）在 `HotkeyEditorDialog` 与
  `HotkeyManager.Apply` 双层拒绝；键盘侧键与普通热键可以并存。
- 注册失败（如 1409 被其他程序占用、权限不足、配置解析失败、鼠标钩子安装失败）：**不崩溃**，写 WARN 日志 + 托盘气泡提示，
  另一个热键与托盘菜单仍可用。
- 两个热键相同时第二个会被拒绝并提示；按键连发由 `MOD_NOREPEAT` + **400ms 去抖**（两种模式共享窗口）共同抑制。

托盘 **「自定义快捷键」**（`HotkeyEditorDialog`）可在界面里录制新组合键：
点“录制…”或输入框后直接按键；键盘热键至少需要一个 Ctrl/Alt/Shift 修饰键（**单个修饰键即可**，
如 `Ctrl+K`），支持字母、数字、F1–F24、Space、方向键及常用符号键；也可以**直接按鼠标侧键**录成
`Mouse4` / `Mouse5`（可单按，或按住 Ctrl/Alt/Shift 再按侧键）。按 Backspace / Delete 或点“清除（禁用）”可留空，
“恢复默认快捷键”还原 `Ctrl+Alt+G` / `Ctrl+Alt+Shift+G`。保存写回 `settings.json` 并
立即 `HotkeyManager.Apply` 重新注册，结果用气泡提示；两个动作相同会在对话框里被拒绝。
Win 修饰键录制支持有限，可在 `settings.json` 手写（如 `Win+Shift+G`）后重新加载。
界面截图：`tests/HotkeyDialogProbe/hotkey-dialog-preview.png`。
窗口的圆角卡片布局、录制小贴士与独立状态行见 §4.1.1。

录制文本框使用 `HotkeyCaptureBox`（继承 `TextBox`），在 `ProcessCmdKey` / `ProcessDialogKey` /
`WndProc` 层先接管按键。这样 `Ctrl+A`、`Ctrl+C`、`Ctrl+V`、`Ctrl+X`、`Ctrl+Z`、
`Ctrl+Y`、`Ctrl+Backspace`、`Ctrl+Delete` 等会被编辑控件提前处理的“单个 Ctrl + 其他键”
也能被录下来（普通 `KeyDown` 收不到这些键）。详见 `docs/2026-12-20-hotkey-recording-fix.md`。
鼠标侧键录制不经过文本框按键消息：`HotkeyEditorDialog` 在开始录制时调用
`HotkeyManager.TryBeginMouseCapture`，钩子捕获下一次 XBUTTON1/2 的按下（同时读取当时的修饰键），
优先于已绑定的侧键热键（只录入、不触发），随后 `EndMouseCapture`；取消/失焦/保存/关闭窗口都会释放录制状态。

---

## 5. 与浏览器扩展配对

1. 右键托盘图标 → **复制配对地址**（或读取 `settings.json` 的 `port` + `token` 自行拼接）：
   `ws://127.0.0.1:47831/ws?token=<32+ 位十六进制 token>`
2. 粘贴到扩展选项/弹窗的“连接地址”，扩展保存进 `chrome.storage.local.bridgeUrl`。
3. 扩展连上后立刻发 `{"type":"hello","version":"0.4.6"}`；服务器把该连接标记为“已连接扩展”，
   tooltip 变为 `已连接扩展`。版本不一致时按 §4.1.3 显示提示。扩展每 20 秒 `ping`，助手回 `{"type":"pong"}`。
4. 若改了 `port` 或 `token`（包括因无效 token 被重新生成），需在托盘重新“复制配对地址”并更新扩展。

安全约束：

- 服务只绑定 **`127.0.0.1`**（`TcpListener(IPAddress.Loopback, port)`），不监听外网卡。
- 只接受 `GET /ws?token=…` + `Upgrade: websocket` + `Connection: Upgrade` + `Sec-WebSocket-Version: 13`
  + 合法 `Sec-WebSocket-Key` + 常量时间 token 比较；其它请求回 400/401/404/405/426 并关闭。
- 拒绝响应/日志**不回显 token**；不回显完整 query；不协商任何 WebSocket 扩展（忽略 `permessage-deflate`）。
- 不强制 `Origin`（扩展 service worker 的 Origin 不固定；认证靠 token）；token 是唯一凭据。
- 明文 `ws://` 仅限回环。**配对地址等同于密钥**，不要发给别人；设置文件同用户可读。
- 未知 `type`、非法 JSON、非对象 JSON 一律忽略（记 DEBUG/WARN，不断连接）；二进制帧以 1003 关闭。

---

## 6. 一次热键后发生什么（Orchestrator）

1. （按热键或点菜单）读取**当时**的 `settings` 快照；400ms 去抖窗口内的重复触发直接忽略。
2. 只读调用 `fushi_cli.exe video player --json --no-launch`（固定参数、固定顺序，**永不**传 `launch`）：
   - `ProcessStartInfo` 重定向 stdout/stderr，`StandardOutputEncoding = UTF-8`（无 BOM）；无控制台窗口；
     工作目录为 CLI 所在目录；总超时 **2500ms**，超时杀进程树并返回 Timeout。
   - 退出码 0 才解析 JSON；输出要求是对象；容忍 BOM、前后少量无关日志行、数字字符串。
3. 业务错误映射为清楚的托盘气泡（**不弹模态框**）：
   - 找不到 CLI → 提示设置 `fushiCliPath`；
   - 超时 / 启动失败 / 非 0 退出码（69 提示 Fushi 未运行）/ 输出非法；
   - `active=false` → “当前没有正在播放的视频…”；
   - `ready=false` → “Fushi 播放器尚未就绪…”；
   - `cue` 清洗后为空 → “当前时刻没有字幕…”（无字幕文件时提示“当前视频没有可用的字幕文件…”）。
4. `SubtitleCleaner.Clean(cue)`；`mode=context` 且 `includeContext=true` 时只读 `subtitle`（否则 `secondarySubtitle`）文件选上下文。
5. `PromptBuilder` 按 `promptTemplate` 生成 prompt（上限 12000 字符）；生成 `id`（GUID）、`mode`、清洗后的 `title` / `cue` / `positionMs`。
6. 发给**最近一个已完成 hello 的连接**（`{"type":"prompt","id":…,"text":…,"meta":{…}}`）。
   - 没有 hello 连接、或发送失败 → `SendPromptAsync` 返回 false → **把完整 prompt 写入剪贴板**（STA/UI 线程，带重试）
     并气泡提示“提示词已复制，可手动粘贴到 chat.deepseek.com 的输入框后发送。”；
   - 已连接时**不**改剪贴板；**绝不排队**（连接断开期间的触发不会补发）。
7. 扩展回传 `ack` → 记日志；`result`：
   - `ok=false` 或 `state=error` → 气泡“发送到 DeepSeek 失败”+ `detail`（无 detail 时用兜底文案）；
   - `state=sent` → “已发送到 DeepSeek”；`state=queued` → “DeepSeek 正忙，已排队”；其它 → 通用提示。
   - `detail` 只用于气泡，不写日志。
8. 意外异常全部捕获 → ERROR 日志 + 气泡，不崩进程（`Application.ThreadException` 等还有兜底）。

### 6.1 日志与隐私

- 位置：`<dataDir>\logs\bridge.log`（默认 `%LOCALAPPDATA%\FushiStudyBridge\logs\bridge.log`）；UTF-8 无 BOM。
- 简单滚动：单文件上限 1 MiB，超出后滚动到 `bridge.log.1`（只保留这一份旧档，再滚动会覆盖）。写日志失败静默降级。
- **绝不写入日志**：字幕正文/cue、上下文正文、完整提示词、token、配对地址、`result.detail`、标题。
- 会记录的元数据：时间戳/级别、错误分类、退出码与 CLI stderr（扁平化、截断）、`positionMs`/`durationMs`/`playing`、
  `cueChars`、是否有字幕文件、**字幕文件名**（不含完整路径，可能含作品名）、字幕 cue 条数与编码/格式、
  上下文匹配方式（time/text/time-fallback）、前后条数、prompt id/mode/字符数、是否截断、`ack/result` 的 `id/ok/state` 等。
- 测试与冒烟均断言日志不含当前字幕原文与 token；`tests/smoke-bridge.log` 是实测样例。
- 如需反馈问题，可附 `bridge.log`（若在意字幕文件名，可自行脱敏）。

---

## 7. 设置文件（`settings.json`）

默认 `%LOCALAPPDATA%\FushiStudyBridge\settings.json`；`--data-dir` / `FUSHI_STUDY_BRIDGE_DATA_DIR` 可改数据目录。
首次启动自动生成完整文件（默认字段见下）；读取时缺失字段自动补全并写回。

| 字段 | 类型 | 默认 | 说明 |
|---|---|---|---|
| `port` | int | `47831` | 监听端口，`1–65535`；非法 → 默认值 + 警告 |
| `token` | string | 自动生成 32 位小写 hex | 至少 32 个十六进制字符；过短/非法 → 重新生成 + 警告（需重新配对） |
| `fushiCliPath` | string | `""` | `fushi_cli.exe` 或含它的目录；空 = 自动发现（见 §8） |
| `hotkey` | string | `"Ctrl+Alt+G"` | 带上下文；空 = 禁用 |
| `hotkeyCurrent` | string | `"Ctrl+Alt+Shift+G"` | 仅当前句；空 = 禁用 |
| `includeContext` | bool | `true` | 带上下文热键是否真的带前后文；`false` 时实际 `mode=current` |
| `contextBefore` | int | `1` | 前 N 条，钳制到 `0–10`（越界 → 调整 + 警告） |
| `contextAfter` | int | `1` | 后 N 条，钳制到 `0–10` |
| `focusDeepSeek` | bool | `false` | 仅保留字段（协议说明：扩展选项，助手不使用），读入并原样写回 |
| `showBalloonNotifications` | bool | `true` | 右下角弹窗通知总开关；由托盘菜单「弹窗设置」窗口维护并保存 |
| `showBalloonSendStatus` | bool | `true` | 分类「发送结果」：已发送、排队、扩展已处理、未连接时提示词已复制 |
| `showBalloonActions` | bool | `true` | 分类「操作成功提示」：保存提示词/快捷键/弹窗设置、复制配对地址、重新加载设置完成 |
| `showBalloonWarnings` | bool | `true` | 分类「提醒与警告」：没有字幕、Fushi 未就绪、超时、快捷键部分未生效、服务未启动、启动/重载提醒 |
| `showBalloonErrors` | bool | `true` | 分类「失败与错误」：发送/读取/剪贴板/保存失败、服务启动失败、意外错误、启动/重载错误 |
| `showBalloonStartup` | bool | `true` | 分类「启动提示」：首次启动的配对与使用引导 |
| `promptTemplate` | string | 默认中文精读模板 | 空/空白/非字符串 → 默认模板 + 警告 |

生成规则与健壮性：

- 读取/解析失败**绝不崩溃**：
  - JSON 非法或根不是对象 → 原文件备份为 `settings.json.invalid-yyyyMMdd-HHmmss.bak`，再恢复默认值并气泡/日志警告；
    若备份失败则**不覆盖原文件**，仅本次使用内存默认值。
  - 目录不可写/读取失败 → 内存默认值 + 警告 + 继续运行（不写坏文件）。
  - 字段类型不对/越界 → 用默认值或钳制值 + 逐条警告。
- 写入是原子的：先写 `settings.json.tmp`，再替换 `settings.json`；UTF-8 无 BOM、缩进、中文不转义。
- 编辑后点托盘“重新加载设置”即可，不必重启：热键总是重新注册；`port`/`token` 变化或服务未运行会重启服务。

弹窗通知的六个布尔值（总开关 + 五个分类）只保存在托盘助手的 `settings.json`，不进入浏览器扩展，也不通过 WebSocket 传输。在「弹窗设置」里点保存且写盘成功后才替换内存设置；保存失败会气泡/日志提示且不改当前值。总开关关闭时所有气泡都不弹；总开关开启时按分类 `BridgeBalloonCategory` 独立门控；被跳过的只有气泡，实际发送/复制、日志、托盘菜单状态、扩展 popup 与「最近错误」仍保留。旧 `settings.json` 缺少任一字段时按 `true` 处理并自动补写；非布尔值回退 `true` 并逐字段给出警告。保存日志记录六个开关与 `changed`，跳过日志区分总开关关闭与具体分类关闭。
- 环境变量：
  - `FUSHI_STUDY_BRIDGE_DATA_DIR` = 数据目录（被 `--data-dir` 覆盖）；
  - `FUSHI_STUDY_BRIDGE_FUSHI_CLI` = CLI 路径（被 `fushiCliPath` 覆盖，优先于注册表/常见目录）。

---

## 8. `fushi_cli.exe` 自动发现

只做文件存在性检查，不执行、不写 Fushi 目录。优先级：

1. `settings.fushiCliPath`（exe 文件，或包含 `fushi_cli.exe` 的目录）；
2. 环境变量 `FUSHI_STUDY_BRIDGE_FUSHI_CLI`（同样支持文件/目录；允许带引号）；
3. 注册表卸载项：`HKLM`/`HKCU` 的 `SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall`（64/32 位视图），
   匹配 `DisplayName`/`InstallLocation`/`DisplayIcon` 含 “Fushi” → 取 `InstallLocation` / 图标所在目录；
4. 程序所在目录（和 `FushiStudyBridge.exe` 放一起的 `fushi_cli.exe`）；
5. 常见目录：`%LOCALAPPDATA%\Programs\Fushi`、`%LOCALAPPDATA%\Fushi`、`%ProgramFiles%\Fushi`、
   `%ProgramFiles(x86)%\Fushi`；
6. `PATH` 各目录。

- 显式配置/环境变量指向的路径不存在 → WARN + 继续自动查找（不会卡死）。
- 全找不到 → `CliNotFound`：提示在 `settings.json` 的 `fushiCliPath` 填写完整路径后重新加载设置。
- 实测：注册表卸载项可命中 `fushi_cli.exe`（`DisplayName` 含 `Fushi` 与版本号，`InstallLocation` 为安装目录）。

**只读保证**：唯一允许的子命令是 `video player --json --no-launch`（常量 `FushiClient.PlayerQueryArguments`，
逐项放进 `ArgumentList`）；不调用 `open`/`start`/`quit`/`launch`，不写 Fushi 目录/DB/设置/字幕；
字幕文件仅 `File.ReadAllBytes` 只读（测试断言读取前后字节一致）。

---

## 9. 字幕清洗、SRT/ASS 解析与上下文

### 9.1 清洗（`SubtitleCleaner`）

- 去掉不可见控制符：`U+200B–200F`（ZWSP/ZWNJ/ZWJ/LRM/RLM）、`U+202A–202E`（bidi 嵌入/覆盖）、
  `U+2060–2064`、`U+2066–206F`、`U+FEFF`、`U+00AD`、`U+034F`、`U+061C`、`U+180E`、`U+FFF9–FFFB`，
  以及其它 C0/C1 控制字符（保留换行）。
- 换行：`CRLF`/`CR`/`U+2028`/`U+2029`/`U+0085` → `\n`；每行 trim、行内连续空白（含 `U+3000`、NBSP、Tab）折叠成一个半角空格；
  去掉空行；结果用 `\n` 连接。
- **不做 NFKC**：保留日文标点（`「」『』、。！？…・〜ー（）` 等）与全角字符。
- 例：`"\u200Eシオンの攻撃も同じく！"` → `"シオンの攻撃も同じく！"`。

### 9.2 SRT（`SrtParser`）

- BOM、`CRLF`/`CR`、缺序号、缺 cue 间空行、多行 cue、时间轴尾随设置（`X1:… align:…`）、
  时间小数 1–3 位（`,` 或 `.`）、`HH:MM:SS` 或 `MM:SS` 均可；`EndMs` 为半开区间终点。
- 样式标签：`<i>/<b>/<u>/<s>/<font>/<span>/<ruby>/<rt>/<br>` 等移除（`<br>` → 换行）、`{\an8}` 类覆盖块移除、
  HTML 实体（`&amp; &lt; &gt; &nbsp;` 等）解码；**不会**误伤 `a < b` 这类普通文本。
- 非法块、空文本 cue 跳过；数字台词（`1`/`2`/`3`）不会被误当序号吞掉（有测试）。

### 9.3 ASS/SSA（`AssParser`）

- 只读 `[Events]`；按 `Format:` 动态字段顺序（`Layer, Start, End, …, Text`，也支持 `Marked=0` 的 SSA 字段顺序、任意列顺序）；
  只处理 `Dialogue:`（`Comment:`/`Picture:`/`Sound:` 跳过）；`Text` 含逗号保留。
- 覆盖标签 `{\an8}`、`{\i1}…{\i0}`、`{\pos(…)}`、`{\k20}`、`{\fad(…)}` 等与 `{…}` 块移除；
  `\N` → 换行，`\n`/`\h` → 空格；时间 `H:MM:SS.cc`（1–3 位小数均可）；BOM/CRLF 支持。

### 9.4 文件编码（`TextFileReader`，只读）

- BOM：UTF-8、UTF-16 LE/BE、UTF-32 LE/BE。
- 无 BOM：严格 UTF-8 → 严格代码页候选（CP932 Shift-JIS、CP936 GBK、CP949、CP950、CP1252）逐个解码后**打分**：
  假名加分、谚文加分、汉字加分、全角标点加分；半角片假名垃圾、注音符号、谚文+汉字混排减分；
  最终回退 Latin-1。目的是避免把 GBK 字节按 Shift-JIS 解成一串半角片假名，同时正确识别 Shift-JIS/GBK/韩文。
- 已知限制：无 BOM 的旧编码是启发式猜测；短文本或纯汉字（无假名/谚文线索）可能判错。**优先 UTF-8**。

### 9.5 上下文选择（`SubtitleContextResolver`）

1. 按 `positionMs` 命中 `[StartMs, EndMs)`（重叠取最具体的一条）→ 若其文本与 CLI 当前 cue 一致（去标记/空白/不可见字符后相等或包含）→ `match=time`；
2. 否则在整份字幕里找文本匹配、离 `positionMs` 最近的一条 → `match=text`（**专治字幕延迟/时间轴不同步**）；
   包含匹配要求较短一方 ≥3 个字符（2 字短句只接受完全相等）；容忍多行/单行差异、LRM/空白差异、CLI 只显示其中一行；
3. 有文本匹配但时间命中不同 → 优先文本就近匹配（`text`）；时间命中但文本完全对不上、又无文本匹配 → `time-fallback`；
4. 都没有 → 无上下文（仍发当前句）。
- 实测现象：本机 CLI 的 `positionMs` 比 SRT 文件时间轴晚约 10 秒（如 `positionMs=404204` 时 file 的当前句在 392266–394018）。
  `positionMs` 不落在任何 cue 内时，按文本匹配到正确句并带出前后句（见 `tests/test-results.txt` 的 LIVE 输出：
  `timeIndex=…, chosenIndex=…, match=text`）。
- 前后文取自字幕文件（按时间顺序），**当前句始终用 CLI 的 `cue`**；`contextBefore/After` 默认 1/1，范围 0–10。
- `{{context}}` 的 label：`【前文】`、`【后文】`、`【当前句】`；无上下文时整个块省略并清理空行。
- 字幕文件不存在/读不了/解析不出 cue：WARN 日志，仍发送当前句（不算失败）。
- 只读，不改字幕文件；不解析 PGS/VobSub 等图形字幕（依赖 Fushi 给出的文本 cue 或外挂 SRT/ASS）。

---

## 10. Prompt 模板

默认模板（`DefaultPromptTemplate.Text`）是中文日语精读老师提示词，要求依次给出：
自然翻译 → 语法拆解 → 重点词汇与表达 → 易错点与语感 → 同类例句；并声明前/后文只作理解线索。
无上下文或仅当前句时，`{{context}}` 为空并被清理，读起来仍然自然。

| 占位符 | 替换 |
|---|---|
| `{{title}}` | 清洗后的作品标题（换行折成空格，≤200 字符） |
| `{{cue}}` | 清洗后的当前字幕（≤6000 字符，安全截断） |
| `{{context}}` | `【前文】` / `【后文】` 块；无上下文为空；上下文总预算 ≤6000 字符 |
| `{{position}}` | `HH:MM:SS / HH:MM:SS`（当前 / 总时长；时长为 0 时只显示当前） |

- **单次正则替换**四个已知占位符：字幕/标题里出现 `{{title}}` 等不会被二次展开；未知占位符原样保留。
- 输出清理：统一 `\n`、去掉行尾空白、把 3+ 连续空行压成 1 个空行、首尾 trim。
- **长度上限 12000 字符**：优先压缩上下文（单条上下文 ≤2000 字符），保留讲解要求；仍超长（如模板本身巨大）时安全截断并加 `…（提示词过长，已截断）`。
- 截断绝不拆 UTF-16 代理对（emoji 安全）；上下文截断优先在换行处，追加 `…（上下文过长，已截断）`。
- `mode` 字段：`context`（带上下文）或 `current`（仅当前句）。请求带上下文但 `includeContext=false`，或仅当前句热键 → `current`。
- 模板为空/空白 → 回退默认模板。
- 托盘菜单 **「自定义提示词」** 打开编辑窗口：可编辑 `promptTemplate`，支持四个占位符，
  带示例预览、字符数、「恢复默认模板」；保存立即生效。
- 也可在 `settings.json` 里替换 `promptTemplate` 后“重新加载设置”。
- 模板内的占位符走单次替换与安全截断；模板为空/空白时回退内置默认模板。

---

## 11. 本地 WebSocket 服务（`BridgeWebSocketServer`）

手写实现（`TcpListener` + 自己的 HTTP Upgrade 解析 + 帧编解码），不使用 `HttpListener`，不依赖外部库。

- 监听：`127.0.0.1:<port>`（`ExclusiveAddressUse = true`），默认 47831；端口被占用 → `BridgeServerStartException`
  中文提示（气泡 + 日志），托盘继续运行；菜单仍可用，可改端口后“重新加载设置”。
- 握手：`GET /ws?token=…`、`Upgrade: websocket`、`Connection` 含 `upgrade`、`Sec-WebSocket-Version: 13`、
  16 字节 base64 `Sec-WebSocket-Key` → `101` + RFC `Sec-WebSocket-Accept`；其它 400/401/404/405/426。
- 帧：FIN/RSV/opcode 校验；客户端帧必须 masked；支持 7/16/64 位长度（≤1 MiB）；文本/续帧分片重组（含跨分片 UTF-8 与分片间 ping）；
  WS `ping`→`pong`（原 payload）、`pong` 忽略、`close` 校验并回显；服务端发出的文本帧一律 FIN、不掩码。
- 协议错误：未掩码 / RSV 置位 / 未知 opcode / 非法控制帧 / 非法分片 → `1002`；二进制 → `1003`；非法 UTF-8 → `1007`；过大 → `1009`。
  错误连接只影响自己，accept 循环继续，可立即重连。
- 握手通过后立即发 `{"type":"ready","server":"FushiStudyBridge","version":"0.4.6"}`（未掩码）。
- 应用层：`hello`（标记已连接扩展；重复 hello 无害）、`ping`→`{"type":"pong"}`、`ack`/`result` 通知上层；
  未知 type / 非法 JSON / 非对象忽略（记 WARN/DEBUG）。
- **prompt 投递**：只投递给 `hello` 过且未关闭的连接，按 `ConnectedAt` 选**最近**的一条；若发送失败再试其他 hello 连接；
  一个都没有/全部失败 → 返回 false → 上层复制剪贴板。**不排队**，旧连接不会收到发给新连接的 prompt。
- **keepalive**：服务端每 20 秒发 WebSocket ping；若 >75 秒没收到任何帧（含浏览器自动 pong / 扩展 20 秒 ping）→ 判失效、发 `1001` 并清理。
  这是 WS 层标准行为，不改变协议 JSON；浏览器会自动回 pong，扩展按协议 ping 更稳。
- 停止服务：发 `1001`、取消 accept、关闭所有连接；可再次 `StartAsync`（测试覆盖同实例重启）。
- 就绪客户端计数与 `ConnectionStateChanged` 事件由连接线程触发，App 用 `BeginInvoke` marshal 到 UI 线程。

协议消息形状以 `docs/protocol.md` 为准；`prompt.meta` 固定 5 字段：
`mode`、`title`（已清洗）、`cue`（已清洗）、`positionMs`、`playbackMode: "video"`。

---

## 12. 项目结构

```text
bridge/
├─ FushiStudyBridge.sln
├─ Directory.Build.props
├─ README.md
├─ publish/FushiStudyBridge.exe
├─ src/FushiStudyBridge.Core/
│  ├─ BridgeInfo.cs, AppPaths.cs, BridgeLogger.cs
│  ├─ Settings/      BridgeSettings, SettingsStore, DefaultPromptTemplate
│  ├─ Fushi/         FushiCliLocator (+注册表卸载项读取), FushiClient, FushiModels
│  ├─ Subtitles/     SubtitleCleaner, SrtParser, AssParser, TextFileReader,
│  │                 SubtitleFile, SubtitleContextResolver, SubtitleCue
│  ├─ Prompts/       PromptBuilder（占位符、限制、安全截断）
│  ├─ Hotkeys/       HotkeySpec + HotkeyParser
│  ├─ Protocol/      WebSocketHandshake, WebSocketFraming, NetworkReader,
│  │                 BridgeConnection, BridgeWebSocketServer, BridgeMessages
│  └─ Orchestration/ BridgeOrchestrator, IBridgeUi（BridgeBalloonKind / BridgeBalloonCategory）
├─ src/FushiStudyBridge.App/
│  ├─ Program.cs               入口/单实例/异常兜底
│  ├─ TrayApplicationContext.cs 托盘菜单/设置重载/服务生命周期/气泡
│  ├─ TrayMenu.cs              自绘圆角右键菜单（状态头/图标/热键徽标/键盘操作）
│  ├─ DialogUi.cs              二级对话框共用配色/圆角卡片/按钮/开关/输入外壳/细滚动条
│  ├─ PromptEditorDialog.cs    「自定义提示词」窗口（模板 + 预览 + 就地校验）
│  ├─ HotkeyEditorDialog.cs    「自定义快捷键」窗口（录制卡片 + 小贴士 + 状态行）
│  ├─ HotkeyCaptureBox.cs      录制专用只读文本框（提前接管编辑快捷键）
│  ├─ TraySettingsDialog.cs    弹窗设置窗口（总开关 + 5 个通知分类开关，高度按内容自适应）
│  ├─ HotkeyManager.cs         隐藏 NativeWindow + RegisterHotKey/UnregisterHotKey
│  ├─ WinFormsUiBridge.cs      UI 线程 marshal/气泡/STA 剪贴板
│  └─ TrayIconFactory.cs       运行时绘制托盘/标题栏图标；RenderBitmap 同源导出扩展 PNG
└─ tests/
├─ FushiStudyBridge.Tests/  97 个测试（见 §13）
├─ FushiStudyBridge.IntegrationTests/ 固定集成测试（8 项：版本比较/边框色/横幅边界像素/鼠标侧键/图标/版本提示/保存/门控，见 §13）
   ├─ FakeFushiCli/            测试用假 CLI（scenario 由环境变量切换）
   ├─ smoke.ps1                发布产物端到端冒烟
   ├─ test-results.txt         最终测试输出
   ├─ smoke-results.txt / smoke-bridge.log
   ├─ TrayMenuProbe/           托盘菜单离屏预览探针与 tray-menu-preview*.png（含 version-mismatch）
   ├─ PromptDialogProbe/       提示词窗口探针、滚动/空模板校验断言与 dialog-preview.png
   ├─ HotkeyDialogProbe/       快捷键窗口探针（录制、同键校验、布局）与 hotkey-dialog-preview.png
├─ HotkeyInputProbe/        Win32 按键消息驱动的录制链路探针
├─ HotkeyMouseProbe/        鼠标侧键探针：真实 WH_MOUSE_LL 钩子 + SendInput XBUTTON1/2 + 录制（仅本地交互式桌面）
   ├─ TraySettingsProbe/       弹窗设置窗口探针与 tray-settings-preview.png
   ├─ TrayIconExportProbe/     用托盘同款绘制代码导出扩展 assets/icons/*.png
   ├─ integration-evidence.txt 0.4.3–0.5.0 固定集成测试输出、外框/横幅暗边/自动重连/鼠标侧键实测与 CI 运行记录
   ├─ tray-settings-evidence.txt 0.4.1 实测（0.4.2 沿用）弹窗设置真实保存/分类门控/三轮往返记录
   ├─ dialog-ui-evidence.txt   0.4.1 实测（0.4.2 沿用）二级对话框探针/高 DPI/DWM 边框验证记录
   └─ icon-evidence.txt        0.4.2 扩展与托盘图标统一的导出尺寸/哈希/截图验证记录
```

---

## 13. 测试

### 13.1 运行方式

```powershell
cd C:\path\to\fushi-study-bridge\bridge

# 普通测试（跳过 LIVE）：95 passed, 2 skipped
dotnet run --project tests\FushiStudyBridge.Tests\FushiStudyBridge.Tests.csproj -c Release

# 包含实况测试（需要 Fushi 正在运行、打开带字幕的视频、当前 cue 非空；只读）
dotnet run --project tests\FushiStudyBridge.Tests\FushiStudyBridge.Tests.csproj -c Release -- --live
# 等价：先 $env:FUSHI_STUDY_BRIDGE_LIVE_TEST='1'

# 过滤：位置参数按测试名子串过滤；--filter=子串 也可以
dotnet run --project tests\FushiStudyBridge.Tests\FushiStudyBridge.Tests.csproj -c Release -- "Settings:"

# 固定集成测试（需先 publish exe；覆盖版本比较、DWM 边框色、横幅边界像素、鼠标侧键、图标一致、版本提示、弹窗保存三轮、分类门控）
dotnet publish src\FushiStudyBridge.App\FushiStudyBridge.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false -o publish
dotnet run --project tests\FushiStudyBridge.IntegrationTests\FushiStudyBridge.IntegrationTests.csproj -c Release -- --exe publish\FushiStudyBridge.exe

# 版本一致性检查（在仓库根目录运行；CI 也会执行）
node scripts\version.mjs check
```

测试运行器是自包含 Console 程序（无 xUnit/NUnit 依赖），任一失败返回非零退出码。
`tests/test-results.txt` 保存了 0.5.0 不带 `--live` 运行的完整输出（95 passed / 0 failed / 2 skipped）。启用 `--live` 需要 Fushi 正在播放带字幕的视频。
固定集成测试由 `tests/FushiStudyBridge.IntegrationTests` 运行，需已发布 exe 与已构建的 `FakeFushiCli`；CI 在 publish 之后执行。

### 13.2 最终结果（2026-12-21）

- `dotnet build FushiStudyBridge.sln -c Release`：**0 warning / 0 error**。
- 0.5.0 普通测试（不带 `--live`）：**95 passed, 0 failed, 2 skipped**（共 97 项；跳过项为两条 LIVE）。
- LIVE 实况测试需 Fushi 正在运行并打开带字幕的视频；本次发布前环境未在播放视频，因此这两项跳过。v0.1.0 的实机 LIVE 结果仍为 2/2（只读读取与上下文逻辑未变）。
- 发布产物冒烟（`tests/smoke.ps1`）：v0.1.0 的实机结果为 **ALL CHECKS PASSED**（见 §13.4）；脚本需要 Fushi 正在播放带字幕的视频。
- 0.5.0 固定集成测试：**8 passed / 0 failed**（约 12.4 秒；新增 `mouse-hotkey`）；联合端到端 **13 / 13**；扩展单元 **85/85**、隔离浏览器 **27/27**；完整结果见 §13.4 与 `tests/integration-evidence.txt`。
- 二级对话框界面由 `PromptDialogProbe`、`HotkeyDialogProbe`、`HotkeyInputProbe`、`HotkeyMouseProbe`、`TraySettingsProbe`、`TrayMenuProbe` 与 125% 高 DPI 检查覆盖；弹窗设置保存往返与门控、鼠标侧键注册/录制/吞键已固化进固定集成测试与探针。
- CI：`.github/workflows/ci.yml` 在 `windows-latest` 运行 `bridge` 与 `extension` 两个任务；前者执行版本检查、构建、核心测试、publish、固定集成测试与联合端到端，后者执行扩展语法/单元/契约测试、打包、zip 逐文件校验与解压后的完整隔离 Edge 套件。已实测通过：0.4.3 的 run `50729790762`/`50730180407`、0.4.4 的 run `50738206384` 均两任务全绿；记录见 `tests/integration-evidence.txt` E 节与 Actions 页面。

### 13.3 覆盖范围（96 用例）

| 组 | 覆盖 |
|---|---|
| Settings / Paths（12） | 首次生成完整默认值 + 32 hex 随机 token；重载保留；非法 JSON 备份恢复；空/非对象；字段修复与警告；合法边界；部分文件补全；原子写入/UTF-8 无 BOM/往返；`showBalloonNotifications` + 五个分类开关默认 true、旧文件补全、往返、Clone、非法值逐项回退、`IsBalloonCategoryEnabled` 总开关/分类门控；不可写目录降级；`--data-dir`>env>默认、相对路径；配对 URL/Mutex |
| SubtitleCleaner（6） | LRM/RLM/bidi/零宽/BOM 去除；日文标点/全角保留；CRLF/Unicode 换行/空白折叠；空输入；SRT 标签/实体/ASS 覆盖剥离；匹配规范化 |
| SRT（6） | BOM/CRLF/样式/多行/实体；1–3 位小数与 HH/MM；缺序号/缺空行；数字台词；非法块/空 cue 跳过；CR-only/无尾换行 |
| ASS（4） | Format 动态顺序 + 逗号 + 覆盖标签 + `\N/\n/\h` + Comment 跳过；SSA `Marked=0` + 列重排；小数时间/非法行；无 Events/空文本 |
| Encoding（3） | UTF-8 BOM/无 BOM、UTF-16 LE/BE、UTF-32 LE/BE；Shift-JIS、GBK、韩文（打分选中）；CP1252、缺失文件不抛 |
| Context（10） | 时间命中；时间空隙文本就近；LRM/换行/空格/部分行匹配；N=2 与边界钳制；重复文本选最近；时间与文本冲突；无匹配/空字幕/time-fallback；`FormatContext`；类真实延迟 SRT；SubtitleFile SRT/ASS/未知扩展/Shift-JIS/错误/不改文件 |
| Prompt（8） | 默认模板上下文渲染；current/`includeContext=false`；自定义模板/未知占位符/单次替换（`$` 安全）；空行/CRLF 清理；空模板/清洗；长上下文截断保要求；长 cue/巨模板 ≤12000；SafeTruncate 代理对/换行；时间格式；无邻居上下文 |
| Hotkey（6） | 默认组合；别名/大小写/顺序/规范文本；A–Z、0–9、F1–F24、全部命名键虚拟键码；非法语法 20 种；`MOD_NOREPEAT`/record 相等；按键码→规范文本（含单个 Ctrl/Alt/Shift + 编辑快捷键）与设置校验 |
| Locator（5） | 配置 > env > 注册表 > 程序目录 > 常见目录 > PATH；缺失显式路径警告回退；全找不到可展示错误；引号/目录/自定义 exe 名/非法路径 |
| FushiClient（9） | 固定参数与 2.5s 超时；真实形状 JSON 解析；active/ready/空 cue 错误；非法/非对象/噪声/BOM/数字字符串；退出码 69/3 且不泄露 stdout；假 CLI 端到端参数顺序与 UTF-8；各错误场景；超时杀进程并恢复；找不到/坏 exe/env 回退 |
| WebSocket（9） | RFC accept key + 纯函数握手接受/拒绝矩阵；真实 101/未掩码 ready/无扩展；线上 401/404/405/400/426 + 重连；hello/ping→pong/ack/result/旧版 `set-notifications` 按未知类型忽略/坏消息忽略；分片+夹 ping+16/64 位长度+跨分片 UTF-8；1002/1003/1007 协议错误；仅 hello 投递最近连接/无排队/重连；keepalive 1001；端口占用/重复启动/重启/仅回环绑定 |
| Orchestrator（8） | 无扩展→剪贴板+气泡+SRT 上下文+不排队+日志隐私；hello 扩展收到 context/current 且不碰剪贴板 + 精确 400ms 去抖；未 hello/停服务回退；CLI 各错误/剪贴板失败/未找到 CLI（验证 Warning/Error 分类）；before/after=2、`includeContext=false`、字幕缺失、ASS 延迟文本匹配；ack/result 气泡（验证 SendStatus/Error 分类）与不记录 detail；超时恢复；默认去抖跨模式 |
| Logger（4） | 级别/时间戳/换行扁平化/异常摘要；滚动；Null/坏路径不抛；并发 320 行完整 |
| LIVE（2） | 真实 `fushi_cli` 只读发现+读取（registry → `<Fushi 安装目录>\fushi_cli.exe`，路径已脱敏）；真实 SRT（367 cue）在延迟位置按文本选中当前句并取前后文、构建 prompt（日志无 cue） |

### 13.4 实况与冒烟证据

**0.4.1–0.4.2 菜单标签、窗口边框、通知分类与图标统一验证（2026-12-21）：**

- **菜单标签与版本**：`TrayMenuProbe` 以 1.25 缩放渲染 440×488 预览，二级入口为「自定义提示词」「自定义快捷键」「弹窗设置」（无省略号）；截图顶部显示当前构建版本号 v0.5.0。`tray-menu-preview-version-mismatch.png` 另展示失配头部 `已连接扩展 0.4.6 · 请重新加载扩展`。弹窗设置对话框的标题、无障碍名、footer 与保存/取消/失败日志同步改名。
- **窗口外框（0.4.4）**：0.4.1–0.4.3 的 `DWMWA_COLOR_NONE` 只是不绘制 DWM 边框，留下 1px 透明框区（深色背景透出时仍是黑线），且窗口表面截图不含 DWM 框导致误判。0.4.4 改为把 `DWMWA_BORDER_COLOR` 设为与底色一致的不透明 COLORREF（#F5F6FA → `0x00FAF6F5`）；真实桌面 `CopyFromScreen` 逐像素验证三个对话框（125%）：左右底边与顶边外框像素均为 `(245,246,250)`，与相邻内容一致；修复前左外框像素为 `(10,10,10)`。原生标题栏、关闭按钮、圆角、阴影保留；集成测试 `chrome-border-color` 拒绝回退到 `DWMWA_COLOR_NONE`。**注意：这不是用户截图里仍看到的内部黑线，见下一条。**
- **品牌横幅暗边（0.4.5，用户看到的那条线）**：用户 0.4.4 截图（1166×834，自定义快捷键，125%）逐像素测量：窗口外框已是底色，但客户区首行 y=40 整行 `(122,122,128)`、首列 x=7 在 y=41–162（header 高度）整列 `(119,121,128)`。根因：`DialogHeaderPanel.OnPaintBackground` 用 18° 旋转 `LinearGradientBrush` 填充时 `SmoothingMode=AntiAlias`，GDI+ 把首行/首列画成半透明抗锯齿边，叠在黑色双缓冲底上约 `(125,126,134)`；用真实 `DialogHeaderPanel` 单独 `DrawToBitmap` 即可复现（首行 `(125,126,134)` vs 第二行 `(238,242,255)`）。0.4.5 在渐变填充期间改为 `SmoothingMode.None`，之后恢复 `AntiAlias` 画圆形装饰与底部浅色描边。真实桌面截屏验证三窗口：弹窗设置/自定义提示词/自定义快捷键的 header 首行与第二行、首列与第二列多处采样逐像素相等（238,242,255 起，最小通道和 728/735），不再有长条深色行/列；外框四边仍 `(245,246,250)`。固定集成测试 `header-edge-pixels` 渲染真实 header 防回退。详见 `tests/dialog-ui-evidence.txt` H 节。
- **提示词窗口**（`PromptDialogProbe`，真实 `PromptEditorDialog`）：1020×760；预览含当前句、模板值含 `{{cue}}`、保存返回 OK；自绘细滚动条可由滚轮驱动（首可见行 0→3），点击轨道跳到末尾（3→7），再拖动滑块回到顶部（7→0）；把模板改为空白点保存时窗口**保持打开**并就地显示错误，点「恢复默认模板」后恢复默认模板与帮助提示。见 `tests/dialog-ui-evidence.txt` A 节。
- **快捷键窗口**（`HotkeyDialogProbe` + `HotkeyInputProbe`）：录制 `Ctrl+Alt+K` 成功；小贴士卡片完整显示 2 行且状态行可见；同键校验保持打开、状态行底部 519 < 底部按钮区 550；`HotkeyInputProbe` 17/17 与 `--cmdkey` 16/16 通过。见 B/C 节。
- **弹窗设置窗口**（`TraySettingsProbe`，真实 `TraySettingsDialog`）：以混合值快照构造时六个开关均按快照初始化；默认全开时 96 dpi 客户区 900×669（高度按内容自适应）；关闭总开关后五个分类开关立即禁用但保留勾选值，重新开启总开关后恢复可用；分类开关可独立切换且不影响总开关或其它分类。截图 `tests/TraySettingsProbe/tray-settings-preview.png`；完整探针输出见 `tests/tray-settings-evidence.txt` C 节。
- **真实保存路径三轮（固定集成测试 `popup-settings-save`）**：在隔离的真实 `TrayApplicationContext.ShowTraySettings` 上点保存按钮：① 关闭「提醒与警告」「启动提示」→ 磁盘 `warnings=false, startup=false`，日志“弹窗设置已保存：总开关=开启，发送结果=开，操作成功提示=开，提醒与警告=关，失败与错误=开，启动提示=关（changed=True）”；② 重新打开看到 `warnings=false, startup=false`，关闭总开关 → 磁盘 `master=false` 且分类值保留，分类控件禁用但保留勾选值；③ 重新打开看到禁用状态，重新开启总开关并勾选「提醒与警告」保存 → 磁盘 `master=true, warnings=true, startup=false`。
- **分类门控（固定集成测试 `category-gates`）**：对发布 exe 用 `FakeFushiCli` + `WM_HOTKEY` + 未连接扩展逐项验证：关闭「发送结果」→ 提示词仍复制到剪贴板并记录 `弹窗设置中「发送结果」已关闭，跳过气泡通知。`；关闭「提醒与警告」的 `notActive` 触发与关闭「失败与错误」的 `invalidJson` 触发同样记录对应跳过日志；关闭总开关输出 `右下角弹窗通知已关闭，跳过气泡通知。`。
- **设置单元覆盖**：`SettingsTests` 的弹窗通知用例覆盖六个布尔值的默认值、旧文件补全、Clone/落盘往返、逐字段非法值回退与重写、`IsBalloonCategoryEnabled` 总开关/分类门控；`OrchestratorTests` 断言发送成功/排队/复制（SendStatus）、未就绪/无字幕（Warning）、读取/发送失败（Error）的分类归属。
- **高 DPI**（PerMonitorV2 / dpi=120 / 125%）：form 尺寸 1293×997（client 1275×950）、1168×837（1150×790）、1143×762（1125×715，内容自适应）；逐张检查无卡片/提示文字裁切、无底栏重叠。见 `tests/dialog-ui-evidence.txt` E 节。
- **扩展图标与托盘统一（0.4.2）**：`TrayIconExportProbe` 调用 `TrayIconFactory.RenderBitmap` 导出 `icon16/32/48/128.png` 与 `icon-1024.png`（16/32/48/128/1024 像素，圆外透明，含深蓝底/金环/白色 F）；扩展 manifest 图标与 `action.default_icon` 指向同一套 PNG，弹窗/设置页的圆形头像容器与深蓝阴影已更新。当前扩展语法 25/25、单元/契约/静态 85/85、隔离浏览器 26/26；打包 zip 46 个条目解压逐文件比对一致、`--fast` 25/25。截图 `extension/tests/browser/artifacts/popup-*.png`/`options*.png` 已目检；详 `tests/icon-evidence.txt`。
- **联合端到端**（`tests/joint/`，真实 0.4.3 exe + 0.4.3 扩展 + 本地 mock DeepSeek）：**13/13** 通过；**扩展**：单元/契约/静态 **85/85**、隔离 Edge 浏览器 **26/26**；通知设置仍只属于弹窗设置，扩展无通知设置 UI/协议/存储。

**0.4.3 版本不一致提示、固定集成测试与 CI（2026-12-21）：**

- **版本不一致集成测试 `version-mismatch-ui`**（真实 `TrayApplicationContext` + 真实 WebSocket 服务 + 测试客户端，见 `tests/integration-evidence.txt`）：旧扩展 `0.4.2` → 状态行 `已连接扩展 0.4.2 · 请重新加载扩展`、tooltip `Fushi Study Bridge · 扩展 0.4.2 较旧，请重新加载扩展`；同版本 `0.4.3` → `已连接扩展` 且无提示；较新扩展 `99.0.0` → `请升级托盘助手` / `较新，请升级助手`；WARN 次数严格为旧=1、旧重连后=1、对齐后=1、新版本=2（每个不一致版本每会话一次）。
- **扩展版本提示 T21**（隔离 Edge）：mock 助手先报告 `99.0.0` → 弹窗/设置页出现黄条 `当前扩展 0.4.3 比托盘助手 99.0.0 旧…` 与「重新加载扩展」按钮（截图 `popup-version-mismatch.png`、`options-version-mismatch.png`）；再报告 `0.0.1` → 文案改为提示升级助手、按钮隐藏；恢复 `0.4.3` → 黄条自动消失。浏览器套件 **26/26**（`--fast` 25/25）。
- **固定集成测试**：`dotnet run --project tests\FushiStudyBridge.IntegrationTests -c Release -- --exe publish\FushiStudyBridge.exe` → **5 passed / 0 failed**（`version-compare`、`icon-assets`、`version-mismatch-ui`、`popup-settings-save`、`category-gates`；约 12 秒）。
- **版本检查**：`node scripts/version.mjs check` 校验 manifest/package/构建属性/BridgeInfo/扩展常量与测试/当前文档/CHANGELOG 版本一致；本版 `0.4.2 -> 0.4.3` 由 `set` 批量更新 26 个文件 63 处，其余历史/证据引用人工核对。
- **CI**：`.github/workflows/ci.yml` 两个任务（`bridge`：版本检查→构建→96 项核心测试→publish→5 项集成测试→联合端到端；`extension`：语法/85 项单元→打包→解压逐文件 SHA-256 校验→解压包内 26 项隔离 Edge 套件）。最新 GitHub Actions 运行见 `tests/integration-evidence.txt` 与 Actions 页面。

**0.4.4 窗口边框最终修复（2026-12-21）：**

- 根因：0.4.1–0.4.3 的 `DWMWA_BORDER_COLOR = DWMWA_COLOR_NONE` 只抑制 DWM 绘制边框，1px 框区仍存在且透明，桌面/后方窗口的深色从中透出，看起来仍是一条黑线；此前的窗口表面截图（CUA/PrintWindow）不含 DWM 框，因而误判。
- 修复：`DialogUi.ApplyWindowChrome` 把 `DWMWA_BORDER_COLOR` 设为与 `form.BackColor` 相同的不透明 COLORREF（`ToColorRef(DialogPalette.Background)` = `0x00FAF6F5`），保留 ROUND 圆角；原生标题栏、按钮、阴影不变。
- 实测方式：直接启动对话框探针在可见桌面显示并 `CopyFromScreen` 截屏（不是窗口表面截图），125% 下三个窗口逐像素检查：左右底与顶边边框像素 `(245,246,250)` 与内容背景一致；修复前左框 `(10,10,10)` 透明透出深色桌面；修复后弹窗设置仅圆角弧外的 12 个像素露出桌面（正常圆角），提示词/快捷键边框环 0 个深色像素。完整数值见 `tests/integration-evidence.txt` E 节与 `tests/dialog-ui-evidence.txt` F 节。
- 回归：固定集成测试新增 `chrome-border-color`（6/6 通过），显式断言 `#F5F6FA → 0x00FAF6F5` 且不是 `DWMWA_COLOR_NONE`；扩展无逻辑变化，仅随版本更新为 0.4.4 并重跑全部套件。

**0.4.5 品牌横幅渐变暗边修复（真正解决用户截图里的黑线，2026-12-21）：**

- **用户 0.4.4 截图逐像素测量**（1166×834，自定义快捷键，125%）：窗口外框已经是底色；真正黑线在客户区内部——首行 y=40（标题栏正下方）整行 `(122,122,128)`，首列 x=7 在 y=41–162（品牌横幅高度）整列 `(119,121,128)`。即用户最初说的「上面和左边」。
- **根因**：`DialogUi.DialogHeaderPanel.OnPaintBackground` 用 18° 旋转的 `LinearGradientBrush` 填充整个横幅时开着 `SmoothingMode.AntiAlias`。GDI+ 对旋转渐变矩形的首行/首列做半透明抗锯齿（约 53% 覆盖），叠在 WinForms 黑色双缓冲底上成为约 `(125,126,134)` 的深灰线。用真实 `DialogHeaderPanel` 单独 `DrawToBitmap` 可稳定复现：未修时首行 `(125,126,134)`、第二行 `(238,242,255)`。
- **修复**：渐变 `FillRectangle` 前临时 `g.SmoothingMode = SmoothingMode.None`，填充后恢复 `AntiAlias` 画圆形装饰与底部浅色描边；其他渐变（按钮 90°）不受影响。
- **真实桌面验证**（`CopyFromScreen`，125% / dpi=120，直接启动对话框探针）：弹窗设置/自定义提示词/自定义快捷键三个窗口 header 首行与第二行、首列与第二列多处采样逐像素相等（`(238,242,255)` 起；最小通道和 728/735）；整窗不存在长条深色行/列；外框四边仍 `(245,246,250)`（保留 0.4.4 修复）。修复前同位置首行/首列约 `(119–125,121–126,128–134)`。详见 `tests/integration-evidence.txt` B 节与 `tests/dialog-ui-evidence.txt` H 节。
- **回归**：固定集成测试新增 `header-edge-pixels`（真实 `DialogHeaderPanel` 离屏渲染，断言首行/首列浅色且与相邻行/列同色；7/7 通过）；扩展逻辑无变化，仅版本号同步为 0.4.5 并重跑全部套件。

**0.4.6 托盘退出再启动后的自动重连修复（2026-12-22）：**

- **现象**：退出托盘后扩展显示「未连接，自动重试中」；重新启动托盘后仍长时间停在重连状态，必须点一次扩展弹窗的「重新连接」才连上。
- **根因**：扩展断线退避上限原为 30 秒（±15% 抖动，最长约 34.5 秒）。托盘退出期间重试次数累计到上限；重启托盘时下一次重试可能还在 27–30 秒后。此时弹窗每 900ms 的 `UI_GET_STATE` 轮询只读状态并保持 SW 存活，不触发连接。隔离 Edge 探针（停 mock 助手到 attempt≥6 再恢复，弹窗打开）：0.4.5 自动连回耗时 **26.9 秒**；真实日志也显示 22:04:09 重启托盘、22:04:32 才握手（约 23 秒）。
- **修复**：退避改为 `0.6s → 1.2s → 2.4s → 4s`（上限 **4 秒**）；popup/设置页轮询 `UI_GET_STATE` 时若断线且无进行中的连接/重试，立即 nudge 一次重连（同一时刻最多每 1.2 秒一次）。协议、助手行为、手动重连按钮与 30 秒 alarm 兜底不变；助手仅随版本号更新。
- **实测**：隔离 Edge 探针 0.4.6 弹窗打开时 **1.7 秒**自动连回；不打开弹窗纯定时器 **2.1 秒**。新增浏览器 E2E **T22**：mock 助手停止至 `attempt≥6` → 弹窗显示「未连接，自动重试中」→ 同端口/令牌恢复后不点任何按钮 → 6 秒内自动 `hello`、回到「已连接」且错误卡消失；实测 **1.947 秒**通过。隔离 Edge 套件 **27/27**；解压包 `--fast` **26/26**；扩展单元 85/85；联合端到端 13/13。

**0.5.0 鼠标侧键全局快捷键（2026-12-25）：**

- **语法/解析**：`Mouse4`（后退侧键 XBUTTON1）、`Mouse5`（前进侧键 XBUTTON2），可单独使用或搭配 Ctrl / Alt / Shift / Win；别名 `XButton1/2`、`MouseBack/Forward`、`MouseSide1/2`、`SideButton1/2`、`侧键1/2` 规范化为 `Mouse4/5`。`HotkeySpec` 新增 `MouseButton`（0=键盘，1/2=侧键）与 `IsMouse`；`HotkeyParser.TryFromMouseButton` 供录制器使用；键盘热键「至少一个修饰键」规则不变。
- **运行**：`HotkeyManager` 在存在侧键绑定或录制期间安装 `WH_MOUSE_LL` 全局低级鼠标钩子；按「侧键 + 当时确切修饰键」查表（`Mouse4` 与 `Ctrl+Mouse4` 为不同绑定）。命中时吞掉 down 与 up（用第二个测试钩子验证透传数为 0），`PostMessage` 给隐藏热键窗口后走原 `Pressed → StartTrigger`；未绑定侧键/不匹配修饰键原样透传。键盘 `RegisterHotKey` 路径不变；重复侧键被拒绝；`TryBeginMouseCapture` 录制优先于触发热键。
- **界面**：`HotkeyEditorDialog` 新增 3 参数构造（`HotkeyManager?`；2 参数探针构造保留），副标题/状态行/录制小贴士说明侧键；录制中直接按侧键即可，状态显示 `已录制：Mouse4（后退侧键）…` / `Ctrl+Mouse5（前进侧键）`；取消/失焦/清空/恢复默认/保存/关闭均释放录制。125% 截图与 96 dpi 96→125% 布局均无重叠（96 dpi `statusBottom=536 ≤ footerTop=550`；125 dpi `599 ≤ 708`；小贴士 3 行）。
- **验证**：
  - 核心单元新增 `Hotkey: mouse side buttons Mouse4/Mouse5 …`：解析/别名/组合/`TryFromMouseButton`/非法值/重复校验（总计 **97 项：95 passed + 2 skipped**）。
  - 固定集成测试 **`mouse-hotkey`**（第 8 项）：真实 `HotkeyManager.Apply("Mouse4","Ctrl+Mouse5")` 2 项注册 0 issues；对真实 `MouseHookCallback` 注入合成 XBUTTON1：down/up 均返回 1 吞掉且 `Pressed=Context`；仅绑 `Ctrl+Mouse4` 时裸 Mouse4 返回 0 透传；重复 Mouse4 → 1 注册 + 1 issue；`TryBeginMouseCapture` 可用；键盘+鼠标共存。固定集成 **8/8**（12.4 秒）。
  - 本地真实输入探针 `HotkeyMouseProbe`（`SendInput` 注入 XBUTTON1/2，探针窗口前台；用先安装的第二个钩子观察 Manager 是否透传）：**14/14** 通过——无绑定时侧键透传（testHookDelta=2）；`Mouse4→Context`、`Mouse5→Current` 各触发一次且被吞（delta=0）；`Ctrl+Mouse4` 命中而裸 Mouse4 透传（delta=2）；录制中按已绑定的 Mouse4 录成 `Mouse4` 且 `pressedDelta=0`；按住 Ctrl 按 XButton2 录成 `Ctrl+Mouse5`；对话框关闭后 Mouse4 绑定仍生效；清空后侧键恢复透传；键盘+鼠标 2 项注册。
  - 扩展无逻辑改动（仅版本 0.5.0）：语法 25/25、单元 85/85、隔离 Edge 27/27、打包 46 条目 / 898,597 字节 / 解压逐文件 SHA-256 一致 / `--fast` 26/26；联合端到端 13/13。

**LIVE 测试（v0.1.0 只读，2026-12-20，Fushi 视频暂停；0.5.0 本次环境无播放视频而跳过）：**

- 发现：`registry` → `<Fushi 安装目录>\fushi_cli.exe`（路径已脱敏）；注册表 `InstallLocation` 也命中其安装目录。
- 真实字幕：`episode.ja.srt`（文件名已脱敏），`format=srt, encoding=utf-8, cues=367`。
- 一次运行：`positionMs=660560`，`timeIndex=197`（按时间命中的是另一句） vs `chosenIndex=194`，`match=text`（按文本匹配当前句），
  `before=1, after=1`，prompt 363 字符、`contextIncluded=True`、`truncated=False`。
- 另一时刻 `positionMs=543009`：`timeIndex=-1`、`chosenIndex=155`、`match=text`。两次都证明字幕延迟/时间轴不同步时上下文仍正确。
- 过程中仅调用 `fushi_cli.exe video player --json --no-launch` 与 `File.ReadAllBytes`；未写 Fushi 目录/DB/字幕；日志不含字幕原文。

**发布产物冒烟（v0.1.0 记录，`tests/smoke.ps1`，实际启动 `publish\FushiStudyBridge.exe`；脚本需 Fushi 正在播放视频）：**

脚本对应用**自己的**隐藏热键窗口 `PostMessage(WM_HOTKEY, …)` 来走真实热键路径（不模拟系统键盘输入），依次验证：

1. 首次启动自动生成 `settings.json`（默认 port 47831、32 hex token、默认模板/热键）。
2. 改为临时端口 + 不常用热键 `Ctrl+Alt+Shift+F11/F12` 重启：服务监听、两个热键注册成功、进程存活。
3. 找到 `FushiStudyBridge.HotkeyWindow`。
4. 无扩展连接：按带上下文热键 → 真实 `fushi_cli` 只读读取 → 真实 SRT 上下文 → 完整提示词写入 Windows 剪贴板
   （含默认中文模板、【前文】/【后文】/【当前句】、无占位符/LRM）；日志不含当前字幕原文与 token。
5. 用 `ClientWebSocket` 连 `/ws?token=…`：收到 `ready` → `hello` → 日志“扩展已连接” → `ping`→`pong`。
6. 已连接后按带上下文热键：收到 `prompt`，`meta.mode=context`、`meta.cue` 非空、`meta.title` 已清洗、`meta.playbackMode=video`、
   `id` 为 GUID、`text` 含前后文；剪贴板**未被改写**。
7. 等过去抖窗口后按仅当前句热键：收到 `prompt`，`meta.mode=current`、`text` 无前/后文。
8. 回传 `ack` + `result(ok=true,state=sent)`：日志记录 `ack/result`，连接仍 `ping`→`pong`；最终日志无字幕原文/token。
9. **单实例 Mutex**：同数据目录启动第二个实例 → 日志记录“已有同数据目录的实例在运行”，第二实例被拦住（等待提示框），
   第一个实例的 WebSocket 仍 `ping`→`pong`。
10. **热键冲突/重复**：另一个隔离配置里 `hotkey == hotkeyCurrent == Ctrl+Alt+Shift+F9` → 第一个注册成功、第二个以
   `err=1409` 失败并写 WARN 日志“仍可通过托盘菜单触发”；进程不退出，WebSocket 仍在监听
   （`tests/smoke-hotkey-conflict.log`）。
11. 结果：v0.1.0 记录 **SMOKE RESULT: ALL CHECKS PASSED**（`tests/smoke-results.txt`）。

> **验证环境的说明**：本次执行环境对子进程写入 `%TEMP%` / `%LOCALAPPDATA%` 有限制（PowerShell 自身可写，但 .NET 子进程被拒绝）。
> 因此冒烟脚本使用 `--data-dir` 指向工作区内 `.smoke-data`，并通过环境变量把单文件解压目录与 WinForms 临时 manifest 重定向到该目录；
> 这只是测试脚本的适配，不影响产品逻辑。普通 Windows 桌面环境默认 `%LOCALAPPDATA%\FushiStudyBridge` 可写，无需任何重定向。
> 默认数据路径的拼装、目录创建失败时的降级由单元测试覆盖；`Program` 中也已捕获 `Application.EnableVisualStyles` 在不可写 TEMP 下的异常并继续运行。
> 冒烟用完整字幕的真实路径、真实 Fushi 状态与真实发布 exe（`--live` 测试和冒烟在写入前已确认 Fushi 有非空 cue）。

### 13.5 复跑冒烟

```powershell
cd C:\path\to\fushi-study-bridge\bridge
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tests\smoke.ps1
```

- 需 Fushi 正在运行并暂停在字幕上（当前 cue 非空）；脚本只读 Fushi；会创建并使用自己的工作区数据目录 `.smoke-data`
  （`-DataDir` 可改；结束时**不**自动删除，便于查看 `logs\bridge.log`；可手动删除）。
- 脚本会临时占用随机端口和不常用热键（`Ctrl+Alt+Shift+F11/F12`，冲突测试用 `F9`），结束时强杀自己启动的隔离实例；
  不会触碰真实用户数据目录。第 10 步的隔离配置在 `.smoke-data\hotkey-conflict\`。
- `tests/smoke.ps1` 为 UTF-8 BOM（Windows PowerShell 5.1 正确解析中文所需）。

---

## 14. 卸载

1. 右键托盘图标 → **退出**（热键随进程退出自动注销；服务停止；日志写完）。
2. 结束进程（若仍存在）：任务管理器结束 `FushiStudyBridge.exe`。
3. 删除本工具自己的文件和目录（**只删这些**）：
   - 程序文件：`bridge\publish\`（或你把 `FushiStudyBridge.exe` 放到的地方）；
   - 数据目录：`%LOCALAPPDATA%\FushiStudyBridge\`（`settings.json`、`logs\`、备份文件）；
     如用过 `--data-dir` / `FUSHI_STUDY_BRIDGE_DATA_DIR`，删除对应目录。
4. 浏览器扩展：在扩展管理页移除；如曾手动设置，清除扩展的 `chrome.storage.local.bridgeUrl`。
5. **不需要**卸载/修复 Fushi，也不会删 Fushi 的任何文件；本工具不写注册表 Run、不装服务、不建计划任务，无残留自启动。
   （`publish` 单文件首次运行可能在 `%TEMP%\.net\FushiStudyBridge` 留下 native 解压缓存，可按需删除。）

---

## 15. 已知限制与注意事项

- **仅 Windows x64**；`publish` 为 win-x64 自包含。使用 WinForms、Win32 `RegisterHotKey` 与 `WH_MOUSE_LL`（不跨平台）。
- **二级对话框外观**：固定浅色主题（不跟随系统深色模式/不提供主题切换），沿用原生标题栏；Windows 11 上 DWM 的 1px 外框色设为与对话框底色一致（0.4.4；不要使用会留下透明缝的 `DWMWA_COLOR_NONE`），旧版 Windows 保留系统默认边框；品牌横幅渐变填充关闭抗锯齿（0.4.5），避免旋转 `LinearGradientBrush` 在首行/首列留下深色暗边。高 DPI 通过 WinForms `AutoScaleMode.Dpi` + 自绘按 `DeviceDpi` 缩放，已在 125%（dpi=120）下逐张检查；超宽/超低分辨率或 150% 以上缩放未做实机自动化验证。提示词窗口可调整大小但有最小尺寸，快捷键固定；弹窗设置高度按内容自适应并限制在工作区内；表单内容超出窗口高度时不提供整表滚动。
- **弹窗设置**：托盘菜单「弹窗设置」含「右下角弹窗通知」总开关 + 「发送结果」「操作成功提示」「提醒与警告」「失败与错误」「启动提示」五个分类开关；通知分类之外没有更细的逐事件开关（例如“已发送”和“已排队”共用「发送结果」）。启动时若同时有多条启动检查，仍汇总为一条启动气泡，其分类取其中最高严重级别对应的分类。提示词与快捷键各有对话框；其余设置改 `settings.json` 后点“重新加载设置”。没有安装器/自动更新/自动开机。
- **热键可能被占用**（1409 等）：该热键不可用，但另一个热键/托盘菜单仍可用，并会气泡+日志说明；没有自动换键。鼠标侧键由全局钩子捕获，不经过 `RegisterHotKey`：绑定后会吞掉该侧键（浏览器默认后退/前进随之被接管，这是绑定生效的预期行为）；未绑定的侧键不受影响。鼠标驱动软件把侧键改写成键盘宏/DPI 切换等其他功能时，本工具无法识别。`WH_MOUSE_LL` 需要托盘助手在交互式桌面会话中运行（RDP 断开/无桌面时本来就不可用）。
- **托盘通知**依赖 Windows 通知区域；专注助手/通知设置可能把它收进通知中心或不弹；关键错误同时写日志。可在弹窗设置关闭总开关或按分类关闭；关闭后只跳过气泡，实际发送/复制、日志、托盘状态与扩展最近错误仍在。
- **剪贴板**需交互式桌面会话；被其它程序占用时会重试（6 次），失败则气泡“未能复制提示词”。无桌面/RDP 断开时托盘不可用。
- **默认数据目录不可写**时（权限/受限环境）：应用以内存默认值继续运行并警告，但不会持久化设置/token；请用 `--data-dir` 指向可写目录。
- **`--data-dir` 解析失败**/缺值：使用默认目录并给出启动提示。
- **Fushi 读取**只支持视频播放页的只读状态（`playbackMode` 固定 `"video"`）；不支持有声书/漫画/阅读器；Fushi 未运行或没有视频/cue 时只提示不发送。
- **图形字幕/硬字幕**不支持（没有文本 cue）；内封文本轨道只要 CLI 返回 cue 即可用，上下文仍依赖 `subtitle` 文件路径（没有则只发当前句）。
- **字幕延迟**：靠文本就近匹配；若当前句在字幕文件里完全找不到（或短于 3 字且不完全相等），可能退化为时间上下文或仅当前句。
  若 `subtitle` 字段为空，只发当前句（仍成功）。
- **旧编码**（无 BOM 的 Shift-JIS/GBK/韩文/Big5 等）是打分启发式，短文本/纯汉字可能判错；UTF-8 与带 BOM 的 UTF-16/32 可靠。
- **上下文/长度**：`contextBefore/After` 钳制 0–10；prompt 上限 12000 字符（超长安全截断，可能丢尾部上下文/模板尾部）；单条上下文 2000 字符。
- **单连接投递**：prompt 只发给最近 hello 的连接；多扩展/多窗口时旧连接收不到。没有消息队列；扩展不在线时的热键只复制剪贴板，不补发。
- **扩展侧**：`focusDeepSeek` 仅保留字段，助手不执行聚焦；通知开关只由弹窗设置维护，扩展不再保存或发送它；扩展的排队与错误处理由扩展负责；`result.detail` 仅气泡显示。
- **keepalive**：服务端 20s WS ping、>75s 无任何帧关闭（1001）。不发任何帧也不回 pong 的旧客户端会被判失效；浏览器/扩展按协议会自动 pong。
- **安全**：无 TLS（仅回环），`ws://` 明文；token 存于设置文件，同用户进程可读；配对地址勿分享。不验证扩展 Origin（认证靠 token）。
- **日志隐私**：不写字幕正文/提示词/token，但会写**字幕文件名**（可能含作品名）与字符数等元数据；只保留一个 `.1` 滚动文件。
- **.NET 6 已 EOL**：本项目按 SDK 6 约束构建；自包含发布不受目标机 runtime 影响。
- **单文件解压**：首次启动需可写的临时目录（默认 `%TEMP%\.net`）；受限环境设 `DOTNET_BUNDLE_EXTRACT_BASE_DIR`。
- **从低完整性目录运行会静默失效**：若把 `FushiStudyBridge.exe` 放在带
  `Low Mandatory Level` 的工作区/沙箱目录（`icacls <exe>` 可见）直接运行，Windows 会
  以低完整性运行它：可监听、读 Fushi，但写 `%LOCALAPPDATA%` 日志与 `Shell_NotifyIcon`
  托盘注册都会失败（无日志、无托盘图标）。请运行 `install.ps1` 安装到
  `%LOCALAPPDATA%\Programs\FushiStudyBridge\` 的副本，或复制到普通目录。
- **Windows 11 托盘图标默认在 `^` 溢出菜单**：可在「设置 → 个性化 → 任务栏 →
  其他系统托盘图标」打开，或点 `^` 把图标拖到任务栏固定。
- **注册表读取**仅读取卸载项（只读）；若注册表里多个 Fushi 条目，取先命中的 InstallLocation。
- **测试用假 CLI** 只在 `tests/`，不随发布产物分发。

---

## 16. 功能验证清单

- [x] FushiClient：自动发现（配置 > env > 注册表 InstallLocation > 程序目录 > 常见目录 > PATH）；固定 `video player --json --no-launch`（选项在子命令后）；UTF-8 stdout；2.5s 超时；JSON 解析；active/ready/cue 错误清楚；只读。
- [x] 字幕清洗 + SRT/ASS 解析（多行/CRLF/样式/ASS 覆盖/编码/BOM）+ `positionMs` 对时 + 文本就近匹配；`contextBefore/After` 可配（默认 1）。
- [x] PromptBuilder：4 个占位符；默认中文精读老师模板；清理空行；上限/安全截断；无上下文自然。
- [x] 设置：默认 `%LOCALAPPDATA%\FushiStudyBridge\settings.json`；首次生成；port 47831；随机 32 hex token；全部字段默认；`FUSHI_STUDY_BRIDGE_DATA_DIR` 与 `--data-dir`；读取错误不崩并提示；配对 URL 拼接。
- [x] 全局热键：隐藏 NativeWindow `RegisterHotKey/UnregisterHotKey`；解析 `Ctrl/Alt/Shift/Win` + 常用键；退出注销；失败气泡+日志
  （冒烟第 10 步实测重复配置 → 1409 警告、进程存活、服务可用；退出注销路径见 `HotkeyManager.Dispose`/`ShutdownCore`）。
- [x] WebSocket：`TcpListener` 仅 127.0.0.1；严格 Upgrade `/ws?token=` + Accept 握手；masked 客户端文本/close/ping/pong/分片；服务端 unmasked 文本；hello/ping→pong/ack/result；旧版 `set-notifications` 按未知类型忽略；非阻塞；可重连；异常日志；集成测试。
- [x] 弹窗设置（0.4.1）：托盘菜单「弹窗设置」打开对话框，总开关 + 五个通知分类（发送结果/操作成功提示/提醒与警告/失败与错误/启动提示）独立门控；保存写回 `settings.json` 并立即生效；总开关关闭时分类控件禁用并保留值；关闭时只跳过对应气泡，实际发送/复制、日志、托盘状态与扩展错误仍保留；六开关缺省 true、旧文件补全、非法值回退、Clone/往返、门控谓词、探针、三轮真实保存与真实 exe 分类跳过日志均有测试；扩展不参与。
- [x] Orchestrator：非阻塞；读→清洗→上下文→prompt→已 hello 发送，否则 STA 剪贴板+气泡“已复制，可手动粘贴”；错误气泡不弹模态；result `ok=false` 显示 detail；400ms 去抖；日志不写字幕正文。
- [x] 托盘：运行时绘制图标；自绘圆角右键菜单（顶部连接状态头/版本、图标、热键徽标、↑↓/Enter/Esc 与点击外部关闭、「自定义提示词」「自定义快捷键」）；tooltip 连接状态；单实例 Mutex（冒烟第 9 步实测）；日志本地滚动。
- [x] 二级对话框统一界面（0.4.0 引入，0.4.1 细化，0.4.4 修正外框色，0.4.5 修正横幅渐变暗边）：`DialogUi.cs` 品牌横幅/圆角卡片/按钮/输入外壳/药丸开关/细滚动条/DWM 外框色与底色一致/渐变填充首行首列无暗边；提示词窗口（实时预览、滚轮/轨道/拖动滚动、空模板就地校验、恢复默认）、快捷键窗口（录制卡片、小贴士、独立状态行、同键校验不遮挡底栏）、弹窗设置窗口（总开关 + 五个分类开关 + 实时状态 + 两列说明网格 + 自适应高度）；真实探针、三轮真实保存、分类门控日志、真实桌面截屏外框与横幅边界逐像素检查、125% 高 DPI 逐张检查通过。
- [x] 图标统一（0.4.2）：`TrayIconFactory.RenderBitmap` 同一套参数绘制托盘/扩展 F 徽标；`TrayIconExportProbe` 导出扩展 16/32/48/128/1024 PNG；manifest、弹窗、设置页与 `brand-icon`/`hero-icon` 圆形样式更新；旧图标生成脚本移除；导出尺寸/哈希/像素检查、扩展 85/85 + 26/26 + 打包 46 条目与 `--fast` 25/25 通过。
- [x] 版本不一致提示（0.4.3）：`BridgeVersion.Compare` + `HelloedClientVersions` 助手侧状态行/tooltip/WARN 一次/提醒气泡（受「提醒与警告」分类控制）；`status.js` 版本比较与提示文案、弹窗/设置页黄条、较旧时「重新加载扩展」按钮、较新时提示升级助手、对齐后隐藏；`version-mismatch-ui` + T21 覆盖旧/同/新/重连；旧版扩展无 UI 时助手侧仍提示。
- [x] 固定集成测试 + CI + 版本检查（0.4.3）：`FushiStudyBridge.IntegrationTests` 5 项（版本比较、图标逐像素同源、版本提示 UI、三轮真实保存、真实 exe 分类门控）；`.github/workflows/ci.yml` `bridge`/`extension` 双任务；`scripts/version.mjs check/set`；真实桌面与 125% 探针截图、扩展 85/85 + 26/26 + 打包 46 条目/解压 `--fast` 25/25、联合端到端 13/13 通过。
- [x] 窗口边框真正修复（0.4.4）：放弃会留下透明 1px 缝的 `DWMWA_COLOR_NONE`，改为与底色一致的不透明 DWM 边框色（`ToColorRef` → `0x00FAF6F5`）；真实桌面截屏逐像素验证三个二级窗口（修复前左框 (10,10,10) → 修复后 (245,246,250)）；集成测试 `chrome-border-color` 防回退。
- [x] 品牌横幅黑线真正修复（0.4.5）：用户 0.4.4 截图定位到窗口内部 header 首行/首列（y=40 行 (122,122,128)、x=7 列 (119,121,128)）；根因是旋转渐变在 AntiAlias 下的半透明首行/首列叠黑色双缓冲底；改为渐变填充时 `SmoothingMode.None`；真实桌面截屏验证三个窗口 header 首行/首列与次行/次列逐像素相等；集成测试 `header-edge-pixels` 防回退。
- [x] 托盘退出再启动自动重连（0.4.6）：重连退避上限 30s→4s；popup/设置页 `UI_GET_STATE` 轮询时断线立即 nudge（每 1.2s 最多一次）；探针 26.9s→1.7s（弹窗）/2.1s（无弹窗）；新增隔离 Edge E2E T22（停服到 attempt≥6 → 恢复 → 6 秒内自动连回、无需点击）实测 1.947s；套件 27/27、解压 `--fast` 26/26。
- [x] 鼠标侧键全局快捷键（0.5.0）：`HotkeyParser` 支持 `Mouse4`/`Mouse5`（单独或搭配修饰键、常见别名）；`HotkeyManager` `WH_MOUSE_LL` 钩子精确匹配、吞 down/up、透传未绑定侧键、录制优先；`HotkeyEditorDialog` 录制与提示；新增单元测试（97 项总数）、集成 `mouse-hotkey`（8/8）与本地 `HotkeyMouseProbe` 14/14；扩展/联合套件通过。
- [x] 构建/测试/publish：Release 0 warn/0 error；0.5.0 非 LIVE **95 passed + 2 skipped**（97 项）；固定集成测试 8/8；联合端到端 13/13；v0.1.0 实机冒烟 ALL CHECKS PASSED；自包含单文件在 `bridge/publish/`。
- [x] 只读 Fushi，未启动额外 Fushi，未改 Fushi 数据；未写注册表 Run/开机启动。
