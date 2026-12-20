using System.ComponentModel;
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
/// 全局热键管理：隐藏 NativeWindow 接收 WM_HOTKEY，RegisterHotKey 注册 / UnregisterHotKey 注销。
/// 注册失败只记录问题并返回，不抛异常、不静默崩溃（由托盘层用气泡+日志提示）。
/// </summary>
internal sealed class HotkeyManager : IDisposable
{
    public const int HotkeyIdContext = 1;
    public const int HotkeyIdCurrent = 2;

    private const int WmHotkey = 0x0312;

    private readonly HotkeyWindow _window;
    private readonly BridgeLogger _logger;
    private readonly Dictionary<int, BridgePromptMode> _registeredModes = new();
    private bool _disposed;

    public HotkeyManager(BridgeLogger logger)
    {
        _logger = logger;
        _window = new HotkeyWindow();
        _window.HotkeyPressed += OnHotkeyPressed;
    }

    public event Action<BridgePromptMode>? Pressed;

    /// <summary>
    /// 按配置重新注册两个热键（先注销旧的）。空字符串 = 禁用该热键；解析失败/被占用记入 Issues。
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
            result.Registered.Add(spec);
            _logger.Info($"已注册全局热键：{spec.CanonicalText}（{plan.Label}）。");
        }

        return result;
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
        foreach (var id in _registeredModes.Keys.ToList())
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
            UnregisterAll();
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

    /// <summary>仅用于接收 WM_HOTKEY 的隐藏顶层窗口（从不 Show，不出现在任务栏/Alt+Tab）。</summary>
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
            if (m.Msg == WmHotkey)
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

            base.WndProc(ref m);
        }
    }
}
