using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace FushiStudyBridge.Core;

/// <summary>热键/菜单的两种取词模式：带上下文 / 仅当前句。</summary>
public enum BridgePromptMode
{
    Context = 0,
    Current = 1,
}

public static class BridgePromptModes
{
    public static string ToProtocol(BridgePromptMode mode)
        => mode == BridgePromptMode.Current ? "current" : "context";
}

public sealed class PromptRequest
{
    public string? Template { get; init; }

    public string Title { get; init; } = "";

    public string Cue { get; init; } = "";

    public long PositionMs { get; init; }

    public long DurationMs { get; init; }

    public BridgePromptMode RequestedMode { get; init; } = BridgePromptMode.Context;

    public bool IncludeContext { get; init; } = true;

    public SubtitleContextSelection? Context { get; init; }
}

public sealed class PromptBuildResult
{
    public string Text { get; init; } = "";

    /// <summary>实际生效的协议 mode：context 或 current（includeContext=false 时带上下文热键也按 current 处理）。</summary>
    public string Mode { get; init; } = "current";

    public bool ContextIncluded { get; init; }

    public int BeforeCount { get; init; }

    public int AfterCount { get; init; }

    public bool Truncated { get; init; }
}

/// <summary>
/// 提示词模板渲染。占位符：{{title}} {{cue}} {{context}} {{position}}（单次替换，字幕里出现的占位符不会被二次展开）。
/// 输出会清理多余空行，并保证总长度不超过 12000 字符（安全截断，不拆代理对）。
/// </summary>
public static class PromptBuilder
{
    public const int MaxPromptChars = 12000;
    public const int MaxContextChars = 6000;
    public const int MaxContextCueChars = 2000;
    public const int MaxCueChars = 6000;
    public const int MaxTitleChars = 200;

    private const string ContextTruncatedSuffix = "\n…（上下文过长，已截断）\n";
    private const string PromptTruncatedSuffix = "\n…（提示词过长，已截断）";

    private static readonly Regex PlaceholderRegex = new(
        @"\{\{(title|cue|context|position)\}\}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex TrailingSpacesRegex = new(@"[ \t]+\n", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex ExcessNewlinesRegex = new(@"\n{3,}", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static PromptBuildResult Build(PromptRequest request)
    {
        var template = NormalizeNewlines(string.IsNullOrWhiteSpace(request.Template) ? DefaultPromptTemplate.Text : request.Template!);

        var titleCleaned = SubtitleCleaner.Clean(request.Title).Replace("\n", " ", StringComparison.Ordinal);
        var title = SafeTruncate(titleCleaned, MaxTitleChars, "…", preferNewline: false, out var titleTruncated);

        var cueCleaned = SubtitleCleaner.Clean(request.Cue);
        var cue = SafeTruncate(cueCleaned, MaxCueChars, "\n…（当前句过长，已截断）", preferNewline: true, out var cueTruncated);

        var position = FormatPosition(request.PositionMs, request.DurationMs);
        var effectiveMode = request.RequestedMode == BridgePromptMode.Context && request.IncludeContext ? "context" : "current";

        var beforeCount = 0;
        var afterCount = 0;
        var contextTruncated = false;
        var contextBlock = "";
        var contextIncluded = false;

        if (effectiveMode == "context" && request.Context != null)
        {
            var beforeCues = CleanContextCues(request.Context.Before);
            var afterCues = CleanContextCues(request.Context.After);
            beforeCount = beforeCues.Count;
            afterCount = afterCues.Count;
            contextBlock = BuildContextBlock(beforeCues, afterCues);

            if (contextBlock.Length > 0)
            {
                // 先估算不带上下文时的长度，把剩余预算留给上下文，避免最后硬截断把讲解要求切掉。
                var baseClean = Cleanup(Render(template, title, cue, "", position));
                var budget = Math.Min(MaxContextChars, MaxPromptChars - baseClean.Length - 8);
                if (budget < 80)
                {
                    contextBlock = "";
                    beforeCount = 0;
                    afterCount = 0;
                }
                else if (contextBlock.Length > budget)
                {
                    contextBlock = SafeTruncate(contextBlock, budget, ContextTruncatedSuffix, preferNewline: true, out _);
                    contextTruncated = true;
                }
            }

            contextIncluded = contextBlock.Trim().Length > 0;
        }

        var rendered = Render(template, title, cue, contextBlock, position);
        var cleaned = Cleanup(rendered);
        var truncated = titleTruncated || cueTruncated || contextTruncated;

        if (cleaned.Length > MaxPromptChars)
        {
            cleaned = SafeTruncate(cleaned, MaxPromptChars, PromptTruncatedSuffix, preferNewline: true, out _);
            truncated = true;
        }

        return new PromptBuildResult
        {
            Text = cleaned,
            Mode = effectiveMode,
            ContextIncluded = contextIncluded,
            BeforeCount = beforeCount,
            AfterCount = afterCount,
            Truncated = truncated,
        };
    }

    /// <summary>渲染模板（单次正则替换，仅替换四个已知占位符；未知占位符原样保留）。</summary>
    public static string Render(string template, string title, string cue, string context, string position)
    {
        return PlaceholderRegex.Replace(template, match => match.Groups[1].Value switch
        {
            "title" => title,
            "cue" => cue,
            "context" => context,
            "position" => position,
            _ => match.Value,
        });
    }

    public static string FormatPosition(long positionMs, long durationMs)
    {
        var current = FormatTimestamp(positionMs);
        return durationMs > 0 ? $"{current} / {FormatTimestamp(durationMs)}" : current;
    }

    public static string FormatTimestamp(long milliseconds)
    {
        if (milliseconds < 0)
        {
            milliseconds = 0;
        }

        var totalSeconds = milliseconds / 1000;
        var hours = totalSeconds / 3600;
        var minutes = (totalSeconds % 3600) / 60;
        var seconds = totalSeconds % 60;
        return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}", hours, minutes, seconds);
    }

    /// <summary>
    /// 安全截断：不超过 maxChars；不拆 UTF-16 代理对；默认优先在换行处截断；追加 suffix。
    /// </summary>
    public static string SafeTruncate(string? text, int maxChars, string suffix, bool preferNewline, out bool wasTruncated)
    {
        wasTruncated = false;
        text ??= "";
        if (maxChars <= 0)
        {
            wasTruncated = text.Length > 0;
            return "";
        }

        if (text.Length <= maxChars)
        {
            return text;
        }

        wasTruncated = true;
        suffix ??= "";
        if (suffix.Length >= maxChars)
        {
            var keep = maxChars;
            if (keep > 0 && char.IsHighSurrogate(text[keep - 1]))
            {
                keep--;
            }

            return text.Substring(0, Math.Max(0, keep));
        }

        var cut = maxChars - suffix.Length;
        if (cut > 0 && char.IsHighSurrogate(text[cut - 1]))
        {
            cut--;
        }

        if (preferNewline && cut > 0)
        {
            var lastNewline = text.LastIndexOf('\n', cut - 1);
            if (lastNewline >= cut / 2)
            {
                cut = lastNewline;
            }
        }

        var head = text.Substring(0, Math.Max(0, cut)).TrimEnd();
        var result = head + suffix;
        if (result.Length > maxChars)
        {
            result = result.Substring(0, maxChars);
        }

        return result;
    }

    public static string SafeTruncate(string? text, int maxChars, string suffix = "…", bool preferNewline = true)
        => SafeTruncate(text, maxChars, suffix, preferNewline, out _);

    private static List<string> CleanContextCues(IReadOnlyList<string>? cues)
    {
        var result = new List<string>();
        if (cues == null)
        {
            return result;
        }

        foreach (var raw in cues)
        {
            var cleaned = SubtitleCleaner.Clean(raw);
            if (cleaned.Length == 0)
            {
                continue;
            }

            result.Add(SafeTruncate(cleaned, MaxContextCueChars, "\n…（本句上下文过长，已截断）", preferNewline: true));
        }

        return result;
    }

    private static string BuildContextBlock(IReadOnlyList<string> before, IReadOnlyList<string> after)
    {
        if (before.Count == 0 && after.Count == 0)
        {
            return "";
        }

        var sb = new StringBuilder();
        if (before.Count > 0)
        {
            sb.Append("【前文】\n");
            foreach (var cue in before)
            {
                sb.Append(cue).Append('\n');
            }

            sb.Append('\n');
        }

        if (after.Count > 0)
        {
            sb.Append("【后文】\n");
            foreach (var cue in after)
            {
                sb.Append(cue).Append('\n');
            }

            sb.Append('\n');
        }

        return sb.ToString();
    }

    private static string Cleanup(string text)
    {
        var t = NormalizeNewlines(text);
        t = TrailingSpacesRegex.Replace(t, "\n");
        t = ExcessNewlinesRegex.Replace(t, "\n\n");
        return t.Trim();
    }

    private static string NormalizeNewlines(string text)
        => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
}
