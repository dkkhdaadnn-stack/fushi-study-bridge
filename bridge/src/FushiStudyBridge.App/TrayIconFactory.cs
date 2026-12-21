using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace FushiStudyBridge.App;

/// <summary>运行时绘制托盘图标（不依赖外部 .ico 资源）；失败时回退 SystemIcons.Application。</summary>
internal static class TrayIconFactory
{
    public static Icon Create(int size = 32)
    {
        try
        {
            size = Math.Clamp(size, 16, 256);
            using var bitmap = RenderBitmap(size);

            var hIcon = bitmap.GetHicon();
            try
            {
                using var temporary = Icon.FromHandle(hIcon);
                return (Icon)temporary.Clone();
            }
            finally
            {
                DestroyIcon(hIcon);
            }
        }
        catch
        {
            return (Icon)SystemIcons.Application.Clone();
        }
    }

    /// <summary>
    /// 以透明背景绘制同一套 F 徽标（深蓝圆底 + 金色圆环 + 白色 F），供托盘 Icon 与扩展 PNG 图标共用。
    /// 调用方负责 Dispose 返回的 Bitmap。size 钳制到 16–1024。
    /// </summary>
    public static Bitmap RenderBitmap(int size)
    {
        size = Math.Clamp(size, 16, 1024);
        var scale = size / 32f;
        var bitmap = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);

        using var background = new SolidBrush(Color.FromArgb(255, 37, 78, 126));
        g.FillEllipse(background, 1f * scale, 1f * scale, 30f * scale, 30f * scale);

        using var ring = new Pen(Color.FromArgb(255, 245, 215, 120), Math.Max(1.25f, 2f * scale));
        g.DrawEllipse(ring, 2.5f * scale, 2.5f * scale, 27f * scale, 27f * scale);

        using var font = new Font("Segoe UI", 19f * scale, FontStyle.Bold, GraphicsUnit.Pixel);
        using var foreground = new SolidBrush(Color.White);
        using var format = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
        };
        g.DrawString("F", font, foreground, new RectangleF(0, 1f * scale, 32f * scale, 30f * scale), format);
        return bitmap;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
