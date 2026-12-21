using System.Drawing.Imaging;
using System.Reflection;

namespace TrayIconExportProbe;

/// <summary>
/// 开发期探针：用托盘助手的 TrayIconFactory.RenderBitmap 导出同一套 F 徽标，
/// 生成浏览器扩展 assets/icons 下的 icon16/32/48/128.png 与 icon-1024.png，保证扩展与托盘图标统一。
/// 用法（在 bridge 目录）：dotnet run --project tests\TrayIconExportProbe -c Release -- ..\extension\assets\icons
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length < 1)
        {
            Console.Error.WriteLine("usage: TrayIconExportProbe <output-directory>");
            return 2;
        }

        var outDir = Path.GetFullPath(args[0]);
        Directory.CreateDirectory(outDir);
        var assembly = Assembly.Load("FushiStudyBridge");
        var type = assembly.GetType("FushiStudyBridge.App.TrayIconFactory", throwOnError: true)!;
        var render = type.GetMethod("RenderBitmap", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;

        foreach (var size in new[] { 16, 32, 48, 128, 1024 })
        {
            using var bitmap = (Bitmap)render.Invoke(null, new object[] { size })!;
            var fileName = size == 1024 ? "icon-1024.png" : $"icon{size}.png";
            var path = Path.Combine(outDir, fileName);
            bitmap.Save(path, ImageFormat.Png);
            Console.WriteLine($"{fileName} {bitmap.Width}x{bitmap.Height} {new FileInfo(path).Length} bytes");
        }

        return 0;
    }
}
