using System.Text;
using FushiStudyBridge.Core;

namespace FushiStudyBridge.Tests;

internal static class LoggerTests
{
    public static void Register(List<TestCase> tests)
    {
        tests.Add(new TestCase("Logger: writes timestamped levels, flattens newlines, includes exception summary", BasicLogging));
        tests.Add(new TestCase("Logger: rolls bridge.log → bridge.log.1 when exceeding max bytes", Rolling));
        tests.Add(new TestCase("Logger: Null logger and unwritable paths never throw", SafeFailure));
        tests.Add(new TestCase("Logger: concurrent writes are not lost or interleaved", ConcurrentWrites));
    }

    private static async Task BasicLogging()
    {
        await Task.CompletedTask;
        using var temp = TempDir.Create("log-");
        var path = Path.Combine(temp.Path, "logs", "bridge.log");
        using (var logger = new BridgeLogger(path))
        {
            logger.Debug("debug-message");
            logger.Info("info-message");
            logger.Warn("warn-message");
            logger.Error("error-message");
            logger.Error("with exception\nsecond line", new InvalidOperationException("boom"));
        }

        Assert.True(File.Exists(path));
        var text = File.ReadAllText(path, Encoding.UTF8);
        Assert.Contains("[DEBUG] debug-message", text);
        Assert.Contains("[INFO] info-message", text);
        Assert.Contains("[WARN] warn-message", text);
        Assert.Contains("[ERROR] error-message", text);
        Assert.Contains("with exception second line", text);
        Assert.Contains("System.InvalidOperationException: boom", text);
        Assert.Equal(5, text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length, "每个日志调用应只占一行。");
        Assert.Matches(@"\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} \[INFO\]", text);
        var bytes = File.ReadAllBytes(path);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "日志应为无 BOM UTF-8。");
    }

    private static async Task Rolling()
    {
        await Task.CompletedTask;
        using var temp = TempDir.Create("log-roll-");
        var path = Path.Combine(temp.Path, "logs", "bridge.log");
        using (var logger = new BridgeLogger(path, maxBytes: 1024))
        {
            for (var i = 0; i < 12; i++)
            {
                logger.Info($"rolling-line-{i:000}-" + new string('x', 60));
            }
        }

        var rolled = path + ".1";
        Assert.True(File.Exists(rolled), "超过上限后应生成 bridge.log.1。");
        Assert.True(File.Exists(path));
        var current = File.ReadAllText(path, Encoding.UTF8);
        var older = File.ReadAllText(rolled, Encoding.UTF8);
        Assert.Contains("rolling-line-011", current);
        Assert.DoesNotContain("rolling-line-000", current);
        Assert.Contains("rolling-line-000", older);
        Assert.DoesNotContain("rolling-line-011", older);
        Assert.True(new FileInfo(path).Length <= 1024 + 512, $"当前日志文件应保持较小：{new FileInfo(path).Length} 字节。");
        Assert.True(new FileInfo(rolled).Length > 500);
    }

    private static async Task SafeFailure()
    {
        await Task.CompletedTask;
        BridgeLogger.Null.Debug("ignored");
        BridgeLogger.Null.Info("ignored");
        BridgeLogger.Null.Warn("ignored");
        BridgeLogger.Null.Error("ignored", new Exception("x"));
        BridgeLogger.Null.Dispose();
        BridgeLogger.Null.Dispose();

        using var temp = TempDir.Create("log-bad-");
        var blocker = Path.Combine(temp.Path, "blocker");
        File.WriteAllText(blocker, "x");
        var logger = new BridgeLogger(Path.Combine(blocker, "logs", "bridge.log"));
        logger.Info("cannot write because parent is a file");
        logger.Error("still no throw", new Exception("inner"));
        logger.Dispose();
        logger.Info("after dispose is ignored");

        // 路径本身是一个目录 → 同样吞掉异常。
        var dirPath = Path.Combine(temp.Path, "logdir");
        Directory.CreateDirectory(dirPath);
        var logger2 = new BridgeLogger(dirPath);
        logger2.Info("directory path");
        logger2.Dispose();
    }

    private static async Task ConcurrentWrites()
    {
        await Task.CompletedTask;
        using var temp = TempDir.Create("log-concurrent-");
        var path = Path.Combine(temp.Path, "logs", "bridge.log");
        using (var logger = new BridgeLogger(path, maxBytes: 10 * 1024 * 1024))
        {
            var tasks = Enumerable.Range(0, 8).Select(worker => Task.Run(() =>
            {
                for (var i = 0; i < 40; i++)
                {
                    logger.Info($"worker-{worker}-line-{i:000}");
                }
            })).ToArray();
            await Task.WhenAll(tasks);
        }

        var lines = File.ReadAllLines(path, Encoding.UTF8);
        Assert.Equal(320, lines.Length);
        for (var worker = 0; worker < 8; worker++)
        {
            for (var i = 0; i < 40; i++)
            {
                Assert.True(lines.Any(l => l.Contains($"worker-{worker}-line-{i:000}")), $"缺少 worker-{worker}-line-{i:000}。");
            }
        }

        Assert.True(lines.All(l => l.Contains("[INFO]") && l.StartsWith("20", StringComparison.Ordinal)), "每行都应是完整日志记录。");
    }
}
