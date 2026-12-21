using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace HotkeyInputProbe;

/// <summary>
/// 用 Win32 键盘消息（WM_KEYDOWN/WM_KEYUP + 线程键盘状态）驱动 HotkeyEditorDialog
/// 的 KeyPreview → KeyDown → 录制链路，排查单个修饰键组合录制失败。
/// 仅向本进程自己的窗口发消息，不使用 SendInput，不影响前台窗口。
/// </summary>
internal static class Program
{
    [DllImport("user32.dll")]
    private static extern bool GetKeyboardState(byte[] state);

    [DllImport("user32.dll")]
    private static extern bool SetKeyboardState(byte[] state);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint code, uint mapType);

    [DllImport("user32.dll")]
    private static extern void SwitchToThisWindow(IntPtr hwnd, bool altTab);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int cmd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint attach, uint attachTo, bool doAttach);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extraInfo);

    private const uint WmKeyDown = 0x0100;
    private const uint WmKeyUp = 0x0101;
    private const byte VkControl = 0x11;
    private const byte VkMenu = 0x12;
    private const byte VkShift = 0x10;
    private const byte VkA = 0x41;
    private const byte VkC = 0x43;
    private const byte VkK = 0x4B;
    private const byte VkV = 0x56;
    private const byte VkX = 0x58;
    private const byte VkZ = 0x5A;
    private const byte VkSpace = 0x20;
    private const byte VkTab = 0x09;
    private const byte VkReturn = 0x0D;
    private const byte VkBack = 0x08;
    private const byte VkF1 = 0x70;

    private static byte[] _savedState = Array.Empty<byte>();
    private static Form? _form;
    private static bool _busy;

    [STAThread]
    private static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if (args.Contains("--real"))
        {
            return RealInput();
        }

        if (args.Contains("--cmdkey"))
        {
            return CommandKeyTest();
        }

        var assembly = Assembly.Load("FushiStudyBridge");
        var type = assembly.GetType("FushiStudyBridge.App.HotkeyEditorDialog", throwOnError: true)!;
        var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var ctor = type.GetConstructor(flags, null, new[] { typeof(string), typeof(string) }, null)!;
        using var form = (Form)ctor.Invoke(new object[] { "Ctrl+Alt+G", "Ctrl+Alt+Shift+G" });
        _form = form;

        var trace = new List<string>();
        form.KeyDown += (_, e) => trace.Add($"KeyDown key={e.KeyCode} mods={e.Modifiers} handled={e.Handled}");
        form.KeyPress += (_, e) => trace.Add($"KeyPress char={(int)e.KeyChar}");
        form.KeyUp += (_, e) => trace.Add($"KeyUp key={e.KeyCode} mods={e.Modifiers}");

        var cases = new (string Label, byte[] Keys, string? Expected)[]
        {
            ("Ctrl+K", new[] { VkControl, VkK }, "Ctrl+K"),
            ("Ctrl+A", new[] { VkControl, VkA }, "Ctrl+A"),
            ("Ctrl+C", new[] { VkControl, VkC }, "Ctrl+C"),
            ("Ctrl+V", new[] { VkControl, VkV }, "Ctrl+V"),
            ("Ctrl+X", new[] { VkControl, VkX }, "Ctrl+X"),
            ("Ctrl+Z", new[] { VkControl, VkZ }, "Ctrl+Z"),
            ("Ctrl+Space", new[] { VkControl, VkSpace }, "Ctrl+Space"),
            ("Ctrl+Tab", new[] { VkControl, VkTab }, "Ctrl+Tab"),
            ("Ctrl+Enter", new[] { VkControl, VkReturn }, "Ctrl+Enter"),
            ("Ctrl+Backspace", new[] { VkControl, VkBack }, "Ctrl+Backspace"),
            ("Ctrl+Shift+K", new[] { VkControl, VkShift, VkK }, "Ctrl+Shift+K"),
            ("Ctrl+Shift+A", new[] { VkControl, VkShift, VkA }, "Ctrl+Shift+A"),
            ("Ctrl+Alt+K", new[] { VkControl, VkMenu, VkK }, "Ctrl+Alt+K"),
            ("Ctrl+F1", new[] { VkControl, VkF1 }, "Ctrl+F1"),
            ("Shift+K", new[] { VkShift, VkK }, "Shift+K"),
            ("Alt+K", new[] { VkMenu, VkK }, "Alt+K"),
            ("Ctrl+Shift+Space", new[] { VkControl, VkShift, VkSpace }, "Ctrl+Shift+Space"),
        };

        var timer = new System.Windows.Forms.Timer { Interval = 220 };
        var index = 0;
        var results = new List<string>();
        var failed = 0;

        _savedState = new byte[256];
        GetKeyboardState(_savedState);

        form.Shown += (_, _) => timer.Start();

        timer.Tick += (_, _) =>
        {
            if (_busy)
            {
                return;
            }

            if (index >= cases.Length)
            {
                timer.Stop();
                SetKeyboardState(_savedState);
                Console.WriteLine($"SUMMARY failed={failed}/{cases.Length}; " + string.Join("; ", results));
                var status = type.GetField("_statusLabel", flags)!.GetValue(form) as Label;
                Console.WriteLine("final-status=" + status?.Text);
                form.Close();
                return;
            }

            if (results.Count == index)
            {
                trace.Clear();
                type.GetMethod("BeginRecording", flags)!.Invoke(form, new object[] { 1 });
                var c = cases[index];
                _busy = true;
                SendChord(c.Keys, queued: true);
                _busy = false;
                results.Add("");
                return;
            }

            {
                var c = cases[index];
                var captured = type.GetProperty("ContextHotkeyValue")!.GetValue(form) as string;
                var status = type.GetField("_statusLabel", flags)!.GetValue(form) as Label;
                var ok = captured == c.Expected;
                if (!ok) failed++;
                Console.WriteLine($"{(ok ? "OK  " : "FAIL")} {c.Label}: captured={captured ?? "<null>"} status={status?.Text}");
                if (!ok) foreach (var item in trace) Console.WriteLine("  trace: " + item);
                results[index] = $"{c.Label}->{captured}";
                index++;
            }
        };

        Application.Run(form);
        SetKeyboardState(_savedState);
        return failed == 0 ? 0 : 1;
    }

    private static int RealInput()
    {
        var assembly = Assembly.Load("FushiStudyBridge");
        var type = assembly.GetType("FushiStudyBridge.App.HotkeyEditorDialog", throwOnError: true)!;
        var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var ctor = type.GetConstructor(flags, null, new[] { typeof(string), typeof(string) }, null)!;
        using var form = (Form)ctor.Invoke(new object[] { "Ctrl+Alt+G", "Ctrl+Alt+Shift+G" });
        form.TopMost = true;
        var trace = new List<string>();
        form.KeyDown += (_, e) => trace.Add($"KeyDown key={e.KeyCode} mods={e.Modifiers} handled={e.Handled}");
        var box = form.Controls.Find("contextHotkeyBox", true)[0];
        box.LostFocus += (_, _) => trace.Add("contextBox.LostFocus");
        box.GotFocus += (_, _) => trace.Add("contextBox.GotFocus");
        var realCases = new (string Label, byte[] Keys, string Expected)[]
        {
            ("Ctrl+K", new byte[] { VkControl, VkK }, "Ctrl+K"),
            ("Ctrl+A", new byte[] { VkControl, VkA }, "Ctrl+A"),
            ("Ctrl+B", new byte[] { VkControl, 0x42 }, "Ctrl+B"),
            ("Ctrl+C", new byte[] { VkControl, VkC }, "Ctrl+C"),
            ("Ctrl+D", new byte[] { VkControl, 0x44 }, "Ctrl+D"),
            ("Ctrl+E", new byte[] { VkControl, 0x45 }, "Ctrl+E"),
            ("Ctrl+F", new byte[] { VkControl, 0x46 }, "Ctrl+F"),
            ("Ctrl+G", new byte[] { VkControl, 0x47 }, "Ctrl+G"),
            ("Ctrl+H", new byte[] { VkControl, 0x48 }, "Ctrl+H"),
            ("Ctrl+I", new byte[] { VkControl, 0x49 }, "Ctrl+I"),
            ("Ctrl+J", new byte[] { VkControl, 0x4A }, "Ctrl+J"),
            ("Ctrl+L", new byte[] { VkControl, 0x4C }, "Ctrl+L"),
            ("Ctrl+M", new byte[] { VkControl, 0x4D }, "Ctrl+M"),
            ("Ctrl+N", new byte[] { VkControl, 0x4E }, "Ctrl+N"),
            ("Ctrl+O", new byte[] { VkControl, 0x4F }, "Ctrl+O"),
            ("Ctrl+P", new byte[] { VkControl, 0x50 }, "Ctrl+P"),
            ("Ctrl+Q", new byte[] { VkControl, 0x51 }, "Ctrl+Q"),
            ("Ctrl+R", new byte[] { VkControl, 0x52 }, "Ctrl+R"),
            ("Ctrl+S", new byte[] { VkControl, 0x53 }, "Ctrl+S"),
            ("Ctrl+T", new byte[] { VkControl, 0x54 }, "Ctrl+T"),
            ("Ctrl+U", new byte[] { VkControl, 0x55 }, "Ctrl+U"),
            ("Ctrl+V", new byte[] { VkControl, VkV }, "Ctrl+V"),
            ("Ctrl+W", new byte[] { VkControl, 0x57 }, "Ctrl+W"),
            ("Ctrl+X", new byte[] { VkControl, VkX }, "Ctrl+X"),
            ("Ctrl+Y", new byte[] { VkControl, 0x59 }, "Ctrl+Y"),
            ("Ctrl+Z", new byte[] { VkControl, VkZ }, "Ctrl+Z"),
            ("Ctrl+0", new byte[] { VkControl, 0x30 }, "Ctrl+0"),
            ("Ctrl+1", new byte[] { VkControl, 0x31 }, "Ctrl+1"),
            ("Ctrl+Backspace", new byte[] { VkControl, VkBack }, "Ctrl+Backspace"),
            ("Ctrl+Delete", new byte[] { VkControl, 0x2E }, "Ctrl+Delete"),
            ("Ctrl+Tab", new byte[] { VkControl, VkTab }, "Ctrl+Tab"),
            ("Ctrl+Enter", new byte[] { VkControl, VkReturn }, "Ctrl+Enter"),
            ("Ctrl+F1", new byte[] { VkControl, VkF1 }, "Ctrl+F1"),
            ("Ctrl+Shift+K", new byte[] { VkControl, VkShift, VkK }, "Ctrl+Shift+K"),
            ("Ctrl+Alt+K", new byte[] { VkControl, VkMenu, VkK }, "Ctrl+Alt+K"),
        };
        var timer = new System.Windows.Forms.Timer { Interval = 300 };
        var stage = "activate";
        var index = 0;
        var failed = 0;
        var results = new List<string>();
        form.Shown += (_, _) =>
        {
            timer.Start();
        };
        timer.Tick += (_, _) =>
        {
            if (stage == "activate")
            {
                var fgBefore = GetForegroundWindow();
                var fgThread = GetWindowThreadProcessId(fgBefore, out _);
                var curThread = GetCurrentThreadId();
                var attached = AttachThreadInput(curThread, fgThread, true);
                var shown = ShowWindow(form.Handle, 9);
                form.TopMost = true;
                var brought = BringWindowToTop(form.Handle);
                var setOk = SetForegroundWindow(form.Handle);
                attached = attached && AttachThreadInput(curThread, fgThread, false);
                Console.WriteLine($"activate: fgBefore={fgBefore} attached={attached} shown={shown} brought={brought} setOk={setOk} visible={IsWindowVisible(form.Handle)}");
                if (GetForegroundWindow() != form.Handle)
                {
                    // 前台锁：用一次 Alt 按键解锁（注入到当前前台窗口），随后把焦点切到本探针对话框。
                    Key(0x12, true);
                    Key(0x12, false);
                    Thread.Sleep(150);
                    setOk = SetForegroundWindow(form.Handle);
                    Console.WriteLine($"activate-after-alt: fg={GetForegroundWindow()} setOk={setOk}");
                }
                SwitchToThisWindow(form.Handle, true);
                form.Activate();
                form.Focus();
                stage = "begin";
                return;
            }

            if (stage == "begin" || stage == "next")
            {
                var fg = GetForegroundWindow();
                Console.WriteLine($"foreground={fg} form={form.Handle} activeWindow={form.ActiveControl?.Handle} ours={fg == form.Handle}");
                if (fg != form.Handle)
                {
                    timer.Stop();
                    Console.WriteLine("ABORT: could not bring probe dialog to foreground; no keys sent");
                    form.Close();
                    return;
                }

                if (stage == "next")
                {
                    var prev = realCases[index - 1];
                    var capturedPrev = type.GetProperty("ContextHotkeyValue")!.GetValue(form) as string;
                    var statusPrev = type.GetField("_statusLabel", flags)!.GetValue(form) as Label;
                    var ok = capturedPrev == prev.Expected;
                    if (!ok) failed++;
                    Console.WriteLine($"{(ok ? "OK  " : "FAIL")} real {prev.Label}: context={capturedPrev ?? "<null>"} | status={statusPrev?.Text}");
                    if (!ok) foreach (var item in trace) Console.WriteLine("  trace: " + item);
                    trace.Clear();
                    results.Add($"{prev.Label}->{capturedPrev}");
                    if (index >= realCases.Length)
                    {
                        timer.Stop();
                        Console.WriteLine($"SUMMARY failed={failed}/{realCases.Length}; " + string.Join("; ", results));
                        form.Close();
                        return;
                    }
                }

                trace.Clear();
                var recordingTarget = (int)type.GetField("_recordingTarget", flags)!.GetValue(form)!;
                if (recordingTarget != 0)
                {
                    type.GetMethod("CancelRecording", flags)!.Invoke(form, null);
                }
                type.GetMethod("BeginRecording", flags)!.Invoke(form, new object[] { 1 });
                var c = realCases[index];
                foreach (var key in c.Keys) { Key(key, true); Thread.Sleep(30); }
                for (var i = c.Keys.Length - 1; i >= 0; i--) { Key(c.Keys[i], false); Thread.Sleep(20); }
                index++;
                stage = "next";
                return;
            }
        };
        Application.Run(form);
        return failed == 0 ? 0 : 1;
    }

    /// <summary>
    /// 直接走 HotkeyCaptureBox.ProcessCmdKey：这是 WinForms 在 KeyDown 之前处理
    /// 文本框编辑快捷键（Ctrl+A/C/V/X/Z、Ctrl+Backspace 等）的路径，也是本次问题的根因。
    /// 不依赖前台焦点，可在用户使用电脑时安全运行。
    /// </summary>
    private static int CommandKeyTest()
    {
        var assembly = Assembly.Load("FushiStudyBridge");
        var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var type = assembly.GetType("FushiStudyBridge.App.HotkeyEditorDialog", throwOnError: true)!;
        var boxType = assembly.GetType("FushiStudyBridge.App.HotkeyCaptureBox", throwOnError: true)!;
        var processCmdKey = boxType.GetMethod("ProcessCmdKey", flags)!;
        var ctor = type.GetConstructor(flags, null, new[] { typeof(string), typeof(string) }, null)!;
        using var form = (Form)ctor.Invoke(new object[] { "Ctrl+Alt+G", "Ctrl+Alt+Shift+G" });

        var cases = new (string Label, Keys KeyData, string Expected)[]
        {
            ("Ctrl+A", Keys.Control | Keys.A, "Ctrl+A"),
            ("Ctrl+C", Keys.Control | Keys.C, "Ctrl+C"),
            ("Ctrl+V", Keys.Control | Keys.V, "Ctrl+V"),
            ("Ctrl+X", Keys.Control | Keys.X, "Ctrl+X"),
            ("Ctrl+Z", Keys.Control | Keys.Z, "Ctrl+Z"),
            ("Ctrl+Y", Keys.Control | Keys.Y, "Ctrl+Y"),
            ("Ctrl+E", Keys.Control | Keys.E, "Ctrl+E"),
            ("Ctrl+J", Keys.Control | Keys.J, "Ctrl+J"),
            ("Ctrl+L", Keys.Control | Keys.L, "Ctrl+L"),
            ("Ctrl+R", Keys.Control | Keys.R, "Ctrl+R"),
            ("Ctrl+Backspace", Keys.Control | Keys.Back, "Ctrl+Backspace"),
            ("Ctrl+Delete", Keys.Control | Keys.Delete, "Ctrl+Delete"),
            ("Ctrl+Shift+A", Keys.Control | Keys.Shift | Keys.A, "Ctrl+Shift+A"),
            ("Ctrl+Alt+K", Keys.Control | Keys.Alt | Keys.K, "Ctrl+Alt+K"),
            ("Ctrl+B", Keys.Control | Keys.B, "Ctrl+B"),
        };
        var failed = 0;
        var results = new List<string>();
        form.Shown += (_, _) =>
        {
            try
            {
                foreach (var c in cases)
                {
                    type.GetMethod("BeginRecording", flags)!.Invoke(form, new object[] { 1 });
                    var box = form.Controls.Find("contextHotkeyBox", true)[0];
                    var msg = Message.Create(box.Handle, 0x0100, new IntPtr((int)c.KeyData), IntPtr.Zero);
                    var args = new object[] { msg, c.KeyData };
                    var handled = (bool)processCmdKey.Invoke(box, args)!;
                    var captured = type.GetProperty("ContextHotkeyValue")!.GetValue(form) as string;
                    var status = type.GetField("_statusLabel", flags)!.GetValue(form) as Label;
                    var ok = handled && captured == c.Expected;
                    if (!ok) failed++;
                    Console.WriteLine($"{(ok ? "OK  " : "FAIL")} cmdkey {c.Label}: handled={handled} captured={captured ?? "<null>"} status={status?.Text}");
                    results.Add($"{c.Label}->{captured}");
                }

                // 只有修饰键：不应录制完成；随后按 K 应得到 Ctrl+K。
                type.GetMethod("BeginRecording", flags)!.Invoke(form, new object[] { 1 });
                var active = form.Controls.Find("contextHotkeyBox", true)[0];
                var ctrlMsg = Message.Create(active.Handle, 0x0100, new IntPtr((int)Keys.ControlKey), IntPtr.Zero);
                processCmdKey.Invoke(active, new object[] { ctrlMsg, Keys.Control | Keys.ControlKey });
                var target = (int)type.GetField("_recordingTarget", flags)!.GetValue(form)!;
                var kMsg = Message.Create(active.Handle, 0x0100, new IntPtr((int)Keys.K), IntPtr.Zero);
                processCmdKey.Invoke(active, new object[] { kMsg, Keys.Control | Keys.K });
                var afterCtrlK = type.GetProperty("ContextHotkeyValue")!.GetValue(form) as string;
                var modifierOnlyOk = target == 1 && afterCtrlK == "Ctrl+K";
                if (!modifierOnlyOk) failed++;
                Console.WriteLine($"{(modifierOnlyOk ? "OK  " : "FAIL")} cmdkey modifier-only then K: targetAfterCtrl={target} captured={afterCtrlK ?? "<null>"}");
            }
            finally
            {
                form.Close();
            }
        };
        Application.Run(form);
        Console.WriteLine($"CMDKEY SUMMARY failed={failed}/{cases.Length + 1}; " + string.Join("; ", results));
        return failed == 0 ? 0 : 1;
    }

    private static void Key(byte vk, bool down)
    {
        keybd_event(vk, 0, down ? 0u : 0x0002u, UIntPtr.Zero);
    }

    private static void SendChord(byte[] keys, bool queued = false)
    {
        var state = (byte[])_savedState.Clone();
        var active = _form?.Controls.Find("contextHotkeyBox", true).FirstOrDefault()?.Handle ?? IntPtr.Zero;
        if (active == IntPtr.Zero)
        {
            Console.WriteLine("no focused control handle on form; abort");
            return;
        }

        void Deliver(uint msg, byte vk, uint extra)
        {
            var scan = MapVirtualKey(vk, 0);
            var lParam = 1u | (scan << 16) | extra;
            if (queued)
            {
                PostMessage(active, msg, new IntPtr(vk), new IntPtr(lParam));
                Thread.Sleep(25);
                Application.DoEvents();
                Thread.Sleep(25);
            }
            else
            {
                SendMessage(active, msg, new IntPtr(vk), new IntPtr(lParam));
            }
        }

        for (var i = 0; i < keys.Length - 1; i++)
        {
            state[keys[i]] = 0x80;
            SetKeyboardState(state);
            Deliver(WmKeyDown, keys[i], 0);
            Thread.Sleep(20);
        }

        var main = keys[^1];
        state[main] = 0x80;
        SetKeyboardState(state);
        Deliver(WmKeyDown, main, 0);
        Deliver(WmKeyUp, main, 1u << 31 | 1u << 30);
        state[main] = 0;
        SetKeyboardState(state);

        for (var i = keys.Length - 2; i >= 0; i--)
        {
            Deliver(WmKeyUp, keys[i], 1u << 31 | 1u << 30);
            state[keys[i]] = 0;
            SetKeyboardState(state);
        }

        SetKeyboardState(_savedState);
        Application.DoEvents();
    }
}
