using System.Drawing.Imaging;
using System.Reflection;
using System.Windows.Forms;
using FushiStudyBridge.Core;

namespace PromptDialogProbe;

/// <summary>开发期探针：直接用反射打开真实的 PromptEditorDialog，便于截图/人工检查。</summary>
internal static class Program
{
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

                var saveButton = form.Controls.Find("savePromptButton", true);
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
