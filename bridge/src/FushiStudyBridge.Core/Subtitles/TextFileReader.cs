using System.Text;

namespace FushiStudyBridge.Core;

public sealed class TextReadResult
{
    public string Text { get; init; } = "";

    public string EncodingName { get; init; } = "";

    public string? Error { get; init; }

    public bool Ok => Error == null;
}

/// <summary>
/// 只读文本文件读取（字幕文件）。优先 UTF-8（严格校验），其次 BOM（UTF-16/UTF-32），
/// 再按常见日文/中文/韩文/西文代码页（CP932/936/949/950/1252）顺序尝试，最后回退 Latin-1。
/// 不依赖 NuGet 包；使用 .NET 自带的 CodePagesEncodingProvider（若不可用则跳过代码页分支）。
/// </summary>
public static class TextFileReader
{
    static TextFileReader()
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }
        catch
        {
            // 某些裁剪运行时不含 CodePages；下面的 GetEncoding 会抛 NotSupportedException，已按分支处理。
        }
    }

    public static TextReadResult ReadAllText(string path)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            return Decode(bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or System.Security.SecurityException)
        {
            return new TextReadResult { Error = $"无法读取字幕文件：{ex.Message}" };
        }
    }

    public static TextReadResult Decode(byte[] bytes)
    {
        if (bytes == null || bytes.Length == 0)
        {
            return new TextReadResult { Text = "", EncodingName = "utf-8" };
        }

        // UTF-8 BOM
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            if (TryStrict(new UTF8Encoding(false, true), bytes, 3, bytes.Length - 3, out var text))
            {
                return new TextReadResult { Text = text, EncodingName = "utf-8 (BOM)" };
            }
        }

        // UTF-32 LE/BE BOM
        if (bytes.Length >= 4 && bytes[0] == 0xFF && bytes[1] == 0xFE && bytes[2] == 0x00 && bytes[3] == 0x00)
        {
            if (TryStrict(new UTF32Encoding(false, false, true), bytes, 4, bytes.Length - 4, out var text))
            {
                return new TextReadResult { Text = text, EncodingName = "utf-32le (BOM)" };
            }
        }

        if (bytes.Length >= 4 && bytes[0] == 0x00 && bytes[1] == 0x00 && bytes[2] == 0xFE && bytes[3] == 0xFF)
        {
            if (TryStrict(new UTF32Encoding(true, false, true), bytes, 4, bytes.Length - 4, out var text))
            {
                return new TextReadResult { Text = text, EncodingName = "utf-32be (BOM)" };
            }
        }

        // UTF-16 LE/BE BOM
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            if (TryStrict(new UnicodeEncoding(false, false, true), bytes, 2, bytes.Length - 2, out var text))
            {
                return new TextReadResult { Text = text, EncodingName = "utf-16le (BOM)" };
            }
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            if (TryStrict(new UnicodeEncoding(true, false, true), bytes, 2, bytes.Length - 2, out var text))
            {
                return new TextReadResult { Text = text, EncodingName = "utf-16be (BOM)" };
            }
        }

        // 无 BOM：先严格 UTF-8。
        if (TryStrict(new UTF8Encoding(false, true), bytes, 0, bytes.Length, out var utf8Text))
        {
            return new TextReadResult { Text = utf8Text, EncodingName = "utf-8" };
        }

        // 常见代码页：日文 Shift-JIS → 简体中文 GBK → 韩文 → 繁体中文 → 西文。
        // 全部严格解码后做简单打分（假名/谚文/汉字加分，误判常见的半角片假名垃圾减分），
        // 避免把 GBK 字节按 Shift-JIS 解成一串半角片假名。
        var codePages = new (int CodePage, string Name)[]
        {
            (932, "shift_jis (CP932)"),
            (936, "gbk (CP936)"),
            (949, "euc-kr (CP949)"),
            (950, "big5 (CP950)"),
            (1252, "windows-1252"),
        };

        string? bestText = null;
        var bestName = "";
        var bestScore = int.MinValue;
        foreach (var (codePage, name) in codePages)
        {
            try
            {
                var encoding = Encoding.GetEncoding(codePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
                if (TryStrict(encoding, bytes, 0, bytes.Length, out var text))
                {
                    var score = ScoreDecodedText(text);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestText = text;
                        bestName = name;
                    }
                }
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or DecoderFallbackException)
            {
                // 该代码页不可用或字节不合法，继续尝试下一个。
            }
        }

        if (bestText != null)
        {
            return new TextReadResult { Text = bestText, EncodingName = bestName };
        }

        return new TextReadResult { Text = Encoding.Latin1.GetString(bytes), EncodingName = "iso-8859-1 (fallback)" };
    }

    private static int ScoreDecodedText(string text)
    {
        var score = 0;
        var hangul = 0;
        var han = 0;
        foreach (var ch in text)
        {
            if (ch is >= '\u3040' and <= '\u30FF')
            {
                score += 6; // 平假名/片假名：日文的强信号
            }
            else if (ch is >= '\uFF61' and <= '\uFF9F')
            {
                score -= 10; // 半角片假名：把 GBK 等字节误当 Shift-JIS 时常见的“乱码”
            }
            else if (ch is >= '\uAC00' and <= '\uD7AF')
            {
                hangul++;
                score += 2; // 谚文
            }
            else if (ch is >= '\u4E00' and <= '\u9FFF')
            {
                han++;
                score += 1; // 汉字
            }
            else if (ch is >= '\u3000' and <= '\u303F' or >= '\uFF01' and <= '\uFF60')
            {
                score += 1; // 中日文标点/全角符号
            }
            else if (ch is >= '\u3100' and <= '\u312F' or >= '\u31A0' and <= '\u31BF')
            {
                score -= 6; // 注音符号：把 GBK 按 Big5 解码时常见的误判信号
            }

            if (ch == '\uFFFD')
            {
                score -= 20;
            }
        }

        // 真正的韩文通常整段是谚文；把 GBK 字节按 CP949 解出来的结果常常是
        // “少量谚文 + 混入汉字”的乱码，对混排做惩罚，让简体中文正确落在 CP936。
        if (hangul > 0 && han > 0)
        {
            score -= 6;
        }

        return score;
    }

    private static bool TryStrict(Encoding encoding, byte[] bytes, int offset, int count, out string text)
    {
        try
        {
            text = encoding.GetString(bytes, offset, count);
            return true;
        }
        catch (DecoderFallbackException)
        {
            text = "";
            return false;
        }
        catch (ArgumentException)
        {
            text = "";
            return false;
        }
    }
}
