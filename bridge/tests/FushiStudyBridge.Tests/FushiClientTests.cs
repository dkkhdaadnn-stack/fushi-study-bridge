using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using FushiStudyBridge.Core;

namespace FushiStudyBridge.Tests;

internal static class FushiClientTests
{
    private const string RealisticJson = @"{
  ""active"": true,
  ""ready"": true,
  ""bookUid"": ""00112233445566778899aabbccddeeff"",
  ""title"": ""テスト作品 S01E23 第23話"",
  ""playing"": true,
  ""positionMs"": 404204,
  ""durationMs"": 1450954,
  ""speed"": 1.0,
  ""volume"": 100.0,
  ""audioTrack"": null,
  ""subtitle"": ""C:\\Fushi\\shujuku\\documents\\video_subtitles\\sample.ja.srt"",
  ""secondarySubtitle"": null,
  ""cue"": ""\u200Eこれはテストの例文です！""
}";

    public static void Register(List<TestCase> tests)
    {
        tests.Add(new TestCase("FushiClient: fixed read-only args, 2.5s timeout, never launch", ContractConstants));
        tests.Add(new TestCase("FushiClient: parses realistic CLI JSON and cleans cue separately", ParseRealisticJson));
        tests.Add(new TestCase("FushiClient: active=false / ready=false / empty cue yield clear errors", InterpretStateErrors));
        tests.Add(new TestCase("FushiClient: invalid JSON / non-object / noisy / BOM / numeric strings", InterpretOutputVariants));
        tests.Add(new TestCase("FushiClient: non-zero exits map to actionable messages", InterpretExitCodes));
        tests.Add(new TestCase("FushiClient: end-to-end against fake CLI returns state and correct arg order", EndToEndSuccessAndArgs));
        tests.Add(new TestCase("FushiClient: end-to-end error scenarios (notActive/notReady/emptyCue/invalidJson/exit69)", EndToEndErrorScenarios));
        tests.Add(new TestCase("FushiClient: timeout kills slow CLI and returns Timeout quickly", EndToEndTimeout));
        tests.Add(new TestCase("FushiClient: not found / bad executable / env fallback", DiscoveryAndLaunchFailures));
    }

    private sealed class CompositeDisposable : IDisposable
    {
        private readonly List<IDisposable> _items;

        public CompositeDisposable(List<IDisposable> items)
        {
            _items = items;
        }

        public void Dispose()
        {
            for (var i = _items.Count - 1; i >= 0; i--)
            {
                try
                {
                    _items[i].Dispose();
                }
                catch
                {
                    // ignore
                }
            }
        }
    }

    private static IDisposable FakeEnv(string scenario, string? subtitle = null, string? jsonFile = null, int? sleepMs = null, string? argsFile = null)
    {
        return new CompositeDisposable(new List<IDisposable>
        {
            TestEnv.Set("FAKE_FUSHI_SCENARIO", scenario),
            TestEnv.Set("FAKE_FUSHI_SUBTITLE", subtitle),
            TestEnv.Set("FAKE_FUSHI_JSON_FILE", jsonFile),
            TestEnv.Set("FAKE_FUSHI_SLEEP_MS", sleepMs?.ToString(CultureInfo.InvariantCulture)),
            TestEnv.Set("FAKE_FUSHI_ARGS_FILE", argsFile),
        });
    }

    private static async Task ContractConstants()
    {
        await Task.CompletedTask;
        Assert.SequenceEqual(new[] { "video", "player", "--json", "--no-launch" }, FushiClient.PlayerQueryArguments);
        Assert.Equal(TimeSpan.FromMilliseconds(2500), FushiClient.DefaultTimeout);
        Assert.Equal(2500, new FushiClient().Timeout.TotalMilliseconds);
    }

    private static async Task ParseRealisticJson()
    {
        await Task.CompletedTask;
        var result = FushiClient.InterpretResult(0, RealisticJson, "");
        Assert.True(result.Ok, result.UserMessage);
        Assert.Equal(FushiQueryError.None, result.Error);
        var state = Assert.NotNull(result.State);
        Assert.True(state.Active);
        Assert.True(state.Ready);
        Assert.True(state.Playing);
        Assert.Equal("00112233445566778899aabbccddeeff", state.BookUid);
        Assert.Contains("テスト作品", state.Title);
        Assert.Equal(404204L, state.PositionMs);
        Assert.Equal(1450954L, state.DurationMs);
        Assert.Equal(1.0, state.Speed);
        Assert.Equal(100.0, state.Volume);
        Assert.Contains("sample.ja.srt", state.SubtitlePath);
        Assert.Equal("", state.SecondarySubtitlePath);
        Assert.Equal("\u200Eこれはテストの例文です！", state.Cue);
        Assert.Equal("これはテストの例文です！", SubtitleCleaner.Clean(state.Cue));
    }

    private static async Task InterpretStateErrors()
    {
        await Task.CompletedTask;
        var inactive = FushiClient.InterpretResult(0, "{\"active\":false,\"ready\":false,\"cue\":\"x\"}", "");
        Assert.False(inactive.Ok);
        Assert.Equal(FushiQueryError.NotActive, inactive.Error);
        Assert.Contains("没有正在播放的视频", inactive.UserMessage);
        Assert.Contains("Fushi", inactive.UserMessage);

        var notReady = FushiClient.InterpretResult(0, "{\"active\":true,\"ready\":false,\"cue\":\"x\"}", "");
        Assert.Equal(FushiQueryError.NotReady, notReady.Error);
        Assert.Contains("尚未就绪", notReady.UserMessage);

        var missingActive = FushiClient.InterpretResult(0, "{\"ready\":true,\"cue\":\"x\"}", "");
        Assert.Equal(FushiQueryError.NotActive, missingActive.Error);

        var emptyCue = FushiClient.InterpretResult(0, "{\"active\":true,\"ready\":true,\"cue\":\"\\u200e \\u200e\",\"subtitle\":\"a.srt\"}", "");
        Assert.Equal(FushiQueryError.EmptyCue, emptyCue.Error);
        Assert.Contains("当前时刻没有字幕", emptyCue.UserMessage);

        var nullCue = FushiClient.InterpretResult(0, "{\"active\":true,\"ready\":true,\"cue\":null,\"subtitle\":\"a.ass\"}", "");
        Assert.Equal(FushiQueryError.EmptyCue, nullCue.Error);

        var noSubtitle = FushiClient.InterpretResult(0, "{\"active\":true,\"ready\":true,\"cue\":\"\"}", "");
        Assert.Equal(FushiQueryError.EmptyCue, noSubtitle.Error);
        Assert.Contains("没有可用的字幕文件", noSubtitle.UserMessage);
    }

    private static async Task InterpretOutputVariants()
    {
        await Task.CompletedTask;
        var invalid = FushiClient.InterpretResult(0, "not json at all", "");
        Assert.Equal(FushiQueryError.InvalidOutput, invalid.Error);
        Assert.Contains("无法解析", invalid.UserMessage);
        Assert.Null(invalid.State);

        var broken = FushiClient.InterpretResult(0, "{\"active\": true,", "");
        Assert.Equal(FushiQueryError.InvalidOutput, broken.Error);

        var array = FushiClient.InterpretResult(0, "[1,2,3]", "");
        Assert.Equal(FushiQueryError.InvalidOutput, array.Error);

        var empty = FushiClient.InterpretResult(0, "   ", "");
        Assert.Equal(FushiQueryError.InvalidOutput, empty.Error);
        Assert.Contains("没有返回", empty.UserMessage);

        // 允许 JSON 前后有日志行 / BOM。
        var noisy = "some log line\n" + RealisticJson + "\ntrailing line";
        var fromNoisy = FushiClient.InterpretResult(0, noisy, "");
        Assert.True(fromNoisy.Ok, fromNoisy.UserMessage);

        var withBom = "\uFEFF" + RealisticJson.Trim();
        var fromBom = FushiClient.InterpretResult(0, withBom, "");
        Assert.True(fromBom.Ok, fromBom.UserMessage);

        // 字段兼容：字符串数字、浮点、大小写字段、缺失可选字段。
        var variants = "{\"ACTIVE\":true,\"ready\":1,\"positionMs\":\"42000.5\",\"durationMs\":90000.4,\"cue\":\"ok\",\"title\":null,\"speed\":\"2.5\",\"volume\":40,\"subtitle\":null}";
        var parsed = FushiClient.InterpretResult(0, variants, "");
        Assert.True(parsed.Ok, parsed.UserMessage);
        Assert.Equal(42001L, parsed.State!.PositionMs);
        Assert.Equal(90000L, parsed.State.DurationMs);
        Assert.Equal(2.5, parsed.State.Speed);
        Assert.Equal("", parsed.State.Title);
        Assert.Equal("", parsed.State.SubtitlePath);

        Assert.False(FushiClient.TryParseState("null", out _, out var nullError));
        Assert.NotNull(nullError);
    }

    private static async Task InterpretExitCodes()
    {
        await Task.CompletedTask;
        var notRunning = FushiClient.InterpretResult(69, "", "fushi app is not running");
        Assert.False(notRunning.Ok);
        Assert.Equal(FushiQueryError.ProcessFailed, notRunning.Error);
        Assert.Contains("未在运行", notRunning.UserMessage);
        Assert.Contains("exitCode=69", notRunning.TechnicalDetail);
        Assert.Contains("fushi app is not running", notRunning.TechnicalDetail);

        var crash = FushiClient.InterpretResult(3, "{\"cue\":\"SECRET_SUBTITLE_SHOULD_NOT_LEAK\"}", "something went wrong");
        Assert.Equal(FushiQueryError.ProcessFailed, crash.Error);
        Assert.Contains("退出码 3", crash.UserMessage);
        Assert.Contains("something went wrong", crash.TechnicalDetail);
        Assert.DoesNotContain("SECRET_SUBTITLE_SHOULD_NOT_LEAK", crash.TechnicalDetail, "非零退出时不得把 stdout 原文带进诊断。");
        Assert.DoesNotContain("SECRET_SUBTITLE_SHOULD_NOT_LEAK", crash.UserMessage);
    }

    private static async Task EndToEndSuccessAndArgs()
    {
        using var temp = TempDir.Create();
        var argsFile = Path.Combine(temp.Path, "args.json");
        var subtitle = Path.Combine(temp.Path, "anime.ja.srt");
        File.WriteAllText(subtitle, "1\n00:00:01,000 --> 00:00:02,000\nテスト\n", new UTF8Encoding(false));
        using var env = FakeEnv("success", subtitle: subtitle, argsFile: argsFile);
        var logger = new BridgeLogger(Path.Combine(temp.Path, "logs", "bridge.log"));
        try
        {
            var client = new FushiClient(logger, TimeSpan.FromSeconds(5));
            var result = await client.QueryPlayerAsync(FakeCliFixture.ExePath);
            Assert.True(result.Ok, result.UserMessage);
            var state = Assert.NotNull(result.State);
            Assert.Equal("テスト作品 S01E02「約束」", state.Title);
            Assert.Equal(42000L, state.PositionMs);
            Assert.Equal(1440000L, state.DurationMs);
            Assert.Equal(subtitle, state.SubtitlePath);
            Assert.Equal("これは テストの字幕です", SubtitleCleaner.Clean(state.Cue));
            Assert.Equal("テスト作品 S01E02「約束」", SubtitleCleaner.Clean(state.Title));

            Assert.True(File.Exists(argsFile), "fake CLI 应记录到参数。");
            using var argsDoc = JsonDocument.Parse(File.ReadAllText(argsFile, Encoding.UTF8));
            var args = argsDoc.RootElement.EnumerateArray().Select(e => e.GetString() ?? "").ToArray();
            Assert.SequenceEqual(new[] { "video", "player", "--json", "--no-launch" }, args, "参数顺序必须是 video player --json --no-launch（全局选项在子命令之后）。");
            Assert.False(args.Contains("launch"), "绝不能传 launch。");

            // 日志不应包含字幕原文。
            var log = LogFileReader.Read(logger.LogFilePath);
            Assert.Contains("Fushi 状态读取成功", log);
            Assert.DoesNotContain("これは テストの字幕です", log);
            Assert.DoesNotContain("テスト作品", log);
        }
        finally
        {
            logger.Dispose();
        }
    }

    private static async Task EndToEndErrorScenarios()
    {
        using var temp = TempDir.Create();
        var logger = new BridgeLogger(Path.Combine(temp.Path, "logs", "bridge.log"));
        try
        {
            var client = new FushiClient(logger, TimeSpan.FromSeconds(5));

            using (FakeEnv("notActive"))
            {
                var r = await client.QueryPlayerAsync(FakeCliFixture.ExePath);
                Assert.False(r.Ok);
                Assert.Equal(FushiQueryError.NotActive, r.Error);
                Assert.Contains("没有正在播放的视频", r.UserMessage);
            }

            using (FakeEnv("notReady"))
            {
                var r = await client.QueryPlayerAsync(FakeCliFixture.ExePath);
                Assert.Equal(FushiQueryError.NotReady, r.Error);
                Assert.Contains("尚未就绪", r.UserMessage);
            }

            using (FakeEnv("emptyCue"))
            {
                var r = await client.QueryPlayerAsync(FakeCliFixture.ExePath);
                Assert.Equal(FushiQueryError.EmptyCue, r.Error);
                Assert.Contains("没有字幕", r.UserMessage);
            }

            using (FakeEnv("invalidJson"))
            {
                var r = await client.QueryPlayerAsync(FakeCliFixture.ExePath);
                Assert.Equal(FushiQueryError.InvalidOutput, r.Error);
                Assert.Contains("无法解析", r.UserMessage);
            }

            using (FakeEnv("nonObject"))
            {
                var r = await client.QueryPlayerAsync(FakeCliFixture.ExePath);
                Assert.Equal(FushiQueryError.InvalidOutput, r.Error);
            }

            using (FakeEnv("exit69"))
            {
                var r = await client.QueryPlayerAsync(FakeCliFixture.ExePath);
                Assert.Equal(FushiQueryError.ProcessFailed, r.Error);
                Assert.Contains("未在运行", r.UserMessage);
            }

            using (FakeEnv("crash"))
            {
                var r = await client.QueryPlayerAsync(FakeCliFixture.ExePath);
                Assert.Equal(FushiQueryError.ProcessFailed, r.Error);
                Assert.Contains("退出码 3", r.UserMessage);
            }
        }
        finally
        {
            logger.Dispose();
        }
    }

    private static async Task EndToEndTimeout()
    {
        using var temp = TempDir.Create();
        var logger = new BridgeLogger(Path.Combine(temp.Path, "logs", "bridge.log"));
        try
        {
            using var env = FakeEnv("sleep", sleepMs: 15000);
            var client = new FushiClient(logger, TimeSpan.FromMilliseconds(400));
            var stopwatch = Stopwatch.StartNew();
            var result = await client.QueryPlayerAsync(FakeCliFixture.ExePath);
            stopwatch.Stop();

            Assert.False(result.Ok);
            Assert.Equal(FushiQueryError.Timeout, result.Error);
            Assert.Contains("超时", result.UserMessage);
            Assert.True(stopwatch.ElapsedMilliseconds < 6000, $"超时路径耗时 {stopwatch.ElapsedMilliseconds} ms，可能未及时终止子进程。");
            Assert.True(stopwatch.ElapsedMilliseconds >= 300, $"超时路径耗时 {stopwatch.ElapsedMilliseconds} ms，似乎未等满设定超时。");

            var log = LogFileReader.Read(logger.LogFilePath);
            Assert.Contains("超时", log);

            // 之后仍可正常读取（客户端可复用）。
            using var env2 = FakeEnv("success");
            var ok = await client.QueryPlayerAsync(FakeCliFixture.ExePath);
            Assert.True(ok.Ok, ok.UserMessage);
        }
        finally
        {
            logger.Dispose();
        }
    }

    private static async Task DiscoveryAndLaunchFailures()
    {
        using var temp = TempDir.Create();
        var logger = new BridgeLogger(Path.Combine(temp.Path, "logs", "bridge.log"));
        try
        {
            // 完全找不到 → CliNotFound，不启动进程。
            var notFoundClient = new FushiClient(logger, discover: _ => new FushiCliDiscovery
            {
                Found = false,
                UserMessage = FushiCliLocator.NotFoundMessage,
                Searched = new[] { @"X:\missing\fushi_cli.exe" },
            });
            var notFound = await notFoundClient.QueryPlayerAsync("whatever");
            Assert.False(notFound.Ok);
            Assert.Equal(FushiQueryError.CliNotFound, notFound.Error);
            Assert.Contains("未找到 fushi_cli.exe", notFound.UserMessage);
            Assert.Contains("fushiCliPath", notFound.UserMessage);

            // 配置路径无效/不存在 → 回退到环境变量 FUSHI_STUDY_BRIDGE_FUSHI_CLI。
            using (FakeEnv("success"))
            using (TestEnv.Set(BridgeInfo.FushiCliEnvVar, FakeCliFixture.ExePath))
            {
                var client = new FushiClient(logger, TimeSpan.FromSeconds(5));
                var r = await client.QueryPlayerAsync(Path.Combine(temp.Path, "nope", "fushi_cli.exe"));
                Assert.True(r.Ok, r.UserMessage);
                Assert.Contains("テスト作品", r.State!.Title);
            }

            // 存在但不是可执行文件 → 启动失败，ProcessFailed（不是崩溃）。
            var bogus = Path.Combine(temp.Path, "bogus", "fushi_cli.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(bogus)!);
            File.WriteAllText(bogus, "this is not an executable");
            var bogusClient = new FushiClient(logger, TimeSpan.FromSeconds(5), discover: path => new FushiCliDiscovery
            {
                Found = true,
                Path = path,
                Source = "fushiCliPath",
            });
            var launchFailure = await bogusClient.QueryPlayerAsync(bogus);
            Assert.False(launchFailure.Ok);
            Assert.Equal(FushiQueryError.ProcessFailed, launchFailure.Error);
            Assert.Contains("无法启动 fushi_cli.exe", launchFailure.UserMessage);
        }
        finally
        {
            logger.Dispose();
        }
    }
}
