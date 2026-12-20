using System.Text;
using System.Text.Json;

namespace FakeFushiCli;

/// <summary>
/// 测试用假 fushi_cli：只响应 `video player --json --no-launch` 这一组参数，
/// 通过环境变量 FAKE_FUSHI_SCENARIO 切换成功/各种失败场景。
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(false);
        }
        catch
        {
            // ignore
        }

        var scenario = Environment.GetEnvironmentVariable("FAKE_FUSHI_SCENARIO") ?? "success";

        var argsFile = Environment.GetEnvironmentVariable("FAKE_FUSHI_ARGS_FILE");
        if (!string.IsNullOrEmpty(argsFile))
        {
            try
            {
                File.WriteAllText(argsFile, JsonSerializer.Serialize(args), new UTF8Encoding(false));
            }
            catch
            {
                // ignore
            }
        }

        switch (scenario)
        {
            case "success":
                WriteSuccess();
                return 0;

            case "file":
            case "bomJson":
            {
                var jsonFile = Environment.GetEnvironmentVariable("FAKE_FUSHI_JSON_FILE");
                if (string.IsNullOrEmpty(jsonFile) || !File.Exists(jsonFile))
                {
                    Console.Error.WriteLine("missing FAKE_FUSHI_JSON_FILE");
                    return 2;
                }

                var text = File.ReadAllText(jsonFile, Encoding.UTF8);
                if (scenario == "bomJson")
                {
                    var stdout = Console.OpenStandardOutput();
                    stdout.Write(new byte[] { 0xEF, 0xBB, 0xBF });
                    stdout.Flush();
                }

                Console.Out.Write(text);
                Console.Out.Flush();
                return 0;
            }

            case "notActive":
                Console.Out.Write("{\"active\":false,\"ready\":false,\"cue\":\"\",\"title\":\"\",\"positionMs\":0,\"durationMs\":0}");
                return 0;

            case "notReady":
                Console.Out.Write("{\"active\":true,\"ready\":false,\"cue\":\"\",\"title\":\"\",\"positionMs\":0,\"durationMs\":0}");
                return 0;

            case "emptyCue":
                Console.Out.Write("{\"active\":true,\"ready\":true,\"cue\":\"\\u200e \\u200e\",\"title\":\"T\",\"subtitle\":\"x.srt\",\"positionMs\":0,\"durationMs\":0}");
                return 0;

            case "invalidJson":
                Console.Out.Write("not json at all");
                return 0;

            case "nonObject":
                Console.Out.Write("[1,2,3]");
                return 0;

            case "exit69":
                Console.Error.WriteLine("fushi app is not running");
                return 69;

            case "crash":
                Console.Error.WriteLine("something went wrong");
                return 3;

            case "sleep":
                var msText = Environment.GetEnvironmentVariable("FAKE_FUSHI_SLEEP_MS") ?? "5000";
                int.TryParse(msText, out var sleepMs);
                if (sleepMs <= 0)
                {
                    sleepMs = 5000;
                }

                Thread.Sleep(sleepMs);
                WriteSuccess();
                return 0;

            default:
                Console.Error.WriteLine("unknown scenario: " + scenario);
                return 64;
        }
    }

    private static void WriteSuccess()
    {
        var subtitle = Environment.GetEnvironmentVariable("FAKE_FUSHI_SUBTITLE") ?? "";
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["active"] = true,
            ["ready"] = true,
            ["bookUid"] = "test-book-uid",
            ["title"] = "テスト作品 S01E02「約束」",
            ["playing"] = true,
            ["positionMs"] = 42000,
            ["durationMs"] = 1440000,
            ["speed"] = 1.0,
            ["volume"] = 100.0,
            ["audioTrack"] = null,
            ["subtitle"] = subtitle,
            ["secondarySubtitle"] = null,
            ["cue"] = "\u200eこれは テストの字幕です",
        });
        Console.Out.Write(json);
        Console.Out.Flush();
    }
}
