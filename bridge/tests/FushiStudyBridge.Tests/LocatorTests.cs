using FushiStudyBridge.Core;

namespace FushiStudyBridge.Tests;

internal static class LocatorTests
{
    public static void Register(List<TestCase> tests)
    {
        tests.Add(new TestCase("Locator: fushiCliPath beats env, registry, common dirs and PATH", ConfiguredWins));
        tests.Add(new TestCase("Locator: env override beats registry/common/PATH", EnvironmentWins));
        tests.Add(new TestCase("Locator: registry InstallLocation, app directory, common dirs, PATH fallbacks", FallbackOrder));
        tests.Add(new TestCase("Locator: missing explicit path warns and falls through; not-found is graceful", MissingAndNotFound));
        tests.Add(new TestCase("Locator: quotes/directories/relative paths are handled", Normalization));
    }

    private static string MakeCli(string root, string name = "fushi_cli.exe")
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, name);
        File.WriteAllText(path, "not a real exe; locator only checks existence");
        return path;
    }

    private static FushiCliLocatorProbe Probe(
        string? env = null,
        IReadOnlyList<string>? registry = null,
        IReadOnlyList<string>? common = null,
        string? baseDir = null,
        IReadOnlyList<string>? pathDirs = null) => new()
    {
        EnvironmentOverride = env,
        RegistryInstallDirectories = registry ?? Array.Empty<string>(),
        CommonDirectories = common ?? Array.Empty<string>(),
        BaseDirectory = baseDir,
        PathDirectories = pathDirs ?? Array.Empty<string>(),
    };

    private static async Task ConfiguredWins()
    {
        await Task.CompletedTask;
        using var temp = TempDir.Create();
        var exeA = MakeCli(Path.Combine(temp.Path, "A"));
        MakeCli(Path.Combine(temp.Path, "B"));
        MakeCli(Path.Combine(temp.Path, "C"));
        MakeCli(Path.Combine(temp.Path, "D"));
        MakeCli(Path.Combine(temp.Path, "E"));
        MakeCli(Path.Combine(temp.Path, "F"));

        var probe = Probe(
            env: Path.Combine(temp.Path, "B"),
            registry: new[] { Path.Combine(temp.Path, "C") },
            common: new[] { Path.Combine(temp.Path, "D") },
            baseDir: Path.Combine(temp.Path, "E"),
            pathDirs: new[] { Path.Combine(temp.Path, "F") });

        var found = FushiCliLocator.Locate(exeA, probe: probe);
        Assert.True(found.Found);
        Assert.Equal(Path.GetFullPath(exeA), found.Path);
        Assert.Equal("fushiCliPath", found.Source);
        Assert.Empty(found.Warnings);

        // 配置成目录也可以。
        var fromDir = FushiCliLocator.Locate(Path.Combine(temp.Path, "A"), probe: probe);
        Assert.True(fromDir.Found);
        Assert.Equal(Path.GetFullPath(exeA), fromDir.Path);
        Assert.Equal("fushiCliPath", fromDir.Source);
    }

    private static async Task EnvironmentWins()
    {
        await Task.CompletedTask;
        using var temp = TempDir.Create();
        MakeCli(Path.Combine(temp.Path, "B"));
        MakeCli(Path.Combine(temp.Path, "C"));
        MakeCli(Path.Combine(temp.Path, "D"));
        var probe = Probe(
            env: Path.Combine(temp.Path, "B"),
            registry: new[] { Path.Combine(temp.Path, "C") },
            common: new[] { Path.Combine(temp.Path, "D") });

        var found = FushiCliLocator.Locate(null, probe: probe);
        Assert.True(found.Found);
        Assert.Equal(Path.GetFullPath(Path.Combine(temp.Path, "B", "fushi_cli.exe")), found.Path);
        Assert.Equal("environment", found.Source);

        // 环境变量指向 exe 文件本身。
        var direct = FushiCliLocator.Locate(null, probe: Probe(env: Path.Combine(temp.Path, "B", "fushi_cli.exe")));
        Assert.True(direct.Found);
        Assert.Equal("environment", direct.Source);
    }

    private static async Task FallbackOrder()
    {
        await Task.CompletedTask;
        using var temp = TempDir.Create();
        var regExe = MakeCli(Path.Combine(temp.Path, "C"));
        var appExe = MakeCli(Path.Combine(temp.Path, "E"));
        var commonExe = MakeCli(Path.Combine(temp.Path, "D"));
        var pathExe = MakeCli(Path.Combine(temp.Path, "F"));

        var registry = FushiCliLocator.Locate(null, probe: Probe(
            registry: new[] { Path.Combine(temp.Path, "missing"), Path.Combine(temp.Path, "C") },
            common: new[] { Path.Combine(temp.Path, "D") },
            baseDir: Path.Combine(temp.Path, "E"),
            pathDirs: new[] { Path.Combine(temp.Path, "F") }));
        Assert.True(registry.Found);
        Assert.Equal(Path.GetFullPath(regExe), registry.Path);
        Assert.Equal("registry", registry.Source);

        var app = FushiCliLocator.Locate(null, probe: Probe(
            common: new[] { Path.Combine(temp.Path, "D") },
            baseDir: Path.Combine(temp.Path, "E"),
            pathDirs: new[] { Path.Combine(temp.Path, "F") }));
        Assert.True(app.Found);
        Assert.Equal(Path.GetFullPath(appExe), app.Path);
        Assert.Equal("app-directory", app.Source);

        var common = FushiCliLocator.Locate(null, probe: Probe(
            common: new[] { Path.Combine(temp.Path, "nope"), Path.Combine(temp.Path, "D") },
            baseDir: Path.Combine(temp.Path, "no-app-dir"),
            pathDirs: new[] { Path.Combine(temp.Path, "F") }));
        Assert.True(common.Found);
        Assert.Equal(Path.GetFullPath(commonExe), common.Path);
        Assert.Equal("common", common.Source);

        var fromPath = FushiCliLocator.Locate(null, probe: Probe(
            common: new[] { Path.Combine(temp.Path, "nope") },
            baseDir: Path.Combine(temp.Path, "no-app-dir"),
            pathDirs: new[] { Path.Combine(temp.Path, "nope2"), Path.Combine(temp.Path, "F") }));
        Assert.True(fromPath.Found);
        Assert.Equal(Path.GetFullPath(pathExe), fromPath.Path);
        Assert.Equal("path", fromPath.Source);
    }

    private static async Task MissingAndNotFound()
    {
        await Task.CompletedTask;
        using var temp = TempDir.Create();
        var envExe = MakeCli(Path.Combine(temp.Path, "B"));
        var missingConfigured = Path.Combine(temp.Path, "does-not-exist", "fushi_cli.exe");
        var found = FushiCliLocator.Locate(missingConfigured, probe: Probe(env: Path.Combine(temp.Path, "B")));
        Assert.True(found.Found, "配置路径不存在时应继续自动查找。");
        Assert.Equal(Path.GetFullPath(envExe), found.Path);
        Assert.Equal("environment", found.Source);
        Assert.NotEmpty(found.Warnings);
        Assert.Contains("不存在", string.Join(" ", found.Warnings));
        Assert.Contains(missingConfigured, string.Join(" ", found.Searched));

        // 配置指向没有 exe 的目录 → 警告并回退。
        var dirWithoutExe = Path.Combine(temp.Path, "empty-dir");
        Directory.CreateDirectory(dirWithoutExe);
        var fallback = FushiCliLocator.Locate(dirWithoutExe, probe: Probe(common: new[] { Path.Combine(temp.Path, "B") }));
        Assert.True(fallback.Found);
        Assert.Equal("common", fallback.Source);
        Assert.NotEmpty(fallback.Warnings);

        // 完全找不到：不抛异常，返回可展示信息。
        var none = FushiCliLocator.Locate(null, probe: Probe(
            env: Path.Combine(temp.Path, "missing-env"),
            registry: new[] { Path.Combine(temp.Path, "missing-reg") },
            common: new[] { Path.Combine(temp.Path, "missing-common") },
            baseDir: Path.Combine(temp.Path, "missing-base"),
            pathDirs: new[] { Path.Combine(temp.Path, "missing-path") }));
        Assert.False(none.Found);
        Assert.Null(none.Path);
        Assert.NotEmpty(none.Searched);
        Assert.Contains("未找到 fushi_cli.exe", none.UserMessage);
        Assert.Contains("fushiCliPath", none.UserMessage);
        Assert.NotEmpty(none.Warnings);
        Assert.Contains("不存在", string.Join(" ", none.Warnings));
    }

    private static async Task Normalization()
    {
        await Task.CompletedTask;
        using var temp = TempDir.Create();
        var exeB = MakeCli(Path.Combine(temp.Path, "B"));
        var probe = Probe(env: "\"" + exeB + "\"");
        var quoted = FushiCliLocator.Locate(null, probe: probe);
        Assert.True(quoted.Found, "环境变量带引号时应被清理。");
        Assert.Equal(Path.GetFullPath(exeB), quoted.Path);

        // 任意文件名（显式给出时）也可用：测试用 fake CLI 依赖这一点。
        var customExe = MakeCli(Path.Combine(temp.Path, "custom"), "FakeFushiCli.exe");
        var custom = FushiCliLocator.Locate(customExe, probe: new FushiCliLocatorProbe());
        Assert.True(custom.Found);
        Assert.Equal(Path.GetFullPath(customExe), custom.Path);
        Assert.Equal("fushiCliPath", custom.Source);

        // 不存在的路径不会抛异常。
        var bad = FushiCliLocator.Locate("Z:\\\0invalid", probe: new FushiCliLocatorProbe());
        Assert.False(bad.Found);
        Assert.NotEmpty(bad.Searched);
    }
}
