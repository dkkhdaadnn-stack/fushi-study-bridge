namespace FushiStudyBridge.Core;

public enum BridgeBalloonKind
{
    Info = 0,
    Warning = 1,
    Error = 2,
}

/// <summary>气泡通知的类型（用于托盘“弹窗设置”里按类型开关）。</summary>
public enum BridgeBalloonCategory
{
    SendStatus = 0,
    Action = 1,
    Warning = 2,
    Error = 3,
    Startup = 4,
}

public static class BridgeBalloonCategories
{
    public static string DisplayName(BridgeBalloonCategory category) => category switch
    {
        BridgeBalloonCategory.SendStatus => "发送结果",
        BridgeBalloonCategory.Action => "操作成功提示",
        BridgeBalloonCategory.Warning => "提醒与警告",
        BridgeBalloonCategory.Error => "失败与错误",
        BridgeBalloonCategory.Startup => "启动提示",
        _ => category.ToString(),
    };
}

/// <summary>
/// 托盘 UI 抽象。实现必须非阻塞（ShowBalloon 可在任意线程调用，由实现 marshal 到 UI 线程）；
/// CopyToClipboardAsync 必须把写入操作放到 STA 的 UI 线程执行并返回是否成功。
/// </summary>
public interface IBridgeUi
{
    void ShowBalloon(
        string title,
        string message,
        BridgeBalloonKind kind = BridgeBalloonKind.Info,
        BridgeBalloonCategory category = BridgeBalloonCategory.Action);

    Task<bool> CopyToClipboardAsync(string text);
}
