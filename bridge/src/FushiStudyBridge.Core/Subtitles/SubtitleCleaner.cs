using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace FushiStudyBridge.Core;

/// <summary>
/// 字幕文本清洗：去掉 LRM/RLM、bidi 嵌入/覆盖/隔离、零宽字符、BOM 等不可见控制符；
/// 规范 CRLF/CR 为 LF、折叠空白、去掉空行；保留日文标点与全角字符（不做 NFKC）。
/// 另提供 SRT 样式标签 / ASS 覆盖标签的剥离，供字幕文件解析与匹配使用。
/// </summary>
public static class SubtitleCleaner
{
    private static readonly Regex AssOverrideRegex = new(@"\{[^{}]*\}", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex SrtBreakRegex = new(@"<\s*br\s*/?\s*>", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex SrtTagRegex = new(
        @"</?\s*(?:i|b|u|s|em|strong|font|span|ruby|rt|rp|p|div|c|v|lang|a)\b[^<>]*>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// 清洗一段字幕/标题。null 或全空白返回空串；多行文本按行 trim 并用 \n 连接。
    /// </summary>
    public static string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        var lines = new List<string>();
        var current = new StringBuilder(text.Length);
        var pendingSpace = false;

        void FlushLine()
        {
            if (current.Length > 0)
            {
                lines.Add(current.ToString());
                current.Clear();
            }

            pendingSpace = false;
        }

        foreach (var ch in text)
        {
            // 各类换行（含 Unicode 行/段分隔符、NEL）→ LF。
            if (ch is '\r' or '\n' or '\u2028' or '\u2029' or '\u0085')
            {
                FlushLine();
                continue;
            }

            if (IsRemovedControl(ch) || char.IsControl(ch))
            {
                continue;
            }

            if (char.IsWhiteSpace(ch))
            {
                // 行首空白丢弃；行内连续空白折叠成一个半角空格；行尾空白在 FlushLine 时自然丢弃。
                if (current.Length > 0)
                {
                    pendingSpace = true;
                }

                continue;
            }

            if (pendingSpace)
            {
                current.Append(' ');
                pendingSpace = false;
            }

            current.Append(ch);
        }

        FlushLine();
        return string.Join("\n", lines);
    }

    /// <summary>是否为需要静默移除的不可见格式/控制字符（不包含换行与空白）。</summary>
    public static bool IsRemovedControl(char ch)
    {
        return ch switch
        {
            '\u200B' or '\u200C' or '\u200D' or '\u200E' or '\u200F' => true, // ZWSP/ZWNJ/ZWJ/LRM/RLM
            >= '\u202A' and <= '\u202E' => true, // LRE/RLE/PDF/LRO/RLO
            '\u2060' or '\u2061' or '\u2062' or '\u2063' or '\u2064' => true, // word joiner / invisible operators
            >= '\u2066' and <= '\u206F' => true, // bidi isolates / deprecated format chars
            '\uFEFF' => true, // BOM / ZWNBSP
            '\u00AD' => true, // soft hyphen
            '\u034F' => true, // combining grapheme joiner
            '\u061C' => true, // Arabic letter mark
            '\u180E' => true, // Mongolian vowel separator
            >= '\uFFF9' and <= '\uFFFB' => true, // interlinear annotation anchors
            _ => false,
        };
    }

    /// <summary>剥离 SRT/WebVTT 常见样式标签与 HTML 实体，处理 {\an8} 与 &lt;br&gt;，再清洗。</summary>
    public static string StripSrtText(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return "";
        }

        var s = AssOverrideRegex.Replace(raw, "");
        s = SrtBreakRegex.Replace(s, "\n");
        s = SrtTagRegex.Replace(s, "");
        s = WebUtility.HtmlDecode(s);
        return Clean(s);
    }

    /// <summary>剥离 ASS/SSA 覆盖标签（{\...} 等）并解释 \N、\n、\h，再清洗。</summary>
    public static string StripAssText(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return "";
        }

        var s = AssOverrideRegex.Replace(raw, "");
        s = s.Replace("\\N", "\n", StringComparison.Ordinal)
            .Replace("\\n", " ", StringComparison.Ordinal)
            .Replace("\\h", " ", StringComparison.Ordinal);
        return Clean(s);
    }

    /// <summary>同时处理 SRT 与 ASS 标记（用于 CLI cue 与文件字幕的宽松匹配）。</summary>
    public static string StripSubtitlesMarkup(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return "";
        }

        var s = AssOverrideRegex.Replace(raw, "");
        s = s.Replace("\\N", "\n", StringComparison.Ordinal)
            .Replace("\\n", " ", StringComparison.Ordinal)
            .Replace("\\h", " ", StringComparison.Ordinal);
        s = SrtBreakRegex.Replace(s, "\n");
        s = SrtTagRegex.Replace(s, "");
        s = WebUtility.HtmlDecode(s);
        return Clean(s);
    }

    /// <summary>匹配用规范化：去掉标记、全部空白与不可见控制符。保留文字与标点。</summary>
    public static string NormalizeForMatch(string? text)
    {
        var cleaned = StripSubtitlesMarkup(text);
        if (cleaned.Length == 0)
        {
            return "";
        }

        var sb = new StringBuilder(cleaned.Length);
        foreach (var ch in cleaned)
        {
            if (char.IsWhiteSpace(ch) || char.IsControl(ch) || IsRemovedControl(ch))
            {
                continue;
            }

            sb.Append(ch);
        }

        return sb.ToString();
    }
}
