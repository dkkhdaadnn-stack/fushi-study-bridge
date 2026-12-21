using System.Drawing.Imaging;
using System.Reflection;
using System.Windows.Forms;
using FushiStudyBridge.Core;

namespace TraySettingsProbe;

/// <summary>开发期探针：用反射打开真实的“弹窗设置”窗口，验证总开关/分类开关并离屏截图。</summary>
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
            types: new[] { typeof(BridgeSettings) },
            modifiers: null)!;
        using var form = (Form)ctor.Invoke(new object[] { new BridgeSettings() });
        string[] names =
        {
            "ShowBalloonNotificationsValue",
            "ShowBalloonSendStatusValue",
            "ShowBalloonActionsValue",
            "ShowBalloonWarningsValue",
            "ShowBalloonErrorsValue",
            "ShowBalloonStartupValue",
        };
        var valueProperties = names.Select(name => type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!).ToArray();
        string[] checkNames =
        {
            "showBalloonNotificationsCheck",
            "showBalloonSendStatusCheck",
            "showBalloonActionsCheck",
            "showBalloonWarningsCheck",
            "showBalloonErrorsCheck",
            "showBalloonStartupCheck",
        };

        form.Shown += (_, _) =>
        {
            form.BeginInvoke(new Action(() =>
            {
                try
                {
                    var checks = checkNames.Select(name => form.Controls.Find(name, true).OfType<CheckBox>().SingleOrDefault()).ToArray();
                    if (checks.Any(c => c == null))
                    {
                        Console.WriteLine("toggle-missing");
                        form.Close();
                        return;
                    }

                    var initialValues = valueProperties.Select(p => p.GetValue(form)).Cast<bool>().ToArray();
                    Console.WriteLine($"shown title={form.Text} client={form.ClientSize.Width}x{form.ClientSize.Height} master={checks[0]!.Checked} categories={string.Join(",", checks.Skip(1).Select(c => c!.Checked))} values={string.Join(",", initialValues)}");
                    using (var bitmap = new Bitmap(form.Width, form.Height))
                    {
                        form.DrawToBitmap(bitmap, new Rectangle(0, 0, bitmap.Width, bitmap.Height));
                        var path = Path.Combine(AppContext.BaseDirectory, "tray-settings-preview.png");
                        bitmap.Save(path, ImageFormat.Png);
                        Console.WriteLine("screenshot=" + path);
                    }

                    // 总开关关闭：分类开关即时禁用但保留各自勾选状态；重新开启后恢复可用。
                    checks[0]!.Checked = false;
                    Console.WriteLine($"master-off value={valueProperties[0].GetValue(form)} categoriesEnabled={string.Join(",", checks.Skip(1).Select(c => c!.Enabled))} categoriesValues={string.Join(",", valueProperties.Skip(1).Select(p => p.GetValue(form)))}");
                    checks[0]!.Checked = true;
                    Console.WriteLine($"master-on categoriesEnabled={string.Join(",", checks.Skip(1).Select(c => c!.Enabled))}");

                    // 分类开关独立切换，不影响总开关与其它分类。
                    checks[3]!.Checked = false; // 提醒与警告
                    checks[5]!.Checked = false; // 启动提示
                    Console.WriteLine($"toggled values={string.Join(",", valueProperties.Select(p => p.GetValue(form)))}");
                    checks[3]!.Checked = true;
                    checks[5]!.Checked = true;
                    Console.WriteLine($"restored values={string.Join(",", valueProperties.Select(p => p.GetValue(form)))}");
                }
                catch (Exception ex)
                {
                    Console.WriteLine("probe-failed=" + ex.Message);
                }

                form.Close();
            }));
        };

        // 以混合值再构造一次，确认初始值来自设置快照而不是写死。
        var offSettings = new BridgeSettings
        {
            ShowBalloonNotifications = false,
            ShowBalloonSendStatus = true,
            ShowBalloonActions = false,
            ShowBalloonWarnings = true,
            ShowBalloonErrors = false,
            ShowBalloonStartup = true,
        };
        using (var offForm = (Form)ctor.Invoke(new object[] { offSettings }))
        {
            var checks = checkNames.Select(name => offForm.Controls.Find(name, true).OfType<CheckBox>().SingleOrDefault()).ToArray();
            Console.WriteLine($"initial-snapshot master={checks[0]?.Checked} categories={string.Join(",", checks.Skip(1).Select(c => c?.Checked))} values={string.Join(",", valueProperties.Select(p => p.GetValue(offForm)))}");
        }

        Application.Run(form);
        Console.WriteLine("done");
    }
}
