# Fushi Study Bridge — published-exe smoke test (Windows PowerShell 5.1+)
# 启动 publish\FushiStudyBridge.exe（隔离 --data-dir、临时端口、不常用的热键），
# 通过向应用自己的隐藏热键窗口 PostMessage(WM_HOTKEY) 触发同一条热键路径，
# 验证：首次生成设置 → 真实 fushi_cli 只读读取 → 剪贴板回退 → WebSocket 配对 → prompt 投递 → result 通知 → 通知开关关闭/开启。
# 只读调用本机 Fushi；不启动额外 Fushi；不改 Fushi 数据；只在本仓库 .smoke-data 下写入。
param(
    [string]$Exe = (Join-Path (Split-Path -Parent $PSScriptRoot) 'publish\FushiStudyBridge.exe'),
    [string]$DataDir = (Join-Path (Split-Path -Parent $PSScriptRoot) '.smoke-data'),
    [int]$Port = 0
)

$ErrorActionPreference = 'Stop'
$bridgeRoot = Split-Path -Parent $PSScriptRoot
$Exe = [System.IO.Path]::GetFullPath($Exe)
$DataDir = [System.IO.Path]::GetFullPath($DataDir)
if (-not $DataDir.StartsWith($bridgeRoot + [System.IO.Path]::DirectorySeparatorChar, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "拒绝清理工作区之外的 DataDir：$DataDir"
}
if (-not (Test-Path -LiteralPath $Exe)) { throw "找不到发布产物：$Exe" }

Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class FushiSmokeNative {
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindowW(string lpClassName, string lpWindowName);
    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
    public static IntPtr FindByTitle(string title) { return FindWindowW(null, title); }
}
"@

function Write-Step([string]$Text) { Write-Host "== $Text" }
function Get-LogText([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) { return '' }
    try {
        $fs = [System.IO.FileStream]::new($Path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, ([System.IO.FileShare]::ReadWrite -bor [System.IO.FileShare]::Delete))
        try { $sr = [System.IO.StreamReader]::new($fs, [System.Text.Encoding]::UTF8); try { return $sr.ReadToEnd() } finally { $sr.Dispose() } }
        finally { $fs.Dispose() }
    } catch { return '' }
}
function Wait-Condition([scriptblock]$Condition, [string]$What, [int]$TimeoutSec = 20) {
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSec)
    while ([DateTime]::UtcNow -lt $deadline) {
        if (& $Condition) { return }
        Start-Sleep -Milliseconds 100
    }
    throw "等待超时：$What"
}
function Wait-LogContains([string]$LogPath, [string]$Needle, [int]$TimeoutSec = 20) {
    Wait-Condition { (Get-LogText $LogPath).Contains($Needle) } "日志出现 '$Needle'" $TimeoutSec
}
function Find-FreePort {
    $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
    $listener.Start()
    try { return $listener.LocalEndpoint.Port } finally { $listener.Stop() }
}
function Start-Bridge([string]$Dir, [string]$LogHint) {
    $psi = [System.Diagnostics.ProcessStartInfo]::new($Exe)
    $psi.UseShellExecute = $false
    $psi.Arguments = '--data-dir "' + $Dir + '"'
    $psi.WorkingDirectory = Split-Path -Parent $Exe
    # 本验证环境限制子进程写 %TEMP%；单文件 native 解压目录改到隔离数据目录内（普通桌面环境无需设置）。
    $psi.EnvironmentVariables['DOTNET_BUNDLE_EXTRACT_BASE_DIR'] = (Join-Path $Dir 'dotnet-extract')
    # WinForms 的 EnableVisualStyles 会写一个临时 manifest；同样重定向到隔离目录，避免受限环境拒绝写 %TEMP%。
    $tempDir = Join-Path $Dir 'temp'
    New-Item -ItemType Directory -Force -Path $tempDir | Out-Null
    $psi.EnvironmentVariables['TEMP'] = $tempDir
    $psi.EnvironmentVariables['TMP'] = $tempDir
    $proc = [System.Diagnostics.Process]::Start($psi)
    if (-not $proc) { throw '无法启动发布产物。' }
    return $proc
}
function Stop-Bridge($Process, [string]$Why) {
    if ($null -eq $Process) { return }
    try {
        if (-not $Process.HasExited) {
            # 托盘应用没有可直接发送的退出消息；冒烟结束强杀自己启动的隔离实例。
            $Process.Kill()
            $Process.WaitForExit(5000) | Out-Null
            Write-Host "   (stopped smoke instance: $Why)"
        }
    } catch { Write-Host "   (stop warning: $($_.Exception.Message))" }
}
function Send-WsText($Socket, [string]$Text) {
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($Text)
    $segment = [System.ArraySegment[byte]]::new($bytes)
    $null = $Socket.SendAsync($segment, [System.Net.WebSockets.WebSocketMessageType]::Text, $true, [System.Threading.CancellationToken]::None).GetAwaiter().GetResult()
}
function Receive-WsText($Socket, [int]$TimeoutMs = 8000) {
    $buffer = [byte[]]::new(65536)
    $ms = [System.IO.MemoryStream]::new()
    $cts = [System.Threading.CancellationTokenSource]::new($TimeoutMs)
    try {
        do {
            $segment = [System.ArraySegment[byte]]::new($buffer)
            $result = $Socket.ReceiveAsync($segment, $cts.Token).GetAwaiter().GetResult()
            if ($result.MessageType -eq [System.Net.WebSockets.WebSocketMessageType]::Close) { throw "WebSocket 被对端关闭：$($result.CloseStatus) $($result.CloseStatusDescription)" }
            $ms.Write($buffer, 0, $result.Count)
        } while (-not $result.EndOfMessage)
        return [System.Text.Encoding]::UTF8.GetString($ms.ToArray())
    } finally { $cts.Dispose(); $ms.Dispose() }
}

$proc = $null
$proc2 = $null
$proc3 = $null
$proc4 = $null
$ws = $null
$failures = [System.Collections.Generic.List[string]]::new()
try {
    # ---------- 1) 首次启动：自动生成设置 ----------
    Write-Step '1) first launch: create settings.json with defaults'
    if (Test-Path -LiteralPath $DataDir) { Remove-Item -LiteralPath $DataDir -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $DataDir | Out-Null
    $proc = Start-Bridge $DataDir 'first-launch'
    $settingsPath = Join-Path $DataDir 'settings.json'
    Wait-Condition { Test-Path -LiteralPath $settingsPath } '首次生成 settings.json' 20
    if ($proc.HasExited) { throw "首次启动实例提前退出：exit=$($proc.ExitCode)" }
    $first = Get-Content -LiteralPath $settingsPath -Raw -Encoding utf8 | ConvertFrom-Json
    if ($first.port -ne 47831) { throw "默认 port 应为 47831，实际 $($first.port)" }
    if ($first.token -notmatch '^[0-9a-f]{32}$') { throw "自动生成的 token 不是 32 位 hex：$($first.token)" }
    if ([string]::IsNullOrWhiteSpace($first.promptTemplate) -or -not $first.promptTemplate.Contains('{{cue}}')) { throw '默认 promptTemplate 缺失。' }
    if ($first.hotkey -ne 'Ctrl+Alt+G' -or $first.hotkeyCurrent -ne 'Ctrl+Alt+Shift+G') { throw '默认热键不符。' }
    if ($first.showBalloonNotifications -ne $true) { throw '默认应开启右下角弹窗通知（showBalloonNotifications=true）。' }
    Write-Host "   PASS default settings created (port=$($first.port), token=32-hex, promptTemplate contains placeholders, notifications on)"
    Stop-Bridge $proc 'after first-launch check'
    $proc = $null
    Start-Sleep -Milliseconds 300

    # ---------- 2) 改用临时端口和不常用热键后重启 ----------
    Write-Step '2) relaunch with ephemeral port + uncommon hotkeys (keep generated token/template)'
    if ($Port -eq 0) { $Port = Find-FreePort }
    $first.port = $Port
    $first.hotkey = 'Ctrl+Alt+Shift+F11'
    $first.hotkeyCurrent = 'Ctrl+Alt+Shift+F12'
    $json = $first | ConvertTo-Json -Depth 12
    [System.IO.File]::WriteAllText($settingsPath, $json + "`n", [System.Text.UTF8Encoding]::new($false))
    $token = [string]$first.token
    $logPath = Join-Path $DataDir 'logs\bridge.log'
    $proc2 = Start-Bridge $DataDir 'smoke'
    Wait-LogContains $logPath "WebSocket 服务已监听 ws://127.0.0.1:$Port/ws" 25
    Wait-LogContains $logPath '已注册全局热键：Ctrl+Alt+Shift+F11' 10
    Wait-LogContains $logPath '已注册全局热键：Ctrl+Alt+Shift+F12' 10
    if ($proc2.HasExited) { throw "冒烟实例提前退出：exit=$($proc2.ExitCode)" }
    Write-Host "   PASS service listening on 127.0.0.1:$Port, both hotkeys registered, process alive (pid=$($proc2.Id))"

    # ---------- 3) 隐藏热键窗口：PostMessage(WM_HOTKEY) 触发 ----------
    Write-Step '3) trigger hotkey path via WM_HOTKEY posted to the app hotkey window'
    $hwnd = [FushiSmokeNative]::FindByTitle('FushiStudyBridge.HotkeyWindow')
    if ($hwnd -eq [IntPtr]::Zero) { throw '找不到 FushiStudyBridge.HotkeyWindow（无法验证热键路径）。' }
    function Post-Hotkey([int]$Id) {
        $ok = [FushiSmokeNative]::PostMessage($hwnd, 0x0312, [IntPtr]$Id, [IntPtr]::Zero)
        if (-not $ok) { throw "PostMessage(WM_HOTKEY, id=$Id) 失败。" }
    }
    Write-Host "   PASS hotkey window found: $hwnd"

    # ---------- 4) 无扩展连接 → 完整 prompt 复制到剪贴板 ----------
    Write-Step '4) no extension connected → full prompt copied to clipboard + balloon'
    try { Set-Clipboard -Value 'FUSHI_SMOKE_RESET' } catch { Write-Host "   (Set-Clipboard warning: $($_.Exception.Message))" }
    Post-Hotkey 1
    Wait-LogContains $logPath 'prompt 已复制到剪贴板' 20
    $clip = [string](Get-Clipboard -Raw)
    if ($clip -notmatch '日语精读老师') { throw '剪贴板中没有默认中文精读提示词。' }
    if (-not $clip.Contains('【当前句】')) { throw '剪贴板提示词缺少【当前句】。' }
    if (-not $clip.Contains('【前文】') -or -not $clip.Contains('【后文】')) { throw '剪贴板提示词缺少前/后文（真实字幕上下文未生效）。' }
    if ($clip.Contains('{{')) { throw '剪贴板中仍有未替换的占位符。' }
    if ($clip.Contains([char]0x200E) -or $clip.Contains([char]0x200F)) { throw '剪贴板提示词仍含 LRM/RLM 不可见字符。' }
    $m = [regex]::Match($clip, '【当前句】\r?\n([^\r\n]+)')
    if (-not $m.Success) { throw '无法从剪贴板解析当前句。' }
    $cueLine = $m.Groups[1].Value
    $logNow = Get-LogText $logPath
    if ($logNow.Contains($cueLine)) { throw '日志中出现了字幕原文！' }
    if ($logNow.Contains($token)) { throw '日志中出现了 token！' }
    Write-Host "   PASS clipboard prompt chars=$($clip.Length), has context + current cue, no placeholders/LRM; log has no cue/token"

    # ---------- 5) WebSocket 配对、hello、ping/pong ----------
    Write-Step '5) WebSocket /ws?token=… : ready, hello, ping→pong'
    $ws = [System.Net.WebSockets.ClientWebSocket]::new()
    $uri = [Uri]::new("ws://127.0.0.1:$Port/ws?token=$token")
    $null = $ws.ConnectAsync($uri, [System.Threading.CancellationToken]::None).GetAwaiter().GetResult()
    if ($ws.State -ne [System.Net.WebSockets.WebSocketState]::Open) { throw "WebSocket 未连接：$($ws.State)" }
    $ready = Receive-WsText $ws
    $readyObj = $ready | ConvertFrom-Json
    if ($readyObj.type -ne 'ready' -or $readyObj.server -ne 'FushiStudyBridge') { throw "ready 消息异常：$ready" }
    Send-WsText $ws '{"type":"hello","version":"0.2.0"}'
    Wait-LogContains $logPath '扩展已连接' 8
    Send-WsText $ws '{"type":"ping"}'
    $pong = Receive-WsText $ws
    if ($pong -ne '{"type":"pong"}') { throw "ping 未收到预期 pong：$pong" }
    Write-Host "   PASS ready=$ready; hello accepted; ping→pong"

    # ---------- 6) 已连接 → 带上下文 prompt 走 WebSocket ----------
    Write-Step '6) connected → context prompt delivered over WebSocket'
    Set-Clipboard -Value 'FUSHI_SMOKE_SHOULD_NOT_CHANGE'
    Post-Hotkey 1
    $promptContextRaw = Receive-WsText $ws 15000
    $promptContext = $promptContextRaw | ConvertFrom-Json
    if ($promptContext.type -ne 'prompt') { throw "期望 prompt，收到：$($promptContextRaw.Substring(0, [Math]::Min(200, $promptContextRaw.Length)))" }
    if ($promptContext.meta.mode -ne 'context') { throw "meta.mode 应为 context，实际 $($promptContext.meta.mode)" }
    if ([string]::IsNullOrWhiteSpace([string]$promptContext.meta.cue)) { throw 'meta.cue 为空。' }
    if ($promptContext.meta.playbackMode -ne 'video') { throw 'meta.playbackMode 应为 video。' }
    if ($promptContext.meta.title -match [char]0x200E) { throw 'meta.title 未清洗。' }
    if (-not ([string]$promptContext.text).Contains('【当前句】') -or -not ([string]$promptContext.text).Contains('【前文】') -or -not ([string]$promptContext.text).Contains('【后文】')) { throw 'context prompt 缺少当前句/前文/后文。' }
    $guid = [guid]::Empty
    if (-not [guid]::TryParse([string]$promptContext.id, [ref]$guid)) { throw 'prompt.id 不是 GUID。' }
    if ((Get-Clipboard -Raw) -ne 'FUSHI_SMOKE_SHOULD_NOT_CHANGE') { throw '已连接扩展时不应改写剪贴板。' }
    Write-Host "   PASS prompt context: id=$($promptContext.id), textChars=$(([string]$promptContext.text).Length), cueChars=$(([string]$promptContext.meta.cue).Length), titleChars=$(([string]$promptContext.meta.title).Length), clipboard untouched"

    # ---------- 7) 仅当前句 ----------
    Write-Step '7) current-only hotkey → prompt with mode=current and no context block'
    Start-Sleep -Milliseconds 550   # 等待 400ms 去抖窗口过去（避免把按键连发当成同一次操作）
    Post-Hotkey 2
    $promptCurrentRaw = Receive-WsText $ws 15000
    $promptCurrent = $promptCurrentRaw | ConvertFrom-Json
    if ($promptCurrent.type -ne 'prompt' -or $promptCurrent.meta.mode -ne 'current') { throw '仅当前句 prompt 的 type/mode 不符。' }
    if (([string]$promptCurrent.text).Contains('【前文】') -or ([string]$promptCurrent.text).Contains('【后文】')) { throw '仅当前句 prompt 不应含前/后文。' }
    if (-not ([string]$promptCurrent.text).Contains('【当前句】')) { throw '仅当前句 prompt 缺少【当前句】。' }
    if ($promptCurrent.id -eq $promptContext.id) { throw '两次 prompt 的 id 不应相同。' }
    Write-Host "   PASS prompt current: id=$($promptCurrent.id), textChars=$(([string]$promptCurrent.text).Length), no context block"

    # ---------- 8) ack/result 入站 ----------
    Write-Step '8) ack + result inbound are logged and connection stays healthy'
    Send-WsText $ws (@{ type = 'ack'; id = [string]$promptCurrent.id; kind = 'accepted' } | ConvertTo-Json -Compress)
    Send-WsText $ws (@{ type = 'result'; id = [string]$promptCurrent.id; ok = $true; state = 'sent'; detail = '' } | ConvertTo-Json -Compress)
    Wait-LogContains $logPath '入站消息：result' 8
    Wait-LogContains $logPath 'state=sent' 8
    Send-WsText $ws '{"type":"ping"}'
    $pong2 = Receive-WsText $ws
    if ($pong2 -ne '{"type":"pong"}') { throw 'result 后连接不再正常响应 pong。' }
    Write-Host '   PASS ack/result logged (state=sent), ping→pong still works'

    # ---------- 8b) 通知开关：关闭后跳过气泡；开启后恢复；均写入 settings.json ----------
    Write-Step '8b) set-notifications off/on persists and suppresses bottom-right balloons'
    Send-WsText $ws '{"type":"set-notifications","enabled":false}'
    Wait-LogContains $logPath '扩展更新通知偏好：右下角弹窗通知已关闭' 8
    $savedOff = Get-Content -LiteralPath $settingsPath -Raw -Encoding utf8 | ConvertFrom-Json
    if ($savedOff.showBalloonNotifications -ne $false) { throw '关闭通知开关后未写入 settings.json。' }

    Start-Sleep -Milliseconds 550
    Post-Hotkey 1
    $promptWhileOffRaw = Receive-WsText $ws 15000
    $promptWhileOff = $promptWhileOffRaw | ConvertFrom-Json
    if ($promptWhileOff.type -ne 'prompt') { throw "通知关闭状态下的热键没有产生 prompt：$($promptWhileOffRaw.Substring(0, [Math]::Min(160, $promptWhileOffRaw.Length)))" }
    Send-WsText $ws (@{ type = 'result'; id = [string]$promptWhileOff.id; ok = $true; state = 'sent'; detail = '' } | ConvertTo-Json -Compress)
    Wait-LogContains $logPath '右下角弹窗通知已关闭，跳过气泡通知' 8
    Write-Host '   PASS off: saved to settings.json and result balloon suppressed'

    Send-WsText $ws '{"type":"set-notifications","enabled":true}'
    Wait-LogContains $logPath '扩展更新通知偏好：右下角弹窗通知已开启' 8
    $savedOn = Get-Content -LiteralPath $settingsPath -Raw -Encoding utf8 | ConvertFrom-Json
    if ($savedOn.showBalloonNotifications -ne $true) { throw '重新开启通知开关后未写入 settings.json。' }
    Send-WsText $ws '{"type":"ping"}'
    if ((Receive-WsText $ws) -ne '{"type":"pong"}') { throw '通知开关切换后 WebSocket 不再响应 pong。' }
    Write-Host '   PASS on: saved to settings.json, balloons re-enabled, WebSocket healthy'

    $finalLog = Get-LogText $logPath
    if ($finalLog.Contains($cueLine)) { throw '最终日志中出现了字幕原文！' }
    if ($finalLog.Contains($token)) { throw '最终日志中出现了 token！' }
    Write-Host '   PASS final log contains no subtitle text and no token'

    # ---------- 9) 单实例 Mutex：同数据目录第二次启动应被拒绝，首个实例不受影响 ----------
    Write-Step '9) single-instance Mutex: second launch on same data-dir exits; first stays healthy'
    $proc3 = Start-Bridge $DataDir 'second-instance'
    Wait-LogContains $logPath '已有同数据目录的实例在运行' 12
    if ($proc3.HasExited) { throw '第二个实例不应在提示前就已退出（或应至少写出日志后退出）。' }
    Stop-Bridge $proc3 'second instance (blocked on single-instance message box)'
    $proc3 = $null
    if ($proc2.HasExited) { throw '第二个实例退出后，第一个实例不应受影响。' }
    Send-WsText $ws '{"type":"ping"}'
    if ((Receive-WsText $ws) -ne '{"type":"pong"}') { throw '单实例测试后原实例的 WebSocket 不再响应。' }
    Write-Host '   PASS second instance blocked by Mutex; first instance still serving WS'

    # ---------- 10) 热键冲突/重复：一个失败不崩溃，另一个与托盘菜单/服务仍可用 ----------
    Write-Step '10) duplicate hotkey config: one registration fails with warning, app still runs and serves WS'
    $conflictDir = Join-Path $DataDir 'hotkey-conflict'
    New-Item -ItemType Directory -Force -Path $conflictDir | Out-Null
    $conflictPort = Find-FreePort
    $first.hotkey = 'Ctrl+Alt+Shift+F9'
    $first.hotkeyCurrent = 'Ctrl+Alt+Shift+F9'
    $first.port = $conflictPort
    [System.IO.File]::WriteAllText((Join-Path $conflictDir 'settings.json'), (($first | ConvertTo-Json -Depth 12) + "`n"), [System.Text.UTF8Encoding]::new($false))
    $conflictLog = Join-Path $conflictDir 'logs\bridge.log'
    $proc4 = Start-Bridge $conflictDir 'hotkey-conflict'
    Wait-LogContains $conflictLog '注册热键 Ctrl+Alt+Shift+F9（hotkeyCurrent（仅当前句））失败' 15
    Wait-LogContains $conflictLog "WebSocket 服务已监听 ws://127.0.0.1:$conflictPort/ws" 20
    Wait-LogContains $conflictLog '仍可通过托盘菜单触发' 8
    if ($proc4.HasExited) { throw '热键冲突时应用不应退出。' }
    Write-Host '   PASS duplicate hotkey produced warning log; process alive; WebSocket service still listening'
    Stop-Bridge $proc4 'hotkey-conflict instance'
    $proc4 = $null

    Write-Host ''
    Write-Host 'SMOKE RESULT: ALL CHECKS PASSED'
}
catch {
    $failures.Add($_.Exception.Message)
    Write-Host ''
    Write-Host "SMOKE RESULT: FAILED — $($_.Exception.Message)"
    if (Test-Path -LiteralPath (Join-Path $DataDir 'logs\bridge.log')) {
        Write-Host '--- tail of bridge.log ---'
        Get-LogText (Join-Path $DataDir 'logs\bridge.log') -split "`n" | Select-Object -Last 20 | ForEach-Object { Write-Host "   $_" }
    }
}
finally {
    if ($ws) { try { $ws.Dispose() } catch { } }
    Stop-Bridge $proc4 'end of smoke'
    Stop-Bridge $proc3 'end of smoke'
    Stop-Bridge $proc2 'end of smoke'
    Stop-Bridge $proc 'end of smoke'
    [void]$failures.Count
}
if ($failures.Count -gt 0) { exit 1 }
exit 0
