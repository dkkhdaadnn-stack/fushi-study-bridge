using System.Drawing.Imaging;
using System.Reflection;
using System.Windows.Forms;

namespace TraySettingsProbe;

/// <summary>开发期探针：用反射打开真实的 TraySettingsDialog，验证复选框/取值并离屏截图。</summary>
internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var assembly = Assembly.Load("FushiStudyBridge");
        var type = assembly.GetType("FushiStudyBridge.App.TraySettingsDialog", throwOnError: true)!;
        var ctor = type.GetConstructor(
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            binder: null,
            types: new[] { typeof(bool) },
            modifiers: null)!;
        using var form = (Form)ctor.Invoke(new object[] { true });
        var valueProperty = type.GetProperty("ShowBalloonNotificationsValue", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

        form.Shown += (_, _) =>
        {
            form.BeginInvoke(new Action(() =>
            {
                try
                {
                    var checks = form.Controls.Find("showBalloonNotificationsCheck", true);
                    if (checks.Length != 1 || checks[0] is not CheckBox check)
                    {
                        Console.WriteLine("checkbox-missing");
                        form.Close();
                        return;
                    }

                    Console.WriteLine($"shown title={form.Text} client={form.ClientSize.Width}x{form.ClientSize.Height} initialCheck={check.Checked} initialValue={valueProperty.GetValue(form)}");
                    using (var bitmap = new Bitmap(form.Width, form.Height))
                    {
                        form.DrawToBitmap(bitmap, new Rectangle(0, 0, bitmap.Width, bitmap.Height));
                        var path = Path.Combine(AppContext.BaseDirectory, "tray-settings-preview.png");
                        bitmap.Save(path, ImageFormat.Png);
                        Console.WriteLine("screenshot=" + path);
                    }

                    check.Checked = true;
                    Console.WriteLine($"value-after-on={valueProperty.GetValue(form)}");
                    check.Checked = false;
                    Console.WriteLine($"value-after-off={valueProperty.GetValue(form)}");
                }
                catch (Exception ex)
                {
                    Console.WriteLine("probe-failed=" + ex.Message);
                }

                form.Close();
            }));
        };

        // 以 false 再构造一次，确认初始值来自参数而不是写死（无需显示）。
        using (var offForm = (Form)ctor.Invoke(new object[] { false }))
        {
            var check = offForm.Controls.Find("showBalloonNotificationsCheck", true).SingleOrDefault() as CheckBox;
            Console.WriteLine($"initial-false={check != null && !check.Checked && !(bool)valueProperty.GetValue(offForm)!}");
        }

        Application.Run(form);
        Console.WriteLine("done");
    }
}
