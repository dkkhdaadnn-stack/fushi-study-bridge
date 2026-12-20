namespace FushiStudyBridge.Core;

/// <summary>字幕文件中的一条 cue（时间区间 [StartMs, EndMs)，文本已清洗）。</summary>
public sealed record SubtitleCue(long StartMs, long EndMs, string Text)
{
    public long DurationMs => Math.Max(0, EndMs - StartMs);
}
