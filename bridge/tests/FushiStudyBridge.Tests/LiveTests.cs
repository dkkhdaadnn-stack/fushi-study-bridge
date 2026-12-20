using System.Text;
using FushiStudyBridge.Core;

namespace FushiStudyBridge.Tests;

/// <summary>
/// 可选实况测试：只读调用本机已安装的 fushi_cli.exe 和当前字幕文件（绝不 launch、不写入）。
/// 默认跳过；用 `dotnet run ... -- --live` 或 FUSHI_STUDY_BRIDGE_LIVE_TEST=1 运行。
/// 需要 Fushi 正在运行并打开了带字幕的视频（当前 cue 非空）。
/// </summary>
internal static class LiveTests
{
    public static void Register(List<TestCase> tests)
    {
        tests.Add(new TestCase("LIVE: locate installed fushi_cli.exe and read current video state read-only", LiveCli, Live: true));
        tests.Add(new TestCase("LIVE: real subtitle file context resolution by text at current position (subtitle delay safe)", LiveContext, Live: true));
    }

    private static async Task<FushiQueryResult> QueryAsync(BridgeLogger logger)
    {
        var discovery = FushiCliLocator.Locate(null, logger);
        Console.WriteLine($"      [live] discovery: found={discovery.Found}, source={discovery.Source}, path={discovery.Path}");
        Console.WriteLine($"      [live] registry dirs: {string.Join(" | ", FushiCliLocatorProbe.CreateDefault(logger).RegistryInstallDirectories)}");
        Assert.True(discovery.Found, "应能在本机找到 fushi_cli.exe。");
        Assert.True(File.Exists(discovery.Path), "找到的 fushi_cli.exe 应存在。");
        Assert.False(string.IsNullOrWhiteSpace(discovery.Source));

        var client = new FushiClient(logger);
        var result = await client.QueryPlayerAsync(null);
        if (!result.Ok)
        {
            Console.WriteLine($"      [live] graceful error: error={result.Error}, message={result.UserMessage}");
        }
        else
        {
            var state = result.State!;
            var cue = SubtitleCleaner.Clean(state.Cue);
            Console.WriteLine(
                $"      [live] ok: titleChars={state.Title.Length}, positionMs={state.PositionMs}, durationMs={state.DurationMs}, playing={state.Playing}, " +
                $"rawCueChars={state.Cue.Length}, cleanedCueChars={cue.Length}, subtitleFile={Path.GetFileName(state.SubtitlePath)}");
            Assert.True(cue.Length > 0, "实况测试要求当前有非空字幕（视频暂停在字幕上）。");
            Assert.DoesNotContain("\u200E", cue);
            Assert.DoesNotContain("\u200F", cue);
            Assert.DoesNotContain("\uFEFF", cue);
            Assert.DoesNotContain("\n\n", cue);
            var log = LogFileReader.Read(logger.LogFilePath);
            Assert.DoesNotContain(cue, log, "实况日志不得包含字幕原文。");
        }

        return result;
    }

    private static async Task LiveCli()
    {
        using var temp = TempDir.Create("live-");
        using var logger = new BridgeLogger(Path.Combine(temp.Path, "logs", "bridge.log"));
        var result = await QueryAsync(logger);
        Assert.True(result.Ok, $"实况读取应成功：{result.UserMessage}");
        Assert.Equal(FushiQueryError.None, result.Error);
    }

    private static async Task LiveContext()
    {
        using var temp = TempDir.Create("live-");
        using var logger = new BridgeLogger(Path.Combine(temp.Path, "logs", "bridge.log"));
        var result = await QueryAsync(logger);
        Assert.True(result.Ok, $"实况读取应成功：{result.UserMessage}");
        var state = result.State!;
        var cue = SubtitleCleaner.Clean(state.Cue);

        var subtitlePath = !string.IsNullOrWhiteSpace(state.SubtitlePath) ? state.SubtitlePath : state.SecondarySubtitlePath;
        Assert.True(!string.IsNullOrWhiteSpace(subtitlePath), "实况视频应提供字幕文件路径。");
        Assert.True(File.Exists(subtitlePath), $"字幕文件应存在：{subtitlePath}");

        var read = SubtitleFile.TryRead(subtitlePath, logger);
        Assert.True(read.Ok, read.Error ?? "字幕文件应可解析。");
        Console.WriteLine($"      [live] subtitle: format={read.Format}, encoding={read.EncodingName}, cues={read.Cues.Count}");

        var byTime = SubtitleContextResolver.FindByTime(read.Cues, state.PositionMs);
        var selection = SubtitleContextResolver.Resolve(read.Cues, state.PositionMs, cue, 1, 1);
        Console.WriteLine(
            $"      [live] context: timeIndex={byTime}, chosenIndex={selection.Index}, match={selection.MatchKind}, " +
            $"before={selection.Before.Count}, after={selection.After.Count}");
        Assert.True(selection.Index >= 0, "应能在字幕文件中找到当前句（时间或文本匹配）。");
        Assert.Equal(cue, selection.Current);
        Assert.True(selection.HasContext, "实况字幕应能给出至少一条前后文。");

        var context = SubtitleContextResolver.FormatContext(selection);
        Console.WriteLine($"      [live] contextBlockChars={context.Length}");
        Assert.Contains("【", context);
        Assert.DoesNotContain("\u200E", context);

        // 字幕延迟场景：如果时间对不上，必须靠文本匹配命中。
        if (byTime != selection.Index)
        {
            Assert.Equal("text", selection.MatchKind);
            Console.WriteLine("      [live] note: position-based time index differs from chosen index → text matching handled subtitle delay.");
        }

        var prompt = PromptBuilder.Build(new PromptRequest
        {
            Template = DefaultPromptTemplate.Text,
            Title = state.Title,
            Cue = state.Cue,
            PositionMs = state.PositionMs,
            DurationMs = state.DurationMs,
            RequestedMode = BridgePromptMode.Context,
            IncludeContext = true,
            Context = selection,
        });
        Console.WriteLine($"      [live] promptChars={prompt.Text.Length}, contextIncluded={prompt.ContextIncluded}, truncated={prompt.Truncated}");
        Assert.True(prompt.Text.Length <= PromptBuilder.MaxPromptChars);
        Assert.True(prompt.ContextIncluded);
        Assert.DoesNotContain(cue, LogFileReader.Read(logger.LogFilePath));
    }
}
