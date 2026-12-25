using System.Diagnostics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using FushiStudyBridge.Core;

namespace FushiStudyBridge.Tests;

internal sealed class OrchestratorFixture : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
    };

    private readonly List<IDisposable> _envs = new();
    private long _now = 1000;

    private OrchestratorFixture(TempDir temp, BridgeLogger logger, BridgeWebSocketServer server, BridgeSettings settings, FakeUi ui, FushiClient client, string playerJsonPath)
    {
        Temp = temp;
        Logger = logger;
        Server = server;
        Settings = settings;
        Ui = ui;
        Client = client;
        PlayerJsonPath = playerJsonPath;
        Orchestrator = new BridgeOrchestrator(() => Settings, Client, Server, Ui, Logger, () => _now);
        Scenario("file");
    }

    public TempDir Temp { get; }

    public BridgeLogger Logger { get; }

    public BridgeWebSocketServer Server { get; }

    public BridgeSettings Settings { get; }

    public FakeUi Ui { get; }

    public FushiClient Client { get; }

    public BridgeOrchestrator Orchestrator { get; }

    public string PlayerJsonPath { get; }

    public long Now => _now;

    public long Advance(long milliseconds)
    {
        _now += milliseconds;
        return _now;
    }

    public long NextTrigger()
    {
        _now += 1000;
        return _now;
    }

    public static async Task<OrchestratorFixture> CreateAsync(Action<BridgeSettings>? configure = null, TimeSpan? timeout = null, Func<string?, FushiCliDiscovery>? discover = null)
    {
        var temp = TempDir.Create("orch-");
        var logger = new BridgeLogger(Path.Combine(temp.Path, "logs", "bridge.log"));
        var token = "0123456789abcdef0123456789abcdef";
        var server = new BridgeWebSocketServer(logger);
        await server.StartAsync(0, token);
        var settings = new BridgeSettings
        {
            Port = server.Port,
            Token = token,
            FushiCliPath = FakeCliFixture.ExePath,
            IncludeContext = true,
            ContextBefore = 1,
            ContextAfter = 1,
            PromptTemplate = DefaultPromptTemplate.Text,
        };
        configure?.Invoke(settings);
        var ui = new FakeUi();
        var client = new FushiClient(logger, timeout ?? TimeSpan.FromSeconds(5), discover);
        return new OrchestratorFixture(temp, logger, server, settings, ui, client, Path.Combine(temp.Path, "player.json"));
    }

    /// <summary>切换 fake CLI 场景（file = 读取 PlayerJsonPath）。</summary>
    public void Scenario(string scenario, string? sleepMs = null)
    {
        foreach (var env in _envs)
        {
            env.Dispose();
        }

        _envs.Clear();
        _envs.Add(TestEnv.Set("FAKE_FUSHI_SCENARIO", scenario));
        _envs.Add(TestEnv.Set("FAKE_FUSHI_SLEEP_MS", sleepMs));
        _envs.Add(TestEnv.Set("FAKE_FUSHI_JSON_FILE", PlayerJsonPath));
        _envs.Add(TestEnv.Set("FAKE_FUSHI_ARGS_FILE", null));
    }

    public string SetPlayer(long positionMs, long durationMs, string? cue, string? subtitlePath, string? title = "テスト作品 S01E02「約束」", bool active = true, bool ready = true)
    {
        Scenario("file");
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["active"] = active,
            ["ready"] = ready,
            ["bookUid"] = "test-book-uid",
            ["title"] = title,
            ["playing"] = true,
            ["positionMs"] = positionMs,
            ["durationMs"] = durationMs,
            ["speed"] = 1.0,
            ["volume"] = 100.0,
            ["audioTrack"] = null,
            ["subtitle"] = subtitlePath,
            ["secondarySubtitle"] = null,
            ["cue"] = cue ?? "",
        }, JsonOptions);
        File.WriteAllText(PlayerJsonPath, json, new UTF8Encoding(false));
        return PlayerJsonPath;
    }

    public string ReadLog() => LogFileReader.Read(Logger.LogFilePath);

    public async ValueTask DisposeAsync()
    {
        try
        {
            Orchestrator.Dispose();
        }
        catch
        {
            // ignore
        }

        try
        {
            await Server.StopAsync();
        }
        catch
        {
            // ignore
        }

        foreach (var env in _envs)
        {
            env.Dispose();
        }

        Logger.Dispose();
        Temp.Dispose();
    }
}

internal static class OrchestratorTests
{
    private const string SrtOne = "1\r\n00:00:38,000 --> 00:00:40,000\r\n前の字幕\r\n\r\n"
                                 + "2\r\n00:00:41,000 --> 00:00:43,000\r\n今の字幕\r\n\r\n"
                                 + "3\r\n00:00:44,000 --> 00:00:46,000\r\n次の字幕\r\n\r\n"
                                 + "4\r\n00:00:47,000 --> 00:00:49,000\r\nその次\r\n";

    private const string SrtFive = "1\r\n00:00:36,000 --> 00:00:37,000\r\n前々\r\n\r\n"
                                  + "2\r\n00:00:38,000 --> 00:00:40,000\r\n前の字幕\r\n\r\n"
                                  + "3\r\n00:00:41,000 --> 00:00:43,000\r\n今の字幕\r\n\r\n"
                                  + "4\r\n00:00:44,000 --> 00:00:46,000\r\n次の字幕\r\n\r\n"
                                  + "5\r\n00:00:47,000 --> 00:00:49,000\r\nその次\r\n";

    private const string AssThree = "[Script Info]\r\nTitle: Test\r\n\r\n[Events]\r\n"
                                    + "Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\r\n"
                                    + "Dialogue: 0,0:00:30.00,0:00:32.00,Default,,0,0,0,,{\\i1}前の台詞{\\i0}\r\n"
                                    + "Dialogue: 0,0:00:33.00,0:00:34.00,Default,,0,0,0,,{\\an8}真ん中の台詞\r\n"
                                    + "Dialogue: 0,0:00:35.00,0:00:36.00,Default,,0,0,0,,次の台詞\\N二行目\r\n";

    public static void Register(List<TestCase> tests)
    {
        tests.Add(new TestCase("Orchestrator: no extension → full prompt on clipboard + balloon; context built from SRT; no queue; log has no cue/token", NoExtensionClipboardFallback));
        tests.Add(new TestCase("Orchestrator: helloed extension receives prompt (context then current) and never touches clipboard; 400ms debounce with fake clock", SendsToHelloedExtensionAndDebounce));
        tests.Add(new TestCase("Orchestrator: connected-but-not-helloed and stopped server both fall back to clipboard", FallbackWhenNotHelloedOrServerStopped));
        tests.Add(new TestCase("Orchestrator: CLI error scenarios produce balloons (notActive/notReady/emptyCue/exit69/notFound/clipboard failure)", ErrorScenarios));
        tests.Add(new TestCase("Orchestrator: contextBefore/After=2, includeContext=false, missing subtitle file, delayed ASS text match", ContextConfigurationVariants));
        tests.Add(new TestCase("Orchestrator: ack/result notifications via balloons; detail is not logged; malformed result tolerated", InboundResultNotifications));
        tests.Add(new TestCase("Orchestrator: CLI timeout becomes a balloon and the client recovers", TimeoutScenario));
        tests.Add(new TestCase("Orchestrator: default debounce is 400ms and covers both modes", DefaultDebounce));
    }

    private static async Task NoExtensionClipboardFallback()
    {
        await using var fx = await OrchestratorFixture.CreateAsync();
        var srt = Path.Combine(fx.Temp.Path, "episode.ja.srt");
        File.WriteAllText(srt, SrtOne, new UTF8Encoding(false));
        fx.SetPlayer(42000, 1440000, "\u200E今の字幕\u200F", srt);

        var result = await fx.Orchestrator.TriggerAsync(BridgePromptMode.Context);
        Assert.Equal(TriggerStatus.Copied, result.Status);
        Assert.Equal("context", result.Mode);
        Assert.NotNull(result.PromptId);
        Assert.True(Guid.TryParse(result.PromptId, out _), "prompt id 应为 GUID。");
        Assert.False(fx.Server.HasHelloedClient);
        Assert.Count(1, fx.Ui.ClipboardWrites);
        Assert.Empty(fx.Ui.Balloons.Where(b => b.Title.Contains("失败", StringComparison.Ordinal)));

        var clip = fx.Ui.ClipboardWrites[0];
        Assert.Contains("作品：テスト作品 S01E02「約束」", clip);
        Assert.Contains("播放位置：00:00:42 / 00:24:00", clip);
        Assert.Contains("【前文】\n前の字幕\n\n【后文】\n次の字幕\n\n【当前句】\n今の字幕", clip);
        Assert.Contains("日语精读老师", clip);
        Assert.DoesNotContain("その次", clip, "默认 contextAfter=1，只带紧邻的一句。");
        Assert.DoesNotContain("\u200E", clip);
        Assert.DoesNotContain("{{", clip);
        Assert.DoesNotContain("\n\n\n", clip);

        var balloon = fx.Ui.Balloons.Last();
        Assert.Contains("已复制", balloon.Title + balloon.Message);
        Assert.Contains("手动粘贴", balloon.Message);
        Assert.Equal(BridgeBalloonKind.Info, balloon.Kind);
        Assert.Equal(BridgeBalloonCategory.SendStatus, balloon.Category);

        // 未连接时不排队：下一次触发仍是复制，而不是补发。
        fx.NextTrigger();
        var second = await fx.Orchestrator.TriggerAsync(BridgePromptMode.Context);
        Assert.Equal(TriggerStatus.Copied, second.Status);
        Assert.Count(2, fx.Ui.ClipboardWrites);
        Assert.NotEqual(result.PromptId, second.PromptId);

        var log = fx.ReadLog();
        Assert.Contains("收到触发", log);
        Assert.Contains("未连接扩展", log);
        Assert.DoesNotContain("今の字幕", log, "日志不得包含字幕原文。");
        Assert.DoesNotContain("前の字幕", log);
        Assert.DoesNotContain("次の字幕", log);
        Assert.DoesNotContain("テスト作品", log, "日志不记录标题。");
        Assert.DoesNotContain(fx.Settings.Token, log, "日志不得包含 token。");
        Assert.DoesNotContain("你是一位细致、耐心的日语精读老师", log, "日志不得包含提示词。");
    }

    private static async Task SendsToHelloedExtensionAndDebounce()
    {
        await using var fx = await OrchestratorFixture.CreateAsync();
        var srt = Path.Combine(fx.Temp.Path, "episode.ja.srt");
        File.WriteAllText(srt, SrtOne, new UTF8Encoding(false));
        fx.SetPlayer(42000, 1440000, "\u200E今の字幕\u200F", srt);

        await using var ws = await RawWsClient.ConnectAsync(fx.Server.Port, "/ws?token=" + fx.Settings.Token);
        await ws.ReadTextAsync(); // ready
        await ws.SendTextAsync("{\"type\":\"hello\",\"version\":\"0.5.0\"}");
        await Wait.UntilOrThrowAsync(() => fx.Server.HasHelloedClient, "hello");

        var first = await fx.Orchestrator.TriggerAsync(BridgePromptMode.Context);
        Assert.Equal(TriggerStatus.Sent, first.Status);
        Assert.Equal("context", first.Mode);
        Assert.NotNull(first.PromptId);

        string promptText;
        string promptId;
        using (var doc = JsonDocument.Parse(await ws.ReadTextAsync()))
        {
            var root = doc.RootElement;
            Assert.Equal("prompt", root.GetProperty("type").GetString());
            promptId = root.GetProperty("id").GetString() ?? "";
            Assert.Equal(first.PromptId, promptId);
            Assert.True(Guid.TryParse(promptId, out _));
            promptText = root.GetProperty("text").GetString() ?? "";
            var meta = root.GetProperty("meta");
            Assert.Equal("context", meta.GetProperty("mode").GetString());
            Assert.Equal("テスト作品 S01E02「約束」", meta.GetProperty("title").GetString());
            Assert.Equal("今の字幕", meta.GetProperty("cue").GetString());
            Assert.Equal(42000, meta.GetProperty("positionMs").GetInt64());
            Assert.Equal("video", meta.GetProperty("playbackMode").GetString());
        }

        Assert.Contains("【前文】\n前の字幕\n\n【后文】\n次の字幕\n\n【当前句】\n今の字幕", promptText);
        Assert.Contains("作品：テスト作品 S01E02「約束」", promptText);
        Assert.Contains("播放位置：00:00:42 / 00:24:00", promptText);
        Assert.DoesNotContain("\u200E", promptText);
        Assert.Empty(fx.Ui.ClipboardWrites);
        Assert.Empty(fx.Ui.Balloons);

        // 去抖：399ms 时忽略，正好 400ms 时放行。
        fx.Advance(399);
        var debounced = await fx.Orchestrator.TriggerAsync(BridgePromptMode.Current);
        Assert.Equal(TriggerStatus.Debounced, debounced.Status);
        Assert.Null(debounced.PromptId);

        // 用应用层 ping 确认没有偷偷发出 prompt：下一条文本必须是 pong。
        await ws.SendTextAsync("{\"type\":\"ping\"}");
        Assert.Equal("{\"type\":\"pong\"}", await ws.ReadTextAsync());

        fx.Advance(1); // 距上次成功触发（被受理的那次）400ms
        var second = await fx.Orchestrator.TriggerAsync(BridgePromptMode.Current);
        Assert.Equal(TriggerStatus.Sent, second.Status);
        Assert.Equal("current", second.Mode);
        using (var doc2 = JsonDocument.Parse(await ws.ReadTextAsync()))
        {
            var root = doc2.RootElement;
            Assert.Equal(second.PromptId, root.GetProperty("id").GetString());
            var text = root.GetProperty("text").GetString() ?? "";
            var meta = root.GetProperty("meta");
            Assert.Equal("current", meta.GetProperty("mode").GetString());
            Assert.DoesNotContain("前の字幕", text);
            Assert.DoesNotContain("次の字幕", text);
            Assert.DoesNotContain("【前文】", text);
            Assert.DoesNotContain("【后文】", text);
            Assert.Contains("【当前句】\n今の字幕", text);
            Assert.DoesNotContain("\n\n\n", text);
        }

        Assert.Empty(fx.Ui.ClipboardWrites);
        Assert.Empty(fx.Ui.Balloons);
        var log = fx.ReadLog();
        Assert.Contains("去抖", log);
        Assert.DoesNotContain("今の字幕", log);
        Assert.DoesNotContain("前の字幕", log);
        Assert.DoesNotContain("テスト作品", log);
        Assert.DoesNotContain(fx.Settings.Token, log);
    }

    private static async Task FallbackWhenNotHelloedOrServerStopped()
    {
        await using var fx = await OrchestratorFixture.CreateAsync();
        var srt = Path.Combine(fx.Temp.Path, "episode.ja.srt");
        File.WriteAllText(srt, SrtOne, new UTF8Encoding(false));
        fx.SetPlayer(42000, 1440000, "今の字幕", srt);

        await using var ws = await RawWsClient.ConnectAsync(fx.Server.Port, "/ws?token=" + fx.Settings.Token);
        await ws.ReadTextAsync(); // ready，但不发 hello

        var result = await fx.Orchestrator.TriggerAsync(BridgePromptMode.Context);
        Assert.Equal(TriggerStatus.Copied, result.Status, "已握手但未 hello 的客户端不算已连接扩展。");
        Assert.Count(1, fx.Ui.ClipboardWrites);
        Assert.False(fx.Server.HasHelloedClient);

        await ws.SendTextAsync("{\"type\":\"ping\"}");
        Assert.Equal("{\"type\":\"pong\"}", await ws.ReadTextAsync(), "未 hello 的客户端不应收到 prompt。");

        // 服务停止后 SendPromptAsync 返回 false → 仍复制到剪贴板，不抛异常。
        await fx.Server.StopAsync();
        fx.NextTrigger();
        var stopped = await fx.Orchestrator.TriggerAsync(BridgePromptMode.Context);
        Assert.Equal(TriggerStatus.Copied, stopped.Status);
        Assert.Count(2, fx.Ui.ClipboardWrites);
        Assert.Contains("未连接", fx.ReadLog());
    }

    private static async Task ErrorScenarios()
    {
        await using var fx = await OrchestratorFixture.CreateAsync();
        var srt = Path.Combine(fx.Temp.Path, "episode.ja.srt");
        File.WriteAllText(srt, SrtOne, new UTF8Encoding(false));

        async Task<TriggerResult> TriggerExpectingFailure(string expectedBalloonText)
        {
            fx.Ui.Clear();
            fx.NextTrigger();
            var r = await fx.Orchestrator.TriggerAsync(BridgePromptMode.Context);
            Assert.Equal(TriggerStatus.Failed, r.Status);
            Assert.Empty(fx.Ui.ClipboardWrites);
            Assert.True(fx.Ui.Balloons.Any(b => (b.Title + b.Message).Contains(expectedBalloonText, StringComparison.Ordinal)),
                $"应有包含“{expectedBalloonText}”的气泡；实际：{string.Join(" | ", fx.Ui.Balloons.Select(b => b.Title + "：" + b.Message))}");
            return r;
        }

        fx.Scenario("notActive");
        var notActive = await TriggerExpectingFailure("没有正在播放的视频");
        Assert.Contains("Fushi", notActive.UserMessage);
        Assert.Equal(BridgeBalloonCategory.Warning, fx.Ui.Balloons.Last().Category);

        fx.Scenario("notReady");
        await TriggerExpectingFailure("尚未就绪");
        Assert.Equal(BridgeBalloonCategory.Warning, fx.Ui.Balloons.Last().Category);

        fx.Scenario("emptyCue");
        await TriggerExpectingFailure("没有字幕");
        Assert.Equal(BridgeBalloonCategory.Warning, fx.Ui.Balloons.Last().Category);

        fx.Scenario("exit69");
        await TriggerExpectingFailure("未在运行");
        Assert.Equal(BridgeBalloonCategory.Error, fx.Ui.Balloons.Last().Category);

        fx.Scenario("invalidJson");
        await TriggerExpectingFailure("无法解析");
        Assert.Equal(BridgeBalloonCategory.Error, fx.Ui.Balloons.Last().Category);

        // 剪贴板写入失败（仍无扩展连接）。
        fx.SetPlayer(42000, 1440000, "今の字幕", srt);
        fx.Ui.Clear();
        fx.Ui.ClipboardSucceeds = false;
        fx.NextTrigger();
        var copyFailed = await fx.Orchestrator.TriggerAsync(BridgePromptMode.Context);
        Assert.Equal(TriggerStatus.Failed, copyFailed.Status);
        Assert.Empty(fx.Ui.ClipboardWrites);
        Assert.True(fx.Ui.Balloons.Any(b => (b.Title + b.Message).Contains("剪贴板", StringComparison.Ordinal)));
        Assert.Equal(BridgeBalloonCategory.Error, fx.Ui.Balloons.Last().Category);
        fx.Ui.ClipboardSucceeds = true;

        // 完全找不到 fushi_cli.exe（用注入的 discover 模拟未安装）。
        var missingClient = new FushiClient(fx.Logger, TimeSpan.FromSeconds(5), _ => new FushiCliDiscovery
        {
            Found = false,
            UserMessage = FushiCliLocator.NotFoundMessage,
            Searched = new[] { @"X:\missing\fushi_cli.exe" },
        });
        using (var missingOrchestrator = new BridgeOrchestrator(() => fx.Settings, missingClient, fx.Server, fx.Ui, fx.Logger, () => fx.Now))
        {
            fx.Ui.Clear();
            fx.NextTrigger();
            var missing = await missingOrchestrator.TriggerAsync(BridgePromptMode.Context);
            Assert.Equal(TriggerStatus.Failed, missing.Status);
            Assert.Empty(fx.Ui.ClipboardWrites);
            Assert.True(fx.Ui.Balloons.Any(b => b.Title.Contains("未找到 fushi_cli.exe")), "应提示未找到 CLI。");
            Assert.Equal(BridgeBalloonCategory.Error, fx.Ui.Balloons.Last().Category);
            Assert.Contains("未找到 fushi_cli.exe", missing.UserMessage);
        }

        var log = fx.ReadLog();
        Assert.DoesNotContain("今の字幕", log);
        Assert.DoesNotContain("前の字幕", log);
        Assert.DoesNotContain("テスト作品", log);
        Assert.DoesNotContain(fx.Settings.Token, log);
    }

    private static async Task ContextConfigurationVariants()
    {
        await using var fx = await OrchestratorFixture.CreateAsync();
        var srt = Path.Combine(fx.Temp.Path, "five.ja.srt");
        File.WriteAllText(srt, SrtFive, new UTF8Encoding(false));
        var ass = Path.Combine(fx.Temp.Path, "three.ja.ass");
        File.WriteAllText(ass, AssThree, new UTF8Encoding(false));

        // 1) before=2 / after=2
        fx.Settings.ContextBefore = 2;
        fx.Settings.ContextAfter = 2;
        fx.SetPlayer(42000, 1440000, "\u200E今の字幕", srt);
        var two = await fx.Orchestrator.TriggerAsync(BridgePromptMode.Context);
        Assert.Equal(TriggerStatus.Copied, two.Status);
        var clipTwo = fx.Ui.ClipboardWrites.Last();
        Assert.Contains("【前文】\n前々\n前の字幕\n\n【后文】\n次の字幕\nその次\n\n【当前句】\n今の字幕", clipTwo);

        // 2) includeContext=false：带上下文热键也只发当前句，mode 为 current。
        fx.Settings.ContextBefore = 1;
        fx.Settings.ContextAfter = 1;
        fx.Settings.IncludeContext = false;
        fx.NextTrigger();
        fx.Ui.Clear();
        var currentOnly = await fx.Orchestrator.TriggerAsync(BridgePromptMode.Context);
        Assert.Equal(TriggerStatus.Copied, currentOnly.Status);
        Assert.Equal("current", currentOnly.Mode);
        var clipCurrent = fx.Ui.ClipboardWrites.Last();
        Assert.DoesNotContain("前の字幕", clipCurrent);
        Assert.DoesNotContain("次の字幕", clipCurrent);
        Assert.DoesNotContain("【前文】", clipCurrent);
        Assert.Contains("【当前句】\n今の字幕", clipCurrent);

        // 3) 字幕文件不存在：仍然发送当前句（不当作失败），日志说明只发当前句。
        fx.Settings.IncludeContext = true;
        var missingSrt = Path.Combine(fx.Temp.Path, "missing.srt");
        fx.SetPlayer(42000, 1440000, "今の字幕", missingSrt);
        fx.NextTrigger();
        fx.Ui.Clear();
        var missing = await fx.Orchestrator.TriggerAsync(BridgePromptMode.Context);
        Assert.Equal(TriggerStatus.Copied, missing.Status);
        var clipMissing = fx.Ui.ClipboardWrites.Last();
        Assert.DoesNotContain("【前文】", clipMissing);
        Assert.DoesNotContain("【后文】", clipMissing);
        Assert.Contains("【当前句】\n今の字幕", clipMissing);
        Assert.Contains("仅发送当前句", fx.ReadLog());

        // 4) ASS 上下文 + 时间轴延迟：position 50000 不在任何 cue 内，按文本就近匹配到 33000–34000 的“真ん中の台詞”。
        fx.SetPlayer(50000, 1440000, "\u200E真ん中の台詞\u200F", ass);
        fx.NextTrigger();
        fx.Ui.Clear();
        var assResult = await fx.Orchestrator.TriggerAsync(BridgePromptMode.Context);
        Assert.Equal(TriggerStatus.Copied, assResult.Status);
        var clipAss = fx.Ui.ClipboardWrites.Last();
        Assert.Contains("【前文】\n前の台詞\n\n【后文】\n次の台詞\n二行目\n\n【当前句】\n真ん中の台詞", clipAss);
        Assert.DoesNotContain("【前文】\n前の台詞\n\n【后文】\n次の台詞\\N二行目", clipAss);
        Assert.DoesNotContain("{\\", clipAss);
        Assert.Contains("match=text", fx.ReadLog());

        // 5) 当前句模式不读字幕文件、不带上下文。
        fx.NextTrigger();
        fx.Ui.Clear();
        var onlyCurrent = await fx.Orchestrator.TriggerAsync(BridgePromptMode.Current);
        Assert.Equal("current", onlyCurrent.Mode);
        var clipOnly = fx.Ui.ClipboardWrites.Last();
        Assert.DoesNotContain("前の台詞", clipOnly);
        Assert.DoesNotContain("次の台詞", clipOnly);
        Assert.Contains("【当前句】\n真ん中の台詞", clipOnly);
    }

    private static async Task InboundResultNotifications()
    {
        await using var fx = await OrchestratorFixture.CreateAsync();
        var srt = Path.Combine(fx.Temp.Path, "episode.ja.srt");
        File.WriteAllText(srt, SrtOne, new UTF8Encoding(false));
        fx.SetPlayer(42000, 1440000, "今の字幕", srt);

        await using var ws = await RawWsClient.ConnectAsync(fx.Server.Port, "/ws?token=" + fx.Settings.Token);
        await ws.ReadTextAsync();
        await ws.SendTextAsync("{\"type\":\"hello\",\"version\":\"0.5.0\"}");
        await Wait.UntilOrThrowAsync(() => fx.Server.HasHelloedClient, "hello");

        var sent = await fx.Orchestrator.TriggerAsync(BridgePromptMode.Context);
        Assert.Equal(TriggerStatus.Sent, sent.Status);
        await ws.ReadTextAsync(); // prompt

        await ws.SendTextAsync("{\"type\":\"ack\",\"id\":\"" + sent.PromptId + "\",\"kind\":\"accepted\"}");
        await ws.SendTextAsync("{\"type\":\"result\",\"id\":\"" + sent.PromptId + "\",\"ok\":false,\"state\":\"error\",\"detail\":\"输入框没找到，请手动粘贴\"}");
        await Wait.UntilOrThrowAsync(() => fx.Ui.Balloons.Any(b => b.Title.Contains("发送到 DeepSeek 失败")), "error result 应气泡提示");
        var errorBalloon = fx.Ui.Balloons.First(b => b.Title.Contains("发送到 DeepSeek 失败"));
        Assert.Contains("输入框没找到，请手动粘贴", errorBalloon.Message);
        Assert.Equal(BridgeBalloonKind.Error, errorBalloon.Kind);
        Assert.Equal(BridgeBalloonCategory.Error, errorBalloon.Category);

        var log = fx.ReadLog();
        Assert.Contains("ack", log);
        Assert.Contains("state=error", log);
        Assert.DoesNotContain("输入框没找到", log, "result.detail 不应写入日志。");
        Assert.DoesNotContain("今の字幕", log);

        await ws.SendTextAsync("{\"type\":\"result\",\"id\":\"x\",\"ok\":true,\"state\":\"sent\",\"detail\":\"\"}");
        await Wait.UntilOrThrowAsync(() => fx.Ui.Balloons.Any(b => b.Title.Contains("已发送到 DeepSeek")), "sent result 应气泡提示");
        Assert.Equal(BridgeBalloonCategory.SendStatus, fx.Ui.Balloons.First(b => b.Title.Contains("已发送到 DeepSeek")).Category);

        await ws.SendTextAsync("{\"type\":\"result\",\"id\":\"y\",\"ok\":true,\"state\":\"queued\"}");
        await Wait.UntilOrThrowAsync(() => fx.Ui.Balloons.Any(b => b.Title.Contains("已排队") || b.Title.Contains("正忙")), "queued result 应气泡提示");
        Assert.Equal(BridgeBalloonCategory.SendStatus, fx.Ui.Balloons.First(b => b.Title.Contains("已排队") || b.Title.Contains("正忙")).Category);

        // 缺少 detail/state 的失败 result 也能给出兜底提示，不崩。
        await ws.SendTextAsync("{\"type\":\"result\",\"id\":\"z\",\"ok\":false}");
        await Wait.UntilOrThrowAsync(() => fx.Ui.Balloons.Count(b => b.Title.Contains("发送到 DeepSeek 失败")) >= 2, "无 detail 的失败 result 也应有兜底提示");
        Assert.Equal(BridgeBalloonCategory.Error, fx.Ui.Balloons.Last(b => b.Title.Contains("发送到 DeepSeek 失败")).Category);

        // 连接仍正常。
        await ws.SendTextAsync("{\"type\":\"ping\"}");
        Assert.Equal("{\"type\":\"pong\"}", await ws.ReadTextAsync());
        Assert.True(fx.Server.HasHelloedClient);
        Assert.Empty(fx.Ui.ClipboardWrites);
    }

    private static async Task TimeoutScenario()
    {
        await using var fx = await OrchestratorFixture.CreateAsync(timeout: TimeSpan.FromMilliseconds(350));
        fx.Scenario("sleep", sleepMs: "15000");
        var stopwatch = Stopwatch.StartNew();
        var result = await fx.Orchestrator.TriggerAsync(BridgePromptMode.Context);
        stopwatch.Stop();
        Assert.Equal(TriggerStatus.Failed, result.Status);
        Assert.Contains("超时", result.UserMessage);
        Assert.True(stopwatch.ElapsedMilliseconds < 6000, $"超时处理耗时 {stopwatch.ElapsedMilliseconds} ms。");
        Assert.Empty(fx.Ui.ClipboardWrites);
        Assert.True(fx.Ui.Balloons.Any(b => b.Title.Contains("超时")), "超时应通过气泡提示。");
        Assert.Contains("超时", fx.ReadLog());

        // 超时之后恢复正常。
        var srt = Path.Combine(fx.Temp.Path, "episode.ja.srt");
        File.WriteAllText(srt, SrtOne, new UTF8Encoding(false));
        fx.SetPlayer(42000, 1440000, "今の字幕", srt);
        fx.NextTrigger();
        fx.Ui.Clear();
        var recovered = await fx.Orchestrator.TriggerAsync(BridgePromptMode.Context);
        Assert.Equal(TriggerStatus.Copied, recovered.Status);
        Assert.Count(1, fx.Ui.ClipboardWrites);
    }

    private static async Task DefaultDebounce()
    {
        using var temp = TempDir.Create("debounce-");
        var logger = new BridgeLogger(Path.Combine(temp.Path, "logs", "bridge.log"));
        await using var server = new BridgeWebSocketServer(logger);
        await server.StartAsync(0, "0123456789abcdef0123456789abcdef");
        var settings = new BridgeSettings { FushiCliPath = FakeCliFixture.ExePath };
        var ui = new FakeUi();
        var client = new FushiClient(logger, TimeSpan.FromSeconds(5), _ => new FushiCliDiscovery { Found = false, UserMessage = FushiCliLocator.NotFoundMessage });
        long now = 5000;
        using var orchestrator = new BridgeOrchestrator(() => settings, client, server, ui, logger, () => now);
        Assert.Equal(400, orchestrator.DebounceMs);

        var first = await orchestrator.TriggerAsync(BridgePromptMode.Context);
        Assert.Equal(TriggerStatus.Failed, first.Status); // stub CLI not found → 失败，但已占用去抖窗口。
        now += 200;
        var blocked = await orchestrator.TriggerAsync(BridgePromptMode.Current);
        Assert.Equal(TriggerStatus.Debounced, blocked.Status);
        now += 200; // 正好 400ms
        var allowed = await orchestrator.TriggerAsync(BridgePromptMode.Current);
        Assert.NotEqual(TriggerStatus.Debounced, allowed.Status);
        Assert.Contains("未找到", allowed.Message);

        // 在等待窗口内切换模式仍被同一窗口去抖。
        now += 100;
        var blockedCurrent = await orchestrator.TriggerAsync(BridgePromptMode.Context);
        Assert.Equal(TriggerStatus.Debounced, blockedCurrent.Status);

        logger.Dispose();
    }
}
