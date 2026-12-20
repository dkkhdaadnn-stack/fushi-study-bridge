using System.Text;
using FushiStudyBridge.Core;

namespace FushiStudyBridge.Tests;

internal static class ContextTests
{
    public static void Register(List<TestCase> tests)
    {
        tests.Add(new TestCase("Context: exact time match picks prev/current/next", TimeMatch));
        tests.Add(new TestCase("Context: delayed subtitles fall back to nearest text match in a timing gap", TextMatchInGap));
        tests.Add(new TestCase("Context: whitespace/newline/LRM and partial cue text still match", TextNormalization));
        tests.Add(new TestCase("Context: N before/after and boundaries clamp correctly", BeforeAfterCounts));
        tests.Add(new TestCase("Context: duplicate text picks the occurrence nearest to position", DuplicateNearest));
        tests.Add(new TestCase("Context: time match with different text falls back to nearest text match", TimeVsText));
        tests.Add(new TestCase("Context: no match, empty cues, time-fallback", NoMatchAndFallback));
        tests.Add(new TestCase("Context: FormatContext labels and empty behavior", FormatContext));
        tests.Add(new TestCase("Context: real-world-like delayed SRT timeline matches current cue via text", RealSampleLike));
        tests.Add(new TestCase("SubtitleFile: reads SRT/ASS by extension and content, Shift-JIS file, graceful errors, no writes", SubtitleFileBehavior));
    }

    private static IReadOnlyList<SubtitleCue> FiveCues() => new[]
    {
        new SubtitleCue(1000, 2000, "一つ目"),
        new SubtitleCue(3000, 4000, "二つ目"),
        new SubtitleCue(5000, 6000, "三つ目"),
        new SubtitleCue(7000, 8000, "四つ目"),
        new SubtitleCue(9000, 10000, "五つ目"),
    };

    private static async Task TimeMatch()
    {
        await Task.CompletedTask;
        var selection = SubtitleContextResolver.Resolve(FiveCues(), 5500, "三つ目", 1, 1);
        Assert.Equal(2, selection.Index);
        Assert.Equal("time", selection.MatchKind);
        Assert.Equal("三つ目", selection.Current);
        Assert.SequenceEqual(new[] { "二つ目" }, selection.Before);
        Assert.SequenceEqual(new[] { "四つ目" }, selection.After);
        Assert.True(selection.HasContext);

        // 恰好落在 EndMs 上视为区间外（半开区间），但文本匹配仍能找到。
        var atEnd = SubtitleContextResolver.Resolve(FiveCues(), 6000, "三つ目", 1, 1);
        Assert.Equal(2, atEnd.Index);
        Assert.Equal("text", atEnd.MatchKind);
    }

    private static async Task TextMatchInGap()
    {
        await Task.CompletedTask;
        var selection = SubtitleContextResolver.Resolve(FiveCues(), 12400, "三つ目", 1, 1);
        Assert.Equal(2, selection.Index);
        Assert.Equal("text", selection.MatchKind);
        Assert.SequenceEqual(new[] { "二つ目" }, selection.Before);
        Assert.SequenceEqual(new[] { "四つ目" }, selection.After);

        // 4500 位于第 2、3 条之间，同样靠文本匹配。
        var gap = SubtitleContextResolver.Resolve(FiveCues(), 4500, "三つ目", 1, 1);
        Assert.Equal(2, gap.Index);
        Assert.Equal("text", gap.MatchKind);
    }

    private static async Task TextNormalization()
    {
        await Task.CompletedTask;
        var cues = new[]
        {
            new SubtitleCue(1000, 2000, "前"),
            new SubtitleCue(3000, 4000, "三つ\n目"),
            new SubtitleCue(5000, 6000, "後"),
        };

        // 时间命中且去空白后文本一致（CLI 可能用空格连接多行，并带 LRM）。
        var timed = SubtitleContextResolver.Resolve(cues, 3500, "\u200E三つ 目\u200F", 1, 1);
        Assert.Equal(1, timed.Index);
        Assert.Equal("time", timed.MatchKind);
        Assert.SequenceEqual(new[] { "前" }, timed.Before);
        Assert.SequenceEqual(new[] { "後" }, timed.After);

        // 时间不命中，带标签的当前句仍按文本命中。
        var text = SubtitleContextResolver.Resolve(cues, 9000, "<i>三つ</i>目", 1, 1);
        Assert.Equal(1, text.Index);
        Assert.Equal("text", text.MatchKind);

        // CLI 只给出多行 cue 的第一行，也应命中。
        var partialCues = new[]
        {
            new SubtitleCue(1000, 2000, "前"),
            new SubtitleCue(3000, 4000, "この文章\nとても勉強になります"),
            new SubtitleCue(5000, 6000, "後"),
        };
        var partial = SubtitleContextResolver.Resolve(partialCues, 9000, "この文章", 1, 1);
        Assert.Equal(1, partial.Index);
        Assert.Equal("text", partial.MatchKind);

        // 太短的包含关系不算匹配。
        Assert.False(SubtitleContextResolver.IsTextMatch("あいうえおかきくけこ", "あい"));
        Assert.True(SubtitleContextResolver.IsTextMatch("この文章\nとても勉強になります", "この文章"));
        Assert.True(SubtitleContextResolver.IsTextMatch("\u200E同じ 文\u200F", "同じ文"));
        Assert.False(SubtitleContextResolver.IsTextMatch("全く違う", "別の文"));
    }

    private static async Task BeforeAfterCounts()
    {
        await Task.CompletedTask;
        var cues = FiveCues();

        var two = SubtitleContextResolver.Resolve(cues, 5500, "三つ目", 2, 2);
        Assert.SequenceEqual(new[] { "一つ目", "二つ目" }, two.Before);
        Assert.SequenceEqual(new[] { "四つ目", "五つ目" }, two.After);

        var first = SubtitleContextResolver.Resolve(cues, 1500, "一つ目", 1, 1);
        Assert.Empty(first.Before);
        Assert.SequenceEqual(new[] { "二つ目" }, first.After);
        Assert.True(first.HasContext);

        var last = SubtitleContextResolver.Resolve(cues, 9500, "五つ目", 1, 1);
        Assert.SequenceEqual(new[] { "四つ目" }, last.Before);
        Assert.Empty(last.After);

        var zero = SubtitleContextResolver.Resolve(cues, 5500, "三つ目", 0, 0);
        Assert.Equal(2, zero.Index);
        Assert.Equal("time", zero.MatchKind);
        Assert.Empty(zero.Before);
        Assert.Empty(zero.After);
        Assert.False(zero.HasContext);

        var clamped = SubtitleContextResolver.Resolve(cues, 5500, "三つ目", 99, 99);
        Assert.SequenceEqual(new[] { "一つ目", "二つ目" }, clamped.Before);
        Assert.SequenceEqual(new[] { "四つ目", "五つ目" }, clamped.After);
        Assert.Equal(2, clamped.Before.Count);

        var negative = SubtitleContextResolver.Resolve(cues, 5500, "三つ目", -3, -1);
        Assert.Empty(negative.Before);
        Assert.Empty(negative.After);
    }

    private static async Task DuplicateNearest()
    {
        await Task.CompletedTask;
        var cues = new[]
        {
            new SubtitleCue(1000, 2000, "同じ"),
            new SubtitleCue(3000, 4000, "間"),
            new SubtitleCue(5000, 6000, "同じ"),
            new SubtitleCue(7000, 8000, "間2"),
        };

        var timed = SubtitleContextResolver.Resolve(cues, 1100, "同じ", 1, 1);
        Assert.Equal(0, timed.Index);
        Assert.Equal("time", timed.MatchKind);
        Assert.SequenceEqual(new[] { "間" }, timed.After);

        var near = SubtitleContextResolver.Resolve(cues, 6500, "同じ", 1, 1);
        Assert.Equal(2, near.Index);
        Assert.Equal("text", near.MatchKind);
        Assert.SequenceEqual(new[] { "間" }, near.Before);
        Assert.SequenceEqual(new[] { "間2" }, near.After);

        var far = SubtitleContextResolver.Resolve(cues, 25000, "同じ", 1, 1);
        Assert.Equal(2, far.Index);
        Assert.Equal("text", far.MatchKind);
    }

    private static async Task TimeVsText()
    {
        await Task.CompletedTask;
        var cues = new[]
        {
            new SubtitleCue(1000, 2000, "A"),
            new SubtitleCue(3000, 4000, "B"),
            new SubtitleCue(5000, 6000, "A"),
            new SubtitleCue(7000, 8000, "C"),
        };

        // 时间命中 idx=1("B") 但文本不符；文本匹配 idx0 / idx2 中离 3800 最近的是 idx2。
        var selection = SubtitleContextResolver.Resolve(cues, 3800, "A", 1, 1);
        Assert.Equal(2, selection.Index);
        Assert.Equal("text", selection.MatchKind);
        Assert.SequenceEqual(new[] { "B" }, selection.Before);
        Assert.SequenceEqual(new[] { "C" }, selection.After);
    }

    private static async Task NoMatchAndFallback()
    {
        await Task.CompletedTask;
        var none = SubtitleContextResolver.Resolve(FiveCues(), 55000, "存在しない台詞", 1, 1);
        Assert.Equal(-1, none.Index);
        Assert.Equal("none", none.MatchKind);
        Assert.False(none.HasContext);
        Assert.Equal("存在しない台詞", none.Current);

        var empty = SubtitleContextResolver.Resolve(Array.Empty<SubtitleCue>(), 1000, "\u200E現在", 1, 1);
        Assert.Equal(-1, empty.Index);
        Assert.Equal("現在", empty.Current);
        Assert.False(empty.HasContext);

        var nullCues = SubtitleContextResolver.Resolve(null, 1000, null, 1, 1);
        Assert.Equal(-1, nullCues.Index);
        Assert.Equal("", nullCues.Current);

        // 时间命中但文本不符、整份字幕也没有可匹配文本 → 仍用时间命中的位置（time-fallback）。
        var fallbackCues = new[]
        {
            new SubtitleCue(1000, 2000, "別の字幕"),
            new SubtitleCue(3000, 4000, "次"),
        };
        var fallback = SubtitleContextResolver.Resolve(fallbackCues, 1500, "今の文", 1, 1);
        Assert.Equal(0, fallback.Index);
        Assert.Equal("time-fallback", fallback.MatchKind);
        Assert.SequenceEqual(new[] { "次" }, fallback.After);
    }

    private static async Task FormatContext()
    {
        await Task.CompletedTask;
        var selection = SubtitleContextResolver.Resolve(FiveCues(), 5500, "三つ目", 1, 1);
        Assert.Equal("【前文】\n二つ目\n\n【后文】\n四つ目\n\n", SubtitleContextResolver.FormatContext(selection));
        Assert.Equal("", SubtitleContextResolver.FormatContext(null));
        Assert.Equal("", SubtitleContextResolver.FormatContext(SubtitleContextSelection.Empty("x")));

        var onlyAfter = SubtitleContextResolver.Resolve(FiveCues(), 1500, "一つ目", 1, 1);
        Assert.Equal("【后文】\n二つ目\n\n", SubtitleContextResolver.FormatContext(onlyAfter));

        var onlyBefore = SubtitleContextResolver.Resolve(FiveCues(), 9500, "五つ目", 1, 1);
        Assert.Equal("【前文】\n四つ目\n\n", SubtitleContextResolver.FormatContext(onlyBefore));

        var multiple = SubtitleContextResolver.Resolve(FiveCues(), 5500, "三つ目", 2, 2);
        Assert.Equal(
            "【前文】\n一つ目\n二つ目\n\n【后文】\n四つ目\n五つ目\n\n",
            SubtitleContextResolver.FormatContext(multiple));
    }

    private static async Task RealSampleLike()
    {
        await Task.CompletedTask;
        // 模拟实测现象：CLI 的 positionMs 比 SRT 文件时间轴晚约 10 秒（字幕延迟），时间对不上但文本能对上。
        var cues = new[]
        {
            new SubtitleCue(386000, 388000, "前の台詞"),
            new SubtitleCue(392266, 394018, "これはテストの例文です！"),
            new SubtitleCue(395520, 399232, "この文章\nとても勉強になります"),
            new SubtitleCue(407323, 408783, "そうか…"),
        };
        var selection = SubtitleContextResolver.Resolve(cues, 404204, "\u200Eこれはテストの例文です！", 1, 1);
        Assert.Equal(1, selection.Index);
        Assert.Equal("text", selection.MatchKind);
        Assert.SequenceEqual(new[] { "前の台詞" }, selection.Before);
        Assert.SequenceEqual(new[] { "この文章\nとても勉強になります" }, selection.After);

        // 位置推进后当前句换成下一条（仍然是文本匹配）。
        var next = SubtitleContextResolver.Resolve(cues, 409476, "\u200Eこの文章 \u200Eとても勉強になります", 1, 1);
        Assert.Equal(2, next.Index);
        Assert.Equal("text", next.MatchKind);
        Assert.SequenceEqual(new[] { "これはテストの例文です！" }, next.Before);
        Assert.SequenceEqual(new[] { "そうか…" }, next.After);
    }

    private static async Task SubtitleFileBehavior()
    {
        await Task.CompletedTask;
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var temp = TempDir.Create();

        // UTF-8 BOM SRT
        var srtPath = Path.Combine(temp.Path, "sample.srt");
        var srtText = "\uFEFF1\r\n00:00:01,000 --> 00:00:02,000\r\n\u200E最初の台詞\r\n\r\n2\r\n00:00:03,000 --> 00:00:04,000\r\n次の台詞\r\n";
        File.WriteAllText(srtPath, srtText, new UTF8Encoding(false));
        var srtBytesBefore = File.ReadAllBytes(srtPath);
        var srt = SubtitleFile.TryRead(srtPath);
        Assert.True(srt.Ok, srt.Error);
        Assert.Equal("srt", srt.Format);
        Assert.Count(2, srt.Cues);
        Assert.Equal("最初の台詞", srt.Cues[0].Text);
        Assert.Equal(1000L, srt.Cues[0].StartMs);
        Assert.SequenceEqual(srtBytesBefore, File.ReadAllBytes(srtPath), "读取字幕文件不得修改它。");

        // ASS
        var assPath = Path.Combine(temp.Path, "sample.ass");
        File.WriteAllText(assPath, "[Events]\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\nDialogue: 0,0:00:01.00,0:00:02.00,Default,,0,0,0,,{\\i1}ASS の台詞{\\i0}\\N二行目\n", new UTF8Encoding(false));
        var ass = SubtitleFile.TryRead(assPath);
        Assert.True(ass.Ok, ass.Error);
        Assert.Equal("ass", ass.Format);
        Assert.Count(1, ass.Cues);
        Assert.Equal("ASS の台詞\n二行目", ass.Cues[0].Text);

        // 未知扩展名 → 按内容识别 ASS
        var txtPath = Path.Combine(temp.Path, "events.txt");
        File.WriteAllText(txtPath, File.ReadAllText(assPath), new UTF8Encoding(false));
        var byContent = SubtitleFile.TryRead(txtPath);
        Assert.True(byContent.Ok);
        Assert.Equal("ass", byContent.Format);

        // Shift-JIS SRT
        var sjisPath = Path.Combine(temp.Path, "sjis.srt");
        var sjisText = "1\r\n00:00:01,000 --> 00:00:02,000\r\nこんにちは、字幕です。\r\n";
        File.WriteAllBytes(sjisPath, Encoding.GetEncoding(932).GetBytes(sjisText));
        var sjis = SubtitleFile.TryRead(sjisPath);
        Assert.True(sjis.Ok, sjis.Error);
        Assert.Contains("932", sjis.EncodingName);
        Assert.Equal("こんにちは、字幕です。", sjis.Cues[0].Text);

        // 错误路径：不抛异常
        var missing = SubtitleFile.TryRead(Path.Combine(temp.Path, "missing.srt"));
        Assert.False(missing.Ok);
        Assert.NotNull(missing.Error);
        Assert.Empty(missing.Cues);

        var emptyResult = SubtitleFile.TryRead(null);
        Assert.False(emptyResult.Ok);
        Assert.NotNull(emptyResult.Error);

        var garbagePath = Path.Combine(temp.Path, "garbage.srt");
        File.WriteAllText(garbagePath, "nothing here at all", new UTF8Encoding(false));
        var garbage = SubtitleFile.TryRead(garbagePath);
        Assert.False(garbage.Ok);
        Assert.NotNull(garbage.Error);

        var emptyFile = Path.Combine(temp.Path, "empty.srt");
        File.WriteAllText(emptyFile, "", new UTF8Encoding(false));
        var emptyRead = SubtitleFile.TryRead(emptyFile);
        Assert.False(emptyRead.Ok);

        Assert.Equal("srt", SubtitleFile.DetectFormat("x.srt", "[Events]\nDialogue: ..."));
        Assert.Equal("ass", SubtitleFile.DetectFormat("x.ssa", "anything"));
        Assert.Equal("ass", SubtitleFile.DetectFormat("x.unknown", "[Events]\nDialogue: 0,..."));
        Assert.Equal("srt", SubtitleFile.DetectFormat("x.unknown", "1\n00:00:01,000 --> 00:00:02,000\nA"));
    }
}
