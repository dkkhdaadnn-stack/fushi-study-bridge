using FushiStudyBridge.Core;

namespace FushiStudyBridge.Tests;

internal static class PromptBuilderTests
{
    public static void Register(List<TestCase> tests)
    {
        tests.Add(new TestCase("Prompt: default template with context renders all placeholders naturally", DefaultWithContext));
        tests.Add(new TestCase("Prompt: current mode / includeContext=false omit context and clean blank lines", CurrentModeOmitsContext));
        tests.Add(new TestCase("Prompt: custom template, unknown placeholder, single-pass replacement", CustomTemplateAndSinglePass));
        tests.Add(new TestCase("Prompt: CRLF template, trailing spaces and extra blank lines are cleaned", BlankLineCleanup));
        tests.Add(new TestCase("Prompt: empty template falls back to default; title/cue cleaned", EmptyTemplateAndCleaning));
        tests.Add(new TestCase("Prompt: long context is truncated under 12000 chars with instructions intact", LongContextTruncated));
        tests.Add(new TestCase("Prompt: long cue / huge template capped safely at 12000 chars", LongCueAndTemplateCapped));
        tests.Add(new TestCase("Prompt: SafeTruncate never splits surrogate pairs and prefers newline boundaries", SafeTruncateSurrogates));
        tests.Add(new TestCase("Prompt: timestamp and position formatting", PositionFormatting));
        tests.Add(new TestCase("Prompt: context without neighbours still yields a natural prompt", ContextWithoutNeighbours));
    }

    private static SubtitleContextSelection SampleContext() => new()
    {
        Index = 1,
        Current = "今の文",
        Before = new[] { "前の文" },
        After = new[] { "後の文" },
        MatchKind = "time",
    };

    private static PromptRequest DefaultRequest() => new()
    {
        Title = "作品 S01E02",
        Cue = "今の文",
        PositionMs = 404204,
        DurationMs = 1450954,
        RequestedMode = BridgePromptMode.Context,
        IncludeContext = true,
        Context = SampleContext(),
    };

    private static async Task DefaultWithContext()
    {
        await Task.CompletedTask;
        var result = PromptBuilder.Build(DefaultRequest());
        Assert.Equal("context", result.Mode);
        Assert.True(result.ContextIncluded);
        Assert.Equal(1, result.BeforeCount);
        Assert.Equal(1, result.AfterCount);
        Assert.False(result.Truncated);
        Assert.Contains("你是一位细致、耐心的日语精读老师", result.Text);
        Assert.Contains("作品：作品 S01E02", result.Text);
        Assert.Contains("播放位置：00:06:44 / 00:24:10", result.Text);
        Assert.Contains("【前文】\n前の文\n\n【后文】\n後の文\n\n【当前句】\n今の文", result.Text);
        Assert.Contains("自然翻译", result.Text);
        Assert.Contains("语法拆解", result.Text);
        Assert.Contains("重点词汇与表达", result.Text);
        Assert.Contains("易错点与语感", result.Text);
        Assert.Contains("同类例句", result.Text);
        Assert.DoesNotContain("{{", result.Text);
        Assert.DoesNotContain("\n\n\n", result.Text);
        Assert.Equal(result.Text.Trim(), result.Text);
        Assert.True(result.Text.Length < 2000);
    }

    private static async Task CurrentModeOmitsContext()
    {
        await Task.CompletedTask;
        var current = DefaultRequest();
        var resultCurrent = PromptBuilder.Build(new PromptRequest
        {
            Title = current.Title,
            Cue = current.Cue,
            PositionMs = current.PositionMs,
            DurationMs = current.DurationMs,
            RequestedMode = BridgePromptMode.Current,
            IncludeContext = true,
            Context = SampleContext(),
        });
        Assert.Equal("current", resultCurrent.Mode);
        Assert.False(resultCurrent.ContextIncluded);
        Assert.Equal(0, resultCurrent.BeforeCount);
        Assert.Equal(0, resultCurrent.AfterCount);
        Assert.DoesNotContain("前の文", resultCurrent.Text);
        Assert.DoesNotContain("後の文", resultCurrent.Text);
        Assert.DoesNotContain("【前文】", resultCurrent.Text);
        Assert.DoesNotContain("【后文】", resultCurrent.Text);
        Assert.Contains("【当前句】\n今の文", resultCurrent.Text);
        Assert.DoesNotContain("\n\n\n", resultCurrent.Text);
        Assert.Contains("播放位置：00:06:44 / 00:24:10\n\n【当前句】", resultCurrent.Text);

        var includeContextFalse = PromptBuilder.Build(new PromptRequest
        {
            Title = current.Title,
            Cue = current.Cue,
            PositionMs = current.PositionMs,
            DurationMs = current.DurationMs,
            RequestedMode = BridgePromptMode.Context,
            IncludeContext = false,
            Context = SampleContext(),
        });
        Assert.Equal("current", includeContextFalse.Mode, "includeContext=false 时带上下文热键也应按 current 处理。");
        Assert.False(includeContextFalse.ContextIncluded);
        Assert.DoesNotContain("前の文", includeContextFalse.Text);
        Assert.Contains("【当前句】\n今の文", includeContextFalse.Text);
    }

    private static async Task CustomTemplateAndSinglePass()
    {
        await Task.CompletedTask;
        var request = new PromptRequest
        {
            Template = "T={{title}}|C={{cue}}|P={{position}}|X={{unknown}}|CTX={{context}}",
            Title = "作品",
            Cue = "台詞",
            PositionMs = 1000,
            DurationMs = 0,
            RequestedMode = BridgePromptMode.Context,
            IncludeContext = true,
            Context = new SubtitleContextSelection { Before = new[] { "前" }, MatchKind = "time" },
        };
        var result = PromptBuilder.Build(request);
        Assert.Equal("T=作品|C=台詞|P=00:00:01|X={{unknown}}|CTX=【前文】\n前", result.Text);
        Assert.True(result.ContextIncluded);
        Assert.Equal(1, result.BeforeCount);

        // cue 中出现的占位符与 $ 替换模式不得被二次展开。
        var tricky = PromptBuilder.Build(new PromptRequest
        {
            Template = "A={{cue}} B={{title}}",
            Title = "題名",
            Cue = "literal {{title}} and {{context}} and $1 $&",
            RequestedMode = BridgePromptMode.Current,
        });
        Assert.Equal("A=literal {{title}} and {{context}} and $1 $& B=題名", tricky.Text);
        Assert.DoesNotContain("題名 and", tricky.Text.Replace("B=題名", ""));
        Assert.Contains("literal {{title}}", tricky.Text);
        Assert.Contains("{{context}}", tricky.Text);
    }

    private static async Task BlankLineCleanup()
    {
        await Task.CompletedTask;
        var template = "行1  \r\n\r\n\r\n\r\n{{cue}}   \r\n\r\n\r\n行3\t \r\n";
        var result = PromptBuilder.Build(new PromptRequest
        {
            Template = template,
            Cue = "台詞",
            RequestedMode = BridgePromptMode.Current,
        });
        Assert.Equal("行1\n\n台詞\n\n行3", result.Text);
        Assert.DoesNotContain("\r", result.Text);
    }

    private static async Task EmptyTemplateAndCleaning()
    {
        await Task.CompletedTask;
        var empty = PromptBuilder.Build(new PromptRequest
        {
            Template = "",
            Title = "\u200E作品\u200F",
            Cue = "\u200E「本当に？」…！？\u200F",
            RequestedMode = BridgePromptMode.Current,
        });
        Assert.Contains("作品：作品\n", empty.Text);
        Assert.Contains("【当前句】\n「本当に？」…！？", empty.Text);
        Assert.DoesNotContain("\u200E", empty.Text);
        Assert.Contains("日语精读老师", empty.Text);
        Assert.True(empty.Text.Length > 100);

        var whitespace = PromptBuilder.Build(new PromptRequest { Template = "   \r\n  ", Cue = "x", RequestedMode = BridgePromptMode.Current });
        Assert.Contains("日语精读老师", whitespace.Text);
    }

    private static async Task LongContextTruncated()
    {
        await Task.CompletedTask;
        var before = Enumerable.Range(0, 12).Select(i => "前" + i + "：" + new string('あ', 600)).ToList();
        var after = Enumerable.Range(0, 12).Select(i => "後" + i + "：" + new string('い', 600)).ToList();
        var result = PromptBuilder.Build(new PromptRequest
        {
            Title = "長い作品",
            Cue = "今の文",
            PositionMs = 1234567,
            DurationMs = 2345678,
            RequestedMode = BridgePromptMode.Context,
            IncludeContext = true,
            Context = new SubtitleContextSelection { Before = before, After = after, MatchKind = "text" },
        });

        Assert.True(result.Text.Length <= PromptBuilder.MaxPromptChars, $"提示词长度 {result.Text.Length} 应 ≤ 12000。");
        Assert.True(result.Truncated, "应标记 Truncated。");
        Assert.True(result.ContextIncluded);
        Assert.Contains("已截断", result.Text);
        Assert.Contains("【当前句】\n今の文", result.Text);
        Assert.Contains("同类例句", result.Text, "截断上下文后，讲解要求应仍然保留。");
        Assert.Contains("作品：長い作品", result.Text);
        Assert.DoesNotContain("\n\n\n", result.Text);
        AssertNoLoneSurrogates(result.Text);

        // 上下文预算不超过 6000 字符左右，不应把整份上下文原样塞入。
        Assert.True(result.Text.Length < 9000, $"实际长度 {result.Text.Length} 应明显小于总上限。");
    }

    private static async Task LongCueAndTemplateCapped()
    {
        await Task.CompletedTask;
        var longCue = string.Concat(Enumerable.Repeat("あ😀い", 5000)); // 20000 chars，包含代理对
        var result = PromptBuilder.Build(new PromptRequest
        {
            Title = new string('題', 500),
            Cue = longCue,
            PositionMs = 1000,
            RequestedMode = BridgePromptMode.Current,
        });
        Assert.True(result.Text.Length <= PromptBuilder.MaxPromptChars, $"长度 {result.Text.Length} 应 ≤ 12000。");
        Assert.True(result.Truncated);
        Assert.Contains("当前句过长，已截断", result.Text);
        Assert.Contains("同类例句", result.Text);
        AssertNoLoneSurrogates(result.Text);

        var hugeTemplate = new string('文', 15000) + "\n{{cue}}";
        var huge = PromptBuilder.Build(new PromptRequest
        {
            Template = hugeTemplate,
            Cue = "台詞",
            RequestedMode = BridgePromptMode.Current,
        });
        Assert.Equal(PromptBuilder.MaxPromptChars, huge.Text.Length);
        Assert.True(huge.Truncated);
        Assert.Contains("提示词过长，已截断", huge.Text);
        AssertNoLoneSurrogates(huge.Text);
    }

    private static async Task SafeTruncateSurrogates()
    {
        await Task.CompletedTask;
        const string emoji = "あ😀い";
        var truncated = PromptBuilder.SafeTruncate(emoji, 3, "…", preferNewline: false, out var was);
        Assert.True(was);
        Assert.True(truncated.Length <= 3);
        AssertNoLoneSurrogates(truncated);

        var untouched = PromptBuilder.SafeTruncate(emoji, 4, "…", preferNewline: false, out var was2);
        Assert.False(was2);
        Assert.Equal(emoji, untouched);

        var zero = PromptBuilder.SafeTruncate("abc", 0, "…", preferNewline: false, out var was3);
        Assert.Equal("", zero);
        Assert.True(was3);

        var newlineCut = PromptBuilder.SafeTruncate("abcdef\nghijkl", 8, "…", preferNewline: true, out var was4);
        Assert.True(was4);
        Assert.Equal("abcdef…", newlineCut);

        // 代理对正好跨在预算边界上。
        var boundary = "ab😀cd";
        for (var limit = 1; limit <= boundary.Length + 1; limit++)
        {
            var piece = PromptBuilder.SafeTruncate(boundary, limit, "…", preferNewline: false);
            Assert.True(piece.Length <= limit, $"limit={limit} 时长度 {piece.Length} 超限。");
            AssertNoLoneSurrogates(piece);
        }

        var suffixTooLong = PromptBuilder.SafeTruncate("abcdef", 2, "……", preferNewline: false);
        Assert.True(suffixTooLong.Length <= 2);
        AssertNoLoneSurrogates(suffixTooLong);
    }

    private static async Task PositionFormatting()
    {
        await Task.CompletedTask;
        Assert.Equal("00:00:00", PromptBuilder.FormatTimestamp(0));
        Assert.Equal("00:00:00", PromptBuilder.FormatTimestamp(-5));
        Assert.Equal("00:06:44", PromptBuilder.FormatTimestamp(404204));
        Assert.Equal("00:24:10", PromptBuilder.FormatTimestamp(1450954));
        Assert.Equal("01:01:01", PromptBuilder.FormatTimestamp(3661000));
        Assert.Equal("00:00:01", PromptBuilder.FormatPosition(1000, 0));
        Assert.Equal("00:00:01 / 00:00:02", PromptBuilder.FormatPosition(1000, 2000));
        Assert.Equal("00:00:01", PromptBuilder.FormatPosition(1000, -1));
    }

    private static async Task ContextWithoutNeighbours()
    {
        await Task.CompletedTask;
        var withEmptyContext = PromptBuilder.Build(new PromptRequest
        {
            Title = "作品",
            Cue = "今の文",
            PositionMs = 1000,
            RequestedMode = BridgePromptMode.Context,
            IncludeContext = true,
            Context = new SubtitleContextSelection { Index = 0, MatchKind = "time" },
        });
        Assert.Equal("context", withEmptyContext.Mode);
        Assert.False(withEmptyContext.ContextIncluded);
        Assert.DoesNotContain("【前文】", withEmptyContext.Text);
        Assert.DoesNotContain("【后文】", withEmptyContext.Text);
        Assert.Contains("【当前句】\n今の文", withEmptyContext.Text);
        Assert.DoesNotContain("\n\n\n", withEmptyContext.Text);

        var noSelection = PromptBuilder.Build(new PromptRequest
        {
            Title = "作品",
            Cue = "今の文",
            PositionMs = 1000,
            RequestedMode = BridgePromptMode.Context,
            IncludeContext = true,
            Context = null,
        });
        Assert.False(noSelection.ContextIncluded);
        Assert.Equal(withEmptyContext.Text, noSelection.Text);
    }

    private static void AssertNoLoneSurrogates(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]))
            {
                Assert.True(i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]), $"发现未配对的代理项（high）@ {i}。");
                i++;
            }
            else
            {
                Assert.False(char.IsLowSurrogate(text[i]), $"发现未配对的代理项（low）@ {i}。");
            }
        }
    }
}
