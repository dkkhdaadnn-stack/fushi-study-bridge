using System.Text;
using FushiStudyBridge.Core;

namespace FushiStudyBridge.Tests;

internal static class SubtitleCleanerTests
{
    public static void Register(List<TestCase> tests)
    {
        tests.Add(new TestCase("Cleaner: removes LRM/RLM, bidi overrides, isolates, BOM, zero-width controls", RemovesInvisible));
        tests.Add(new TestCase("Cleaner: preserves Japanese punctuation and full-width characters (no NFKC)", PreservesPunctuation));
        tests.Add(new TestCase("Cleaner: normalizes CRLF/CR/Unicode newlines and collapses whitespace per line", NormalizesWhitespace));
        tests.Add(new TestCase("Cleaner: null/empty/control-only inputs return empty string", EmptyInputs));
        tests.Add(new TestCase("Cleaner: strips SRT tags, <br>, entities and ASS overrides", StripsMarkup));
        tests.Add(new TestCase("Cleaner: NormalizeForMatch ignores markup and all whitespace", NormalizeForMatch));
    }

    private static async Task RemovesInvisible()
    {
        await Task.CompletedTask;
        var raw = "\u200Eなぜ ここに来た？\u200F\u202A\u202B\u202C\u202D\u202E\uFEFF\u200B";
        Assert.Equal("なぜ ここに来た？", SubtitleCleaner.Clean(raw));
        Assert.Equal("これはテストの例文です！", SubtitleCleaner.Clean("\u200Eこれはテストの例文です！"));
        Assert.Equal("前後", SubtitleCleaner.Clean("前\u200E後"));
        Assert.Equal("前後", SubtitleCleaner.Clean("前\u200B\u200C\u200D\u2060後"));
        Assert.Equal("AB", SubtitleCleaner.Clean("\u2066A\u2069\u061C\u00ADB"));
        Assert.Equal("AB", SubtitleCleaner.Clean("\u034F\u180E\uFFF9A\uFFFA\uFFFB\u202EB"));
        Assert.Equal("", SubtitleCleaner.Clean("\u200E\u200F\u202A\u202E\uFEFF \u3000\t\r\n"));
    }

    private static async Task PreservesPunctuation()
    {
        await Task.CompletedTask;
        const string japanese = "「本当に？」…！？、。・〜～ー（）【】『』";
        Assert.Equal(japanese, SubtitleCleaner.Clean(japanese));
        const string fullWidth = "ＡＢＣ１２３！？";
        Assert.Equal(fullWidth, SubtitleCleaner.Clean(fullWidth));
        const string mixed = "“超直感”による『回避』、マジか…！";
        Assert.Equal(mixed, SubtitleCleaner.Clean(mixed));
    }

    private static async Task NormalizesWhitespace()
    {
        await Task.CompletedTask;
        var raw = "  一行目  \r\n\t二行目\u3000\u3000です\t\r\n\r\n  三行目\u00A0です \r";
        Assert.Equal("一行目\n二行目 です\n三行目 です", SubtitleCleaner.Clean(raw));
        Assert.Equal("A B", SubtitleCleaner.Clean("A\t\u3000\u00A0 B"));
        Assert.Equal("A\nB\nC", SubtitleCleaner.Clean("A\rB\nC"));
        Assert.Equal("A\nB\nC", SubtitleCleaner.Clean("A\u2028B\u2029C"));
        Assert.Equal("A\nB", SubtitleCleaner.Clean("A\u0085B"));
        Assert.Equal("A\nB", SubtitleCleaner.Clean("A\n\n\nB"));
        Assert.Equal("word1 word2", SubtitleCleaner.Clean("word1   \t  word2"));
        Assert.Equal("A\nB", SubtitleCleaner.Clean("  A  \n\n  \n B  "));
    }

    private static async Task EmptyInputs()
    {
        await Task.CompletedTask;
        Assert.Equal("", SubtitleCleaner.Clean(null));
        Assert.Equal("", SubtitleCleaner.Clean(""));
        Assert.Equal("", SubtitleCleaner.Clean("   \t\r\n\u3000 "));
        Assert.Equal("", SubtitleCleaner.Clean("\u200E\uFEFF\u202B"));
        Assert.Equal("AB", SubtitleCleaner.Clean("A\u0000B"));
        Assert.Equal("AB", SubtitleCleaner.Clean("A\u0007\u001FB"));
    }

    private static async Task StripsMarkup()
    {
        await Task.CompletedTask;
        var srt = "<i>斜体</i> <font color=\"#ff0\">黄色</font>{\\an8}<br>次行 &amp; &lt;tag&gt;";
        Assert.Equal("斜体 黄色\n次行 & <tag>", SubtitleCleaner.StripSrtText(srt));
        Assert.Equal("一行目\n二行目", SubtitleCleaner.StripSrtText("<b>一行目</b><br/>二行目"));
        Assert.Equal("<i>literal</i>", SubtitleCleaner.StripSrtText("&lt;i&gt;literal&lt;/i&gt;"));
        Assert.Equal("通常の文 < 3 です", SubtitleCleaner.StripSrtText("通常の文 < 3 です"));

        var ass = "{\\an8}{\\i1}斜体{\\i0} と {\\k20}カラオケ\\N二行目\\n続き\\h空白";
        Assert.Equal("斜体 と カラオケ\n二行目 続き 空白", SubtitleCleaner.StripAssText(ass));
        Assert.Equal("位置指定済み", SubtitleCleaner.StripAssText("{\\pos(10,20)\\fad(200,200)}位置指定済み"));
        Assert.Equal("通常の文", SubtitleCleaner.StripAssText("通常の文 {波括弧}"));
    }

    private static async Task NormalizeForMatch()
    {
        await Task.CompletedTask;
        Assert.Equal(
            "この文章とても勉強になります",
            SubtitleCleaner.NormalizeForMatch("<i>この文章</i>\nとても\u200E勉強になります"));
        Assert.Equal("", SubtitleCleaner.NormalizeForMatch(" \r\n\u200E "));
        Assert.Equal("テスト！？", SubtitleCleaner.NormalizeForMatch("テスト ！？"));
    }
}

internal static class SrtParserTests
{
    public static void Register(List<TestCase> tests)
    {
        tests.Add(new TestCase("SRT: BOM + CRLF + styles + multi-line + entity decoding", BasicParsing));
        tests.Add(new TestCase("SRT: timestamp fractions (1/2/3 digits) and hour/minute forms", TimestampFractions));
        tests.Add(new TestCase("SRT: missing indices and missing blank lines are tolerated", MissingIndicesAndBlankLines));
        tests.Add(new TestCase("SRT: numeric dialogue lines are preserved; index lines are not swallowed", NumericDialogue));
        tests.Add(new TestCase("SRT: malformed blocks and empty cues are skipped", MalformedBlocks));
        tests.Add(new TestCase("SRT: CR-only line endings and no trailing newline", CrOnlyAndNoTrailingNewline));
    }

    private static async Task BasicParsing()
    {
        await Task.CompletedTask;
        var content = "\uFEFF1\r\n00:00:01,000 --> 00:00:03,500\r\n<i>一行目</i>\r\n二行目\r\n\r\n"
                      + "2\r\n00:00:04.250 --> 00:00:06.000 X1:100 X2:200\r\n{\\an8}<font color=\"#fff\">色</font> &amp; 続き\r\n";
        var cues = SrtParser.Parse(content);
        Assert.Count(2, cues);
        Assert.Equal(1000L, cues[0].StartMs);
        Assert.Equal(3500L, cues[0].EndMs);
        Assert.Equal("一行目\n二行目", cues[0].Text);
        Assert.Equal(4250L, cues[1].StartMs);
        Assert.Equal(6000L, cues[1].EndMs);
        Assert.Equal("色 & 続き", cues[1].Text);

        Assert.Empty(SrtParser.Parse(null));
        Assert.Empty(SrtParser.Parse(""));
        Assert.Empty(SrtParser.Parse("not a subtitle at all\njust text"));
    }

    private static async Task TimestampFractions()
    {
        await Task.CompletedTask;
        var cues = SrtParser.Parse("1\n00:00:01,5 --> 00:00:02,05\nA\n\n2\n0:01:02,003 --> 0:01:03,9\nB\n");
        Assert.Count(2, cues);
        Assert.Equal(1500L, cues[0].StartMs);
        Assert.Equal(2050L, cues[0].EndMs);
        Assert.Equal(62003L, cues[1].StartMs);
        Assert.Equal(63900L, cues[1].EndMs);

        var longCue = SrtParser.Parse("1\n01:02:03,004 --> 01:02:04,500\n長い\n");
        Assert.Count(1, longCue);
        Assert.Equal(3723004L, longCue[0].StartMs);
        Assert.Equal(3724500L, longCue[0].EndMs);
    }

    private static async Task MissingIndicesAndBlankLines()
    {
        await Task.CompletedTask;
        var withoutIndices = "00:00:01,000 --> 00:00:02,000\n甲\n00:00:03,000 --> 00:00:04,000\n乙";
        var cues = SrtParser.Parse(withoutIndices);
        Assert.Count(2, cues);
        Assert.Equal("甲", cues[0].Text);
        Assert.Equal("乙", cues[1].Text);

        var indexedNoBlank = "1\n00:00:01,000 --> 00:00:02,000\n甲\n2\n00:00:03,000 --> 00:00:04,000\n乙\n";
        var cues2 = SrtParser.Parse(indexedNoBlank);
        Assert.Count(2, cues2);
        Assert.Equal("甲", cues2[0].Text);
        Assert.Equal("乙", cues2[1].Text);

        var multiNoBlank = "1\n00:00:01,000 --> 00:00:02,000\n一行目\n二行目\n2\n00:00:03,000 --> 00:00:04,000\n次の句\n";
        var cues3 = SrtParser.Parse(multiNoBlank);
        Assert.Count(2, cues3);
        Assert.Equal("一行目\n二行目", cues3[0].Text);
        Assert.Equal("次の句", cues3[1].Text);
    }

    private static async Task NumericDialogue()
    {
        await Task.CompletedTask;
        var content = "1\n00:00:01,000 --> 00:00:02,000\n1\n2\n3\n\n2\n00:00:03,000 --> 00:00:04,000\n次\n";
        var cues = SrtParser.Parse(content);
        Assert.Count(2, cues);
        Assert.Equal("1\n2\n3", cues[0].Text);
        Assert.Equal("次", cues[1].Text);
    }

    private static async Task MalformedBlocks()
    {
        await Task.CompletedTask;
        var content = "garbage\n\n1\nnot-a-timing\nignored\n\n2\n00:00:01,000 --> 00:00:02,000\n<i> </i>\n\n"
                      + "3\n00:00:03,000 --> 00:00:04,000\n有効\n\n4\n00:00:05,000 --> bad\n無効\n";
        var cues = SrtParser.Parse(content);
        Assert.Count(1, cues);
        Assert.Equal("有効", cues[0].Text);
        Assert.Equal(3000L, cues[0].StartMs);
    }

    private static async Task CrOnlyAndNoTrailingNewline()
    {
        await Task.CompletedTask;
        var content = "1\r00:00:01,000 --> 00:00:02,000\r一行目\r二行目\r\r2\r00:00:03,000 --> 00:00:04,000\r最後";
        var cues = SrtParser.Parse(content);
        Assert.Count(2, cues);
        Assert.Equal("一行目\n二行目", cues[0].Text);
        Assert.Equal("最後", cues[1].Text);
    }
}

internal static class AssParserTests
{
    public static void Register(List<TestCase> tests)
    {
        tests.Add(new TestCase("ASS: Events/Format/Dialogue with styles, commas, comments, escapes", BasicAssParsing));
        tests.Add(new TestCase("ASS: SSA Marked=0 format and alternate field order", SsaAndAlternateFormat));
        tests.Add(new TestCase("ASS: centisecond/millisecond timestamps and malformed lines", TimestampsAndMalformed));
        tests.Add(new TestCase("ASS: no [Events] / only comments / empty text yield no cues", NoEventsOrEmpty));
    }

    private static async Task BasicAssParsing()
    {
        await Task.CompletedTask;
        var content = "\uFEFF[Script Info]\r\nTitle: Test\r\nScriptType: v4.00+\r\n\r\n"
                      + "[V4+ Styles]\r\nFormat: Name, Fontname, Fontsize\r\nStyle: Default,Arial,20\r\n\r\n"
                      + "[Events]\r\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\r\n"
                      + "Dialogue: 0,0:00:01.00,0:00:03.50,Default,,0,0,0,,{\\an8}{\\i1}一行目{\\i0}\\N二行目\r\n"
                      + "Comment: 0,0:00:03.50,0:00:04.00,Default,,0,0,0,,コメント\r\n"
                      + "Dialogue: 0,0:00:05.20,0:00:06.00,Default,,0,0,0,,a,b、{\\k20}カラオケ\\n続き\r\n";
        var cues = AssParser.Parse(content);
        Assert.Count(2, cues);
        Assert.Equal(1000L, cues[0].StartMs);
        Assert.Equal(3500L, cues[0].EndMs);
        Assert.Equal("一行目\n二行目", cues[0].Text);
        Assert.Equal(5200L, cues[1].StartMs);
        Assert.Equal(6000L, cues[1].EndMs);
        Assert.Equal("a,b、カラオケ 続き", cues[1].Text);
    }

    private static async Task SsaAndAlternateFormat()
    {
        await Task.CompletedTask;
        var content = "[Events]\n"
                      + "Format: Marked, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\n"
                      + "Dialogue: Marked=0,0:00:10.00,0:00:11.50,Default,,0000,0000,0000,,{\\pos(10,20)}SSA 形式, カンマ含み\n"
                      + "Format: End, Start, Text, Style\n"
                      + "Dialogue: 0:00:21.00,0:00:20.00,並び替えの本文,Default\n";
        var cues = AssParser.Parse(content);
        Assert.Count(2, cues);
        Assert.Equal(10000L, cues[0].StartMs);
        Assert.Equal(11500L, cues[0].EndMs);
        Assert.Equal("SSA 形式, カンマ含み", cues[0].Text);
        Assert.Equal(20000L, cues[1].StartMs);
        Assert.Equal(21000L, cues[1].EndMs);
        Assert.Equal("並び替えの本文", cues[1].Text);
    }

    private static async Task TimestampsAndMalformed()
    {
        await Task.CompletedTask;
        var content = "[Events]\n"
                      + "Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\n"
                      + "Dialogue: 0,0:00:01.5,0:00:01.05,Default,,0,0,0,,端数テスト\n"
                      + "Dialogue: 0,0:00:01.005,0:00:02.00,Default,,0,0,0,,ミリ秒\n"
                      + "Dialogue: 0,bad,0:00:02.00,Default,,0,0,0,,不正時刻\n"
                      + "Dialogue: 0,0:00:03.00,0:00:04.00,Default,,0,0,0,,{\\i1}   {\\i0}\n"
                      + "Dialogue: 0,0:00:05.00,0:00:06.00,Default,,0,0\n"
                      + "Comment: 0,0:00:06.00,0:00:07.00,Default,,0,0,0,,コメントだけ\n";
        var cues = AssParser.Parse(content);
        Assert.Count(2, cues);
        Assert.Equal(1500L, cues[0].StartMs);
        Assert.Equal(1050L, cues[0].EndMs);
        Assert.Equal("端数テスト", cues[0].Text);
        Assert.Equal(1005L, cues[1].StartMs);
        Assert.Equal(2000L, cues[1].EndMs);
        Assert.Equal("ミリ秒", cues[1].Text);
    }

    private static async Task NoEventsOrEmpty()
    {
        await Task.CompletedTask;
        Assert.Empty(AssParser.Parse(null));
        Assert.Empty(AssParser.Parse(""));
        Assert.Empty(AssParser.Parse("[Script Info]\nTitle: X\n\n[V4+ Styles]\nFormat: Name\nStyle: Default\n"));
        Assert.Empty(AssParser.Parse("[Events]\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\nComment: 0,0:00:01.00,0:00:02.00,Default,,0,0,0,,comment\n"));
        var result = AssParser.Parse("[Events]\r\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\r\nDialogue: 0,0:00:00.00,0:00:01.00,Default,,0,0,0,,{\\an8}\\N\r\n");
        Assert.Empty(result);
    }
}

internal static class TextFileReaderTests
{
    public static void Register(List<TestCase> tests)
    {
        tests.Add(new TestCase("Encoding: UTF-8 BOM, UTF-8 no BOM, UTF-16 LE/BE, UTF-32 BOM", UnicodeEncodings));
        tests.Add(new TestCase("Encoding: Shift-JIS and GBK legacy subtitles decode correctly (scored heuristic)", LegacyEncodings));
        tests.Add(new TestCase("Encoding: Windows-1252 fallback; missing file returns error without throwing", WesternAndMissingFile));
    }

    private static async Task UnicodeEncodings()
    {
        await Task.CompletedTask;
        const string text = "日本語の字幕「テスト」";

        var utf8Bom = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(new UTF8Encoding(false).GetBytes(text)).ToArray();
        var r1 = TextFileReader.Decode(utf8Bom);
        Assert.True(r1.Ok);
        Assert.Equal(text, r1.Text);
        Assert.Contains("utf-8", r1.EncodingName);

        var utf8 = new UTF8Encoding(false).GetBytes(text);
        var r2 = TextFileReader.Decode(utf8);
        Assert.Equal(text, r2.Text);
        Assert.Equal("utf-8", r2.EncodingName);

        var utf16le = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(text)).ToArray();
        var r3 = TextFileReader.Decode(utf16le);
        Assert.Equal(text, r3.Text);
        Assert.Contains("utf-16le", r3.EncodingName);

        var utf16be = Encoding.BigEndianUnicode.GetPreamble().Concat(Encoding.BigEndianUnicode.GetBytes(text)).ToArray();
        var r4 = TextFileReader.Decode(utf16be);
        Assert.Equal(text, r4.Text);
        Assert.Contains("utf-16be", r4.EncodingName);

        var utf32le = Encoding.UTF32.GetPreamble().Concat(Encoding.UTF32.GetBytes(text)).ToArray();
        var r5 = TextFileReader.Decode(utf32le);
        Assert.Equal(text, r5.Text);
        Assert.Contains("utf-32le", r5.EncodingName);

        var utf32be = new UTF32Encoding(true, true).GetPreamble().Concat(new UTF32Encoding(true, false).GetBytes(text)).ToArray();
        var r6 = TextFileReader.Decode(utf32be);
        Assert.Equal(text, r6.Text);
        Assert.Contains("utf-32be", r6.EncodingName);
    }

    private static async Task LegacyEncodings()
    {
        await Task.CompletedTask;
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        // "こんにちは" 的 Shift-JIS 字节。
        var sjisBytes = new byte[] { 0x82, 0xB1, 0x82, 0xF1, 0x82, 0xC9, 0x82, 0xBF, 0x82, 0xCD };
        var sjis = TextFileReader.Decode(sjisBytes);
        Assert.True(sjis.Ok);
        Assert.Equal("こんにちは", sjis.Text);
        Assert.Contains("932", sjis.EncodingName);

        // "你好，世界" 的 GBK 字节：按 Shift-JIS 严格解码会变成半角片假名乱码，打分应选中 GBK。
        var gbkBytes = new byte[] { 0xC4, 0xE3, 0xBA, 0xC3, 0xA3, 0xAC, 0xCA, 0xC0, 0xBD, 0xE7 };
        var gbk = TextFileReader.Decode(gbkBytes);
        Assert.True(gbk.Ok);
        Assert.Equal("你好，世界", gbk.Text);
        Assert.Contains("936", gbk.EncodingName);

        var koreanBytes = Encoding.GetEncoding(949).GetBytes("안녕하세요");
        var korean = TextFileReader.Decode(koreanBytes);
        Assert.Equal("안녕하세요", korean.Text);
        Assert.Contains("949", korean.EncodingName);
    }

    private static async Task WesternAndMissingFile()
    {
        await Task.CompletedTask;
        var latin = new byte[] { (byte)'c', (byte)'a', (byte)'f', 0xE9, (byte)' ', (byte)'n', (byte)'o', 0xEB, (byte)'l' };
        var result = TextFileReader.Decode(latin);
        Assert.True(result.Ok);
        Assert.Equal("café noël", result.Text);

        using var temp = TempDir.Create();
        var missing = TextFileReader.ReadAllText(Path.Combine(temp.Path, "nope.srt"));
        Assert.False(missing.Ok);
        Assert.NotNull(missing.Error);
        Assert.Equal("", missing.Text);

        var empty = TextFileReader.Decode(Array.Empty<byte>());
        Assert.True(empty.Ok);
        Assert.Equal("", empty.Text);
    }
}
