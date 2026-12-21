using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using FushiStudyBridge.Core;

namespace PromptDialogProbe;

/// <summary>开发期探针：直接用反射打开真实的 PromptEditorDialog，便于截图/人工检查。</summary>
internal static class Program
{
    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var assembly = Assembly.Load("FushiStudyBridge");
        var type = assembly.GetType("FushiStudyBridge.App.PromptEditorDialog", throwOnError: true)!;
        var ctor = type.GetConstructor(
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            binder: null,
            types: new[] { typeof(string) },
            modifiers: null)!;
        using var form = (Form)ctor.Invoke(new object[]
        {
            DefaultPromptTemplate.Text,
        });

        form.Shown += (_, _) =>
        {
            var preview = form.Controls.Find("promptPreviewBox", true);
            var extra = form.Controls.Find("extraPromptBox", true);
            var template = form.Controls.Find("promptTemplateBox", true);
            Console.WriteLine($"shown title={form.Text} templateBoxes={template.Length} extraBoxes={extra.Length}");
            Console.WriteLine("preview-has-current-cue=" + (preview.Length == 1 &&
                preview[0].Text.Contains("【当前句】", StringComparison.Ordinal)));
            Console.WriteLine("preview-head=" + (preview.Length == 1
                ? preview[0].Text.Substring(0, Math.Min(80, preview[0].Text.Length)).Replace("\r", "").Replace("\n", " | ")
                : ""));
            Console.WriteLine("dialog-size=" + form.ClientSize.Width + "x" + form.ClientSize.Height);
            var save = form.Controls.Find("savePromptButton", true);
            if (save.Length == 1)
            {
                var p = form.PointToClient(save[0].PointToScreen(System.Drawing.Point.Empty));
                Console.WriteLine($"save-button-client={p.X},{p.Y} {save[0].Width}x{save[0].Height} bottom={p.Y + save[0].Height}");
            }
            Console.WriteLine("client-rect=" + form.ClientRectangle);

            form.BeginInvoke(new Action(() =>
            {
                try
                {
                    using var bitmap = new System.Drawing.Bitmap(form.Width, form.Height);
                    form.DrawToBitmap(bitmap, new System.Drawing.Rectangle(0, 0, bitmap.Width, bitmap.Height));
                    var path = Path.Combine(AppContext.BaseDirectory, "dialog-preview.png");
                    bitmap.Save(path, ImageFormat.Png);
                    Console.WriteLine("screenshot=" + path);
                }
                catch (Exception ex)
                {
                    Console.WriteLine("screenshot-failed=" + ex.Message);
                }

                // 自绘细滚动条：滚轮与点击轨道都应滚动多行文本框。
                var templateBox = form.Controls.Find("promptTemplateBox", true)[0];
                var firstBefore = (int)SendMessage(templateBox.Handle, 0x00CE, IntPtr.Zero, IntPtr.Zero);
                SendMessage(templateBox.Handle, 0x020A, new IntPtr(unchecked((int)0xFF880000)), IntPtr.Zero);
                Application.DoEvents();
                var firstAfterWheel = (int)SendMessage(templateBox.Handle, 0x00CE, IntPtr.Zero, IntPtr.Zero);
                Console.WriteLine($"scroll-wheel type={templateBox.GetType().Name} first={firstBefore}->{firstAfterWheel} ok={firstAfterWheel > firstBefore}");

                var shell = form.Controls.Find("promptTemplateShell", true)[0];
                var scrollBar = shell.Controls.Find("dialogScrollBar", true)[0];
                var clickPoint = new IntPtr((Math.Max(1, scrollBar.Height - 6) << 16) | (scrollBar.Width / 2));
                SendMessage(scrollBar.Handle, 0x0201, new IntPtr(1), clickPoint);
                SendMessage(scrollBar.Handle, 0x0202, IntPtr.Zero, clickPoint);
                Application.DoEvents();
                var firstAfterTrack = (int)SendMessage(templateBox.Handle, 0x00CE, IntPtr.Zero, IntPtr.Zero);
                Console.WriteLine($"scroll-track first={firstAfterWheel}->{firstAfterTrack} ok={firstAfterTrack >= firstAfterWheel}");

                var dragMidPoint = new IntPtr(((scrollBar.Height / 2) << 16) | (scrollBar.Width / 2));
                SendMessage(scrollBar.Handle, 0x0201, new IntPtr(1), clickPoint);
                SendMessage(scrollBar.Handle, 0x0200, new IntPtr(1), dragMidPoint);
                SendMessage(scrollBar.Handle, 0x0202, IntPtr.Zero, dragMidPoint);
                Application.DoEvents();
                var firstAfterDrag = (int)SendMessage(templateBox.Handle, 0x00CE, IntPtr.Zero, IntPtr.Zero);
                Console.WriteLine($"scroll-drag first={firstAfterTrack}->{firstAfterDrag} ok={firstAfterDrag < firstAfterTrack && firstAfterDrag >= 0}");

                // 空白模板就地提示并保持对话框打开；恢复默认模板后提示复位。
                var saveButton = form.Controls.Find("savePromptButton", true);
                var help = form.Controls.Find("promptHelpLabel", true)[0] as Label;
                var resetButton = form.Controls.Find("resetPromptButton", true)[0] as Button;
                templateBox.Text = "   ";
                Application.DoEvents();
                (saveButton[0] as Button)?.PerformClick();
                Application.DoEvents();
                Console.WriteLine($"blank-validation kept-open={!form.IsDisposed && form.DialogResult != DialogResult.OK} error={help?.Text.Contains("不能为空") == true}");
                resetButton?.PerformClick();
                Application.DoEvents();
                Console.WriteLine($"reset-restored={templateBox.Text.Contains("{{cue}}")} help-reset={help?.Text.StartsWith("其他文字原样发送") == true}");

                if (saveButton.Length == 1 && saveButton[0] is Button button)
                {
                    var templateValue = form.GetType().GetProperty("PromptTemplateValue")!.GetValue(form) as string;
                    Console.WriteLine("value-preview=" + (templateValue != null && templateValue.Contains("{{cue}}", StringComparison.Ordinal)));
                    button.PerformClick();
                    if (!form.IsDisposed)
                    {
                        form.Close();
                    }
                }
                else
                {
                    form.Close();
                }
            }));
        };

        Application.Run(form);
        Console.WriteLine($"dialog-result={form.DialogResult}");
    }
}
