namespace FushiStudyBridge.Core;

public enum BridgeBalloonKind
{
    Info = 0,
    Warning = 1,
    Error = 2,
}

/// <summary>
/// 托盘 UI 抽象。实现必须非阻塞（ShowBalloon 可在任意线程调用，由实现 marshal 到 UI 线程）；
/// CopyToClipboardAsync 必须把写入操作放到 STA 的 UI 线程执行并返回是否成功。
/// </summary>
public interface IBridgeUi
{
    void ShowBalloon(string title, string message, BridgeBalloonKind kind = BridgeBalloonKind.Info);

    Task<bool> CopyToClipboardAsync(string text);
}
