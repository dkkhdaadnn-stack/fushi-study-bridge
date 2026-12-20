using System.Text;

namespace FushiStudyBridge.Tests;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(false);
        }
        catch
        {
            // ignore
        }

        var tests = new List<TestCase>();
        SettingsTests.Register(tests);
        SubtitleCleanerTests.Register(tests);
        SrtParserTests.Register(tests);
        AssParserTests.Register(tests);
        TextFileReaderTests.Register(tests);
        ContextTests.Register(tests);
        PromptBuilderTests.Register(tests);
        HotkeyTests.Register(tests);
        LocatorTests.Register(tests);
        FushiClientTests.Register(tests);
        WebSocketTests.Register(tests);
        OrchestratorTests.Register(tests);
        LoggerTests.Register(tests);
        LiveTests.Register(tests);

        var exitCode = await TestRunner.RunAsync(tests, args);
        return exitCode;
    }
}
