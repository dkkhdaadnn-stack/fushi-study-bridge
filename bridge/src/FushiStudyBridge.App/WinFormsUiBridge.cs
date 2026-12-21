using System.Drawing;
using System.Windows.Forms;
using FushiStudyBridge.Core;

namespace FushiStudyBridge.App;

/// <summary>
/// IBridgeUi 的 WinForms 实现：用隐藏 Control 把任意线程的调用 marshal 到 UI 线程；
/// 气泡通知走 NotifyIcon.ShowBalloonTip；剪贴板写入在 STA 的 UI 线程执行（带重试）。
/// </summary>
internal sealed class WinFormsUiBridge : IBridgeUi, IDisposable
{
    private readonly BridgeLogger _logger;
    private readonly Func<BridgeSettings>? _settingsProvider;
    private readonly Control _invoker;
    private NotifyIcon? _notifyIcon;
    private bool _disposed;

    public WinFormsUiBridge(BridgeLogger logger, Func<BridgeSettings>? settingsProvider = null)
    {
        _logger = logger;
        _settingsProvider = settingsProvider;
        _invoker = new Control();
        // 在 UI 线程强制创建隐藏句柄，之后其它线程就可以 BeginInvoke。
        _ = _invoker.Handle;
    }

    public void AttachNotifyIcon(NotifyIcon notifyIcon) => _notifyIcon = notifyIcon;

    /// <summary>把动作投递到 UI 线程（已在 UI 线程则直接执行）。返回是否成功投递。</summary>
    public bool Post(Action action)
    {
        if (_disposed)
        {
            return false;
        }

        try
        {
            if (_invoker.IsDisposed || !_invoker.IsHandleCreated)
            {
                return false;
            }

            if (_invoker.InvokeRequired)
            {
                _invoker.BeginInvoke(action);
                return true;
            }

            action();
            return true;
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
        {
            return false;
        }
    }

    public void ShowBalloon(
        string title,
        string message,
        BridgeBalloonKind kind = BridgeBalloonKind.Info,
        BridgeBalloonCategory category = BridgeBalloonCategory.Action)
    {
        Post(() =>
        {
            var allowed = CheckBalloonAllowed(category);
            if (!allowed.Allowed)
            {
                _logger.Debug(allowed.SkipLog);
                return;
            }

            ShowBalloonOnUiThread(title, message, kind);
        });
    }

    private (bool Allowed, string SkipLog) CheckBalloonAllowed(BridgeBalloonCategory category)
    {
        BridgeSettings? settings;
        try
        {
            settings = _settingsProvider?.Invoke();
        }
        catch (Exception ex)
        {
            _logger.Warn($"读取通知开关失败，按开启处理：{ex.GetType().Name}");
            return (true, "");
        }

        if (settings == null)
        {
            return (true, "");
        }

        if (!settings.ShowBalloonNotifications)
        {
            return (false, "右下角弹窗通知已关闭，跳过气泡通知。");
        }

        if (!settings.IsBalloonCategoryEnabled(category))
        {
            return (false, $"弹窗设置中「{BridgeBalloonCategories.DisplayName(category)}」已关闭，跳过气泡通知。");
        }

        return (true, "");
    }

    private void ShowBalloonOnUiThread(string title, string message, BridgeBalloonKind kind)
    {
        try
        {
            var icon = _notifyIcon;
            if (icon == null)
            {
                _logger.Warn("托盘图标尚未创建，无法显示通知。");
                return;
            }

            var safeTitle = SingleLine(title);
            if (safeTitle.Length > 63)
            {
                safeTitle = safeTitle.Substring(0, 62) + "…";
            }

            var safeMessage = SingleLine(message);
            if (safeMessage.Length > 250)
            {
                safeMessage = safeMessage.Substring(0, 249) + "…";
            }

            var toolTipIcon = kind switch
            {
                BridgeBalloonKind.Error => ToolTipIcon.Error,
                BridgeBalloonKind.Warning => ToolTipIcon.Warning,
                _ => ToolTipIcon.Info,
            };
            icon.ShowBalloonTip(5000, safeTitle, safeMessage, toolTipIcon);
        }
        catch (Exception ex)
        {
            _logger.Warn($"显示托盘通知失败：{ex.GetType().Name}: {ex.Message}");
        }
    }

    public Task<bool> CopyToClipboardAsync(string text)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var posted = Post(() =>
        {
            try
            {
                Clipboard.SetDataObject(text ?? "", true, 6, 60);
                tcs.TrySetResult(true);
            }
            catch (Exception ex)
            {
                _logger.Warn($"写入剪贴板失败：{ex.GetType().Name}: {ex.Message}");
                tcs.TrySetResult(false);
            }
        });

        if (!posted)
        {
            tcs.TrySetResult(false);
        }

        return tcs.Task;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            if (!_invoker.IsDisposed)
            {
                _invoker.Dispose();
            }
        }
        catch
        {
            // ignore
        }
    }

    private static string SingleLine(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        var chars = new char[text.Length];
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            chars[i] = ch is '\r' or '\n' or '\t' || char.IsControl(ch) ? ' ' : ch;
        }

        return new string(chars).Trim();
    }
}
