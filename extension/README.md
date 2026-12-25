# Fushi Study Bridge — Edge / Chromium 扩展（v0.5.0）

把 **Fushi 学习助手**通过热键生成的提示词，安全地送进你已经登录的
`https://chat.deepseek.com` 对话输入框并自动发送。
扩展只通过本机回环 WebSocket（`ws://127.0.0.1:47831/ws?token=…`）与桌面托盘助手通信，
**不读取 Cookie / 密码，不做任何登录绕过，也不会在无人操作时自动发送内容**。

- 清单版本：Manifest V3
- 版本 / 协议：`0.5.0`（接口契约见仓库的 [`docs/protocol.md`](../docs/protocol.md)）
- 实测浏览器：Microsoft Edge **159.0.4402.72**（headless，独立临时 profile）
- 最低声明版本：Chromium 116（推荐 120+；`chrome.alarms` 的 30 秒周期与 WebSocket 保活在较新版本更稳定）
- 图标：弹窗、设置页、工具栏与扩展管理页统一使用与托盘助手相同的 **F 徽标**（深蓝圆底 + 金环 + 白色 F）；`assets/icons/icon16/32/48/128.png` 与 `icon-1024.png` 由 `bridge/tests/TrayIconExportProbe` 调用托盘同款 `TrayIconFactory.RenderBitmap` 同源导出（0.4.2 起）。

---

## 1. 安装（解压加载到 Edge）

1. 解压 `dist/fushi-study-bridge-extension-v0.5.0.zip`。
   zip 顶层是 **`fushi-study-bridge-extension/`** 文件夹，`manifest.json` 就在它里面。
2. Edge 地址栏打开 `edge://extensions` → 打开左下角「开发人员模式」。
3. 点击「加载解压缩的扩展」→ 选择解压出来的 `fushi-study-bridge-extension` 文件夹。
4. 首次安装会自动打开设置页（若没弹出：点击工具栏的扩展图标 →「设置」）。
5. 无需安装任何 npm 依赖，无需构建步骤；源码即产物。

> 重新加载扩展后，之前已打开的 DeepSeek 标签页里旧的内容脚本会自动失效；
> 扩展在下次收到提示词时会用 `chrome.scripting` **自动补注入**（已通过浏览器测试 T19 验证），
> 也可以手动刷新一次 `chat.deepseek.com`。不需要重新登录。

## 2. 配置

1. 启动 **Fushi Study Bridge 托盘助手**（它监听 `127.0.0.1:47831`，并生成 token）。
2. 在托盘菜单点击「复制配对地址」，得到形如
   `ws://127.0.0.1:47831/ws?token=<至少 32 位十六进制>` 的完整地址。
3. 打开扩展「设置」→ 粘贴到「配对地址（`bridgeUrl`）」→ 点击 **保存并重连**。
   - 保存后**立刻**断开旧连接并连接新地址（浏览器测试 T2 / T2b 验证）。
   - 地址会被规范化并存入 `chrome.storage.local.bridgeUrl`（协议约定字段）。
   - 只允许 `ws://127.0.0.1:<port>/ws?token=…` 或 `ws://localhost:<port>/ws?token=…`；
     其他主机、`http(s)://`、缺端口、错误路径、缺 token 都会被拒绝，避免把 token 发到外网。
   - 非十六进制/过短的 token 只会给出黄色提示，不阻止保存（便于兼容助手侧调整）。
4. 可选项「发送时切换到 DeepSeek 标签页」（默认开，存于 `chrome.storage.local.fsbSettings.focusDeepSeek`）。
   关闭后会在后台标签页里尝试写入并发送；部分系统会限制后台页面焦点，可能无法确认发送成功（此时提示词仍留在输入框里）。
5. 在 Edge 打开 `https://chat.deepseek.com` 并**手动登录**。登录 / 人机验证由你本人完成，扩展只负责提示。

### 连接状态与角标

| 工具栏角标 | 状态 | 含义 |
| --- | --- | --- |
| `ON`（绿） | `connected` | 已连上桌面助手并收到 `ready` |
| `…`（琥珀） | `connecting` | 正在连接 / 重连中 |
| `!`（红） | `error` | 未连接，正在按退避自动重试；或配对地址无效 |
| 无 | `unconfigured` | 尚未配置 `bridgeUrl` |

Popup 展示：连接状态与详情、令牌打码后的配对地址、待处理数量、桌面助手版本、最近结果、
正在处理的提示词 / 排队数量、最近错误（可清除），以及「打开 DeepSeek」「重新连接」「设置」按钮。
设置页展示同样的连接状态 + 使用说明 + 权限说明 + 故障排查。

**版本不一致提示（0.4.3）**：助手与扩展的版本来自握手已有的 `hello.version` / `ready.version`（无新消息类型）。
扩展弹窗与设置页在已连接且双方版本不同时显示黄色「版本不一致」提示条：

- 扩展较旧（如扩展 `0.4.2`、助手 `0.5.0`）：说明哪个更旧，并显示「重新加载扩展」按钮（调用 `chrome.runtime.reload()`；重新加载后若仍提示，说明安装目录里的文件还是旧版，需要安装新版扩展包）。
- 扩展较新：提示安装新版托盘助手，不显示会误导的重新加载按钮。
- 版本相同、尚未收到 `ready` 的版本或断开后：提示条自动隐藏。

助手侧也会独立检测并提示（旧版扩展没有提示条）：托盘菜单状态行变琥珀色（`已连接扩展 0.4.2 · 请重新加载扩展`），tooltip 同步，并在每个不一致版本首次出现时写一次 WARN + 弹一次提醒气泡。详见 `../bridge/README.md` §4.1.3。
截图：`tests/browser/artifacts/popup-version-mismatch.png`、`options-version-mismatch.png`。

## 3. 使用

1. 播放 Fushi 学习内容时按热键（默认 `Ctrl+Alt+G`；仅当前句 `Ctrl+Alt+Shift+G`，以助手设置为准）。
2. 助手通过 WebSocket 发送 `prompt`；扩展：
   - 立刻回 `ack` `{kind:"accepted"}`；
   - 选中或打开一个 `chat.deepseek.com` 标签页（优先 `active` 的 DeepSeek 标签页，其次上次使用的，再其次最后聚焦窗口内的）；
   - 把 `text` **原样**写入输入框（不改写、不裁剪；`meta` 只用于显示提示）；
   - 发送并确认后回 `result` `{ok:true, state:"sent"}`。
3. 若 DeepSeek 正在生成或发送按钮暂不可用：先回一次 `result` `{ok:true, state:"queued"}`，
   等空闲后自动继续，成功后回 `sent`，失败则回 `error`（并说明原因）。
4. 失败时（找不到输入框/发送按钮、页面未响应等）**不会清空输入框**；已写入的提示词原样保留，
   同时回 `result` `{ok:false, state:"error", detail:"…中文说明…"}`，popup / 设置页显示最近错误。

## 4. 协议实现（与 `docs/protocol.md` 对齐）

| 方向 | 消息 | 行为 |
| --- | --- | --- |
| 扩展 → 助手 | `hello` `{type,version:"0.5.0"}` | WebSocket `open` 后第一帧 |
| 扩展 → 助手 | `ping` `{type:"ping"}` | 每 20 秒；45 秒内没有任何入站帧则判定心跳超时并重连 |
| 扩展 → 助手 | `ack` `{type:"ack",id,kind:"accepted"}` | 通过校验并进入处理队列后立刻发送（每个有效 prompt 一次；重复 id 会重新 ack） |
| 扩展 → 助手 | `result` `{type,id,ok,state,detail}` | `sent` / `queued` / `error`；`ok` 由 `state` 推导，`detail` ≤240 字符 |
| 助手 → 扩展 | `ready` | 记录 server/version，状态置为已连接 |
| 助手 → 扩展 | `pong` | 刷新心跳活性 |
| 助手 → 扩展 | `prompt` `{type,id,text,meta}` | 校验 `id`/`text`；`text` 原样保留；`meta` 只取文档列出的字段 |
| 助手 → 扩展 | 未知 `type` / 非法 JSON | 忽略，不影响连接 |
| 扩展 → 助手 | `queued` 的 `ok` | 约定为 `true`（“已接受、稍后发送”不是失败）；`error` 才是 `ok:false` |

补充约定：

- **`queued` 每个 prompt 最多一次**。两种来源：DeepSeek 在等待（生成中 / 发送按钮不可用），或该 prompt 排在另一条提示词之后。
- **重复 id**：若已完成则重新 ack 并重放最后一条 `result`（不会二次写入/发送）；若仍在处理则只重新 ack。避免助手重试导致重复发送。
- **无效 prompt**（空文本、超长 >200000 字符、含 NUL、缺 id）：若带 id 则回 `error` 结果、不 ack；否则忽略。
- **短暂断线时的结果不丢**：`ack` / `result` 在 socket 断开时会进入有界 outbox，重连并发送 `hello` 后按顺序补发（不会重放 prompt 执行）。
- **队列串行**：同一时间只向页面派发一条 prompt，其余在扩展内排队（因此后续 prompt 会立即收到一次 `queued`）。
- **任务状态**存于 `chrome.storage.session`；Service Worker 被回收后重启可恢复队列与“已派发但仍在等待”的任务（通过向内容脚本查询状态 / 重放内容脚本缓存的结果；不会盲目重发已派发任务，避免重复发送）。此恢复路径未单独做自动化终止 SW 的测试。

## 5. 发送策略（实机 DOM，2026-12-20）

实况 `chat.deepseek.com`（2026-12-20）的输入框是
`<textarea name="search" placeholder="给 DeepSeek 发送消息 " rows="2" autocomplete="off">`；
同一页的搜索框也会叫 `name="search"`，所以**必须以聊天 placeholder 为更强的信号**，
不能把 `name="search"` 一律当搜索框。旧版 bundle 里见过的 `name="user query"` 也兼容。
该输入框的 placeholder 是「给 DeepSeek 发送消息 」/「Message DeepSeek」，
它的 React `onKeyDown` 自己处理 Enter；**发送按钮没有稳定的 aria-label / title / data-testid，类名是 hash**。
因此扩展不依赖“发送”两个字存在，主路径是：

1. 等到输入框可见可写；若检测到登录 / 验证码墙则直接返回中文 `error`（提示手动完成）。
2. 若明显在生成（见下）先 `queued` 并等待空闲（最多 10 分钟；内容脚本每 ~8 秒发一次进度心跳保持 SW 活跃）。
3. 写提示词：
   - **textarea**：`HTMLTextAreaElement.prototype.value` 的 **native setter** → 派发冒泡的 `input`（`InputEvent`，带 `inputType:"insertText"` 与 `data`）以通过 React 受控输入；回读 `value` 对比确认（严格比较，含首尾空白/空行/emoji）。
     备选：聚焦 + 全选 + `document.execCommand('insertText')`；再不匹配则再试一次 native setter。
   - **contenteditable**（兜底，防未来改版）：聚焦 + Range 全选 + `execCommand('insertText')`；失败依次尝试
     `execCommand('delete')` + insertText、合成 `paste`（`DataTransfer`）、直接写入文本节点/`<br>` + `InputEvent`。每次都会读 `innerText` 校验。
     校验接受“空白折叠”差异（`exact:false`）；真实 textarea 路径要求精确一致。
4. 发送：
   - **主路径**：在输入框上派发**可取消的** `keydown` `Enter`（`key:"Enter", code:"Enter", keyCode:13, bubbles:true, cancelable:true`）。
   - 若页面上存在**语义明确的发送按钮**（aria-label/title/tooltip/text/testid/class/icon/`type=submit` 里的 send/submit/发送 信号），且可用，则先真实点击它。
   - **不依赖“发送”文字**：DeepSeek 当前空输入时 tooltip 是「请输入你的问题」，生成时是「停止生成 / Stop」。
   - 结构性兜底（最后手段）：只有 `Enter` **确实把文字改掉了却没发送**（说明这不是 DeepSeek 的 Enter 提交框，比如普通 textarea 插入换行）时，才重新填回原文并点击“输入框所在 composer 区域内最后一个、可见的、纯图标、非停止类”控件；每次任务最多点 1 次。
   - 发送确认：输入框被清空，或页面出现新的提示词文本，或**操作前不存在**的停止/生成中指示出现。URL 变化只记录、不单独当作成功依据。
   - 失败提示词保留：发送尝试后仍未确认时，输入框里的完整提示词**不清空**，回 `error` 并请用户手动发送。
5. 生成中判断（多信号，宁可多等）：
   - 可见的停止控件：`aria-label` / `title` / `data-tooltip` / `data-title` / 文本含「停止生成」「停止回答」「Stop generating」「Stop」等，或 testid/id/class 含 stop，或只含方形 `<rect>` 的图标（无 path/polygon）；停止/忙碌类控件**永远不会被当作发送按钮点击**。
   - composer 区域内的 `aria-busy="true"` / `data-loading="true"` / `data-generating="true"`。
   - 输入框非空且发送按钮不可用（`disabled` / `aria-disabled="true"`）——对应“send 按钮不可用”。
   - 我们写入后，发送按钮可能有一小段 React 状态更新延迟：给 **900ms 宽限**；仍不可用则按“生成中”等待而不是按 Enter。
   - 等待期间不连点：停止类信号存在时只轮询（约每 500ms），空闲后才继续；没有明显停止控件时也只会以 1.4s 观察窗 + 0.8/1.6/2.4s 退避，最多额外按 4 次 Enter（DeepSeek 的 `onTryToSubmit` 在生成中会静默拒绝，因此无害）；仍无结果则报错并保留文本。
6. 失败回传的 `detail` 是简短中文（≤240 字符），不含堆栈或 token。

### 标签页选择 / 注入

- `chrome.tabs.query({url:"https://chat.deepseek.com/*"})`；排序打分：`active`（+40）→ 上次使用（+35）→ 最后聚焦窗口（+10）→ 未丢弃/加载完成（小幅）→ 标签顺序。
  实测场景：active 的 B 胜出；切到非 DeepSeek 标签后上次使用的 B 胜出；重新激活 A 后 A 胜出。
- 没有 DeepSeek 标签页 → `chrome.tabs.create("https://chat.deepseek.com/")`，随后等待加载、注入并执行。
- 内容脚本未就绪（旧标签页 / 刚安装 / 重载）→ `tabs.sendMessage` 失败即 `chrome.scripting.executeScript` 补注入并重试（共 45 秒窗口）；脚本带幂等保护（同一扩展上下文的重复注入直接返回，失效的旧上下文则重新安装）。
- 内容脚本发送失败（如发送按钮一直无响应）时，标签页关闭 / 发送中刷新 / 45 秒无进度会由 `tabs` 事件与 watchdog 收尾为 `error`，不会永远卡住。

## 6. 权限、CSP 与隐私

| 权限 | 用途 |
| --- | --- |
| `storage` | `chrome.storage.local.bridgeUrl`、`fsbSettings`、最近错误、上次使用的标签页；`chrome.storage.session` 存运行时队列/状态 |
| `tabs` | 查找/切换/打开 `chat.deepseek.com` 标签页，监听激活/关闭/刷新；记录上次使用 |
| `alarms` | `fsb-keepalive` 每 30 秒兜底唤醒 Service Worker（连接断了而重连定时器随 SW 一起丢失时） |
| `scripting` | 对安装/重载前已打开的 DeepSeek 标签页补注入内容脚本 |
| `https://chat.deepseek.com/*`（host） | 唯一站点权限 |
| `content_scripts` 匹配 | 仅 `https://chat.deepseek.com/*`，`run_at: document_idle`，仅顶层 frame |

- **没有**申请：`cookies`、`webRequest`、`debugger`、`clipboardRead/Write`、`identity`、`management`、`nativeMessaging`、`proxy`、`history`、`activeTab` 等；也没有 `<all_urls>`。`tests/manifest.test.js` 会静态断言这一点。
- 运行时代码中没有 `document.cookie`、`chrome.cookies`、`XMLHttpRequest`、`fetch(`、`eval(`、`new Function`、`navigator.clipboard`；只有 service worker 可以 `new WebSocket`（连接存储的 `bridgeUrl`）。
- CSP（`content_security_policy.extension_pages`）：
  `script-src 'self'; object-src 'self'; connect-src 'self' ws://127.0.0.1:* ws://localhost:*`
  ——脚本只能来自扩展包（无 inline script / event handler，popup/options 均为外部 JS），网络仅允许本机回环 WebSocket。
- 配对 token：仅存于本机 `chrome.storage.local`；popup/设置页状态只展示打码头尾的版本；只发往回环地址；日志不打印 token；`result.detail` / 标题中也不含 token。
- 登录信息：扩展**不读取、不填充、不提交**账号密码；密码框 / 验证码 / 挑战页只作为“需要用户手动处理”的信号，返回 `error`，不尝试绕过。

## 7. 保活、重连与持久化

- WebSocket 打开即发 `hello`；每 20 秒 `ping`，服务端应回 `pong`；45 秒无任何入站帧判死并重连。
- 断线自动重连：指数退避 `0.6s → 1.2s → 2.4s → 4s`（上限 4 秒，±15% 抖动，成功连接后重置）。**0.4.6 修复**：此前上限 30 秒，退出托盘一会儿再启动后，下一次重试可能还要等近 27–30 秒，看起来像「一直正在重连、必须手动点重新连接」；现在托盘重启后最多约 4 秒自动连回。
- **0.4.6**：popup/设置页打开时会每秒轮询 `UI_GET_STATE`；若当前断线且没有进行中的连接，worker 会**立即 nudge 一次重连**（同一时刻最多每 1.2 秒一次，避免托盘未启动时空转）。因此重启托盘后打开弹窗，通常 1–2 秒内自动连回，无需点「重新连接」。托盘未打开期间仍按上面的短退避重试。
- `chrome.alarms` 每 30 秒兜底：若 SW 被回收后由 alarm 唤醒，会重新读 `bridgeUrl`、恢复会话队列、必要时重连（每 5 秒的 watchdog 负责发现“派发后内容脚本失联”）。
- 连接/队列/最近结果快照写入 `chrome.storage.session.fsbPublicState`，供 popup/options 即时订阅 + 1 秒轮询；`chrome.storage.onChanged` 监听 `bridgeUrl` 变化并**防抖后强制重连**。
- Service Worker 启动（首次/每次唤醒）只做幂等初始化；`chrome.runtime.onInstalled` 首次安装时自动打开设置页；`onStartup` / `onAlarm` 兜底唤醒并确保连接。

## 8. 测试

所有命令在 `extension/` 目录运行（Node 24 内建测试运行器；**零第三方依赖**）。

```powershell
cd extension
node --test "tests/*.test.js"   # 单元 / 契约 / 静态检查（约 0.2 秒）
node tests/check-syntax.mjs     # 对所有 js/mjs/cjs 跑 node --check
node tests/browser/run.mjs      # 隔离 Edge headless 端到端验证（约 80 秒）
node tests/browser/run.mjs --fast   # 跳过 30 秒的“无输入框超时”用例
```

（也提供 `package.json` 脚本：`npm test`、`npm run check`、`npm run test:browser`、`npm run package`；只调用 Node 内建模块。）

### 8.1 单元 / 契约 / 静态测试

- `tests/url.test.js`：配对地址校验（仅 loopback、`ws://`、端口、`/ws`、token、规范化、警告、打码、关闭码文案）。
- `tests/tabs.test.js`：`isDeepSeekUrl` 防仿冒；active / 上次使用 / 聚焦窗口 / discarded 的选标签偏好；状态文案与角标映射；三段式版本比较与版本不一致提示文案（扩展较旧/较新/无法解析/相同不提示）。
- `tests/text.test.js`：写入校验的文本归一化、严格与空白宽松比较、截断/缺失拒绝、preview/detail/snippet。
- `tests/protocol.test.js`：入站 JSON 解析、未知类型、`prompt` 校验与 `text` 原样保留、meta 清洗、`hello/ping/ack/result` 消息形状（含 `queued.ok=true`、`error.ok=false`）。
- `tests/selectors.test.js`（基于 `tests/helpers/mini-dom.js` 的零依赖迷你 DOM，29 例）：
  主输入框选择、decoy 排除、contenteditable/textarea 兜底、隐藏/禁用/只读、发送按钮多信号、结构性兜底、
  停止按钮（停止生成 / Stop / tooltip 包装 / 方形图标）绝不误选、禁用发送 + 草稿 → busy、空输入 → 非 busy、
  composer 区域、登录/验证码/挑战墙检测、可见性。
- `tests/manifest.test.js`：MV3 清单、最小权限、CSP、content script 与补注入列表同步、资源存在与 PNG 尺寸、
  页面无 inline script / 事件处理器、运行时源码无 cookie/clipboard/eval/fetch 等扫描、协议字段存在性。
- `tests/check-syntax.mjs`：所有 JS 文件 `node --check`。

### 8.2 隔离浏览器端到端验证（`tests/browser/`）

- 启动**独立的 headless Microsoft Edge**：临时 `--user-data-dir`（绝不使用你的 Edge profile），
  `--load-extension` 加载本目录；`--proxy-server=http://127.0.0.1:9`（死端口）+ `--host-resolver-rules=MAP chat.deepseek.com 127.0.0.1`
  作为安全网——若拦截漏了，导航只会失败，不会访问真实站点。
- 通过 CDP `Fetch` 拦截 `https://chat.deepseek.com/*`（新标签页在 `waitForDebuggerOnStart` 阶段先启用拦截再放行），
  返回本地 `mock-chat.page.html` + `mock-chat.page.js`（**不是真实 DeepSeek**，页面顶部有「MOCK · 本地测试页面」标识）。
- 用 Node 内建模块手写 RFC 6455 mock 助手（`mock-ws-server.mjs`）：支持握手、帧、`hello→ready`、`ping→pong`，
  记录全部入站消息；测试可主动下发 `prompt` / 未知类型 / 非法 prompt、断开连接等。
- 自写极简 CDP 驱动（`cdp.mjs`，Node 24 内建 `WebSocket` + `fetch`），不依赖 Playwright/Puppeteer。
- 覆盖（27 个用例，详见 `tests/browser/artifacts/summary.json` 与 `run.mjs` 顶部注释）：
  - T0 初次安装：`unconfigured`、空角标、自动打开设置页、**alarm 已注册（0.5 min）**；
  - T1/T2/T2b：设置页拒绝非法/非回环地址且不保存；保存合法地址后规范化、存 `bridgeUrl`、立刻连接、`hello` 首帧、`ready`、`ON`、打码；换端口立即重连到新助手并切回；旧 socket 关闭；
  - T3/T5/T15：popup 连接状态、打码 token、最近结果、最近错误显示与「清除」、「打开 DeepSeek」聚焦已有标签、截图；
  - T4：**没有 DeepSeek 标签页 → 自动打开** → 原生 setter + input + Enter → **含首尾空白/空行/emoji 的多行文本逐字一致** → `ack → sent`；`sendClicks=0`、`stopClicks=0`、`directWrites=0`；
  - T4b/T4c：未知 type 忽略；空文本 prompt → 不 ack、直接 `error`、不碰标签页；重复 id 重放结果且不重复写入；
  - T6/T7：`busy-then-idle`（带标签的停止按钮）与 `busy-opaque`（只有方形图标、无标签）→ 生成中 `queued` 恰好一次、输入框尚未被触碰、`stop` 点击 0 次 → 空闲后经 Enter 发送；
  - T11b：生成中无停止标签、仅“发送按钮不可用” → 宽限 900ms 后 `queued`，等待可用后发送，不连按 Enter；
  - T8/T9：contenteditable（`execCommand insertText`）+ 明确「发送」按钮真实点击 / Enter 提交，两种都发送并校验；
  - T10：普通 textarea 的 Enter 只插入换行 → 检测文本被改写 → 重填原文 → 点击 composer 内最后一个未标注图标按钮 → 发送（结构性兜底）；
  - T11：已有草稿 + 发送按钮禁用 → 判忙排队 → 可用后覆盖草稿为 prompt 并点击发送；
  - T12：发送按钮单击无效果、Enter 无效 → 点击 1 次、Enter 重试有界（4 次）、`queued` 一次、`error`、**提示词仍逐字保留在输入框**、`lastError` 正确、连接仍 `ON`；
  - T13/T14：登录墙 / 验证码墙 → 中文 `error`（提示手动完成）、不写入不点击；
  - T16：多标签：active B 胜出 → 切到非 DeepSeek 标签后上次使用 B 胜出 → 重新激活 A 后 A 胜出；
  - T17：运行超过 20 秒后观察到 `ping` 帧，连接保持 `ON`/connected；
  - T18：强制断开 socket → 角标离开 `ON`（观察到 `!`）→ 无人工操作下自动重连、新 `hello`、`ready`、`ON`；
  - T19：扩展 reload（旧内容脚本全部失效）→ SW 重连 → 向已打开的 DeepSeek 标签页 `chrome.scripting` 补注入 → 成功发送；
  - T20：页面始终没有输入框 → 等 30 秒后返回明确 `error`，连接不受影响（`--fast` 可跳过）。
  - T21：版本不一致提示：mock 助手先报告 `99.0.0`（扩展 `0.5.0` 较旧）→ 弹窗/设置页出现黄条与「重新加载扩展」按钮并截图；再报告 `0.0.1`（助手较旧）→ 文案改为提示升级助手且隐藏重新加载按钮；恢复相同版本 → 黄条自动隐藏。
  - T22：退出托盘再启动 → 自动重连：mock 助手停止并等重试退避累计到 `attempt≥6`，此时弹窗显示「未连接，自动重试中」；同一端口/令牌恢复助手后**不点击任何按钮**，弹窗在 6 秒内自动回到「已连接」（实测约 2 秒；0.4.5 实测约 26.9 秒）。

**真实已登录 DeepSeek 实况验证（2026-12-20 12:33）**：在修复实机 DOM 的
`textarea[name="search"]` 定位后，按 `Ctrl+Alt+G` 发送当前 Fushi 字幕提示词成功
（`result state=sent`），页面返回了自然翻译/语法拆解回答；详见
[`../docs/2026-12-20-live-dom-hotfix.md`](../docs/2026-12-20-live-dom-hotfix.md)。
其余自动化测试使用 mock：真实 DeepSeek 的 DOM 线索来自公开 `main.js`（2026-12 bundle）
与实机 DevTools 核对；mock 页面按这些线索构建了
受控 textarea（instance `value` 拦截模拟 React 受控输入，只有 native setter + input 事件才能写入）、
无发送标签的图标按钮、动态停止按钮、延迟启用发送等情形。如果 DeepSeek 之后的改版变化更大，扩展会按设计
返回 `error` 并保留输入框里的提示词，而不是乱点。

> 透明说明：早期一次 harness 调试中，自动打开的新标签页在拦截生效前加载了**公开的未登录登录页**
> （`/sign_in`），扩展正确地返回了“需要登录”的错误；没有输入账号、没有提交任何提示词或消息。
> 随后为新标签页补上了 `Target.targetCreated → attach → Fetch.enable` 时序，并加入死端口代理 + host 解析兜底；
> 之后所有浏览器验证都来自本地 mock 页面。

### 8.3 最近一次实测结果

见本文件末尾「验证记录」与 `tests/browser/artifacts/summary.json`。测试截图（均由 harness 实际截取）：
`tests/browser/artifacts/popup-connected.png`、`popup-after-send.png`、`popup-error.png`、
`popup-version-mismatch.png`、`options-connected.png`、`options-version-mismatch.png`、`mock-chat-after-send.png`。

## 9. 已知限制

- **真实 DeepSeek 已实况验证一次（2026-12-20 12:33）**，但没有对其他账号发送；
  发送按钮 / 停止按钮的 DOM 启发式仍可能随改版失效。
- **单条串行**：不并行发送；DeepSeek 长时间生成（>10 分钟）会超时并保留文本报错。
- **会覆盖输入框里原有草稿**（按设计要把提示词填入并发送）；失败时保留的是本次提示词，不是旧草稿。
- **contenteditable 兜底**用空白宽松校验（`exact:false` 仍算成功）；富文本编辑器可能把 `\n\n` 渲染成额外的空行/段落换行。当前真实 DeepSeek 的 textarea 路径是逐字精确校验的。
- 如果页面在发送中**整页刷新 / 标签页被关闭**，无法确认结果，返回 `error`，提示词可能丢失（SPA 内 `history.pushState` 不受影响，已实测）。
- 没有明显的停止控件、发送按钮也不可用的“不可见忙碌”页面，最多额外按 4 次 Enter（约 10 秒）就会报错并保留文本；DeepSeek 真实生成状态应能被停止按钮或不可用发送按钮识别。
- `focusDeepSeek` 关闭时在后台标签页写入/发送属于尽力而为，可能被系统限制（失败会保留文本）。
- 队列/“正在处理”状态在浏览器重启后不保留（`chrome.storage.session` 语义）；同一浏览器会话内 SW 重启有恢复逻辑但未做强制杀 SW 的自动化测试。
- 没有“取消已排队提示词”的 UI/协议命令（协议未定义）。
- token 以明文存于本机 `chrome.storage.local`（已打码显示、仅发回环）；共享 Windows 账号下其他本机程序理论上可读。
- 仅 Edge 159 实测；Chrome/Chromium 116+ 设计上可用但未逐一验证。不支持 Firefox/Safari。
- 无遥测、无自动更新（unpacked 扩展需手动重新加载）。

## 10. 目录结构

```text
extension/
├─ manifest.json              # MV3 清单（权限、CSP、content_scripts、action、options）
├─ service-worker.js          # 后台：WebSocket / 重连 / 队列 / 标签页 / 注入 / 恢复 / badge
├─ content/content.js         # 内容脚本：任务状态机、排队、写入校验、Enter/按钮发送、错误保留
├─ src/shared/
│  ├─ constants.js            # 版本、消息类型、storage key、timing 常量
│  ├─ text.js                 # 归一化/比较/preview/detail/snippet（纯函数）
│  ├─ url.js                  # 配对地址校验、打码、关闭码文案（纯函数）
│  ├─ tabs.js                 # isDeepSeekUrl / 选标签偏好（纯函数）
│  ├─ status.js               # 连接状态文案、badge 映射、版本比较与不一致提示（纯函数）
│  └─ protocol.js             # 入站解析、prompt 校验、hello/ping/ack/result 构造（纯函数）
├─ src/content/
│  ├─ selectors.js            # 输入框/发送按钮/停止按钮/登录墙/忙碌 启发式（可测的纯 DOM 逻辑）
│  └─ writer.js               # native setter、execCommand、Enter keydown、点击、写入校验
├─ popup/                     # popup.html / popup.css / popup.js
├─ options/                   # options.html / options.css / options.js
├─ assets/icons/              # icon16/32/48/128.png + icon-1024.png：与托盘同源的 F 徽标，由 bridge/tests/TrayIconExportProbe 导出
├─ tools/
│  └─ package.mjs             # 零依赖 Node zip 打包脚本 `npm run package`
├─ tests/
│  ├─ *.test.js               # node --test：url/tabs/text/protocol/selectors/manifest
│  ├─ helpers/mini-dom.js     # 测试用迷你 DOM（无第三方依赖）
│  ├─ check-syntax.mjs        # 所有 JS 的 node --check
│  └─ browser/                # 隔离 Edge 端到端 harness + mock 页面/助手 + artifacts
├─ README.md
├─ package.json               # 仅脚本，无依赖
└─ dist/fushi-study-bridge-extension-v0.5.0.zip   # 打包产物（顶层含 fushi-study-bridge-extension/）
```

## 11. 打包

```powershell
node tools/package.mjs       # 或 npm run package
```

生成 `dist/fushi-study-bridge-extension-v0.5.0.zip`，zip 内顶层目录为 **`fushi-study-bridge-extension/`**，
其中直接包含 `manifest.json`（以及 README、测试、源码、截图证据）。解压后把该文件夹加载为“解压缩的扩展”即可。
zip 不包含 `dist/` 自身与任何临时文件。

## 验证记录

_（2026-12-25，Windows，Node v24.19.0，Microsoft Edge 159.0.4402.72；另见 `tests/browser/artifacts/summary.json`）_

- 单元 / 契约 / 静态测试：`node --test "tests/*.test.js"` → **85 passed / 0 failed**
  （url 11、tabs 13、text 10、protocol 12、selectors 30、manifest 9）。
- 语法检查：`node tests/check-syntax.mjs` → **25/25** 个 js/mjs 文件通过 `node --check`。
- 浏览器端到端：`node tests/browser/run.mjs` → **27 passed / 0 failed**（Edge 159 独立临时 profile，
  CDP Fetch 拦截 + 本地 mock 页面 + 本地 mock 助手；含 20 秒 ping 观察、30 秒“无输入框”超时用例与托盘重启自动重连 T22）。
- 打包后验证：`dist/fushi-study-bridge-extension-v0.5.0.zip`（46 个条目）解压到临时目录，逐文件 SHA-256 与源码比对
  （0 缺失 / 0 不一致）；再以解压出的文件夹为扩展目录运行 `node tests/browser/run.mjs --fast`
  → **26 passed / 0 failed**（`--fast` 跳过 30 秒的 T20 超时用例，T22 仍运行）。
- 2026-12-20 12:33 实况验证：在真实已登录的 DeepSeek 标签页按 `Ctrl+Alt+G`，当前字幕提示词成功写入并
  发送（`result state=sent`），DeepSeek 返回了自然翻译 / 语法拆解回答。这是唯一一次真实账号发送。
- 其它自动化浏览器测试仍使用 `%TEMP%\fsb-edge-test-*` 临时 profile 的 headless Edge，结束后删除；
  没有触碰 Fushi 的数据或用户的其它标签页。
