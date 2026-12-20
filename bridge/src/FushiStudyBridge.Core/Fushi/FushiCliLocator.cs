using System.Security;
using Microsoft.Win32;

namespace FushiStudyBridge.Core;

/// <summary>fushi_cli.exe 的查找结果。找不到时 Found=false 且 UserMessage 可直接展示。</summary>
public sealed class FushiCliDiscovery
{
    public bool Found { get; init; }

    public string? Path { get; init; }

    /// <summary>fushiCliPath / environment / registry / app-directory / common / path。</summary>
    public string Source { get; init; } = "";

    public IReadOnlyList<string> Searched { get; init; } = Array.Empty<string>();

    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();

    public string UserMessage { get; init; } = "";
}

/// <summary>查找时可注入的环境信息（默认取本机环境；测试可完全控制）。</summary>
public sealed class FushiCliLocatorProbe
{
    public const string FileName = "fushi_cli.exe";

    public string? EnvironmentOverride { get; init; }

    public IReadOnlyList<string> RegistryInstallDirectories { get; init; } = Array.Empty<string>();

    public IReadOnlyList<string> CommonDirectories { get; init; } = Array.Empty<string>();

    public string? BaseDirectory { get; init; }

    public IReadOnlyList<string> PathDirectories { get; init; } = Array.Empty<string>();

    public static FushiCliLocatorProbe CreateDefault(BridgeLogger? logger = null)
    {
        var common = new List<string>();
        AddIfNotEmpty(common, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Fushi");
        AddIfNotEmpty(common, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Fushi");
        AddIfNotEmpty(common, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Fushi");
        AddIfNotEmpty(common, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Fushi");

        var pathDirs = new List<string>();
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var part in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var cleaned = part.Trim().Trim('"');
            if (cleaned.Length > 0)
            {
                pathDirs.Add(cleaned);
            }
        }

        return new FushiCliLocatorProbe
        {
            EnvironmentOverride = Environment.GetEnvironmentVariable(BridgeInfo.FushiCliEnvVar),
            RegistryInstallDirectories = RegistryUninstallReader.ReadFushiInstallLocations(logger),
            CommonDirectories = common,
            BaseDirectory = AppContext.BaseDirectory,
            PathDirectories = pathDirs,
        };
    }

    private static void AddIfNotEmpty(List<string> list, string root, params string[] parts)
    {
        if (string.IsNullOrWhiteSpace(root))
        {
            return;
        }

        var path = root;
        foreach (var part in parts)
        {
            path = Path.Combine(path, part);
        }

        list.Add(path);
    }
}

/// <summary>
/// 按优先级查找 fushi_cli.exe：
/// settings.fushiCliPath &gt; 环境变量 FUSHI_STUDY_BRIDGE_FUSHI_CLI &gt; 注册表卸载项 InstallLocation
/// &gt; 程序所在目录 &gt; 常见安装目录 &gt; PATH。
/// 仅做文件存在性检查，不执行、不写入 Fushi 目录。
/// </summary>
public static class FushiCliLocator
{
    public const string NotFoundMessage =
        "未找到 fushi_cli.exe。请确认 Fushi 已安装，或在 settings.json 的 fushiCliPath 中填写 fushi_cli.exe 的完整路径，然后点击“重新加载设置”。";

    public static FushiCliDiscovery Locate(string? configuredPath, BridgeLogger? logger = null, FushiCliLocatorProbe? probe = null)
    {
        probe ??= FushiCliLocatorProbe.CreateDefault(logger);
        logger ??= BridgeLogger.Null;

        var searched = new List<string>();
        var warnings = new List<string>();
        var attempted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        FushiCliDiscovery? TryFile(string candidate, string source)
        {
            if (!attempted.Add(candidate))
            {
                return null;
            }

            searched.Add(candidate);
            if (File.Exists(candidate))
            {
                return new FushiCliDiscovery
                {
                    Found = true,
                    Path = Path.GetFullPath(candidate),
                    Source = source,
                    Searched = searched,
                    Warnings = warnings,
                };
            }

            return null;
        }

        FushiCliDiscovery? TryInputPath(string? raw, string source, bool warnIfMissing)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            var text = raw.Trim().Trim('"').Trim();
            if (text.Length == 0)
            {
                return null;
            }

            try
            {
                text = Environment.ExpandEnvironmentVariables(text);
                if (!Path.IsPathRooted(text))
                {
                    text = Path.GetFullPath(text);
                }

                if (Directory.Exists(text))
                {
                    var fromDir = TryFile(Path.Combine(text, FushiCliLocatorProbe.FileName), source);
                    if (fromDir == null && warnIfMissing)
                    {
                        warnings.Add($"目录中未找到 {FushiCliLocatorProbe.FileName}：{text}（继续自动查找）");
                    }

                    return fromDir;
                }

                if (File.Exists(text))
                {
                    return TryFile(text, source);
                }

                if (warnIfMissing)
                {
                    warnings.Add($"指定的 fushi_cli.exe 不存在：{text}（继续自动查找）");
                }

                if (attempted.Add(text))
                {
                    searched.Add(text);
                }
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException or SecurityException)
            {
                warnings.Add($"路径无效：{raw}（继续自动查找）");
            }

            return null;
        }

        // 1. settings.fushiCliPath
        var found = TryInputPath(configuredPath, "fushiCliPath", warnIfMissing: true);
        if (found != null)
        {
            return Complete(found, logger);
        }

        // 2. 环境变量
        found = TryInputPath(probe.EnvironmentOverride, "environment", warnIfMissing: true);
        if (found != null)
        {
            return Complete(found, logger);
        }

        // 3. 注册表卸载项 InstallLocation
        foreach (var dir in probe.RegistryInstallDirectories)
        {
            found = TryInputPath(dir, "registry", warnIfMissing: false);
            if (found != null)
            {
                return Complete(found, logger);
            }
        }

        // 4. 程序所在目录
        if (!string.IsNullOrWhiteSpace(probe.BaseDirectory))
        {
            found = TryDirectory(probe.BaseDirectory, "app-directory");
            if (found != null)
            {
                return Complete(found, logger);
            }
        }

        // 5. 常见目录
        foreach (var dir in probe.CommonDirectories)
        {
            found = TryDirectory(dir, "common");
            if (found != null)
            {
                return Complete(found, logger);
            }
        }

        // 6. PATH
        foreach (var dir in probe.PathDirectories)
        {
            found = TryDirectory(dir, "path");
            if (found != null)
            {
                return Complete(found, logger);
            }
        }

        foreach (var warning in warnings)
        {
            logger.Warn("查找 fushi_cli.exe：" + warning);
        }

        logger.Warn($"未找到 fushi_cli.exe（已检查 {searched.Count} 个位置）。");
        logger.Debug("查找位置：" + string.Join(" | ", searched));
        return new FushiCliDiscovery
        {
            Found = false,
            Source = "",
            Searched = searched,
            Warnings = warnings,
            UserMessage = NotFoundMessage,
        };

        FushiCliDiscovery? TryDirectory(string dir, string source)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(dir))
                {
                    return null;
                }

                var cleaned = Environment.ExpandEnvironmentVariables(dir.Trim().Trim('"').Trim());
                if (cleaned.Length == 0)
                {
                    return null;
                }

                return TryFile(Path.Combine(cleaned, FushiCliLocatorProbe.FileName), source);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException or SecurityException)
            {
                return null;
            }
        }
    }

    private static FushiCliDiscovery Complete(FushiCliDiscovery discovery, BridgeLogger logger)
    {
        foreach (var warning in discovery.Warnings)
        {
            logger.Warn("查找 fushi_cli.exe：" + warning);
        }

        logger.Info($"已找到 fushi_cli.exe（来源：{discovery.Source}）：{discovery.Path}");
        return discovery;
    }
}

/// <summary>只读查询注册表卸载项，找 Fushi 的 InstallLocation。任何异常都吞掉并记 DEBUG。</summary>
internal static class RegistryUninstallReader
{
    public static IReadOnlyList<string> ReadFushiInstallLocations(BridgeLogger? logger = null)
    {
        var results = new List<string>();
        if (!OperatingSystem.IsWindows())
        {
            return results;
        }

        const string uninstallSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        var views = new[]
        {
            (RegistryHive.LocalMachine, RegistryView.Registry64),
            (RegistryHive.LocalMachine, RegistryView.Registry32),
            (RegistryHive.CurrentUser, RegistryView.Registry64),
            (RegistryHive.CurrentUser, RegistryView.Registry32),
        };

        foreach (var (hive, view) in views)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var root = baseKey.OpenSubKey(uninstallSubKey);
                if (root == null)
                {
                    continue;
                }

                foreach (var name in root.GetSubKeyNames())
                {
                    try
                    {
                        using var app = root.OpenSubKey(name);
                        if (app == null)
                        {
                            continue;
                        }

                        var displayName = app.GetValue("DisplayName") as string ?? "";
                        var installLocation = (app.GetValue("InstallLocation") as string ?? "").Trim().Trim('"');
                        if (displayName.IndexOf("Fushi", StringComparison.OrdinalIgnoreCase) < 0
                            && installLocation.IndexOf("Fushi", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            continue;
                        }

                        if (installLocation.Length > 0)
                        {
                            results.Add(installLocation);
                        }

                        var icon = (app.GetValue("DisplayIcon") as string ?? "").Trim();
                        if (icon.Length > 0)
                        {
                            var iconPath = icon;
                            if (iconPath.StartsWith("\"", StringComparison.Ordinal))
                            {
                                var endQuote = iconPath.IndexOf('"', 1);
                                if (endQuote > 1)
                                {
                                    iconPath = iconPath.Substring(1, endQuote - 1);
                                }
                            }
                            else
                            {
                                var comma = iconPath.LastIndexOf(',');
                                if (comma > 0)
                                {
                                    iconPath = iconPath.Substring(0, comma);
                                }
                            }

                            var iconDir = Path.GetDirectoryName(iconPath.Trim());
                            if (!string.IsNullOrEmpty(iconDir)
                                && iconDir.IndexOf("Fushi", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                results.Add(iconDir);
                            }
                        }
                    }
                    catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
                    {
                        logger?.Debug($"读取卸载项 {name} 失败：{ex.GetType().Name}");
                    }
                }
            }
            catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException or PlatformNotSupportedException)
            {
                logger?.Debug($"读取注册表卸载项失败（{hive}/{view}）：{ex.GetType().Name}");
            }
        }

        return results.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
