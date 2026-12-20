using System.Text;

namespace FushiStudyBridge.Core;

/// <summary>由字幕文件选出的上下文：当前 cue 在文件中的位置，以及前后各 N 条（已清洗）。</summary>
public sealed class SubtitleContextSelection
{
    /// <summary>当前 cue 在文件 cue 列表里的下标；-1 表示没有匹配到。</summary>
    public int Index { get; init; } = -1;

    public string Current { get; init; } = "";

    public IReadOnlyList<string> Before { get; init; } = Array.Empty<string>();

    public IReadOnlyList<string> After { get; init; } = Array.Empty<string>();

    /// <summary>time（按时间命中且文本吻合）/ text（按文本就近命中，防字幕延迟）/ time-fallback / none。</summary>
    public string MatchKind { get; init; } = "none";

    public bool HasContext => Before.Count > 0 || After.Count > 0;

    public static SubtitleContextSelection Empty(string? current = "") => new()
    {
        Current = SubtitleCleaner.Clean(current),
        MatchKind = "none",
    };
}

/// <summary>
/// 上下文选择：优先按 positionMs 对时；若时间命中的 cue 与 CLI 当前句不一致（字幕延迟/时间轴不同步），
/// 则在整份字幕里按“去空白后的文本”就近匹配当前句；CLI 当前句始终作为当前句，仅前后文取自字幕文件。
/// </summary>
public static class SubtitleContextResolver
{
    public static SubtitleContextSelection Resolve(
        IReadOnlyList<SubtitleCue>? cues,
        long positionMs,
        string? currentCue,
        int before,
        int after)
    {
        var current = SubtitleCleaner.Clean(currentCue);
        before = Math.Clamp(before, BridgeSettings.MinContextCues, BridgeSettings.MaxContextCues);
        after = Math.Clamp(after, BridgeSettings.MinContextCues, BridgeSettings.MaxContextCues);

        if (cues == null || cues.Count == 0)
        {
            return new SubtitleContextSelection { Current = current, MatchKind = "none" };
        }

        var timeIndex = FindByTime(cues, positionMs);
        var compactCurrent = SubtitleCleaner.NormalizeForMatch(current);
        var textIndex = compactCurrent.Length == 0 ? -1 : FindByText(cues, compactCurrent, positionMs);

        int index;
        string matchKind;
        if (timeIndex >= 0 && IsTextMatch(cues[timeIndex].Text, compactCurrent))
        {
            index = timeIndex;
            matchKind = "time";
        }
        else if (textIndex >= 0)
        {
            index = textIndex;
            matchKind = "text";
        }
        else if (timeIndex >= 0)
        {
            index = timeIndex;
            matchKind = "time-fallback";
        }
        else
        {
            return new SubtitleContextSelection { Current = current, MatchKind = "none" };
        }

        var beforeList = new List<string>();
        for (var i = Math.Max(0, index - before); i < index; i++)
        {
            beforeList.Add(cues[i].Text);
        }

        var afterList = new List<string>();
        for (var i = index + 1; i <= Math.Min(cues.Count - 1, index + after); i++)
        {
            afterList.Add(cues[i].Text);
        }

        return new SubtitleContextSelection
        {
            Index = index,
            Current = current,
            Before = beforeList,
            After = afterList,
            MatchKind = matchKind,
        };
    }

    /// <summary>按 [StartMs, EndMs) 对时；重叠时取 StartMs 最大（最具体）的一条。</summary>
    public static int FindByTime(IReadOnlyList<SubtitleCue> cues, long positionMs)
    {
        var best = -1;
        var bestStart = long.MinValue;
        for (var i = 0; i < cues.Count; i++)
        {
            var cue = cues[i];
            if (cue.StartMs <= positionMs && positionMs < cue.EndMs && cue.StartMs >= bestStart)
            {
                best = i;
                bestStart = cue.StartMs;
            }
        }

        return best;
    }

    /// <summary>在所有文本匹配的 cue 中选离 positionMs 最近的一条（字幕延迟时用）。</summary>
    public static int FindByText(IReadOnlyList<SubtitleCue> cues, string compactCurrent, long positionMs)
    {
        if (string.IsNullOrEmpty(compactCurrent))
        {
            return -1;
        }

        var best = -1;
        var bestDistance = long.MaxValue;
        for (var i = 0; i < cues.Count; i++)
        {
            if (!IsTextMatch(cues[i].Text, compactCurrent))
            {
                continue;
            }

            var distance = DistanceToCue(cues[i], positionMs);
            if (distance < bestDistance)
            {
                best = i;
                bestDistance = distance;
            }
        }

        return best;
    }

    /// <summary>
    /// 文本匹配：两边都做 NormalizeForMatch（去标记、空白、不可见字符）后相等；
    /// 或者一方包含另一方且较短一方至少 3 个字符（容忍字幕多行/单行差异、CLI 只显示其中一行等情况）。
    /// 只有 2 个字符的短句仅接受完全相等，避免「何？」之类误匹配到任意含它的长句。
    /// </summary>
    public static bool IsTextMatch(string? cueText, string? compactCurrent)
    {
        var cueCompact = SubtitleCleaner.NormalizeForMatch(cueText);
        var currentCompact = compactCurrent == null ? "" : SubtitleCleaner.NormalizeForMatch(compactCurrent);
        if (cueCompact.Length == 0 || currentCompact.Length == 0)
        {
            return false;
        }

        if (string.Equals(cueCompact, currentCompact, StringComparison.Ordinal))
        {
            return true;
        }

        var shorter = Math.Min(cueCompact.Length, currentCompact.Length);
        if (shorter < 3)
        {
            return false;
        }

        return cueCompact.Contains(currentCompact, StringComparison.Ordinal)
               || currentCompact.Contains(cueCompact, StringComparison.Ordinal);
    }

    private static long DistanceToCue(SubtitleCue cue, long positionMs)
    {
        if (positionMs < cue.StartMs)
        {
            return cue.StartMs - positionMs;
        }

        if (positionMs >= cue.EndMs)
        {
            return positionMs - cue.EndMs;
        }

        return 0;
    }

    /// <summary>把上下文渲染为提示词中的 {{context}} 文本块；没有上下文时返回空串。</summary>
    public static string FormatContext(SubtitleContextSelection? selection)
    {
        if (selection == null || !selection.HasContext)
        {
            return "";
        }

        var sb = new StringBuilder();
        if (selection.Before.Count > 0)
        {
            sb.Append("【前文】\n");
            foreach (var cue in selection.Before)
            {
                var text = SubtitleCleaner.Clean(cue);
                if (text.Length > 0)
                {
                    sb.Append(text).Append('\n');
                }
            }

            sb.Append('\n');
        }

        if (selection.After.Count > 0)
        {
            sb.Append("【后文】\n");
            foreach (var cue in selection.After)
            {
                var text = SubtitleCleaner.Clean(cue);
                if (text.Length > 0)
                {
                    sb.Append(text).Append('\n');
                }
            }

            sb.Append('\n');
        }

        return sb.ToString();
    }
}
