// 开发期探针（仅本地交互式桌面；不参与 CI）：
// - 用真实 HotkeyManager 的 WH_MOUSE_LL 钩子验证 Mouse4/Mouse5、修饰键精确匹配、吞掉侧键默认行为（再用第二个测试钩子观察是否透传）；
// - 用 SendInput 注入 XBUTTON1/2（含 Ctrl+Mouse4/Ctrl+Mouse5），并用真实 HotkeyEditorDialog 录制 Mouse4 / Ctrl+Mouse5；
// - 运行时会短暂把探针窗口切到前台；探针把结果写入命令行参数指定的输出目录（result.txt、hotkey-dialog-mouse.png、probe.log）。
// 用法：dotnet run --project bridge\tests\HotkeyMouseProbe -c Release -- <outDir>
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using FushiStudyBridge.Core;

internal static class Program
{
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);
    [DllImport("user32.dll", SetLastError = true)] static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int c);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [StructLayout(LayoutKind.Sequential)] struct P { public int X, Y; }
    [DllImport("user32.dll")] static extern bool GetCursorPos(out P p);

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public InputUnion U; }
    [StructLayout(LayoutKind.Explicit)] struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    const uint INPUT_MOUSE = 0, INPUT_KEYBOARD = 1, MOUSEEVENTF_XDOWN = 0x0080, MOUSEEVENTF_XUP = 0x0100, KEYEVENTF_KEYUP = 0x0002;
    const ushort VK_CONTROL = 0x11;

    static int testXDown, testXUp, testTotal, moveTotal;
    static readonly List<string> SeenMessages = new();
    static readonly HookProc TestProc = TestCallback;
    static IntPtr testHook = IntPtr.Zero;
    static readonly StringBuilder Sb = new();
    static readonly List<(string Name, bool Ok, string Detail)> Checks = new();

    static int XButtonData(int b) => b == 1 ? 1 : 2;
    static IntPtr TestCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int m = wParam.ToInt32();
            if (m != 0x0200 && SeenMessages.Count < 40) SeenMessages.Add("0x" + m.ToString("X"));
            if (m == 0x0200) moveTotal++;
            if (m == 0x020B) { testXDown++; testTotal++; }
            else if (m == 0x020C) { testXUp++; testTotal++; }
        }
        return CallNextHookEx(testHook, nCode, wParam, lParam);
    }
    static void InstallTestHook()
    {
        testHook = SetWindowsHookEx(14, TestProc, GetModuleHandle(null), 0);
        if (testHook == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "test hook failed");
    }
    static int XPress(int button)
    {
        int before = testTotal;
        var down = new INPUT { type = INPUT_MOUSE, U = new InputUnion { mi = new MOUSEINPUT { mouseData = (uint)XButtonData(button), dwFlags = MOUSEEVENTF_XDOWN } } };
        var up = new INPUT { type = INPUT_MOUSE, U = new InputUnion { mi = new MOUSEINPUT { mouseData = (uint)XButtonData(button), dwFlags = MOUSEEVENTF_XUP } } };
        uint a = SendInput(1, new[] { down }, Marshal.SizeOf<INPUT>());
        uint b = SendInput(1, new[] { up }, Marshal.SizeOf<INPUT>());
        if (a != 1 || b != 1) Sb.AppendLine($"  XPress({button}) SendInput returned {a},{b} err={Marshal.GetLastWin32Error()}");
        return testTotal - before;
    }
    static void Key(ushort vk, bool down)
    {
        var i = new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = down ? 0u : KEYEVENTF_KEYUP } } };
        SendInput(1, new[] { i }, Marshal.SizeOf<INPUT>());
    }
    static void Check(string name, bool ok, string detail = "")
    {
        Checks.Add((name, ok, detail));
        Sb.AppendLine((ok ? "PASS  " : "FAIL  ") + name + (detail != "" ? "  [" + detail + "]" : ""));
    }
    static void Focus(Form f)
    {
        ShowWindow(f.Handle, 5);
        BringWindowToTop(f.Handle);
        SetForegroundWindow(f.Handle);
        f.Activate();
    }
    static object? Call(object o, string name, params object?[] args) =>
        o.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(o, args);

    [STAThread]
    static int Main(string[] args)
    {
        var outDir = Path.GetFullPath(args[0]);
        Directory.CreateDirectory(outDir);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        var asm = Assembly.Load("FushiStudyBridge");
        var hmType = asm.GetType("FushiStudyBridge.App.HotkeyManager", true)!;
        var log = new BridgeLogger(Path.Combine(outDir, "probe.log"));
        InstallTestHook();
        using var host = new Form { Text = "MouseProbe", StartPosition = FormStartPosition.Manual, Location = new Point(80, 80), Size = new Size(360, 200), TopMost = true, ShowInTaskbar = false };
        host.Shown += async (_, _) =>
        {
            try { await RunTests(asm, hmType, log, host, outDir); }
            catch (Exception ex) { Sb.AppendLine("PROBE ERROR: " + ex); }
            finally { host.Close(); }
        };
        Application.Run(host);
        if (testHook != IntPtr.Zero) { UnhookWindowsHookEx(testHook); testHook = IntPtr.Zero; }
        var failed = Checks.Count(c => !c.Ok);
        Sb.AppendLine($"RESULT: {Checks.Count - failed} passed, {failed} failed ({Checks.Count} checks)");
        Console.WriteLine(Sb.ToString());
        File.WriteAllText(Path.Combine(outDir, "result.txt"), Sb.ToString(), Encoding.UTF8);
        return failed == 0 ? 0 : 1;
    }

    static async Task RunTests(Assembly asm, Type hmType, BridgeLogger log, Form host, string outDir)
    {
        Focus(host);
        await Task.Delay(350);
        Sb.AppendLine($"testHook=0x{testHook.ToInt64():X} foreground=0x{GetForegroundWindow().ToInt64():X} host=0x{host.Handle.ToInt64():X}");
        GetCursorPos(out var p0);
        { var mv = new INPUT { type = INPUT_MOUSE, U = new InputUnion { mi = new MOUSEINPUT { dx = 2, dy = 2, dwFlags = 1 } } }; uint mr = SendInput(1, new[] { mv }, Marshal.SizeOf<INPUT>()); await Task.Delay(150); GetCursorPos(out var p1); Sb.AppendLine($"  move SendInput ret={mr} cursor {p0.X},{p0.Y} -> {p1.X},{p1.Y} moveMsgs={moveTotal}"); }
        var mgr = Activator.CreateInstance(hmType, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new object[] { log }, null)!;
        try
        {
            var pressed = new List<BridgePromptMode>();
            var evt = hmType.GetEvent("Pressed", BindingFlags.Instance | BindingFlags.Public)!;
            evt.AddEventHandler(mgr, new Action<BridgePromptMode>(m => pressed.Add(m)));
            var apply = hmType.GetMethod("Apply", BindingFlags.Instance | BindingFlags.Public)!;

            // 0) no bindings: side buttons pass through to the second (test) hook
            int pass = XPress(1);
            await Task.Delay(250);
            Sb.AppendLine("  first-test messages: " + string.Join(",", SeenMessages) + " testTotal=" + testTotal);
            { int b0 = testTotal; mouse_event(0x0080, 0, 0, 1, UIntPtr.Zero); mouse_event(0x0100, 0, 0, 1, UIntPtr.Zero); await Task.Delay(200); Sb.AppendLine("  mouse_event x1 delta=" + (testTotal - b0)); }
            Check("no-bindings side button passes through", pass == 2, "observed=" + pass + " down=" + testXDown + " up=" + testXUp);

            // 1) apply mouse bindings
            var res = apply.Invoke(mgr, new object?[] { "Mouse4", "Mouse5" })!;
            var reg = (System.Collections.ICollection)res.GetType().GetProperty("Registered")!.GetValue(res)!;
            var issues = (System.Collections.ICollection)res.GetType().GetProperty("Issues")!.GetValue(res)!;
            Check("Apply(Mouse4, Mouse5) registers 2 with no issues", reg.Count == 2 && issues.Count == 0, $"registered={reg.Count} issues={issues.Count}");
            int t = testTotal; XPress(1); await Task.Delay(300);
            Check("Mouse4 triggers Context once and is swallowed", pressed.SequenceEqual(new[] { BridgePromptMode.Context }) && testTotal == t, "pressed=" + string.Join(",", pressed) + " testHookDelta=" + (testTotal - t));
            pressed.Clear(); t = testTotal; XPress(2); await Task.Delay(300);
            Check("Mouse5 triggers Current once and is swallowed", pressed.SequenceEqual(new[] { BridgePromptMode.Current }) && testTotal == t, "pressed=" + string.Join(",", pressed) + " testHookDelta=" + (testTotal - t));

            // 2) Ctrl+Mouse4 binding: bare Mouse4 passes through; Ctrl+Mouse4 triggers
            pressed.Clear(); res = apply.Invoke(mgr, new object?[] { "Ctrl+Mouse4", "Mouse5" })!;
            reg = (System.Collections.ICollection)res.GetType().GetProperty("Registered")!.GetValue(res)!;
            issues = (System.Collections.ICollection)res.GetType().GetProperty("Issues")!.GetValue(res)!;
            Check("Apply(Ctrl+Mouse4, Mouse5) registers 2", reg.Count == 2 && issues.Count == 0, $"registered={reg.Count} issues={issues.Count}");
            t = testTotal; XPress(1); await Task.Delay(300);
            Check("bare Mouse4 does not match Ctrl+Mouse4 (passes through)", pressed.Count == 0 && testTotal - t == 2, "pressed=" + pressed.Count + " testHookDelta=" + (testTotal - t));
            t = testTotal; Key(VK_CONTROL, true); await Task.Delay(100); XPress(1); await Task.Delay(300); Key(VK_CONTROL, false); await Task.Delay(120);
            Check("Ctrl+Mouse4 triggers Context and is swallowed", pressed.SequenceEqual(new[] { BridgePromptMode.Context }) && testTotal == t, "pressed=" + string.Join(",", pressed) + " testHookDelta=" + (testTotal - t));

            // duplicate mouse binding rejected
            pressed.Clear(); res = apply.Invoke(mgr, new object?[] { "Mouse4", "Mouse4" })!;
            reg = (System.Collections.ICollection)res.GetType().GetProperty("Registered")!.GetValue(res)!;
            issues = (System.Collections.ICollection)res.GetType().GetProperty("Issues")!.GetValue(res)!;
            Check("duplicate Mouse4 rejected (1 registered, 1 issue)", reg.Count == 1 && issues.Count == 1, $"registered={reg.Count} issues={issues.Count}");
            if (issues.Count > 0) Sb.AppendLine("  issue=" + issues.Cast<object>().First());

            // 3) dialog recording with mouse hook (bound Mouse4/Mouse5 should be captured, not triggered)
            apply.Invoke(mgr, new object?[] { "Mouse4", "Mouse5" });
            var dlgType = asm.GetType("FushiStudyBridge.App.HotkeyEditorDialog", true)!;
            var ctor = dlgType.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Single(c => c.GetParameters().Length == 3);
            using var dlg = (Form)ctor.Invoke(new object?[] { "Ctrl+Alt+G", "Ctrl+Alt+Shift+G", mgr })!;
            dlg.StartPosition = FormStartPosition.Manual; dlg.Location = new Point(80, 80); dlg.TopMost = true;
            dlg.Show(); Focus(dlg); await Task.Delay(500);
            var begin = dlgType.GetMethod("BeginRecording", BindingFlags.Instance | BindingFlags.NonPublic)!;
            begin.Invoke(dlg, new object[] { 1 }); await Task.Delay(250);
            int before = pressed.Count; XPress(1); await Task.Delay(350);
            var ctxVal = (string)dlgType.GetProperty("ContextHotkeyValue")!.GetValue(dlg)!;
            var status = (Label)dlg.Controls.Find("hotkeyStatusLabel", true)[0];
            Check("recording captures Mouse4 while bound (no action triggered)", ctxVal == "Mouse4" && pressed.Count == before, $"box={ctxVal} pressedDelta={pressed.Count - before} status={status.Text}");

            begin.Invoke(dlg, new object[] { 2 }); await Task.Delay(250);
            Key(VK_CONTROL, true); await Task.Delay(100); XPress(2); await Task.Delay(300); Key(VK_CONTROL, false); await Task.Delay(100);
            var curVal = (string)dlgType.GetProperty("CurrentHotkeyValue")!.GetValue(dlg)!;
            Check("recording captures Ctrl+Mouse5", curVal == "Ctrl+Mouse5", $"box={curVal} status={status.Text}");

            // layout: status does not overlap footer; tips card visible
            var tips = dlg.Controls.Find("hotkeyTipsCard", true)[0]; var footer = dlg.Controls.Find("hotkeyDialogFooter", true)[0];
            int statusBottom = dlg.PointToClient(status.PointToScreen(Point.Empty)).Y + status.Height;
            int footerTop = dlg.PointToClient(footer.PointToScreen(Point.Empty)).Y;
            int tipsBottom = dlg.PointToClient(tips.PointToScreen(Point.Empty)).Y + tips.Height;
            Check("dialog layout fits (status bottom <= footer top)", statusBottom <= footerTop, $"statusBottom={statusBottom} footerTop={footerTop} tipsBottom={tipsBottom} dialog={dlg.Size}");
            try
            {
                using var bmp = new Bitmap(dlg.Width, dlg.Height);
                dlg.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
                bmp.Save(Path.Combine(outDir, "hotkey-dialog-mouse.png"), ImageFormat.Png);
            }
            catch (Exception ex) { Sb.AppendLine("screenshot failed: " + ex.Message); }

            dlg.Close(); await Task.Delay(250);
            Focus(host); await Task.Delay(250);

            // 4) after dialog close, bindings still active; recording ended
            pressed.Clear(); t = testTotal; XPress(1); await Task.Delay(300);
            Check("after dialog close, Mouse4 binding triggers again", pressed.SequenceEqual(new[] { BridgePromptMode.Context }) && testTotal == t, "pressed=" + pressed.Count + " hookDelta=" + (testTotal - t));

            // 5) clear bindings -> pass-through again
            apply.Invoke(mgr, new object?[] { "", "" }); pressed.Clear(); t = testTotal; XPress(2); await Task.Delay(250);
            Check("after clearing hotkeys, side buttons pass through", pressed.Count == 0 && testTotal - t == 2, "testHookDelta=" + (testTotal - t));

            // 6) keyboard + mouse coexist
            res = apply.Invoke(mgr, new object?[] { "Ctrl+Alt+G", "Mouse4" })!;
            reg = (System.Collections.ICollection)res.GetType().GetProperty("Registered")!.GetValue(res)!;
            Check("keyboard + mouse coexist (2 registered)", reg.Count == 2, "registered=" + reg.Count);
            apply.Invoke(mgr, new object?[] { "", "" });
        }
        finally
        {
            ((IDisposable)mgr).Dispose();
        }
    }
}

