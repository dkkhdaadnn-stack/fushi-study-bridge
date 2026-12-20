# 修复：单个 Ctrl + 其他键无法录制快捷键（2026-12-20）

## 用户反馈

快捷键设置窗口写着“至少一个 Ctrl / Alt / Shift 修饰键”，但实测录制时只用
**单个 Ctrl 加其他键**无法成功。

## 复现

用真实键盘事件（`keybd_event`）驱动已经在前台的 `HotkeyEditorDialog`，依次点击
“录制…”并按下各组合键。修复前 **12/35** 失败，失败时输入框保持“请按下新的组合键…”
占位提示，状态栏停在“正在录制…”，没有任何错误提示：

- 失败：`Ctrl+A`、`Ctrl+C`、`Ctrl+E`、`Ctrl+J`、`Ctrl+L`、`Ctrl+R`、`Ctrl+V`、
  `Ctrl+X`、`Ctrl+Y`、`Ctrl+Z`、`Ctrl+Backspace`、`Ctrl+Delete`
- 正常：`Ctrl+K`、`Ctrl+B`、`Ctrl+D` 等普通字母，`Ctrl+0/1`，`Ctrl+Shift+K`，
  `Ctrl+Alt+K`，`Ctrl+Tab`、`Ctrl+Enter`、`Ctrl+F1`

所以并不是所有单个 Ctrl 组合都失败；用户更可能正好试了
`Ctrl+A`/`Ctrl+C`/`Ctrl+V`/`Ctrl+Z` 这类编辑快捷键。完整输出见
`bridge/tests/hotkey-input-before-fix.txt`。

## 根因

旧实现依赖 Form 的 `KeyPreview` → `KeyDown`（`OnDialogKeyDown`）来识别按键。
但 WinForms 会把 `Ctrl+A`、`Ctrl+C`、`Ctrl+V`、`Ctrl+X`、`Ctrl+Z` 等视为
**命令键**，在 `TextBox` 的 `ProcessCmdKey` 中提前处理；这些键不会触发
`KeyDown`。即使文本框设置了 `ReadOnly = true`、`ShortcutsEnabled = false`，
它们仍然被 WinForms 的命令键/编辑控件路径吃掉了。

结果是：按 Ctrl 时状态正常，按下字母键时处理函数根本收不到 `KeyDown A`，
状态便一直停在“正在录制…”。（`Ctrl+E/J/L/R` 也属于被命令键路径吞掉的组合。）

## 修复

新增 `bridge/src/FushiStudyBridge.App/HotkeyCaptureBox.cs`：录制专用的只读
`TextBox` 子类，录制期间在更早的层级接管按键：

- 重写 `ProcessCmdKey`：命令键（编辑快捷键等）先交给录制逻辑；
- 重写 `ProcessDialogKey`：Tab / Enter / 方向键等对话框键先交给录制逻辑；
- 重写 `WndProc`：普通 `WM_KEYDOWN` / `WM_SYSKEYDOWN` 直接交给录制逻辑，
  并吞掉录制期间的 `WM_CHAR` / 按键抬起消息，避免进入编辑控件。

`HotkeyEditorDialog` 的两个输入框改用 `HotkeyCaptureBox`，由 `Captured` 事件
（`Keys`，含修饰键）调用 `OnBoxKeyCaptured`；不再依赖 Form 的 `KeyPreview`/`KeyDown`。
`Esc` 取消、单独 `Backspace`/`Delete` 清空、只按修饰键继续等待等原有行为保持不变。
快捷键规范格式、单修饰键允许规则（`HotkeyParser.TryFromKeyCode` /
`HotkeySettingsValidator`）没有放宽或收紧。

同时更新了界面帮助文字：明确支持单个 Ctrl/Alt/Shift 以及
`Ctrl+A / Ctrl+C / Ctrl+V` 等编辑快捷键。

## 修复后验证

| 验证 | 结果 | 证据 |
|---|---|---|
| 主测试套件 `-- --live` | **97 passed, 0 failed, 0 skipped** | `bridge/tests/test-results.txt` |
| 真实键盘事件驱动对话框（前台） | **35/35 通过**（含全部 26 个 Ctrl+字母、Ctrl+0/1、Backspace/Delete、Ctrl+Tab/Enter、Ctrl+F1、Ctrl+Shift+K、Ctrl+Alt+K） | `bridge/tests/hotkey-input-after-fix.txt` |
| `HotkeyInputProbe --cmdkey`（ProcessCmdKey 路径） | **16/16 通过**（含 Ctrl+A/C/V/X/Z/Y/E/J/L/R/Backspace/Delete、修饰键只按后接 K） | `bridge/tests/hotkey-cmdkey-results.txt` |
| `HotkeyInputProbe` 队列消息 + 完整消息泵 | **17/17 通过** | `bridge/tests/hotkey-message-input-after-fix.txt` |
| 发布 exe 冒烟 / 联合端到端 | 见本次最终交付记录 | `bridge/tests/smoke-results.txt` / `tests/joint/artifacts/summary.json` |

修复前/后的失败与通过集合直接对照：修复前失败的 12 个组合在修复后全部得到
规范文本（如 `Ctrl+A`、`Ctrl+Backspace`），可以通过“保存”写入并重新注册。

## 已知限制

- 被 Windows 或输入法在系统层全局占用的组合（例如 `Win+L`、`Ctrl+Alt+Del`、
  `Ctrl+Shift+Esc`、`Ctrl+Space` 等）不会到达对话框，任何应用都无法录制；
  请换一个未被占用的组合。
- `Win` 修饰键不在 WinForms `Control.ModifierKeys` 中，界面录制仍只支持
  `Ctrl` / `Alt` / `Shift`（Win 组合可手写进 `settings.json` 后“重新加载设置”）。
- 如果组合键已被其他程序全局注册，保存时仍会按原逻辑提示注册失败，换一个即可。
