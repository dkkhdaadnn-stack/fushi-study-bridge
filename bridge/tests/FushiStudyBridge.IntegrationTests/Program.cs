using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using FushiStudyBridge.Core;
using WinFormsTimer = System.Windows.Forms.Timer;

namespace FushiStudyBridge.IntegrationTests;

/// <summary>
/// 固定集成测试（零第三方依赖）：在真实 WinForms 消息循环与真实发布 exe 上验证
/// 设置保存三轮、分类门控、版本不一致提示、图标导出同源性。运行前需要已 publish：
///   dotnet run --project tests\FushiStudyBridge.IntegrationTests -c Release -- --exe publish\FushiStudyBridge.exe
/// </summary>
internal static class Program
{
    private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags AllStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private const string TestToken = "0123456789abcdef0123456789abcdef";

    private static string _bridgeRoot = string.Empty;

    private static readonly Assembly AppAssembly = Assembly.Load("FushiStudyBridge");
    private static readonly Type ContextType = AppAssembly.GetType("FushiStudyBridge.App.TrayApplicationContext", true)!;
    private static readonly Type IconFactoryType = AppAssembly.GetType("FushiStudyBridge.App.TrayIconFactory", true)!;

    private static string RepoRoot => Path.GetFullPath(Path.Combine(_bridgeRoot, ".."));
    private static string IntegrationRoot => Path.Combine(_bridgeRoot, ".test-tmp", "integration");

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        try
        {
            _bridgeRoot = LocateBridgeRoot();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("FAIL locate bridge root: " + ex.Message);
            return 2;
        }

        var exe = Path.GetFullPath(ArgValue(args, "--exe") ?? Path.Combine(_bridgeRoot, "publish", "FushiStudyBridge.exe"));
        var filter = ArgValue(args, "--filter");

        var tests = new (string Name, Action Run)[]
        {
            ("version-compare", TestVersionCompare),
            ("chrome-border-color", TestChromeBorderColor),
            ("header-edge-pixels", TestHeaderEdgePixels),
            ("mouse-hotkey", TestMouseHotkey),
            ("icon-assets", TestIconAssets),
            ("version-mismatch-ui", TestVersionMismatchUi),
            ("popup-settings-save", TestPopupSettingsSave),
            ("category-gates", () => TestCategoryGates(exe)),
        };

        var passed = 0;
        var failed = 0;
        var sw = Stopwatch.StartNew();
        try
        {
            foreach (var test in tests)
            {
                if (!string.IsNullOrEmpty(filter) && test.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                var started = Stopwatch.StartNew();
                try
                {
                    test.Run();
                    passed++;
                    Console.WriteLine($"PASS  {test.Name} ({started.ElapsedMilliseconds} ms)");
                }
                catch (Exception ex)
                {
                    failed++;
                    Console.WriteLine($"FAIL  {test.Name}: {ex.Message}");
                    if (ex.InnerException != null)
                    {
                        Console.WriteLine("      inner: " + ex.InnerException.Message);
                    }
                }
            }
        }
        finally
        {
            TryDeleteDirectory(IntegrationRoot);
        }

        Console.WriteLine();
        Console.WriteLine($"RESULT: {passed} passed, {failed} failed ({passed + failed} tests, {sw.Elapsed.TotalSeconds:0.0}s)");
        return failed == 0 ? 0 : 1;
    }

    /* ================================================================== */
    /* 1. Core version comparison                                          */
    /* ================================================================== */

    private static void TestVersionCompare()
    {
        Check(BridgeVersion.Compare("0.4.2", "0.4.2") == 0, "equal versions");
        Check(BridgeVersion.Compare("0.4.2", "0.4.3") < 0, "older patch");
        Check(BridgeVersion.Compare("0.4.3", "0.4.2") > 0, "newer patch");
        Check(BridgeVersion.Compare("0.10.0", "0.9.9") > 0, "numeric not lexical minor");
        Check(BridgeVersion.Compare("1.0.0", "0.99.99") > 0, "major wins");
        Check(BridgeVersion.Compare("0.4.3-beta", "0.4.3") == 0, "pre-release suffix compares core");
        Check(BridgeVersion.Compare("0.4.3+build.7", "0.4.3") == 0, "build suffix compares core");
        Check(BridgeVersion.Compare("0.4", "0.4.3") == null, "two-part version is not comparable");
        Check(BridgeVersion.Compare("v0.4.3", "0.4.3") == null, "leading v is not comparable");
        Check(BridgeVersion.Compare("", "0.4.3") == null, "empty side is not comparable");
        Check(BridgeVersion.Compare(null, "0.4.3") == null, "null side is not comparable");
    }

    /* ================================================================== */
    /* 1b. Native frame border color blends with the dialog background     */
    /* ================================================================== */

    private static void TestChromeBorderColor()
    {
        var dialogUi = AppAssembly.GetType("FushiStudyBridge.App.DialogUi", true)!;
        var palette = AppAssembly.GetType("FushiStudyBridge.App.DialogPalette", true)!;
        var background = (Color)palette.GetField("Background", AllStatic)!.GetValue(null)!;
        var toColorRef = dialogUi.GetMethod("ToColorRef", AllStatic)
            ?? throw new Exception("DialogUi.ToColorRef not found");

        var actual = (int)toColorRef.Invoke(null, new object[] { background })!;
        var expected = background.R | (background.G << 8) | (background.B << 16);
        Check(background == Color.FromArgb(245, 246, 250), "DialogPalette.Background changed; update border expectations explicitly");
        Check(actual == expected, $"COLORREF mismatch: 0x{actual:X8}, expected 0x{expected:X8}");
        Check(actual == 0x00FAF6F5, $"expected opaque #F5F6FA COLORREF 0x00FAF6F5, got 0x{actual:X8}");
        Check(actual != unchecked((int)0xFFFFFFFE), "must not use DWMWA_COLOR_NONE: it leaves a transparent 1px gap that shows dark desktop as a black line");
        var transparentFallback = (int)toColorRef.Invoke(null, new object[] { Color.Transparent })!;
        Check(transparentFallback == expected, "transparent color must fall back to DialogPalette.Background");
        Console.WriteLine($"  chrome-border: DialogPalette.Background #{background.R:X2}{background.G:X2}{background.B:X2} -> COLORREF 0x{actual:X8} (opaque, not DWMWA_COLOR_NONE)");
    }

    /* ================================================================== */
    /* 1c. Header gradient must not leave dark 1px top/left seam           */
    /* ================================================================== */

    private static void TestHeaderEdgePixels()
    {
        // 回归：DialogHeaderPanel 用旋转角度的 LinearGradientBrush 在 AntiAlias 下填充时，
        // 首行/首列曾变成半透明抗锯齿边叠在黑色缓冲上（~125,126,134），正是用户看到的
        // 「标题栏下面横线 + 标题区左侧竖线」。渐变填充改为 SmoothingMode.None 后，首行/首列
        // 必须与相邻行/列同色且为浅色。用与真实对话框相同的 DialogHeaderPanel，离屏宿主即可稳定复现。
        var headerType = AppAssembly.GetType("FushiStudyBridge.App.DialogHeaderPanel", true)!;
        using var host = new Form
        {
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-32000, -32000),
            ShowInTaskbar = false,
            FormBorderStyle = FormBorderStyle.None,
            ClientSize = new Size(800, 160),
            BackColor = Color.FromArgb(245, 246, 250),
        };
        var header = (Control)Activator.CreateInstance(headerType, nonPublic: true)!;
        header.Dock = DockStyle.Top;
        host.Controls.Add(header);
        host.Show();
        Application.DoEvents();

        var w = header.Width;
        var h = header.Height;
        Check(w >= 300 && h >= 30, $"unexpected header size {w}x{h}");
        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        header.DrawToBitmap(bmp, new Rectangle(0, 0, w, h));

        static bool IsLight(Color c) => c.R >= 218 && c.G >= 224 && c.B >= 238;
        static bool Near(Color a, Color b) =>
            Math.Abs(a.R - b.R) <= 14 && Math.Abs(a.G - b.G) <= 14 && Math.Abs(a.B - b.B) <= 14;

        foreach (var x in new[] { 8, w / 4, w / 2, 3 * w / 4, w - 12 })
        {
            var top = bmp.GetPixel(x, 0);
            var next = bmp.GetPixel(x, 1);
            Check(IsLight(top), $"dark pixel on header top edge x={x}: {top}");
            Check(Near(top, next), $"header top edge differs from row 1 at x={x}: {top} vs {next}");
        }

        foreach (var y in new[] { 8, h / 4, h / 2, 3 * h / 4, h - 3 })
        {
            var left = bmp.GetPixel(0, y);
            var next = bmp.GetPixel(1, y);
            Check(IsLight(left), $"dark pixel on header left edge y={y}: {left}");
            Check(Near(left, next), $"header left edge differs from column 1 at y={y}: {left} vs {next}");
        }

        var edge = bmp.GetPixel(8, 0);
        var inner = bmp.GetPixel(8, 1);
        Console.WriteLine($"  header-edge: {w}x{h} top-left={bmp.GetPixel(0, 0)} row0@x8={edge} row1@x8={inner} (no dark top/left gradient seam)");
        host.Close();
    }

    /* ================================================================== */
    /* 1d. Mouse side-button hotkeys: hook registration + synthetic XBUTTON */
    /* ================================================================== */

    private static void TestMouseHotkey()
    {
        var managerType = AppAssembly.GetType("FushiStudyBridge.App.HotkeyManager", true)!;
        Directory.CreateDirectory(IntegrationRoot);
        var logger = new BridgeLogger(Path.Combine(IntegrationRoot, "mouse-hotkey.log"));
        var manager = Activator.CreateInstance(
            managerType,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null,
            new object[] { logger },
            null)!;
        try
        {
            var pressed = new List<BridgePromptMode>();
            var pressedEvent = managerType.GetEvent("Pressed", BindingFlags.Instance | BindingFlags.Public)!;
            Action<BridgePromptMode> handler = mode => pressed.Add(mode);
            pressedEvent.AddEventHandler(manager, handler);
            var apply = managerType.GetMethod("Apply", BindingFlags.Instance | BindingFlags.Public)!;

            object Result(params string[] keys)
            {
                var result = apply.Invoke(manager, new object?[] { keys[0], keys[1] })!;
                var registered = (System.Collections.ICollection)result.GetType().GetProperty("Registered")!.GetValue(result)!;
                var issues = (System.Collections.ICollection)result.GetType().GetProperty("Issues")!.GetValue(result)!;
                return (registered, issues);
            }

            var (registered, issues) = ((System.Collections.ICollection, System.Collections.ICollection))Result("Mouse4", "Ctrl+Mouse5");
            Check(registered.Count == 2 && issues.Count == 0, $"Mouse4 + Ctrl+Mouse5 should register 2 with no issues (registered={registered.Count}, issues={issues.Count})");

            // Synthetic WH_MOUSE_LL XBUTTON1 down/up through the real private hook callback (no OS input needed):
            // bare Mouse4 is bound, so both down and up must be swallowed (return 1) and Context must fire.
            var callback = managerType.GetMethod("MouseHookCallback", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var hookStructType = managerType.GetNestedType("MsllHookStruct", BindingFlags.NonPublic)!;
            var ptr = Marshal.AllocHGlobal(Marshal.SizeOf(hookStructType));
            try
            {
                var info = Activator.CreateInstance(hookStructType)!;
                hookStructType.GetField("MouseData", BindingFlags.Instance | BindingFlags.Public)!.SetValue(info, (uint)(1 << 16)); // XBUTTON1
                Marshal.StructureToPtr(info, ptr, false);
                var downResult = (IntPtr)callback.Invoke(manager, new object[] { 0, new IntPtr(0x020B), ptr })!;
                Application.DoEvents();
                var upResult = (IntPtr)callback.Invoke(manager, new object[] { 0, new IntPtr(0x020C), ptr })!;
                Application.DoEvents();
                Check(downResult == new IntPtr(1) && upResult == new IntPtr(1), $"XBUTTON1 down/up should be swallowed (down={downResult}, up={upResult})");
                Check(pressed.SequenceEqual(new[] { BridgePromptMode.Context }), $"Mouse4 should trigger Context once (got: {string.Join(",", pressed)})");
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }

            // A plain Mouse4 press must not match Ctrl+Mouse4; only the exact modifier set matches.
            pressed.Clear();
            (registered, issues) = ((System.Collections.ICollection, System.Collections.ICollection))Result("Ctrl+Mouse4", "Mouse5");
            Check(registered.Count == 2 && issues.Count == 0, $"Ctrl+Mouse4 + Mouse5 should register (registered={registered.Count}, issues={issues.Count})");
            ptr = Marshal.AllocHGlobal(Marshal.SizeOf(hookStructType));
            try
            {
                var info = Activator.CreateInstance(hookStructType)!;
                hookStructType.GetField("MouseData", BindingFlags.Instance | BindingFlags.Public)!.SetValue(info, (uint)(1 << 16));
                Marshal.StructureToPtr(info, ptr, false);
                var resultDown = (IntPtr)callback.Invoke(manager, new object[] { 0, new IntPtr(0x020B), ptr })!;
                Application.DoEvents();
                Check(resultDown == IntPtr.Zero && pressed.Count == 0, "bare Mouse4 must pass through when only Ctrl+Mouse4 is bound");
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }

            // Duplicate mouse side-button binding is rejected (unlike keyboard RegisterHotKey failures, no 1409).
            (registered, issues) = ((System.Collections.ICollection, System.Collections.ICollection))Result("Mouse4", "Mouse4");
            Check(registered.Count == 1 && issues.Count == 1, $"duplicate Mouse4 should register once with one issue (registered={registered.Count}, issues={issues.Count})");

            // Keyboard + mouse hotkeys coexist.
            (registered, issues) = ((System.Collections.ICollection, System.Collections.ICollection))Result("Ctrl+Alt+Shift+F12", "Mouse5");
            Check(registered.Count == 2 && issues.Count == 0, $"keyboard + mouse should coexist (registered={registered.Count}, issues={issues.Count})");

            // Recording capture hook can be started/stopped (used by HotkeyEditorDialog).
            var beginCapture = managerType.GetMethod("TryBeginMouseCapture", BindingFlags.Instance | BindingFlags.Public)!;
            var endCapture = managerType.GetMethod("EndMouseCapture", BindingFlags.Instance | BindingFlags.Public)!;
            var captureArgs = new object?[] { (Action<int, HotkeyModifiers>)((_, _) => { }), "" };
            var captureOk = (bool)beginCapture.Invoke(manager, captureArgs)!;
            Check(captureOk, "TryBeginMouseCapture should install/use the mouse hook (" + captureArgs[1] + ")");
            endCapture.Invoke(manager, null);

            Result("", "");
            pressed.Clear();
            pressedEvent.RemoveEventHandler(manager, handler);
            Console.WriteLine("  mouse-hotkey: Mouse4/Ctrl+Mouse5 registered; synthetic XBUTTON1 swallowed + Context fired; Ctrl+Mouse4 left bare Mouse4 passthrough; duplicate rejected; capture hook available");
        }
        finally
        {
            ((IDisposable)manager).Dispose();
        }
    }

    /* ================================================================== */
    /* 2. Extension icons are pixel-identical to TrayIconFactory output    */
    /* ================================================================== */

    private static void TestIconAssets()
    {
        var render = IconFactoryType.GetMethod("RenderBitmap", AllStatic)
            ?? throw new Exception("TrayIconFactory.RenderBitmap not found");
        var iconDir = Path.Combine(RepoRoot, "extension", "assets", "icons");
        var expected = new (int Size, string File)[]
        {
            (16, "icon16.png"),
            (32, "icon32.png"),
            (48, "icon48.png"),
            (128, "icon128.png"),
            (1024, "icon-1024.png"),
        };

        foreach (var (size, file) in expected)
        {
            var path = Path.Combine(iconDir, file);
            Check(File.Exists(path), "missing icon file: " + file);
            using var drawn = (Bitmap)render.Invoke(null, new object[] { size })!
                ?? throw new Exception("RenderBitmap returned null for " + size);
            using var committed = new Bitmap(path);
            Check(committed.Width == size && committed.Height == size, $"{file} dimensions {committed.Width}x{committed.Height} != {size}");
            Check(committed.GetPixel(0, 0).A == 0 && committed.GetPixel(size - 1, size - 1).A == 0, file + " corner alpha must be transparent");
            Check(BitmapsEqual(drawn, committed), file + " is stale: pixels differ from TrayIconFactory.RenderBitmap (re-run TrayIconExportProbe)");
        }

        Console.WriteLine("  icon-export: 16/32/48/128/1024 PNG pixel-match TrayIconFactory.RenderBitmap");
    }

    private static bool BitmapsEqual(Bitmap a, Bitmap b)
    {
        if (a.Width != b.Width || a.Height != b.Height) return false;
        var rect = new Rectangle(0, 0, a.Width, a.Height);
        var da = a.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var db = b.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var rowA = new byte[a.Width * 4];
            var rowB = new byte[b.Width * 4];
            for (var y = 0; y < a.Height; y++)
            {
                Marshal.Copy(da.Scan0 + y * da.Stride, rowA, 0, rowA.Length);
                Marshal.Copy(db.Scan0 + y * db.Stride, rowB, 0, rowB.Length);
                if (!rowA.AsSpan().SequenceEqual(rowB)) return false;
            }
            return true;
        }
        finally
        {
            a.UnlockBits(da);
            b.UnlockBits(db);
        }
    }

    /* ================================================================== */
    /* 3. Version mismatch: real app + real WebSocket server + test client */
    /* ================================================================== */

    private static void TestVersionMismatchUi()
    {
        var oldVersion = OlderVersion(BridgeInfo.Version);
        const string newVersion = "99.0.0";
        var expectedHeaderOld = $"状态：已连接扩展 {oldVersion} · 请重新加载扩展";
        var expectedHeaderNormal = "状态：已连接扩展";
        var expectedHeaderNew = $"状态：已连接扩展 {newVersion} · 请升级托盘助手";
        var expectedTooltipOld = $"Fushi Study Bridge · 扩展 {oldVersion} 较旧，请重新加载扩展";
        var expectedTooltipNew = $"Fushi Study Bridge · 扩展 {newVersion} 较新，请升级助手";

        RunOnSta(() =>
        {
            var temp = Path.Combine(IntegrationRoot, "version-mismatch-" + Guid.NewGuid().ToString("N"));
            var dataDir = Path.Combine(temp, "data");
            Directory.CreateDirectory(dataDir);
            try
            {
                var port = GetFreePort();
                var settings = new BridgeSettings
                {
                    Port = port,
                    Token = TestToken,
                    Hotkey = "Ctrl+Alt+Shift+F6",
                    HotkeyCurrent = "Ctrl+Alt+Shift+F7",
                    IncludeContext = true,
                    ContextBefore = 1,
                    ContextAfter = 1,
                    ShowBalloonNotifications = true,
                    ShowBalloonWarnings = false, // keep the test quiet; WARN log + tray hints still apply
                };
                var store = new SettingsStore(dataDir, new BridgeLogger(Path.Combine(temp, "setup.log")));
                Check(store.Save(settings, out var saveError), "save settings fixture: " + saveError);

                var logPath = Path.Combine(dataDir, "logs", "bridge.log");
                var logger = new BridgeLogger(logPath);
                var ctx = CreateContext(dataDir, logger);
                var menuField = ContextType.GetField("_menu", AllInstance) ?? throw new Exception("TrayApplicationContext._menu not found");
                var notifyField = ContextType.GetField("_notifyIcon", AllInstance) ?? throw new Exception("TrayApplicationContext._notifyIcon not found");
                var menu = (Control)menuField.GetValue(ctx)!;
                var notify = (NotifyIcon)notifyField.GetValue(ctx)!;
                string Header() => menu.AccessibleDescription ?? string.Empty;
                string Tooltip() => notify.Text ?? string.Empty;

                var headerOld = string.Empty;
                var tooltipOld = string.Empty;
                var headerNormal = string.Empty;
                var headerNew = string.Empty;
                var tooltipNew = string.Empty;
                var warningsAfterOld = 0;
                var warningsAfterOldReconnect = 0;
                var warningsAfterNormal = 0;
                var warningsAfterNew = 0;
                Exception? scenarioError = null;

                var scenario = Task.Run(async () =>
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(35));
                    var ct = cts.Token;
                    try
                    {
                        await WaitFileContainsAsync(logPath, "WebSocket 服务已监听", 15000, ct);
                        await Task.Delay(900, ct); // let the 700 ms startup timer finish

                        // 1) old extension: header / tooltip / one WARN
                        using (var ws = await ConnectExtensionAsync(port, oldVersion, ct))
                        {
                            headerOld = await WaitUntilAsync(Header, h => h == expectedHeaderOld, "older-extension header", ct);
                            tooltipOld = Tooltip();
                            Check(tooltipOld == expectedTooltipOld, $"older-extension tooltip: {tooltipOld}");
                            warningsAfterOld = await WaitWarningCountAsync(logPath, 1, ct);
                        }
                        await WaitUntilAsync(Header, h => h == "状态：等待扩展连接", "waiting after first close", ct);

                        // 2) same old extension reconnects: header returns, WARN must not repeat
                        using (var ws = await ConnectExtensionAsync(port, oldVersion, ct))
                        {
                            await WaitUntilAsync(Header, h => h == expectedHeaderOld, "older-extension header after reconnect", ct);
                            await Task.Delay(450, ct);
                            warningsAfterOldReconnect = CountOccurrences(ReadTextShared(logPath), "扩展版本不一致：");
                            Check(warningsAfterOldReconnect == 1, $"mismatch WARN repeated on reconnect (count={warningsAfterOldReconnect})");
                        }
                        await WaitUntilAsync(Header, h => h == "状态：等待扩展连接", "waiting after old reconnect close", ct);

                        // 3) matching extension: hints clear, no new WARN
                        using (var ws = await ConnectExtensionAsync(port, BridgeInfo.Version, ct))
                        {
                            headerNormal = await WaitUntilAsync(Header, h => h == expectedHeaderNormal, "matching-version header", ct);
                            Check(Tooltip() == "Fushi Study Bridge · 已连接扩展", "matching-version tooltip: " + Tooltip());
                            await Task.Delay(350, ct);
                            warningsAfterNormal = CountOccurrences(ReadTextShared(logPath), "扩展版本不一致：");
                            Check(warningsAfterNormal == 1, $"WARN changed for matching version (count={warningsAfterNormal})");
                        }
                        await WaitUntilAsync(Header, h => h == "状态：等待扩展连接", "waiting after matching close", ct);

                        // 4) newer extension: tell user to upgrade helper; this distinct version warns once
                        using (var ws = await ConnectExtensionAsync(port, newVersion, ct))
                        {
                            headerNew = await WaitUntilAsync(Header, h => h == expectedHeaderNew, "newer-extension header", ct);
                            tooltipNew = Tooltip();
                            Check(tooltipNew == expectedTooltipNew, $"newer-extension tooltip: {tooltipNew}");
                            warningsAfterNew = await WaitWarningCountAsync(logPath, 2, ct);
                        }
                        await WaitUntilAsync(Header, h => h == "状态：等待扩展连接", "waiting after newer close", ct);
                    }
                    catch (Exception ex)
                    {
                        scenarioError = ex;
                    }
                });

                var finished = false;
                var watchdog = new WinFormsTimer { Interval = 150 };
                watchdog.Tick += (_, _) =>
                {
                    if (finished || !scenario.IsCompleted) return;
                    finished = true;
                    watchdog.Stop();
                    try
                    {
                        scenario.GetAwaiter().GetResult();
                    }
                    catch (Exception ex)
                    {
                        scenarioError ??= ex;
                    }
                    FinishContext(ctx);
                };
                watchdog.Start();
                Application.Run((ApplicationContext)ctx);
                watchdog.Stop();

                if (scenarioError != null)
                {
                    throw new Exception(scenarioError.Message, scenarioError);
                }

                Check(headerOld == expectedHeaderOld, $"older header: {headerOld}");
                Check(headerNormal == expectedHeaderNormal, $"normal header: {headerNormal}");
                Check(headerNew == expectedHeaderNew, $"newer header: {headerNew}");
                Check(warningsAfterOld == 1, $"expected 1 WARN after old connect, got {warningsAfterOld}");
                Check(warningsAfterOldReconnect == 1, $"expected 1 WARN after old reconnect, got {warningsAfterOldReconnect}");
                Check(warningsAfterNormal == 1, $"expected 1 WARN after matching connect, got {warningsAfterNormal}");
                Check(warningsAfterNew == 2, $"expected 2 WARNs after newer connect, got {warningsAfterNew}");
                Check(ReadTextShared(logPath).Contains($"扩展版本不一致：扩展 {oldVersion} 较旧，助手 {BridgeInfo.Version}"), "older-extension WARN line");
                Check(ReadTextShared(logPath).Contains($"扩展版本不一致：扩展 {newVersion} 较新，助手 {BridgeInfo.Version}"), "newer-extension WARN line");
                Console.WriteLine($"  older extension {oldVersion} → \"{headerOld}\" / tooltip \"{tooltipOld}\"");
                Console.WriteLine($"  matching extension {BridgeInfo.Version} → \"{headerNormal}\"");
                Console.WriteLine($"  newer extension {newVersion} → \"{headerNew}\" / tooltip \"{tooltipNew}\"");
                Console.WriteLine("  WARN counts: old=1, old-reconnect=1, matching=1, newer=2 (once per mismatched version per session)");
            }
            finally
            {
                TryDeleteDirectory(temp);
            }
        });
    }

    private static async Task<ClientWebSocket> ConnectExtensionAsync(int port, string version, CancellationToken ct)
    {
        var ws = new ClientWebSocket();
        try
        {
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            connectCts.CancelAfter(8000);
            await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/ws?token={TestToken}"), connectCts.Token);
            var hello = Encoding.UTF8.GetBytes("{\"type\":\"hello\",\"version\":\"" + version + "\"}");
            await ws.SendAsync(hello, WebSocketMessageType.Text, true, connectCts.Token);
            var buffer = new byte[4096];
            using var readyCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            readyCts.CancelAfter(5000);
            await ws.ReceiveAsync(buffer, readyCts.Token); // ready
            return ws;
        }
        catch
        {
            ws.Dispose();
            throw;
        }
    }

    private static async Task<int> WaitWarningCountAsync(string logPath, int expected, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var last = -1;
        while (sw.ElapsedMilliseconds < 8000)
        {
            last = CountOccurrences(ReadTextShared(logPath), "扩展版本不一致：");
            if (last == expected)
            {
                await Task.Delay(300, ct);
                var settled = CountOccurrences(ReadTextShared(logPath), "扩展版本不一致：");
                if (settled == expected) return settled;
                last = settled;
            }
            await Task.Delay(80, ct);
        }
        throw new TimeoutException($"expected {expected} mismatch WARN(s), last={last}");
    }

    private static async Task<string> WaitUntilAsync(Func<string> read, Func<string, bool> ok, string label, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var last = string.Empty;
        while (sw.ElapsedMilliseconds < 9000)
        {
            last = read();
            if (ok(last)) return last;
            await Task.Delay(90, ct);
        }
        throw new TimeoutException($"waiting for {label}; last=\"{last}\"");
    }

    /* ================================================================== */
    /* 4. Popup settings dialog: three real ShowTraySettings save rounds   */
    /* ================================================================== */

    private static void TestPopupSettingsSave()
    {
        var temp = Path.Combine(IntegrationRoot, "popup-settings-" + Guid.NewGuid().ToString("N"));
        var dataDir = Path.Combine(temp, "data");
        Directory.CreateDirectory(dataDir);
        var settingsPath = Path.Combine(dataDir, "settings.json");
        var logPath = Path.Combine(dataDir, "logs", "harness.log");
        try
        {
            var port = GetFreePort();
            var settings = new BridgeSettings
            {
                Port = port,
                Token = TestToken,
                Hotkey = "Ctrl+Alt+Shift+F6",
                HotkeyCurrent = "Ctrl+Alt+Shift+F7",
                IncludeContext = true,
                ContextBefore = 1,
                ContextAfter = 1,
            };
            var store = new SettingsStore(dataDir, new BridgeLogger(Path.Combine(temp, "setup.log")));
            Check(store.Save(settings, out var saveError), "save settings fixture: " + saveError);

            RunOnSta(() =>
            {
                var logger = new BridgeLogger(logPath);
                var ctx = CreateContext(dataDir, logger);
                var showMethod = ContextType.GetMethod("ShowTraySettings", AllInstance)
                    ?? throw new Exception("ShowTraySettings not found");
                var step = 0;
                Exception? error = null;
                var finished = false;
                WinFormsTimer? openTimer = null;
                WinFormsTimer? interactTimer = null;
                WinFormsTimer? watchdog = null;

                void Fail(string message)
                {
                    if (error == null) error = new Exception(message);
                    Finish();
                }

                void Safe(Action action)
                {
                    try
                    {
                        action();
                    }
                    catch (Exception ex)
                    {
                        Fail(ex.Message);
                    }
                }

                void Finish()
                {
                    if (finished) return;
                    finished = true;
                    try { openTimer?.Stop(); } catch { }
                    try { interactTimer?.Stop(); } catch { }
                    try { watchdog?.Stop(); } catch { }
                    FinishContext(ctx);
                }

                T Find<T>(Control root, string name) where T : Control
                {
                    return root.Controls.Find(name, true).OfType<T>().FirstOrDefault()
                        ?? throw new Exception("dialog control not found: " + name);
                }

                void ExpectDialogState(string label, bool master, bool warnings, bool startup, bool categoriesEnabled)
                {
                    var dialog = Application.OpenForms.Cast<Form>().First(f => f.GetType().Name == "TraySettingsDialog");
                    var masterBox = Find<CheckBox>(dialog, "showBalloonNotificationsCheck");
                    var warningsBox = Find<CheckBox>(dialog, "showBalloonWarningsCheck");
                    var startupBox = Find<CheckBox>(dialog, "showBalloonStartupCheck");
                    Check(masterBox.Checked == master, $"{label}: master initial={masterBox.Checked}, expected {master}");
                    Check(warningsBox.Checked == warnings, $"{label}: warnings initial={warningsBox.Checked}, expected {warnings}");
                    Check(startupBox.Checked == startup, $"{label}: startup initial={startupBox.Checked}, expected {startup}");
                    Check(warningsBox.Enabled == categoriesEnabled && startupBox.Enabled == categoriesEnabled,
                        $"{label}: category Enabled={warningsBox.Enabled}/{startupBox.Enabled}, expected {categoriesEnabled}");
                    Console.WriteLine($"{label} initial master,warnings,startup={masterBox.Checked},{warningsBox.Checked},{startupBox.Checked} categoriesEnabled={warningsBox.Enabled}");
                }

                void OnOpenTick()
                {
                    openTimer!.Stop();
                    if (finished || step is not (0 or 1 or 2)) return;
                    step++;
                    interactTimer!.Start();
                    try
                    {
                        showMethod.Invoke(ctx, null);
                    }
                    catch (Exception ex)
                    {
                        Fail("ShowTraySettings threw: " + (ex.InnerException ?? ex).Message);
                        return;
                    }
                    if (error != null) return;

                    try
                    {
                        if (step == 1)
                        {
                            Console.WriteLine("after-dialog-1");
                            CheckSettings("dialog-1", settingsPath, master: true, send: true, actions: true, warnings: false, errors: true, startup: false);
                            CheckLog(logPath, "dialog-1", "弹窗设置已保存：总开关=开启，发送结果=开，操作成功提示=开，提醒与警告=关，失败与错误=开，启动提示=关（changed=True）");
                            openTimer.Interval = 450;
                            openTimer.Start();
                        }
                        else if (step == 2)
                        {
                            Console.WriteLine("after-dialog-2");
                            CheckSettings("dialog-2", settingsPath, master: false, send: true, actions: true, warnings: false, errors: true, startup: false);
                            CheckLog(logPath, "dialog-2", "弹窗设置已保存：总开关=关闭，发送结果=开，操作成功提示=开，提醒与警告=关，失败与错误=开，启动提示=关（changed=True）");
                            openTimer.Interval = 450;
                            openTimer.Start();
                        }
                        else
                        {
                            Console.WriteLine("after-dialog-3");
                            CheckSettings("dialog-3", settingsPath, master: true, send: true, actions: true, warnings: true, errors: true, startup: false);
                            CheckLog(logPath, "dialog-3", "弹窗设置已保存：总开关=开启，发送结果=开，操作成功提示=开，提醒与警告=开，失败与错误=开，启动提示=关（changed=True）");
                            Finish();
                        }
                    }
                    catch (Exception ex)
                    {
                        Fail(ex.Message);
                    }
                }

                void OnInteractTick()
                {
                    interactTimer!.Stop();
                    if (finished) return;
                    var dialog = Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.GetType().Name == "TraySettingsDialog");
                    if (dialog == null) return;
                    try
                    {
                        var master = Find<CheckBox>(dialog, "showBalloonNotificationsCheck");
                        var warnings = Find<CheckBox>(dialog, "showBalloonWarningsCheck");
                        var startup = Find<CheckBox>(dialog, "showBalloonStartupCheck");
                        var save = Find<Button>(dialog, "saveTraySettingsButton");
                        if (step == 1)
                        {
                            ExpectDialogState("dialog-1", master: true, warnings: true, startup: true, categoriesEnabled: true);
                            warnings.Checked = false;
                            startup.Checked = false;
                            save.PerformClick();
                        }
                        else if (step == 2)
                        {
                            ExpectDialogState("dialog-2", master: true, warnings: false, startup: false, categoriesEnabled: true);
                            master.Checked = false;
                            Check(!warnings.Enabled && !startup.Enabled, "dialog-2: category controls should disable while master off");
                            Check(!warnings.Checked && !startup.Checked, "dialog-2: disabled category controls must keep their values");
                            Console.WriteLine($"dialog-2 after master off categoriesEnabled={warnings.Enabled},{startup.Enabled} values={warnings.Checked},{startup.Checked}");
                            save.PerformClick();
                        }
                        else if (step == 3)
                        {
                            ExpectDialogState("dialog-3", master: false, warnings: false, startup: false, categoriesEnabled: false);
                            master.Checked = true;
                            Check(warnings.Enabled && startup.Enabled, "dialog-3: category controls should re-enable when master on");
                            warnings.Checked = true;
                            save.PerformClick();
                        }
                    }
                    catch (Exception ex)
                    {
                        Fail(ex.Message);
                    }
                }

                openTimer = new WinFormsTimer { Interval = 900 };
                openTimer.Tick += (_, _) => Safe(OnOpenTick);
                interactTimer = new WinFormsTimer { Interval = 220 };
                interactTimer.Tick += (_, _) => Safe(OnInteractTick);
                watchdog = new WinFormsTimer { Interval = 30000 };
                watchdog.Tick += (_, _) => Fail("popup settings save scenario timed out");
                openTimer.Start();
                watchdog.Start();
                Application.Run((ApplicationContext)ctx);
                openTimer.Stop();
                interactTimer.Stop();
                watchdog.Stop();

                if (error != null) throw new Exception(error.Message, error);
            });
        }
        finally
        {
            TryDeleteDirectory(temp);
        }
    }

    private static void CheckSettings(string label, string settingsPath, bool master, bool send, bool actions, bool warnings, bool errors, bool startup)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(settingsPath));
        var root = doc.RootElement;
        var actual = (
            master: root.GetProperty("showBalloonNotifications").GetBoolean(),
            send: root.GetProperty("showBalloonSendStatus").GetBoolean(),
            actions: root.GetProperty("showBalloonActions").GetBoolean(),
            warnings: root.GetProperty("showBalloonWarnings").GetBoolean(),
            errors: root.GetProperty("showBalloonErrors").GetBoolean(),
            startup: root.GetProperty("showBalloonStartup").GetBoolean());
        Console.WriteLine($"{label} saved: master={actual.master},send={actual.send},actions={actual.actions},warnings={actual.warnings},errors={actual.errors},startup={actual.startup}");
        Check(actual == (master, send, actions, warnings, errors, startup), $"{label}: persisted settings mismatch");
    }

    private static void CheckLog(string logPath, string label, string needle)
    {
        var text = ReadTextShared(logPath);
        Check(text.Contains(needle), $"{label}: missing log line: {needle}");
        Console.WriteLine($"{label} logHasSaveLine=True");
    }

    /* ================================================================== */
    /* 5. Published exe category gates with FakeFushiCli + WM_HOTKEY       */
    /* ================================================================== */

    private static void TestCategoryGates(string exe)
    {
        Check(File.Exists(exe), "published exe not found: " + exe + " (run dotnet publish first or pass --exe)");
        var fakeCli = Path.Combine(_bridgeRoot, "tests", "FakeFushiCli", "bin", "Release", "net6.0", "FakeFushiCli.exe");
        Check(File.Exists(fakeCli), "FakeFushiCli.exe not found: " + fakeCli);

        var temp = Path.Combine(IntegrationRoot, "category-gates-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var fixture = Path.Combine(temp, "fixture.srt");
            File.WriteAllLines(fixture, new[]
            {
                "1", "00:00:39,000 --> 00:00:41,000", "前の文です。", "",
                "2", "00:00:41,000 --> 00:00:43,000", "これは テストの字幕です", "",
                "3", "00:00:43,000 --> 00:00:45,000", "次の文です。", "",
            }, new UTF8Encoding(false));

            var cases = new (string Name, string Scenario, Action<BridgeSettings> Configure, string ExpectedSkip, string ExpectedExtra)[]
            {
                ("send-off", "success", s => s.ShowBalloonSendStatus = false,
                    "弹窗设置中「发送结果」已关闭，跳过气泡通知。", "未连接扩展，prompt 已复制到剪贴板"),
                ("warning-off", "notActive", s => s.ShowBalloonWarnings = false,
                    "弹窗设置中「提醒与警告」已关闭，跳过气泡通知。", "本次触发未生成提示词：error=NotActive"),
                ("error-off", "invalidJson", s => s.ShowBalloonErrors = false,
                    "弹窗设置中「失败与错误」已关闭，跳过气泡通知。", "本次触发未生成提示词：error=InvalidOutput"),
                ("master-off", "success", s => s.ShowBalloonNotifications = false,
                    "右下角弹窗通知已关闭，跳过气泡通知。", "未连接扩展，prompt 已复制到剪贴板"),
            };

            foreach (var c in cases)
            {
                var dataDir = Path.Combine(temp, c.Name);
                Directory.CreateDirectory(dataDir);
                var port = GetFreePort();
                var settings = new BridgeSettings
                {
                    Port = port,
                    Token = TestToken,
                    FushiCliPath = fakeCli,
                    Hotkey = "Ctrl+Alt+Shift+F9",
                    HotkeyCurrent = "Ctrl+Alt+Shift+F8",
                    IncludeContext = true,
                    ContextBefore = 1,
                    ContextAfter = 1,
                    ShowBalloonNotifications = true,
                    ShowBalloonSendStatus = true,
                    ShowBalloonActions = true,
                    ShowBalloonWarnings = true,
                    ShowBalloonErrors = true,
                    ShowBalloonStartup = true,
                };
                c.Configure(settings);
                var store = new SettingsStore(dataDir, new BridgeLogger(Path.Combine(dataDir, "setup.log")));
                Check(store.Save(settings, out var saveError), c.Name + " save settings: " + saveError);

                Process? proc = null;
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = exe,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                        WorkingDirectory = dataDir,
                    };
                    psi.ArgumentList.Add("--data-dir");
                    psi.ArgumentList.Add(dataDir);
                    psi.Environment["FAKE_FUSHI_SCENARIO"] = c.Scenario;
                    psi.Environment["FAKE_FUSHI_SUBTITLE"] = fixture;
                    psi.Environment["DOTNET_BUNDLE_EXTRACT_BASE_DIR"] = Path.Combine(temp, "bundle");

                    proc = Process.Start(psi) ?? throw new Exception("failed to start published exe");
                    var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                    var stderrTask = proc.StandardError.ReadToEndAsync();
                    var logPath = Path.Combine(dataDir, "logs", "bridge.log");
                    WaitFileContains(logPath, "WebSocket 服务已监听", 20000);
                    Thread.Sleep(850); // startup timer / hotkey window ready

                    var hwnd = FindHotkeyWindow(proc.Id);
                    Check(hwnd != IntPtr.Zero, $"{c.Name}: FushiStudyBridge.HotkeyWindow not found (pid={proc.Id})");
                    Check(PostMessageW(hwnd, 0x0312, new IntPtr(1), IntPtr.Zero), $"{c.Name}: PostMessageW(WM_HOTKEY) failed");

                    var skipLine = "跳过气泡通知。";
                    WaitFileContains(logPath, skipLine, 15000);
                    var text = ReadTextShared(logPath);
                    Check(text.Contains(c.ExpectedSkip), $"{c.Name}: missing skip log: {c.ExpectedSkip}");
                    Check(text.Contains(c.ExpectedExtra), $"{c.Name}: missing behavior log: {c.ExpectedExtra}");
                    Check(text.Contains("收到触发：mode=context"), $"{c.Name}: trigger log missing");
                    Check(!text.Contains("未处理异常") && !text.Contains("Unhandled exception"), $"{c.Name}: unexpected exception in log");
                    Console.WriteLine($"  gate {c.Name}: {c.ExpectedSkip}");
                }
                finally
                {
                    if (proc != null)
                    {
                        try
                        {
                            if (!proc.HasExited)
                            {
                                proc.Kill(entireProcessTree: true);
                                proc.WaitForExit(5000);
                            }
                        }
                        catch
                        {
                            // best-effort cleanup; test failure is reported above
                        }
                        proc.Dispose();
                    }
                }
            }
        }
        finally
        {
            TryDeleteDirectory(temp);
        }
    }

    private static IntPtr FindHotkeyWindow(int pid)
    {
        var found = IntPtr.Zero;
        EnumWindows((hWnd, _) =>
        {
            GetWindowThreadProcessId(hWnd, out var ownerPid);
            if (ownerPid != (uint)pid) return true;
            var text = new StringBuilder(256);
            GetWindowTextW(hWnd, text, text.Capacity);
            if (text.ToString() != "FushiStudyBridge.HotkeyWindow") return true;
            found = hWnd;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder text, int maxCount);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private static void WaitFileContains(string path, string needle, int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (ReadTextShared(path).Contains(needle)) return;
            Thread.Sleep(100);
        }
        throw new TimeoutException($"timed out waiting for log text in {Path.GetFileName(path)}: {needle}");
    }

    private static async Task WaitFileContainsAsync(string path, string needle, int timeoutMs, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (ReadTextShared(path).Contains(needle)) return;
            await Task.Delay(90, ct);
        }
        throw new TimeoutException($"timed out waiting for log text: {needle}");
    }

    /* ================================================================== */
    /* Shared helpers                                                      */
    /* ================================================================== */

    private static object CreateContext(string dataDir, BridgeLogger logger)
    {
        var ctor = ContextType.GetConstructors(AllInstance).Single(c => c.GetParameters().Length == 3);
        return ctor.Invoke(new object?[] { dataDir, logger, null });
    }

    private static void FinishContext(object ctx)
    {
        try
        {
            ContextType.GetMethod("ShutdownCore", AllInstance)?.Invoke(ctx, null);
        }
        catch
        {
            // best-effort shutdown
        }
        try
        {
            Application.ExitThread();
        }
        catch
        {
            // best-effort message loop exit
        }
    }

    private static void RunOnSta(Action action, int timeoutMs = 55000)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        if (!thread.Join(timeoutMs))
        {
            throw new TimeoutException("STA integration scenario timed out");
        }
        if (error != null)
        {
            throw new Exception(error.Message, error);
        }
    }

    private static string OlderVersion(string version)
    {
        var core = version.Split('-', '+')[0].Split('.');
        var major = core.Length > 0 && int.TryParse(core[0], out var ma) ? ma : 0;
        var minor = core.Length > 1 && int.TryParse(core[1], out var mi) ? mi : 0;
        var patch = core.Length > 2 && int.TryParse(core[2], out var pa) ? pa : 0;
        if (patch > 0) patch--;
        else if (minor > 0) { minor--; patch = 99; }
        else if (major > 0) { major--; minor = 99; patch = 99; }
        return $"{major}.{minor}.{patch}";
    }

    private static int GetFreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static string ReadTextShared(string path)
    {
        try
        {
            if (!File.Exists(path)) return string.Empty;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return sr.ReadToEnd();
        }
        catch (IOException)
        {
            return string.Empty;
        }
    }

    private static int CountOccurrences(string text, string needle)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }
        return count;
    }

    private static string LocateBridgeRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "FushiStudyBridge.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "tests", "FakeFushiCli")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new InvalidOperationException("bridge root (FushiStudyBridge.sln) not found from " + AppContext.BaseDirectory);
    }

    private static string? ArgValue(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == name) return args[i + 1];
        }
        return null;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch
        {
            // temp cleanup failure never changes test results
        }
    }
}
