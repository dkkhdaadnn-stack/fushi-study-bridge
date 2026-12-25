# Changelog

本项目遵循 [Semantic Versioning](https://semver.org/lang/zh-CN/)；日期使用本地日期。下载与校验和见 [Releases](https://github.com/dkkhdaadnn-stack/fushi-study-bridge/releases)。

## [0.5.0] - 2026-12-25

### 新功能：全局快捷键支持鼠标侧键（Mouse4 / Mouse5）

- **支持范围**：键盘热键继续用 `RegisterHotKey`；鼠标的**后退侧键 = `Mouse4`（XBUTTON1）**、**前进侧键 = `Mouse5`（XBUTTON2）** 也可作为全局快捷键。两个动作可以分别绑定一个侧键，例如 `hotkey=Mouse4`、`hotkeyCurrent=Mouse5`；也可以搭配修饰键（`Ctrl+Mouse4`、`Alt+Shift+Mouse5` 等）。侧键**可单独使用**，不再强制要求修饰键（键盘热键仍至少需要一个 Ctrl / Alt / Shift / Win）。
- **录制**：在「自定义快捷键」里点「录制…」后直接按鼠标侧键即可录成 `Mouse4` / `Mouse5`；按住 Ctrl/Alt/Shift 再按侧键则录成组合键。录制由 `HotkeyManager` 的全局低级鼠标钩子捕获，即使侧键已绑定热键，录制时也只录入、不触发动作。
- **绑定后的行为**：`HotkeyManager` 安装 `WH_MOUSE_LL` 低级鼠标钩子，按「侧键 + 当前确切修饰键」匹配；命中时**同时吞掉按下与松开的 XBUTTON 事件**（避免在浏览器里同时触发后退/前进），并向隐藏热键窗口投递消息后走原有 `Pressed → StartTrigger` 路径；未绑定的侧键或无修饰键要求的场景原样透传，不干扰浏览器默认后退/前进。两个动作不能共用同一侧键组合（重复在对话框和 `Apply` 层都会被拒绝）；同一自定义热键配置中的 `Ctrl+Mouse4` 与裸 `Mouse4` 互不冲突、精确匹配。
- **语法与别名**：`HotkeyParser.TryParse` 接受 `Mouse4` / `Mouse5` 以及 `XButton1` / `XButton2`、`MouseBack` / `MouseForward`、`MouseSide1` / `MouseSide2`、`SideButton1` / `SideButton2`、`侧键1` / `侧键2`，规范化为 `Mouse4` / `Mouse5`；支持 `Mouse4` 单独或 `Ctrl+Mouse4` 等任意修饰键组合。`HotkeySpec` 新增 `MouseButton` / `IsMouse`，`HotkeyParser.TryFromMouseButton` 供录制器使用；`HotkeySettingsValidator` 的重复校验对侧键同样生效。
- **文档/界面**：快捷键窗口的副标题、默认状态行、录制中/已录制状态与「录制小贴士」均说明鼠标侧键（`Mouse4` 后退 / `Mouse5` 前进，可单独使用或搭配修饰键）；小贴士 3 行仍完整显示，状态行不压底栏（96 dpi `statusBottom=536 ≤ footerTop=550`；125 dpi `599 ≤ 708`）。
- **回归/验证**：
  - 核心单元测试新增 `Hotkey: mouse side buttons Mouse4/Mouse5 …`：裸侧键、组合键、别名、`TryFromMouseButton`、非法值、重复校验。
  - 固定集成测试新增 `mouse-hotkey`（第 8 项）：真实 `HotkeyManager.Apply("Mouse4","Ctrl+Mouse5")` 注册成功；向真实私有 `MouseHookCallback` 传入合成的 XBUTTON1 按下/松开，验证两者均返回 1 被吞掉且 `Pressed=Context`；仅绑定 `Ctrl+Mouse4` 时裸 `Mouse4` 返回 0 透传；重复侧键被拒绝；`TryBeginMouseCapture` 可用；键盘+鼠标可共存。
  - 本地真实输入探针 `HotkeyMouseProbe`（`SendInput` 注入 XBUTTON1/2；用第二个测试钩子观察是否透传）：**14 / 14** 通过——`Mouse4→Context`、`Mouse5→Current` 均被吞掉；`Ctrl+Mouse4` 命中而裸 `Mouse4` 透传；录制中按已绑定的 `Mouse4` 录成 `Mouse4` 且不触发动作；`Ctrl+Mouse5` 录制成功；对话框关闭后绑定仍生效；清空后侧键恢复透传；键盘+鼠标共存。探针还验证了 125% 对话框布局与截图。
- **验证汇总**：核心/单元 **95 passed + 2 skipped**（共 97 项）；固定集成测试 **8 / 8**（12.4 秒）；联合端到端 **13 / 13**；扩展语法 25/25、单元 85/85、隔离 Edge 27/27、打包 46 条目 / 898,597 字节 / 解压逐文件一致 / `--fast` 26/26。扩展逻辑无改动，仅随版本号更新为 0.5.0。
- **发布物**：exe `137,098,359` 字节，SHA-256 `99d13218a892e6cbecb2f9da4e3cc26a962d242639e342efed5266bbe73642a7`；扩展 zip `898,597` 字节，SHA-256 `5824359d7ef53a3306b53f32803edf5c2cf41f0c844d4c9fa6dafc5a51c878bb`；完整包与校验和见 Release 附件。

## [0.4.6] - 2026-12-22

### 修复：退出托盘再启动后，扩展长时间停在「正在重连」，必须手动点「重新连接」

- **现象**：退出托盘后扩展显示「未连接，自动重试中」；重新启动托盘后仍长时间停在重连状态，点一次扩展弹窗的「重新连接」才会立刻连上。
- **根因**：扩展断线重连的指数退避上限是 **30 秒**（±15% 抖动，实际最长约 34.5 秒）。托盘退出期间重试次数不断累加，退避很快升到上限；托盘重新启动时，下一次自动重试可能还在近 27–30 秒之后。此时打开弹窗只会每 900ms 轮询 `UI_GET_STATE` 读状态、并让 Service Worker 保持存活，**不会触发新的连接尝试**；所以看起来像「一直重连、必须点按钮」。用隔离 Edge 实测（停止 mock 助手到 `attempt=6` 再恢复）：0.4.5 自动连回耗时 **26.9 秒**；真实桥日志也显示 22:04:09 重启托盘、22:04:32 才握手（约 23 秒）。
- **修复**：
  - 重连退避改为 `0.6s → 1.2s → 2.4s → 4s`（**上限 4 秒**，±15% 抖动，成功连接后重置）；本机回环连接失败成本很低，托盘重启后最多约 4 秒自动连回。
  - 新增 **UI nudge**：popup/设置页轮询 `UI_GET_STATE` 时，若当前断线且没有进行中的连接/退避重试，立即触发一次重连；同一时刻最多每 1.2 秒一次（托盘未启动时也不会空转刷请求）。因此重启托盘后只要弹窗开着，通常 1–2 秒内自动恢复，无需点击「重新连接」。
  - 协议、托盘助手行为、手动「重新连接」按钮与 `chrome.alarms` 每 30 秒兜底均保持不变；托盘助手仅随版本号更新为 0.4.6。
- **实测**：
  - 隔离 Edge 探针（弹窗打开）：0.4.5 为 **26.9s**；0.4.6 为 **1.7s**；不打开弹窗、纯定时器重连为 **2.1s**。
  - 新增浏览器端到端 **T22**：mock 助手停止直到退避累计 `attempt≥6`，弹窗显示「未连接，自动重试中」；同一端口/令牌恢复助手后**不点任何按钮**，断言 6 秒内自动 `hello`、回到「已连接」且错误卡消失；实测 **1.947s**，通过。

### 验证

- 托盘助手：Release 构建 0 warning / 0 error；非 LIVE **94 passed + 2 skipped**（96 项）；固定集成测试 **7 / 7**（12.2 秒）；联合端到端 **13 / 13**。
- 扩展：语法 **25 / 25**；单元/契约/静态 **85 / 85**；隔离 Edge **27 / 27**（新增 T22）；打包 v0.4.6 zip **46 个条目**、`900,360` 字节，解压逐文件 SHA-256 一致，解压目录 `--fast` **26 / 26**（跳过 30 秒 T20，仍含 T22）。
- 发布物：exe `137,090,167` 字节，SHA-256 `7ab411f5125e2271b572fa8b2d1266f5f03ab24e77764b293276609c2ec2d732`；扩展 zip `900,360` 字节，SHA-256 `1ccbf3bb5c497afd72199f483a55e360c1227c93e08395a7d45f79130d5cc3f6`；完整包与校验和见 Release 附件。

## [0.4.5] - 2026-12-21

### 真正找到并修掉二级窗口“黑线”：标题区渐变的首行/首列抗锯齿暗边

- **根因（0.4.4 的 DWM 外框修复并没有解决用户截图里的那条线）**：用户 0.4.4 截图逐像素分析显示，黑线位于窗口**内部**——`(0,40)` 起整行 `(122,122,128)`（标题栏正下方 1px 横线）以及 `(7,41)–(7,162)` 整列 `(119,121,128)`（品牌横幅左侧 1px 竖线，仅 header 高度）。窗口外框本身已是底色。
- **绘制原因**：`DialogHeaderPanel.OnPaintBackground` 用 18° 旋转的 `LinearGradientBrush` 填充整个 header，且当时 `Graphics.SmoothingMode = AntiAlias`。GDI+ 对抗锯齿的旋转渐变矩形把**首行与首列**画成半透明抗锯齿边，叠在 WinForms 黑色双缓冲底上后变成深灰线；只影响上边与左边，正是用户一直说的「上面和左边」。用同一个 `DialogHeaderPanel` 单独 `DrawToBitmap` 即可稳定复现（未修时首行 `(125,126,134)`，第二行 `(238,242,255)`）。
- **修复**：填充渐变前设 `g.SmoothingMode = SmoothingMode.None`，`FillRectangle` 后再恢复 `AntiAlias` 画柔和圆形装饰与底部浅色描边。首行/首列现在与相邻行/列完全一致（`(238,242,255)` 起）。
- **真实桌面验证（125% / dpi=120，`CopyFromScreen`）**：弹窗设置、自定义提示词、自定义快捷键三个对话框的 header 首行 vs 第二行、首列 vs 第二列在多处采样**逐像素相等**（最小通道和 728 / 735，均为浅色渐变）；整窗不再有长条深色行/列；外框四边仍为底色 `(245,246,250)`（0.4.4 的 DWM 边框色修复保留，避免外圈透明缝）。
- **回归测试**：固定集成测试新增 `header-edge-pixels`（第 7 项），用真实 `DialogHeaderPanel` 渲染并断言首行/首列不暗且与相邻行/列同色；`chrome-border-color` 保留防外框回退。固定集成测试 **7 / 7**。
- 扩展逻辑未变，仅版本号同步为 **0.4.5** 并重跑测试、重新打包。

### 验证

- 托盘助手：Release 构建 0 warning / 0 error；非 LIVE **94 passed + 2 skipped**（96 项）；固定集成测试 **7 / 7**（约 12.8 秒）；联合端到端 **13 / 13**。
- 扩展：语法 **25 / 25**；单元/契约/静态 **85 / 85**；隔离 Edge **26 / 26**；打包 v0.4.5 zip **46 个条目**、`896,851` 字节，解压逐文件 SHA-256 一致，`--fast` **25 / 25**。
- 发布物：exe `137,090,167` 字节，SHA-256 `2da3081b7f0ecd96818bb827182485ca9367df4784d516776bc9a7563c519950`；扩展 zip `896,851` 字节，SHA-256 `d1adbe181b5b1b14edb77d1598516fe5cd67b57192072dc13928aa54d1823b84`；完整包与校验和见 Release 附件。

## [0.4.4] - 2026-12-21

### 二级窗口“黑线”真正修复

- **0.4.1–0.4.3 的修复为什么没生效**：那几版把 `DWMWA_BORDER_COLOR` 设为 `DWMWA_COLOR_NONE`（调用返回 S_OK）。但 `NONE` 只是不绘制 DWM 边框，窗口四周仍保留 1px 的透明框区；当桌面或后方窗口是深色时，从这条缝里透出来，看起来仍是一条黑线。当时用 CUA/PrintWindow 只截到窗口表面（不含 DWM 绘制的 1px 边框），因此误判为已修好。
- **0.4.4 的做法**：`DialogUi.ApplyWindowChrome` 把 `DWMWA_BORDER_COLOR` 设为与对话框底色一致的不透明 COLORREF（新增纯函数 `DialogUi.ToColorRef(form.BackColor)`；`DialogPalette.Background` `#F5F6FA` → `0x00FAF6F5`），DWM 绘制的 1px 边框就与内容背景完全同色、无缝融合；`DWMWA_WINDOW_CORNER_PREFERENCE = ROUND` 保留，原生标题栏、关闭按钮、圆角与阴影不变；旧版 Windows 忽略该属性，沿用默认边框。
- **真实桌面逐像素验证**（直接启动探针在可见桌面用 `Graphics.CopyFromScreen` 截屏，125% / dpi=120，不是窗口表面截图）：
  - 修复前弹窗设置左框像素 `(10,10,10)`（深色桌面透出），内容从下一个像素 `(245,246,250)` 开始；右侧/底边同样透出后方背景。
  - 修复后弹窗设置、自定义提示词、自定义快捷键三个窗口的左右底边与顶边边框像素均为 `(245,246,250)`，与内容/底色一致；弹窗设置仅四个圆角弧外正常露出桌面，提示词与快捷键边框环 0 个深色像素。
- 新增固定集成测试 `chrome-border-color`：断言 `#F5F6FA → 0x00FAF6F5`，并显式拒绝 `DWMWA_COLOR_NONE`（`0xFFFFFFFE`）回退；固定集成测试由 5 项增至 **6 项**。
- `docs/architecture.md`、`bridge/README.md`、`bridge/tests/dialog-ui-evidence.txt` F 节与 `integration-evidence.txt` 已更正此前“无边框”的失实描述并记录本次实际测量。
- 扩展逻辑未改，仅随助手版本同步为 **0.4.4** 并重跑测试、重新打包（否则 0.4.3 扩展会收到版本不一致提示）。

### 验证

- 托盘助手：Release 构建 0 warning / 0 error；非 LIVE **94 passed + 2 skipped**（96 项）；固定集成测试 **6 / 6**（约 12.6 秒）；联合端到端 **13 / 13**（0.4.4 exe + 0.4.4 扩展）。
- 扩展：语法 **25 / 25**；单元/契约/静态 **85 / 85**；隔离 Edge **26 / 26**；打包 v0.4.4 zip **46 个条目**、`897,008` 字节，解压逐文件 SHA-256 一致，`--fast` **25 / 25**。
- GitHub Actions CI：run `50738206384`（head `e827d977`）两任务全绿——bridge 的版本检查/96 项核心测试/6 项固定集成测试/联合端到端，extension 的 25 项语法/85 项单元/46 文件打包校验/解压包 26 项隔离 Edge 套件全部通过。
- 发布物：exe `137,090,167` 字节，SHA-256 `0bd0d2079b38cac0262fe67cdf6083532d88ae87243d72e2bc7cb73510779640`；扩展 zip `897,008` 字节，SHA-256 `91f6666d40a806e1a2dfa877ce239bbbaa9011308a3d41599a4dad36a62e3621`；完整包与校验和见 Release 附件。

## [0.4.3] - 2026-12-21

### 扩展与助手版本不一致提示

- **助手侧（旧版扩展也能看到）**：`BridgeWebSocketServer` 暴露已 hello 连接的版本，`TrayApplicationContext` 用新增的 `BridgeVersion.Compare` 与助手版本比较。扩展较旧时托盘菜单状态行变为琥珀色 `已连接扩展 0.4.2 · 请重新加载扩展`，tooltip 同步显示 `扩展 0.4.2 较旧，请重新加载扩展`；扩展较新时为 `请升级托盘助手`；版本非三段式时显示 `版本与助手不一致`。收发与配对不受影响。
- 每个不一致的扩展版本在每个助手会话内只写一次 WARN 日志、弹一次「提醒与警告」气泡（仍受弹窗设置分类/总开关控制；气泡关闭后状态行与日志仍在）；同一版本重复重连不重复提示。
- **扩展侧（0.4.3+）**：`src/shared/status.js` 新增纯函数 `compareVersions` / `versionMismatchNotice`；弹窗与设置页在已连接且版本不同时显示黄色「版本不一致」提示条。扩展较旧时显示「重新加载扩展」按钮（`chrome.runtime.reload()`），扩展较新时提示升级托盘助手且不显示容易误导的重新加载按钮；版本相同/尚未 ready/断开后自动隐藏。旧版扩展没有提示条，但助手侧仍会提示。
- 复用握手已有的 `hello.version` 与 `ready.version`，不新增消息类型、不拒绝握手；旧扩展（如 0.4.1/0.4.2/0.3.0）无需升级即可被助手识别并提示重新加载。

### 固定集成测试、版本检查与 CI

- 新增 `bridge/tests/FushiStudyBridge.IntegrationTests`（零第三方依赖，5 项）：`version-compare` 版本比较；`icon-assets` 逐像素检查 16/32/48/128/1024 扩展图标与 `TrayIconFactory.RenderBitmap` 同源；`version-mismatch-ui` 用真实助手 + 真实 WebSocket 服务验证旧/同/新版本下的状态行、tooltip、WARN 次数（1→1→1→2）；`popup-settings-save` 三轮真实对话框保存与主/分类联动；`category-gates` 用发布 exe + `FakeFushiCli` + `WM_HOTKEY` 验证关闭发送结果/提醒与警告/失败与错误/总开关时的跳过日志与实际行为。
- 新增 `scripts/version.mjs`：`check` 校验代码、配置、测试与当前文档的版本引用一致（CI 强制执行）；`set x.y.z` 批量更新当前版本号，CHANGELOG/证据/README 历史引用人工核对。
- 新增 `.github/workflows/ci.yml`：`bridge` 任务运行版本检查、Release 构建、96 项核心测试、publish、5 项固定集成测试、联合端到端；`extension` 任务运行语法/单元/契约测试、打包、zip 与源码逐文件 SHA-256 校验，并在解压后的包内运行完整隔离 Edge 套件。首次运行暴露 CI 默认 Node 20 在 Windows 无内建 WebSocket/`--test` glob 不展开，两个任务改用 Node 24 后通过：run `50729790762`（head `f87cb121`）两任务全绿，记录见 `bridge/tests/integration-evidence.txt` D 节。
- 本次环境稳定性修复：`TrayMenuProbe` 跟进 `SetConnectionState` 新签名并新增 `tray-menu-preview-version-mismatch.png`；`TrayMenu` / 托盘图标的 0.4.2 外观不变。

### 验证

- 托盘助手：Release 构建 0 warning / 0 error；非 LIVE 测试 **94 passed + 2 skipped**（96 项，LIVE 需 Fushi 正在播放带字幕的视频）；固定集成测试 **5 / 5** 通过；联合端到端 **13 / 13**。
- 扩展：语法 **25 / 25**；单元/契约/静态 **85 / 85**（新增版本比较与提示文案用例）；隔离 Edge 浏览器 **26 / 26**（新增 T21：扩展较旧→黄条+重新加载按钮、助手较旧→提示升级且无按钮、版本对齐后隐藏，并生成 `popup-version-mismatch.png`、`options-version-mismatch.png`）。
- 打包：v0.4.3 扩展 zip **46 个条目**、`896,816` 字节，解压逐文件 SHA-256 一致 0 缺失/0 不一致；解压目录 `browser/run.mjs --fast` **25 / 25**。
- 证据：`bridge/tests/integration-evidence.txt`（本地集成测试输出与 CI 记录）、`bridge/tests/icon-evidence.txt`、`extension/tests/browser/artifacts/summary.json`。
- 发布物：exe `137,090,167` 字节，SHA-256 `b7cbc950dd06a4b4a0fe567214d751d7583123f186636279470f7de85520036a`；扩展 zip `896,816` 字节，SHA-256 `4eb576e15073ab0f10f8a357c6de4f0e85ba5c50004ab6cc1075093e090735af`；完整包与校验和见 Release 附件。

## [0.4.2] - 2026-12-21

### 浏览器扩展图标与托盘助手统一

- 浏览器扩展的弹窗头部、设置页、工具栏按钮与扩展管理页图标，从早期的“蓝紫圆角方块 + 白色上传箭头”改为与托盘助手同一枚 **F 徽标**：深蓝圆底（`#254E7E`）、金色圆环（`#F5D778`）、`Segoe UI Bold` 白色 `F`，透明背景圆形。
- `TrayIconFactory` 抽出公开的 `RenderBitmap(int size)`（16–1024）：透明背景上按同一套比例绘制；托盘 `Create(size)` 仍用该位图转 `Icon`，外观不变。
- 新增 `bridge/tests/TrayIconExportProbe`：通过反射调用同一 `RenderBitmap`，导出 `extension/assets/icons/icon16.png`、`icon32.png`、`icon48.png`、`icon128.png` 与 `icon-1024.png`；移除旧的 `extension/tools/generate-icons.py`（会重新生成旧图标的脚本）。扩展 `manifest.json` 的 `icons`（16/32/48/128）与 `action.default_icon`（16/32/48）指向同一套 PNG。
- 扩展 `popup.css` 的 `.brand-icon` 与 `options.css` 的 `.hero-icon` 改为 `border-radius: 50%` + 深蓝阴影，配合圆形图标不露出方形阴影角。弹窗 40×40、设置页 56×56 的徽标与托盘菜单/对话框标题栏一致。
- 扩展功能、协议、设置与权限不变；通知分类设置仍只属于托盘助手，扩展只更新版本号、图标与截图产物。

### 验证

- 托盘助手：Release 构建 0 warning / 0 error；非 LIVE 测试 **94 passed + 2 skipped**（共 96 项，LIVE 需 Fushi 正在播放视频，本次环境未播放）；联合端到端 **13/13** 通过（0.4.2 exe + 0.4.2 扩展 + 本地 mock DeepSeek）。
- 扩展：`node tests/check-syntax.mjs` **25/25**；单元/契约/静态 **83/83**（含 manifest 图标尺寸与 `default_icon` 映射校验）；隔离 Edge 浏览器 **25/25**；重新生成的 `popup-connected.png`、`popup-after-send.png`、`popup-error.png`、`options-connected.png` 已确认显示新徽标。
- 打包：v0.4.2 扩展 zip **44 个条目**（已移除旧 `generate-icons.py`），解压逐文件 SHA-256 比对 0 缺失 / 0 不一致；解压目录 `browser/run.mjs --fast` **24/24** 通过。图标导出尺寸/哈希与像素检查见 `bridge/tests/icon-evidence.txt`。
- 发布物：exe `137,084,023` 字节，SHA-256 `a60b8ba466f8ca7e347926b80908fcfb5a0c8726e3c6bb2b8bf07f6914b55168`；扩展 zip `659,894` 字节，SHA-256 `345e6cb31a9c0f1ac4124e3a756f8a749c6fad93680e69c261f31b0efc06446f`；完整包与校验和见 Release 附件。

## [0.4.1] - 2026-12-21

### 菜单文案与窗口边框

- **「托盘设置」重命名为「弹窗设置」**：托盘菜单、对话框标题/横幅、无障碍名称、保存/取消/失败日志与文档统一改名。
- **去掉三个二级入口的省略号**：托盘菜单固定为 **自定义提示词 / 自定义快捷键 / 弹窗设置**；提示词窗口内的「恢复默认模板」「保存」等按钮文案不变。
- **去掉二级窗口顶部与左侧的细黑线**：0.4.0 的窗口仍带 Windows 11 DWM 的 1px 边框。新增 `DialogUi.ApplyWindowChrome`，对三个窗口设置 `DWMWA_WINDOW_CORNER_PREFERENCE = DWMWCP_ROUND` 与 `DWMWA_BORDER_COLOR = DWMWA_COLOR_NONE`；原生标题栏、关闭按钮、圆角与窗口阴影保留。旧版 Windows 忽略该属性，保留默认边框。已用 125% 真实桌面窗口截图核对。

### 「弹窗设置」新增通知分类开关

总开关仍为「右下角弹窗通知」（`showBalloonNotifications`）；下面新增五个默认开启的分类开关，用两列卡片网格展示，总开关关闭时分类开关即时禁用但保留勾选值：

| 界面分类 | `settings.json` 字段（默认 `true`） | 控制哪些气泡 |
|---|---|---|
| 发送结果 | `showBalloonSendStatus` | 已发送到 DeepSeek、DeepSeek 正忙已排队、扩展已处理、未连接时提示词已复制 |
| 操作成功提示 | `showBalloonActions` | 提示词 / 快捷键 / 弹窗设置已保存、配对地址已复制、设置已重新加载 |
| 提醒与警告 | `showBalloonWarnings` | 当前没有字幕、Fushi 未运行或未就绪、读取超时、快捷键部分未生效、服务未启动、启动/重载提醒 |
| 失败与错误 | `showBalloonErrors` | 发送失败、剪贴板 / 读取 / 保存失败、服务启动失败、意外错误、启动/重载错误 |
| 启动提示 | `showBalloonStartup` | 首次启动的配对与使用引导（启动检查的警告、错误分别归入上面两类） |

- 核心新增 `BridgeBalloonCategory`，`IBridgeUi.ShowBalloon` 与 `WinFormsUiBridge` 按“总开关 + 分类开关”门控；所有 Orchestrator 与托盘操作气泡都有明确分类。只有气泡被跳过，实际发送/复制、保存、日志、托盘状态、扩展 popup 与「最近错误」不受影响。
- 跳过日志：总开关关闭写 `右下角弹窗通知已关闭，跳过气泡通知。`；分类关闭写 `弹窗设置中「<分类名>」已关闭，跳过气泡通知。`。
- `settings.json` 新增五个布尔字段；旧配置缺少字段时全部按 `true` 补全，非法值逐字段回退 `true` 并警告；保存成功日志记录六个开关及 `changed`。
- 弹窗设置窗口高度改为按实际内容自适应并限制在工作区内，避免高 DPI 下留出大片空白。
- 浏览器扩展不变：0.4.1 仅随包更新版本号与打包截图，仍没有通知开关或 `set-notifications` 协议。

### 升级说明

- 推荐下载 v0.4.1 完整包；或退出托盘助手 → 替换 exe → 启动。从 0.4.0 升级只需替换 exe（扩展仅版本号变化，可顺手重载）；从 0.4.0 及更早版本升级时，`settings.json` 中原有的通知开关与其它设置全部保留，新增分类字段默认全部开启，之后可在「弹窗设置」里逐类关闭。
- 右键托盘图标 →「弹窗设置」→ 开关总开关与五个分类 →「保存」。

### 测试与验证

- 托盘助手：**96 项**中 94 passed + 2 skipped（LIVE 只读测试需要 Fushi 正在播放视频；本次环境未播放），0 failed；构建 0 warning / 0 error。
- 设置测试扩展覆盖六个布尔值默认值、旧文件补全、Clone/往返、非法值逐项回退与 `IsBalloonCategoryEnabled` 总开关/分类门控；Orchestrator 测试断言 SendStatus / Warning / Error 分类归属。
- `TraySettingsProbe`：混合快照初始化、默认全开 900×669（96 dpi）、总开关关闭 → 五个分类禁用且保留值 → 重新开启恢复、分类独立切换全部通过；截图 `bridge/tests/TraySettingsProbe/tray-settings-preview.png`。
- 真实保存集成（`bridge/tests/tray-settings-evidence.txt` A）：三轮 `TrayApplicationContext.ShowTraySettings` + 真实保存按钮 + 重建对话框，验证关闭分类、关闭总开关、重新开启并恢复分类的 `settings.json` 落盘与日志行。
- 真实 exe 门控（同文件 B）：关闭「发送结果」时提示词仍复制到剪贴板并记录 `弹窗设置中「发送结果」已关闭，跳过气泡通知。`；关闭「提醒与警告」/「失败与错误」/「总开关」也分别输出对应跳过日志且实际行为正常。
- 菜单/边框/高 DPI：`TrayMenuProbe` 重渲染 440×488 三图（v0.4.1，入口无省略号）；真实桌面窗口（computer-use，125%，1127×754）确认四边无 1px 深色边框；PerMonitorV2/125% 下三窗口尺寸 1293×997、1168×837、1143×762，逐张检查无裁切（`bridge/tests/dialog-ui-evidence.txt`）。提示词/快捷键窗口探针（滚动、空模板校验、同键校验、`HotkeyInputProbe` 17/17 + `--cmdkey` 16/16）继续通过。
- 扩展：**83 / 83** 单元/契约/静态测试；隔离 Edge 浏览器 **25 / 25**；打包后的 v0.4.1 zip（45 个条目，解压逐文件一致）以 `--fast` 运行 **24 / 24** 通过。
- 联合端到端：**13 / 13** 通过（真实 0.4.1 exe + 0.4.1 扩展 + 本地 mock DeepSeek）。
- 发布物：exe `137,084,023` 字节，SHA-256 `be0588550d52b578bd9d4e5cbf0259e9fdb8f1ec0de51a501a024a7f6220fb03`；扩展 zip `635,140` 字节，SHA-256 `f5ffb58134cdb623c4da732e54133f4f02ae53a56bdfedad0ac920fe0441508a`；完整包与校验和见 Release 附件。

## [0.4.0] - 2026-12-21

### 界面更新：三个二级对话框统一视觉

- 新增 `bridge/src/FushiStudyBridge.App/DialogUi.cs`，为「自定义提示词…」「自定义快捷键…」「托盘设置…」提供统一浅色靛蓝视觉：品牌渐变横幅（应用图标 + `FUSHI STUDY BRIDGE` 眉题 + 标题 + 说明）、白底圆角卡片、圆角按钮（主/次/Ghost，保留键盘和焦点环）、圆角输入外壳与聚焦光环、药丸开关、自绘细滚动条、原生标题栏应用图标。
- **自定义提示词**：改为「提示词模板」+「预览（示例数据）」两张卡片；占位符提示移到模板卡片右上，底部固定显示模板/预览字符数与上限。多行输入使用 `ScrollableTextBox` + `SlimScrollBar`，支持滚轮、拖动滑块和点击轨道。模板为空时不再弹系统 `MessageBox`，改为在帮助行就地显示红色提示并保持窗口打开；「恢复默认模板」与实时预览（120ms 去抖）保持原有行为。
- **自定义快捷键**：两个动作各为一张卡片（圆角快捷键输入框 +「录制…」/「清除（禁用）」）；下方「录制小贴士」卡片完整显示支持范围；录制/校验状态行独立放在卡片下方，不再被卡片高度裁切。录制、清空、恢复默认、同键拒绝与保存后重新注册行为不变；`HotkeyInputProbe` 的 17 项按键/单修饰键与 `--cmdkey` 的 16 项编辑快捷键/仅修饰键检查全部通过。
- **托盘设置**：改为品牌横幅 + 单卡片布局；药丸开关「右下角弹窗通知」配实时状态「● 已开启 / ○ 已关闭」、说明文字与浅靛蓝提示条。保存仍只写助手 `settings.json` 的 `showBalloonNotifications` 并立即生效；真实 `ShowTraySettings` 集成往返（true→false 保存、重新打开为 false、改回 true 保存）通过，关闭时气泡门控日志保持正确。
- 三个窗口设置 `AutoScaleDimensions = 96x96` + `AutoScaleMode.Dpi`，自绘按 `DeviceDpi` 缩放；在 PerMonitorV2 / 125%（dpi=120）下逐张渲染检查：提示词 form 1293×997、快捷键 1168×837、托盘设置 893×559，无卡片/文字裁切或底栏重叠。
- **浏览器扩展**：0.4.0 不变更功能，仅随版本号更新 banner、协议握手版本与打包/截图产物；设置页仍然没有通知开关（通知设置只属于托盘设置）。
- **兼容性**：设置字段、命令行参数、WebSocket 协议消息与扩展配对方式均未变；`hello`/`ready` 中的版本号随发布更新为 `0.4.0`。

### 升级说明

- 推荐下载 v0.4.0 完整包；或退出托盘助手 → 替换 exe 与 `extension/` → 启动助手 → 在 `edge://extensions` 重新加载扩展。
- 从 v0.3.0 升级：设置、热键、模板与通知开关全部保留，只需替换 exe；扩展只是版本号与截图更新，可顺手重载。
- 从 v0.2.0 或更早升级：请同时重载扩展，旧设置页里的通知卡片会消失，通知开关改到托盘菜单「托盘设置…」。

### 测试与验证

- 托盘助手：**96 项**中 94 passed + 2 skipped（LIVE 只读测试需要 Fushi 正在播放视频；本次环境未播放），0 failed；构建 0 warning / 0 error。
- 界面探针（`bridge/tests/dialog-ui-evidence.txt`）：提示词窗口滚动/空模板校验/复位断言通过；快捷键窗口录制、同键校验和底部布局断言通过；高 DPI 三窗口渲染检查通过；`HotkeyInputProbe` 17/17 与 `--cmdkey` 16/16 通过。
- 托盘设置：`TraySettingsProbe` 通过；真实 `TrayApplicationContext.ShowTraySettings` 开关往返与气泡门控集成验证通过（`bridge/tests/tray-settings-evidence.txt`）。
- 扩展：**83 / 83** 单元/契约/静态测试；隔离 Edge 浏览器 **25 / 25**；打包后的 v0.4.0 zip（45 个条目，解压逐文件一致）以 `--fast` 运行 **24 / 24** 通过。
- 联合端到端：**13 / 13** 通过（真实 0.4.0 exe + 0.4.0 扩展 + 本地 mock DeepSeek）。
- 发布物：exe `137,073,783` 字节，SHA-256 `14d0d90e632f4b381abcd769e710da459352f77c4701ee3cb874abfd4da90cb2`；扩展 zip 更新为 `v0.4.0`（`635,216` 字节，SHA-256 `e99b3fc849b7137bf98bcaf8177bb1450e368773cbb20bc124ee6f86e5822ea4`）；完整包与校验和见 Release 附件。
- UI 限制：固定浅色主题、保留原生标题栏；未做主题切换/深色模式；125% 缩放已检查，150% 及以上未做实机自动化验证。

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

[Unreleased]: https://github.com/dkkhdaadnn-stack/fushi-study-bridge/compare/v0.5.0...HEAD
[0.5.0]: https://github.com/dkkhdaadnn-stack/fushi-study-bridge/releases/tag/v0.5.0
[0.4.6]: https://github.com/dkkhdaadnn-stack/fushi-study-bridge/releases/tag/v0.4.6
[0.4.5]: https://github.com/dkkhdaadnn-stack/fushi-study-bridge/releases/tag/v0.4.5
[0.4.4]: https://github.com/dkkhdaadnn-stack/fushi-study-bridge/releases/tag/v0.4.4
[0.4.3]: https://github.com/dkkhdaadnn-stack/fushi-study-bridge/releases/tag/v0.4.3
[0.4.2]: https://github.com/dkkhdaadnn-stack/fushi-study-bridge/releases/tag/v0.4.2
[0.4.1]: https://github.com/dkkhdaadnn-stack/fushi-study-bridge/releases/tag/v0.4.1
[0.4.0]: https://github.com/dkkhdaadnn-stack/fushi-study-bridge/releases/tag/v0.4.0
[0.3.0]: https://github.com/dkkhdaadnn-stack/fushi-study-bridge/releases/tag/v0.3.0
[0.2.0]: https://github.com/dkkhdaadnn-stack/fushi-study-bridge/releases/tag/v0.2.0
[0.1.0]: https://github.com/dkkhdaadnn-stack/fushi-study-bridge/releases/tag/v0.1.0
