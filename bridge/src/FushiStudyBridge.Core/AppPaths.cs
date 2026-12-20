using System.Security.Cryptography;
using System.Text;

namespace FushiStudyBridge.Core;

/// <summary>数据目录、配对地址与单实例 Mutex 名称的解析。</summary>
public static class AppPaths
{
    public static string DefaultDataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), BridgeInfo.DefaultDataDirName);

    /// <summary>
    /// 解析数据目录：--data-dir 参数 &gt; FUSHI_STUDY_BRIDGE_DATA_DIR &gt; %LOCALAPPDATA%\FushiStudyBridge。
    /// 解析失败时回退到默认目录，并通过 <paramref name="error"/> 返回可展示的提示。
    /// </summary>
    public static string ResolveDataDir(
        IReadOnlyList<string> args,
        out string? error,
        Func<string, string?>? envLookup = null,
        string? currentDirectory = null)
    {
        envLookup ??= Environment.GetEnvironmentVariable;
        error = null;

        string? fromArgs = null;
        if (args != null)
        {
            for (var i = 0; i < args.Count; i++)
            {
                var arg = args[i];
                if (arg == BridgeInfo.DataDirArg)
                {
                    if (i + 1 >= args.Count || string.IsNullOrWhiteSpace(args[i + 1]))
                    {
                        error = "启动参数 --data-dir 缺少目录路径，已使用默认数据目录。";
                        fromArgs = null;
                        break;
                    }

                    fromArgs = args[i + 1];
                    break;
                }

                if (arg.StartsWith(BridgeInfo.DataDirArg + "=", StringComparison.Ordinal))
                {
                    var value = arg.Substring(BridgeInfo.DataDirArg.Length + 1);
                    if (string.IsNullOrWhiteSpace(value))
                    {
                        error = "启动参数 --data-dir= 缺少目录路径，已使用默认数据目录。";
                        break;
                    }

                    fromArgs = value;
                    break;
                }
            }
        }

        var fromEnv = envLookup(BridgeInfo.DataDirEnvVar);

        foreach (var (raw, source) in new[] { (fromArgs, "--data-dir"), (fromEnv, BridgeInfo.DataDirEnvVar) })
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            if (TryNormalizeDirectory(raw, currentDirectory, out var normalized))
            {
                return normalized;
            }

            error = $"无法使用 {source} 指定的数据目录（路径无效）：{raw}。已使用默认数据目录。";
        }

        TryNormalizeDirectory(DefaultDataDir, currentDirectory, out var fallback);
        return fallback ?? DefaultDataDir;
    }

    public static string ResolveDataDir(IReadOnlyList<string> args, out string? error)
        => ResolveDataDir(args, out error, Environment.GetEnvironmentVariable, null);

    private static bool TryNormalizeDirectory(string raw, string? currentDirectory, out string normalized)
    {
        normalized = "";
        try
        {
            var expanded = Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"'));
            if (string.IsNullOrWhiteSpace(expanded))
            {
                return false;
            }

            var full = Path.IsPathRooted(expanded)
                ? Path.GetFullPath(expanded)
                : Path.GetFullPath(expanded, string.IsNullOrEmpty(currentDirectory) ? Environment.CurrentDirectory : currentDirectory);

            // 去掉末尾分隔符，但保留盘符根（例如 C:\）。
            full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (full.Length == 2 && full[1] == ':')
            {
                full += Path.DirectorySeparatorChar;
            }

            normalized = full;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException)
        {
            return false;
        }
    }

    public static string SettingsFile(string dataDir) => Path.Combine(dataDir, "settings.json");

    public static string LogsDirectory(string dataDir) => Path.Combine(dataDir, "logs");

    public static string LogFile(string dataDir) => Path.Combine(LogsDirectory(dataDir), "bridge.log");

    public static string BuildPairingUrl(int port, string token)
        => $"ws://{BridgeInfo.DefaultHost}:{port}{BridgeInfo.WebSocketPath}?token={token}";

    /// <summary>每个数据目录一个本地会话级单实例 Mutex（不同 --data-dir 可并行做隔离测试）。</summary>
    public static string SingleInstanceMutexName(string dataDir)
    {
        var normalized = (dataDir ?? "").Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToLowerInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        var suffix = Convert.ToHexString(hash, 0, 8).ToLowerInvariant();
        return @"Local\FushiStudyBridge-" + suffix;
    }
}
