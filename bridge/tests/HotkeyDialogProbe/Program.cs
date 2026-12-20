using System.Drawing.Imaging;
using System.Reflection;
using System.Windows.Forms;

namespace HotkeyDialogProbe;

/// <summary>开发期探针：打开真实 HotkeyEditorDialog，模拟录制组合键、截图并确认保存。</summary>
internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var assembly = Assembly.Load("FushiStudyBridge");
        var type = assembly.GetType("FushiStudyBridge.App.HotkeyEditorDialog", throwOnError: true)!;
        var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var ctor = type.GetConstructor(flags, null, new[] { typeof(string), typeof(string) }, null)!;
        using var form = (Form)ctor.Invoke(new object[] { "Ctrl+Alt+G", "Ctrl+Alt+Shift+G" });

        form.Shown += (_, _) =>
        {
            type.GetMethod("BeginRecording", flags)!.Invoke(form, new object[] { 1 });
            type.GetMethod("OnBoxKeyCaptured", flags)!.Invoke(form, new object[] { 1, Keys.Control | Keys.Alt | Keys.K });
            var captured = type.GetProperty("ContextHotkeyValue")!.GetValue(form) as string;
            var current = type.GetProperty("CurrentHotkeyValue")!.GetValue(form) as string;
            Console.WriteLine("captured-context=" + captured);
            Console.WriteLine("current=" + current);
            Console.WriteLine("capture-ok=" + (captured == "Ctrl+Alt+K" && current == "Ctrl+Alt+Shift+G"));

            form.BeginInvoke(new Action(() =>
            {
                try
                {
                    using var bitmap = new System.Drawing.Bitmap(form.Width, form.Height);
                    form.DrawToBitmap(bitmap, new System.Drawing.Rectangle(0, 0, bitmap.Width, bitmap.Height));
                    var path = Path.Combine(AppContext.BaseDirectory, "hotkey-dialog-preview.png");
                    bitmap.Save(path, ImageFormat.Png);
                    Console.WriteLine("screenshot=" + path);
                }
                catch (Exception ex)
                {
                    Console.WriteLine("screenshot-failed=" + ex.Message);
                }

                var save = form.Controls.Find("saveHotkeyButton", true);
                if (save.Length == 1 && save[0] is Button button)
                {
                    button.PerformClick();
                }

                if (!form.IsDisposed)
                {
                    form.Close();
                }
            }));
        };

        Application.Run(form);
        Console.WriteLine("dialog-result=" + form.DialogResult);
    }
}
