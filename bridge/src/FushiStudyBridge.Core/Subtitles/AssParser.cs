using System.Globalization;
using System.Text.RegularExpressions;

namespace FushiStudyBridge.Core;

/// <summary>
/// 健壮的 ASS/SSA 解析：只读 [Events] 的 Dialogue 行，按 Format 字段顺序取 Start/End/Text；
/// 支持 Text 内含逗号、\N/\n/\h、覆盖标签（{\an8}、{\k20}、{\i1} 等）、BOM、CRLF。
/// </summary>
public static class AssParser
{
    private static readonly string[] DefaultFields =
    {
        "layer", "start", "end", "style", "name", "marginl", "marginr", "marginv", "effect", "text",
    };

    private static readonly Regex AssTimeRegex = new(
        @"^\s*(\d{1,3}):(\d{1,2}):(\d{1,2})[.:](\d{1,3})\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static IReadOnlyList<SubtitleCue> Parse(string? content)
    {
        var cues = new List<SubtitleCue>();
        if (string.IsNullOrWhiteSpace(content))
        {
            return cues;
        }

        var text = content.TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = text.Split('\n');

        var inEventsSection = false;
        string[]? fields = null;

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (line.StartsWith("[", StringComparison.Ordinal) && line.EndsWith("]", StringComparison.Ordinal))
            {
                inEventsSection = line.Equals("[Events]", StringComparison.OrdinalIgnoreCase);
                fields = null;
                continue;
            }

            if (!inEventsSection)
            {
                continue;
            }

            if (line.StartsWith("Format:", StringComparison.OrdinalIgnoreCase))
            {
                var rest = line.Substring("Format:".Length);
                fields = rest.Split(',').Select(part => part.Trim()).ToArray();
                continue;
            }

            if (!line.StartsWith("Dialogue:", StringComparison.OrdinalIgnoreCase))
            {
                // Comment:、Picture:、Sound:、Movie:、Command: 等一律跳过。
                continue;
            }

            var activeFields = fields is { Length: > 0 } ? fields : DefaultFields;
            var payload = line.Substring("Dialogue:".Length);
            var parts = payload.Split(',', activeFields.Length);
            if (parts.Length < activeFields.Length)
            {
                continue;
            }

            var startIndex = FindField(activeFields, "start");
            var endIndex = FindField(activeFields, "end");
            var textIndex = FindField(activeFields, "text");
            if (startIndex < 0 || endIndex < 0 || textIndex < 0 || textIndex >= parts.Length)
            {
                continue;
            }

            if (!TryParseAssTime(parts[startIndex], out var startMs) || !TryParseAssTime(parts[endIndex], out var endMs))
            {
                continue;
            }

            var cleaned = SubtitleCleaner.StripAssText(parts[textIndex]);
            if (cleaned.Length == 0)
            {
                continue;
            }

            cues.Add(new SubtitleCue(startMs, endMs, cleaned));
        }

        return cues;
    }

    private static int FindField(string[] fields, string name)
    {
        for (var i = 0; i < fields.Length; i++)
        {
            if (fields[i].Trim().Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    internal static bool TryParseAssTime(string? value, out long milliseconds)
    {
        milliseconds = 0;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var match = AssTimeRegex.Match(value);
        if (!match.Success)
        {
            return false;
        }

        var hours = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        var minutes = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        var seconds = int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);
        var fractionText = match.Groups[4].Value;
        var fraction = int.Parse(fractionText, CultureInfo.InvariantCulture);
        for (var i = fractionText.Length; i < 3; i++)
        {
            fraction *= 10;
        }

        milliseconds = hours * 3_600_000L + minutes * 60_000L + seconds * 1000L + fraction;
        return true;
    }
}
