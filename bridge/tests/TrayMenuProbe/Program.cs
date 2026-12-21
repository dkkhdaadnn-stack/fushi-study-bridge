using System.Drawing.Imaging;
using System.Reflection;
using System.Windows.Forms;

namespace TrayMenuProbe;

/// <summary>开发期探针：用反射创建真实的 TrayMenu 并离屏渲染成图片，便于检查菜单视觉。</summary>
internal static class Program
{
    [STAThread]
    private static void Main()
    {
        try
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        }
        catch
        {
            // 与主程序一致：旧系统忽略。
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var assembly = Assembly.Load("FushiStudyBridge");
        var menuType = assembly.GetType("FushiStudyBridge.App.TrayMenu", throwOnError: true)!;
        var stateType = assembly.GetType("FushiStudyBridge.App.TrayConnectionState", throwOnError: true)!;
        var constructor = menuType.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Single(candidate => candidate.GetParameters().Length == 8);
        Action noop = () => { };

        using var menu = (Form)constructor.Invoke(new object[] { noop, noop, noop, noop, noop, noop, noop, noop });
        var setHotkeys = menuType.GetMethod("SetHotkeys", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
        var setConnectionState = menuType.GetMethod("SetConnectionState", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
        var previewHover = menuType.GetMethod("PreviewHover", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
        setHotkeys.Invoke(menu, new object?[] { "Ctrl+Z", "Ctrl+Alt+Shift+G" });

        _ = menu.Handle;
        menu.PerformLayout();
        Console.WriteLine($"size={menu.Width}x{menu.Height} scale={menuType.GetField("_scale", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(menu)}");

        var connected = Enum.Parse(stateType, "Connected");
        setConnectionState.Invoke(menu, new object?[] { connected, 1, null });
        Render(menu, Path.Combine(AppContext.BaseDirectory, "tray-menu-preview.png"));

        previewHover.Invoke(menu, new object[] { 0 });
        Render(menu, Path.Combine(AppContext.BaseDirectory, "tray-menu-preview-hover.png"));

        previewHover.Invoke(menu, new object[] { -1 });
        var bridgeInfoType = Assembly.Load("FushiStudyBridge.Core").GetType("FushiStudyBridge.Core.BridgeInfo", throwOnError: true)!;
        var currentVersion = (string)bridgeInfoType.GetField("Version")!.GetValue(null)!;
        var parts = currentVersion.Split('.').Select(int.Parse).ToArray();
        parts[2] = Math.Max(0, parts[2] - 1);
        var olderVersion = string.Join(".", parts);
        setConnectionState.Invoke(menu, new object?[] { connected, 1, $"已连接扩展 {olderVersion} · 请重新加载扩展" });
        Render(menu, Path.Combine(AppContext.BaseDirectory, "tray-menu-preview-version-mismatch.png"));

        var waiting = Enum.Parse(stateType, "Waiting");
        setConnectionState.Invoke(menu, new object?[] { waiting, 0, null });
        Render(menu, Path.Combine(AppContext.BaseDirectory, "tray-menu-preview-waiting.png"));
        Console.WriteLine("done");
    }

    private static void Render(Form menu, string path)
    {
        Console.WriteLine($"{Path.GetFileName(path)} size={menu.Width}x{menu.Height}");
        using var bitmap = new Bitmap(menu.Width, menu.Height);
        menu.DrawToBitmap(bitmap, new Rectangle(0, 0, bitmap.Width, bitmap.Height));
        bitmap.Save(path, ImageFormat.Png);
        Console.WriteLine("saved " + path);
    }
}
