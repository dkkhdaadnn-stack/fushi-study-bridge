using System.Globalization;
using System.Text.RegularExpressions;

namespace FushiStudyBridge.Core;

/// <summary>健壮的 SRT 解析：容忍 BOM、CRLF/CR、缺少序号、多行、样式标签、时间轴尾随设置。</summary>
public static class SrtParser
{
    private static readonly Regex TimingRegex = new(
        @"^\s*(?:(\d{1,3}):)?(\d{1,2}):(\d{2})[,.](\d{1,3})\s*-->\s*(?:(\d{1,3}):)?(\d{1,2}):(\d{2})[,.](\d{1,3})(?:\s+.*)?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex IndexLineRegex = new(@"^\s*\d+\s*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static IReadOnlyList<SubtitleCue> Parse(string? content)
    {
        var cues = new List<SubtitleCue>();
        if (string.IsNullOrWhiteSpace(content))
        {
            return cues;
        }

        var text = content.TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = text.Split('\n');

        var i = 0;
        while (i < lines.Length)
        {
            if (!TryParseTiming(lines[i], out var startMs, out var endMs))
            {
                i++;
                continue;
            }

            i++;
            var textLines = new List<string>();
            while (i < lines.Length)
            {
                var current = lines[i];
                if (string.IsNullOrWhiteSpace(current))
                {
                    break;
                }

                // 下一块时间轴直接开始（缺少空行）。
                if (TryParseTiming(current, out _, out _))
                {
                    break;
                }

                // 缺空行时，下一块的序号行紧挨着时间轴；不要把序号当成上一句台词。
                if (i + 1 < lines.Length && IndexLineRegex.IsMatch(current) && TryParseTiming(lines[i + 1], out _, out _))
                {
                    break;
                }

                textLines.Add(current);
                i++;
            }

            var cleaned = SubtitleCleaner.StripSrtText(string.Join("\n", textLines));
            if (cleaned.Length > 0)
            {
                cues.Add(new SubtitleCue(startMs, endMs, cleaned));
            }
        }

        return cues;
    }

    internal static bool TryParseTiming(string? line, out long startMs, out long endMs)
    {
        startMs = 0;
        endMs = 0;
        if (string.IsNullOrEmpty(line))
        {
            return false;
        }

        var match = TimingRegex.Match(line);
        if (!match.Success)
        {
            return false;
        }

        startMs = ToMilliseconds(match.Groups[1], match.Groups[2], match.Groups[3], match.Groups[4]);
        endMs = ToMilliseconds(match.Groups[5], match.Groups[6], match.Groups[7], match.Groups[8]);
        return true;
    }

    private static long ToMilliseconds(Group hoursGroup, Group minutesGroup, Group secondsGroup, Group fractionGroup)
    {
        var minutes = int.Parse(minutesGroup.Value, CultureInfo.InvariantCulture);
        var seconds = int.Parse(secondsGroup.Value, CultureInfo.InvariantCulture);
        var fractionText = fractionGroup.Value;
        var fraction = int.Parse(fractionText, CultureInfo.InvariantCulture);
        for (var i = fractionText.Length; i < 3; i++)
        {
            fraction *= 10;
        }

        long total = minutes * 60_000L + seconds * 1000L + fraction;
        if (hoursGroup.Success)
        {
            total += long.Parse(hoursGroup.Value, CultureInfo.InvariantCulture) * 3_600_000L;
        }

        return total;
    }
}
