using System.Windows.Forms;
using FushiStudyBridge.Core;

namespace FushiStudyBridge.App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        }
        catch
        {
            // 旧系统可能不支持，忽略。
        }

        var dataDir = AppPaths.ResolveDataDir(args, out var dataDirError);
        try
        {
            Directory.CreateDirectory(dataDir);
        }
        catch
        {
            // 日志与 SettingsStore 会各自报告并降级，不在这里崩溃。
        }

        var logger = BridgeLogger.CreateForDataDir(dataDir);
        logger.Info($"===== 启动 Fushi Study Bridge {BridgeInfo.Version}（dataDir={dataDir}）=====");
        if (dataDirError != null)
        {
            logger.Warn(dataDirError);
        }

        // EnableVisualStyles 会写一个临时 manifest；极少数受限环境（TEMP 不可写）会抛
        // UnauthorizedAccessException。托盘应用没有标准控件，缺省主题样式也能正常运行，故降级而不崩溃。
        try
        {
            Application.EnableVisualStyles();
        }
        catch (Exception ex)
        {
            logger.Warn($"Application.EnableVisualStyles 失败（忽略并继续）：{ex.GetType().Name}: {ex.Message}");
        }

        try
        {
            Application.SetCompatibleTextRenderingDefault(false);
        }
        catch (Exception ex)
        {
            logger.Warn($"Application.SetCompatibleTextRenderingDefault 失败（忽略并继续）：{ex.GetType().Name}");
        }

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

        Mutex? mutex = null;
        var ownsMutex = false;
        try
        {
            var mutexName = AppPaths.SingleInstanceMutexName(dataDir);
            mutex = new Mutex(initiallyOwned: false, mutexName);
            try
            {
                ownsMutex = mutex.WaitOne(0);
            }
            catch (AbandonedMutexException)
            {
                // 上一个实例异常退出；这个 Mutex 现在归我们所有。
                ownsMutex = true;
            }

            if (!ownsMutex)
            {
                logger.Info("已有同数据目录的实例在运行，本次启动退出。");
                try
                {
                    MessageBox.Show(
                        "Fushi Study Bridge 已在运行。\n请在系统托盘（通知区域）找到它的图标。",
                        "Fushi Study Bridge",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
                catch
                {
                    // ignore
                }

                return 0;
            }

            Application.ThreadException += (_, e) =>
            {
                logger.Error("UI 线程未处理异常", e.Exception);
                ShowUnexpectedError(logger, dataDir, e.Exception);
            };
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                logger.Error("进程未处理异常", e.ExceptionObject as Exception);
            };
            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                logger.Error("未观察的任务异常", e.Exception);
                e.SetObserved();
            };

            using var context = new TrayApplicationContext(dataDir, logger, dataDirError);
            Application.Run(context);
            logger.Info("消息循环结束，进程退出。");
            return 0;
        }
        catch (Exception ex)
        {
            logger.Error("启动失败", ex);
            try
            {
                MessageBox.Show(
                    "Fushi Study Bridge 启动失败：\n" + ex.Message + "\n\n详情见日志：" + AppPaths.LogFile(dataDir),
                    "Fushi Study Bridge",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
            catch
            {
                // ignore
            }

            return 1;
        }
        finally
        {
            if (ownsMutex && mutex != null)
            {
                try
                {
                    mutex.ReleaseMutex();
                }
                catch
                {
                    // ignore
                }
            }

            mutex?.Dispose();
            logger.Dispose();
        }
    }

    private static void ShowUnexpectedError(BridgeLogger logger, string dataDir, Exception exception)
    {
        try
        {
            MessageBox.Show(
                "Fushi Study Bridge 遇到未预期的错误，已记录到日志：\n" + AppPaths.LogFile(dataDir) + "\n\n" + exception.Message,
                "Fushi Study Bridge",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
        catch
        {
            logger.Warn("显示未预期错误对话框失败。");
        }
    }
}
