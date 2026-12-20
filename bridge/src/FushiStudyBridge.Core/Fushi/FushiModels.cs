namespace FushiStudyBridge.Core;

/// <summary>fushi_cli video player --json --no-launch 的只读快照。</summary>
public sealed class FushiPlayerState
{
    public bool Active { get; init; }

    public bool Ready { get; init; }

    public string BookUid { get; init; } = "";

    public string Title { get; init; } = "";

    public bool Playing { get; init; }

    public long PositionMs { get; init; }

    public long DurationMs { get; init; }

    public double Speed { get; init; }

    public double Volume { get; init; }

    public string SubtitlePath { get; init; } = "";

    public string SecondarySubtitlePath { get; init; } = "";

    /// <summary>CLI 返回的原始 cue（可能含 U+200E 等不可见控制符）；展示/匹配前必须经 SubtitleCleaner.Clean。</summary>
    public string Cue { get; init; } = "";
}

public enum FushiQueryError
{
    None = 0,
    CliNotFound,
    Timeout,
    ProcessFailed,
    InvalidOutput,
    NotActive,
    NotReady,
    EmptyCue,
    Unexpected,
}

/// <summary>一次读取的结果；UserMessage 可直接给用户看，TechnicalDetail 只写日志/调试。</summary>
public sealed class FushiQueryResult
{
    public bool Ok { get; init; }

    public FushiPlayerState? State { get; init; }

    public FushiQueryError Error { get; init; }

    public string UserMessage { get; init; } = "";

    public string? TechnicalDetail { get; init; }

    public static FushiQueryResult Success(FushiPlayerState state) => new()
    {
        Ok = true,
        State = state,
        Error = FushiQueryError.None,
    };

    public static FushiQueryResult Failure(FushiQueryError error, string userMessage, string? technicalDetail = null) => new()
    {
        Ok = false,
        Error = error,
        UserMessage = userMessage,
        TechnicalDetail = technicalDetail,
    };
}
