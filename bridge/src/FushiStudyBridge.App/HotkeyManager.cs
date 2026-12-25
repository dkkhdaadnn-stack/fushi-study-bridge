using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using FushiStudyBridge.Core;

namespace FushiStudyBridge.App;

internal sealed class HotkeyApplyResult
{
    public List<string> Issues { get; } = new();

    public List<HotkeySpec> Registered { get; } = new();

    public bool HasIssues => Issues.Count > 0;
}

/// <summary>
/// 全局热键管理：
/// - 键盘热键：隐藏 NativeWindow 接收 WM_HOTKEY，RegisterHotKey / UnregisterHotKey；
/// - 鼠标侧键：WH_MOUSE_LL 低级鼠标钩子识别 XBUTTON1/2（Mouse4 后退 / Mouse5 前进，可搭配
///   Ctrl / Alt / Shift / Win）。绑定后吞掉侧键默认的后退/前进行为；录制时也由这个钩子捕获侧键。
/// 钩子回调只做查表/投递消息，不执行重活；注册失败只记录问题并返回，不抛异常、不静默崩溃
/// （由托盘层用气泡+日志提示）。
/// </summary>
internal sealed class HotkeyManager : IDisposable
{
    public const int HotkeyIdContext = 1;
    public const int HotkeyIdCurrent = 2;

    private const int WmHotkey = 0x0312;
    private const int WmMouseHotkey = 0x8000 + 0x0512;
    private const int WmMouseHookCheck = 0x8000 + 0x0513;
    private const int WhMouseLl = 14;
    private const int WmXButtonDown = 0x020B;
    private const int WmXButtonUp = 0x020C;
    private const int VkControl = 0x11;
    private const int VkMenu = 0x12;
    private const int VkShift = 0x10;
    private const int VkLWin = 0x5B;
    private const int VkRWin = 0x5C;

    private readonly HotkeyWindow _window;
    private readonly BridgeLogger _logger;
    private readonly Dictionary<int, BridgePromptMode> _registeredModes = new();
    private readonly HashSet<int> _keyboardIds = new();
    private readonly Dictionary<(int Button, HotkeyModifiers Modifiers), (int Id, BridgePromptMode Mode)> _mouseBindings = new();
    private readonly LowLevelMouseProc _mouseHookProc;
    private IntPtr _mouseHook;
    private Action<int, HotkeyModifiers>? _mouseCaptureHandler;
    private int _swallowedXButtons; // bit1 = XBUTTON1, bit2 = XBUTTON2; swallow the matching up too
    private bool _disposed;

    public HotkeyManager(BridgeLogger logger)
    {
        _logger = logger;
        _window = new HotkeyWindow();
        _window.HotkeyPressed += OnHotkeyPressed;
        _window.ShouldRemoveMouseHook += MaybeRemoveMouseHook;
        _mouseHookProc = MouseHookCallback;
    }

    public event Action<BridgePromptMode>? Pressed;

    /// <summary>
    /// 按配置重新注册两个热键（先注销旧的）。空字符串 = 禁用该热键；解析失败/被占用记入 Issues。
    /// 键盘热键走 RegisterHotKey；Mouse4 / Mouse5 注册进低级鼠标钩子（重复的侧键组合会被拒绝）。
    /// </summary>
    public HotkeyApplyResult Apply(string? contextHotkeyText, string? currentHotkeyText)
    {
        var result = new HotkeyApplyResult();
        UnregisterAll();

        var plans = new (int Id, string Label, string? Text, BridgePromptMode Mode)[]
        {
            (HotkeyIdContext, "hotkey（带上下文）", contextHotkeyText, BridgePromptMode.Context),
            (HotkeyIdCurrent, "hotkeyCurrent（仅当前句）", currentHotkeyText, BridgePromptMode.Current),
        };

        var parsed = new List<(int Id, string Label, HotkeySpec Spec, BridgePromptMode Mode)>();
        foreach (var plan in plans)
        {
            var text = (plan.Text ?? "").Trim();
            if (text.Length == 0)
            {
                _logger.Info($"{plan.Label} 为空，未注册（已禁用）。");
                continue;
            }

            if (!HotkeyParser.TryParse(text, out var spec, out var parseError) || spec == null)
            {
                var message = $"热键配置 {plan.Label} 无效：“{text}”：{parseError}";
                _logger.Warn(message);
                result.Issues.Add(message);
                continue;
            }

            parsed.Add((plan.Id, plan.Label, spec, plan.Mode));
        }

        if (parsed.Any(p => p.Spec.IsMouse) && !EnsureMouseHook(out var hookError))
        {
            var message = $"启用鼠标侧键热键失败：{hookError}。仍可通过托盘菜单触发。";
            _logger.Warn(message);
            result.Issues.Add(message);
            parsed.RemoveAll(p => p.Spec.IsMouse);
        }

        foreach (var plan in parsed)
        {
            var spec = plan.Spec;
            if (spec.IsMouse)
            {
                var key = (spec.MouseButton, spec.Modifiers);
                if (_mouseBindings.ContainsKey(key))
                {
                    var duplicate = $"热键 {spec.CanonicalText}（{plan.Label}）无效：该鼠标侧键组合已分配给另一个动作。仍可通过托盘菜单触发。";
                    _logger.Warn(duplicate);
                    result.Issues.Add(duplicate);
                    continue;
                }

                _mouseBindings[key] = (plan.Id, plan.Mode);
                _registeredModes[plan.Id] = plan.Mode;
                result.Registered.Add(spec);
                _logger.Info($"已注册鼠标侧键热键：{spec.CanonicalText}（{plan.Label}）。");
                continue;
            }

            if (!RegisterHotKey(_window.Handle, plan.Id, spec.Win32Modifiers, spec.VirtualKey))
            {
                var code = Marshal.GetLastWin32Error();
                var reason = code switch
                {
                    1409 => "该组合键已被其他程序占用",
                    5 => "没有权限（可能被更高权限的程序占用）",
                    _ => $"Win32 错误 {code}（{new Win32Exception(code).Message}）",
                };
                var message = $"注册热键 {spec.CanonicalText}（{plan.Label}）失败：{reason}。仍可通过托盘菜单触发。";
                _logger.Warn(message + $" [err={code}]");
                result.Issues.Add(message);
                continue;
            }

            _registeredModes[plan.Id] = plan.Mode;
            _keyboardIds.Add(plan.Id);
            result.Registered.Add(spec);
            _logger.Info($"已注册全局热键：{spec.CanonicalText}（{plan.Label}）。");
        }

        MaybeRemoveMouseHook();
        return result;
    }

    /// <summary>录制对话框开始录制时调用：安装鼠标钩子并在下一次侧键按下时回调（按钮 1/2 + 当时修饰键）。</summary>
    public bool TryBeginMouseCapture(Action<int, HotkeyModifiers> onCaptured, out string error)
    {
        error = "";
        if (_disposed)
        {
            error = "热键管理器已释放";
            return false;
        }

        if (!EnsureMouseHook(out var hookError))
        {
            error = hookError ?? "无法安装鼠标钩子";
            return false;
        }

        _mouseCaptureHandler = onCaptured;
        return true;
    }

    /// <summary>录制结束/取消时调用；没有鼠标绑定且没有待收尾的按键时会卸载钩子。</summary>
    public void EndMouseCapture()
    {
        _mouseCaptureHandler = null;
        MaybeRemoveMouseHook();
    }

    private void OnHotkeyPressed(int id)
    {
        if (!_registeredModes.TryGetValue(id, out var mode))
        {
            return;
        }

        try
        {
            Pressed?.Invoke(mode);
        }
        catch (Exception ex)
        {
            // 绝不让异常穿过 WndProc。
            _logger.Error($"处理热键回调时出错（id={id}）", ex);
        }
    }

    private void UnregisterAll()
    {
        foreach (var id in _keyboardIds.ToList())
        {
            try
            {
                if (!UnregisterHotKey(_window.Handle, id))
                {
                    _logger.Debug($"UnregisterHotKey(id={id}) 返回 false，err={Marshal.GetLastWin32Error()}。");
                }
            }
            catch (Exception ex)
            {
                _logger.Debug($"注销热键 id={id} 时出错：{ex.GetType().Name}");
            }
        }

        _registeredModes.Clear();
        _keyboardIds.Clear();
        _mouseBindings.Clear();
        MaybeRemoveMouseHook();
    }

    /* ---------------- low-level mouse hook (Mouse4 / Mouse5) ---------------- */

    private bool EnsureMouseHook(out string? error)
    {
        error = null;
        if (_mouseHook != IntPtr.Zero)
        {
            return true;
        }

        var hook = SetWindowsHookEx(WhMouseLl, _mouseHookProc, GetHookModuleHandle(), 0);
        if (hook == IntPtr.Zero)
        {
            var code = Marshal.GetLastWin32Error();
            error = $"Win32 错误 {code}（{new Win32Exception(code).Message}）";
            _logger.Warn($"安装鼠标侧键钩子失败：{error}");
            return false;
        }

        _mouseHook = hook;
        _logger.Info("已启用鼠标侧键热键（全局低级鼠标钩子）。");
        return true;
    }

    private static IntPtr GetHookModuleHandle()
    {
        var module = GetModuleHandle(null);
        if (module != IntPtr.Zero)
        {
            return module;
        }

        try
        {
            using var process = Process.GetCurrentProcess();
            var name = process.MainModule?.ModuleName;
            if (!string.IsNullOrEmpty(name))
            {
                module = GetModuleHandle(name);
            }
        }
        catch
        {
            // 回退为 NULL（WH_MOUSE_LL 在多数环境下可接受）。
        }

        return module;
    }

    private void MaybeRemoveMouseHook()
    {
        if (_mouseHook == IntPtr.Zero)
        {
            return;
        }

        if (_mouseBindings.Count > 0 || _mouseCaptureHandler != null || _swallowedXButtons != 0)
        {
            return;
        }

        UnhookMouseHook();
    }

    private void UnhookMouseHook()
    {
        var hook = _mouseHook;
        _mouseHook = IntPtr.Zero;
        if (hook == IntPtr.Zero)
        {
            return;
        }

        try
        {
            if (!UnhookWindowsHookEx(hook))
            {
                _logger.Debug($"UnhookWindowsHookEx 返回 false，err={Marshal.GetLastWin32Error()}。");
            }
        }
        catch (Exception ex)
        {
            _logger.Debug($"卸载鼠标钩子时出错：{ex.GetType().Name}");
        }
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            try
            {
                var message = wParam.ToInt32();
                if (message == WmXButtonDown || message == WmXButtonUp)
                {
                    var info = Marshal.PtrToStructure<MsllHookStruct>(lParam);
                    var button = (int)((info.MouseData >> 16) & 0xFFFF);
                    if (button is HotkeyParser.MouseButtonBack or HotkeyParser.MouseButtonForward)
                    {
                        var bit = 1 << button;
                        if (message == WmXButtonDown)
                        {
                            var modifiers = ReadMouseModifiers();
                            var capture = _mouseCaptureHandler;
                            if (capture != null)
                            {
                                _swallowedXButtons |= bit;
                                try
                                {
                                    capture(button, modifiers);
                                }
                                catch (Exception ex)
                                {
                                    _logger.Debug($"处理鼠标侧键录制时出错：{ex.GetType().Name}");
                                }

                                return (IntPtr)1;
                            }

                            if (_mouseBindings.TryGetValue((button, modifiers), out var binding))
                            {
                                _swallowedXButtons |= bit;
                                if (!PostMessage(_window.Handle, WmMouseHotkey, new IntPtr(binding.Id), IntPtr.Zero))
                                {
                                    _logger.Debug($"投递鼠标侧键热键失败，err={Marshal.GetLastWin32Error()}。");
                                }

                                return (IntPtr)1;
                            }
                        }
                        else if ((_swallowedXButtons & bit) != 0)
                        {
                            // 只吞掉同一个已处理按键的抬起；不要让浏览器在松开时触发后退/前进。
                            _swallowedXButtons &= ~bit;
                            PostMessage(_window.Handle, WmMouseHookCheck, IntPtr.Zero, IntPtr.Zero);
                            return (IntPtr)1;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                try
                {
                    _logger.Debug($"鼠标侧键钩子回调出错：{ex.GetType().Name}");
                }
                catch
                {
                    // 不在回调里再抛异常。
                }
            }
        }

        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private static HotkeyModifiers ReadMouseModifiers()
    {
        var result = HotkeyModifiers.None;
        if ((GetAsyncKeyState(VkControl) & 0x8000) != 0)
        {
            result |= HotkeyModifiers.Control;
        }

        if ((GetAsyncKeyState(VkMenu) & 0x8000) != 0)
        {
            result |= HotkeyModifiers.Alt;
        }

        if ((GetAsyncKeyState(VkShift) & 0x8000) != 0)
        {
            result |= HotkeyModifiers.Shift;
        }

        if ((GetAsyncKeyState(VkLWin) & 0x8000) != 0 || (GetAsyncKeyState(VkRWin) & 0x8000) != 0)
        {
            result |= HotkeyModifiers.Windows;
        }

        return result;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _window.HotkeyPressed -= OnHotkeyPressed;
            _window.ShouldRemoveMouseHook -= MaybeRemoveMouseHook;
            _mouseCaptureHandler = null;
            UnregisterAll();
            UnhookMouseHook();
            _window.DestroyHandle();
        }
        catch (Exception ex)
        {
            _logger.Debug($"释放热键窗口时出错：{ex.GetType().Name}");
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct MsllHookStruct
    {
        public int X;
        public int Y;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr DwExtraInfo;
    }

    /// <summary>仅用于接收 WM_HOTKEY / 鼠标侧键投递消息的隐藏顶层窗口（从不 Show，不出现在任务栏/Alt+Tab）。</summary>
    private sealed class HotkeyWindow : NativeWindow
    {
        private const int WsExToolWindow = 0x00000080;

        public HotkeyWindow()
        {
            var createParams = new CreateParams
            {
                Caption = "FushiStudyBridge.HotkeyWindow",
                X = 0,
                Y = 0,
                Width = 0,
                Height = 0,
                Style = 0,
                ExStyle = WsExToolWindow,
                Parent = IntPtr.Zero,
            };
            CreateHandle(createParams);
        }

        public event Action<int>? HotkeyPressed;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmHotkey || m.Msg == WmMouseHotkey)
            {
                try
                {
                    HotkeyPressed?.Invoke(m.WParam.ToInt32());
                }
                catch
                {
                    // 防御：WndProc 不允许异常冒泡。
                }

                return;
            }

            if (m.Msg == WmMouseHookCheck)
            {
                try
                {
                    ShouldRemoveMouseHook?.Invoke();
                }
                catch
                {
                    // 防御：WndProc 不允许异常冒泡。
                }

                return;
            }

            base.WndProc(ref m);
        }

        public event Action? ShouldRemoveMouseHook;
    }
}
