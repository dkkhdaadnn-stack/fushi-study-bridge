using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace FushiStudyBridge.Core;

/// <summary>
/// 只读的 Fushi 状态读取器。固定执行 `fushi_cli.exe video player --json --no-launch`：
/// 全局参数 --json / --no-launch 放在子命令之后；绝不传 launch，绝不写 Fushi 目录/数据库。
/// </summary>
public sealed class FushiClient
{
    /// <summary>唯一允许执行的子命令与参数（顺序即实际传入顺序）。</summary>
    public static readonly IReadOnlyList<string> PlayerQueryArguments = new[] { "video", "player", "--json", "--no-launch" };

    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMilliseconds(2500);

    private readonly BridgeLogger _logger;
    private readonly TimeSpan _timeout;
    private readonly Func<string?, FushiCliDiscovery> _discover;

    public FushiClient(BridgeLogger? logger = null, TimeSpan? timeout = null, Func<string?, FushiCliDiscovery>? discover = null)
    {
        _logger = logger ?? BridgeLogger.Null;
        _timeout = timeout ?? DefaultTimeout;
        if (_timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), "超时时间必须大于 0。");
        }

        _discover = discover ?? (path => FushiCliLocator.Locate(path, _logger));
    }

    public TimeSpan Timeout => _timeout;

    public async Task<FushiQueryResult> QueryPlayerAsync(string? configuredCliPath, CancellationToken ct = default)
    {
        FushiCliDiscovery discovery;
        try
        {
            discovery = _discover(configuredCliPath);
        }
        catch (Exception ex)
        {
            _logger.Error("查找 fushi_cli.exe 时出错", ex);
            return FushiQueryResult.Failure(
                FushiQueryError.CliNotFound,
                FushiCliLocator.NotFoundMessage,
                $"{ex.GetType().Name}: {ex.Message}");
        }

        if (!discovery.Found || string.IsNullOrWhiteSpace(discovery.Path))
        {
            var message = string.IsNullOrWhiteSpace(discovery.UserMessage) ? FushiCliLocator.NotFoundMessage : discovery.UserMessage;
            _logger.Warn($"无法读取 Fushi 状态：未找到 fushi_cli.exe（已检查 {discovery.Searched.Count} 个位置）。");
            return FushiQueryResult.Failure(FushiQueryError.CliNotFound, message);
        }

        return await RunCliAsync(discovery.Path!, ct).ConfigureAwait(false);
    }

    private async Task<FushiQueryResult> RunCliAsync(string exePath, CancellationToken ct)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = exePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
            WorkingDirectory = Path.GetDirectoryName(exePath) ?? Environment.CurrentDirectory,
        };
        foreach (var arg in PlayerQueryArguments)
        {
            startInfo.ArgumentList.Add(arg);
        }

        Process? process = null;
        try
        {
            process = new Process { StartInfo = startInfo };
            try
            {
                if (!process.Start())
                {
                    _logger.Error("fushi_cli.exe 未能启动（Process.Start 返回 false）。");
                    return FushiQueryResult.Failure(
                        FushiQueryError.ProcessFailed,
                        "无法启动 fushi_cli.exe。请确认 fushiCliPath 指向可执行文件，并且 Fushi 安装完整。");
                }
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                _logger.Error("启动 fushi_cli.exe 失败", ex);
                return FushiQueryResult.Failure(
                    FushiQueryError.ProcessFailed,
                    "无法启动 fushi_cli.exe。请确认 fushiCliPath 指向可执行文件，并且 Fushi 安装完整。",
                    $"{ex.GetType().Name}: {ex.Message}");
            }

            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();

            using var timeoutCts = new CancellationTokenSource(_timeout);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);

            try
            {
                await process.WaitForExitAsync(linkedCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                    }
                }
                catch
                {
                    // 进程可能已退出。
                }

                try
                {
                    await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMilliseconds(1000)).ConfigureAwait(false);
                }
                catch
                {
                    // ignore
                }

                await DrainQuietlyAsync(stdoutTask).ConfigureAwait(false);
                await DrainQuietlyAsync(stderrTask).ConfigureAwait(false);

                if (ct.IsCancellationRequested)
                {
                    _logger.Info("读取 Fushi 状态已取消。");
                    return FushiQueryResult.Failure(FushiQueryError.Unexpected, "读取已取消。");
                }

                _logger.Warn($"读取 Fushi 状态超时（{_timeout.TotalMilliseconds:0} ms），已终止 fushi_cli 进程。");
                return FushiQueryResult.Failure(
                    FushiQueryError.Timeout,
                    $"读取 Fushi 播放状态超时（{_timeout.TotalSeconds.ToString("0.##", CultureInfo.InvariantCulture)} 秒）。请确认 Fushi 正在运行且没有卡住，然后重试。",
                    $"timeout after {_timeout.TotalMilliseconds:0} ms");
            }

            // 进程退出后等 stdout/stderr 收尾；防极端情况下子进程占用管道导致卡死。
            var stdout = await ReadQuietlyAsync(stdoutTask, 1000).ConfigureAwait(false);
            var stderr = await ReadQuietlyAsync(stderrTask, 1000).ConfigureAwait(false);
            int exitCode;
            try
            {
                exitCode = process.ExitCode;
            }
            catch (InvalidOperationException)
            {
                exitCode = -1;
            }

            var result = InterpretResult(exitCode, stdout, stderr);
            LogResult(result, exitCode);
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.Error("读取 Fushi 状态时发生意外错误", ex);
            return FushiQueryResult.Failure(
                FushiQueryError.Unexpected,
                "读取字幕时发生意外错误，详情见日志。",
                $"{ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            try
            {
                process?.Dispose();
            }
            catch
            {
                // ignore
            }
        }
    }

    private void LogResult(FushiQueryResult result, int exitCode)
    {
        if (result.Ok && result.State != null)
        {
            var state = result.State;
            // 只记录元数据与长度，不记录标题/字幕原文。
            _logger.Info(
                $"Fushi 状态读取成功：positionMs={state.PositionMs}, durationMs={state.DurationMs}, playing={state.Playing}, " +
                $"cueChars={SubtitleCleaner.Clean(state.Cue).Length}, hasSubtitleFile={!string.IsNullOrWhiteSpace(state.SubtitlePath)}");
            return;
        }

        var detail = string.IsNullOrWhiteSpace(result.TechnicalDetail) ? "" : $", detail={result.TechnicalDetail}";
        _logger.Warn($"Fushi 状态读取失败：error={result.Error}, exitCode={exitCode}{detail}");
    }

    /// <summary>
    /// 把一次进程执行结果解释为强类型结果（纯函数，便于单元测试）。
    /// 不会把 stdout 原文放进错误详情，避免把字幕内容带进日志。
    /// </summary>
    public static FushiQueryResult InterpretResult(int exitCode, string? stdout, string? stderr)
    {
        stdout ??= "";
        stderr ??= "";

        if (exitCode != 0)
        {
            var detail = BuildFailureDetail(exitCode, stderr);
            if (exitCode == 69)
            {
                return FushiQueryResult.Failure(
                    FushiQueryError.ProcessFailed,
                    "Fushi 未在运行，或当前没有可读取的播放状态。请先打开 Fushi 的视频播放页，再按热键。",
                    detail);
            }

            return FushiQueryResult.Failure(
                FushiQueryError.ProcessFailed,
                $"fushi_cli 调用失败（退出码 {exitCode}）。请确认 Fushi 正在运行；详情见日志。",
                detail);
        }

        if (string.IsNullOrWhiteSpace(stdout))
        {
            return FushiQueryResult.Failure(
                FushiQueryError.InvalidOutput,
                "fushi_cli 没有返回任何状态数据。请确认 Fushi 版本受支持，详情见日志。",
                "empty stdout");
        }

        if (!TryParseState(stdout, out var state, out var parseError))
        {
            return FushiQueryResult.Failure(
                FushiQueryError.InvalidOutput,
                "无法解析 fushi_cli 返回的状态数据。请确认 Fushi 版本受支持，详情见日志。",
                parseError);
        }

        if (!state!.Active)
        {
            return FushiQueryResult.Failure(
                FushiQueryError.NotActive,
                "当前没有正在播放的视频。请先在 Fushi 中打开视频播放页，再按热键。");
        }

        if (!state.Ready)
        {
            return FushiQueryResult.Failure(
                FushiQueryError.NotReady,
                "Fushi 播放器尚未就绪，请稍等片刻后重试。");
        }

        if (SubtitleCleaner.Clean(state.Cue).Length == 0)
        {
            var hasSubtitleFile = !string.IsNullOrWhiteSpace(state.SubtitlePath) || !string.IsNullOrWhiteSpace(state.SecondarySubtitlePath);
            return hasSubtitleFile
                ? FushiQueryResult.Failure(
                    FushiQueryError.EmptyCue,
                    "当前时刻没有字幕。请确认字幕已加载，或等字幕出现后再按热键。")
                : FushiQueryResult.Failure(
                    FushiQueryError.EmptyCue,
                    "当前视频没有可用的字幕文件：请检查 Fushi 是否已加载字幕，或稍后再试。");
        }

        return FushiQueryResult.Success(state);
    }

    private static string BuildFailureDetail(int exitCode, string stderr)
    {
        var detail = $"exitCode={exitCode}";
        var stderrLine = SanitizeForLog(stderr, 300);
        if (stderrLine.Length > 0)
        {
            detail += $"; stderr={stderrLine}";
        }

        return detail;
    }

    private static string SanitizeForLog(string? text, int maxChars)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        var flat = text.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Trim();
        return flat.Length <= maxChars ? flat : flat.Substring(0, maxChars) + "…";
    }

    private static async Task<string> ReadQuietlyAsync(Task<string> task, int timeoutMs)
    {
        try
        {
            return await task.WaitAsync(TimeSpan.FromMilliseconds(timeoutMs)).ConfigureAwait(false);
        }
        catch
        {
            return "";
        }
    }

    private static async Task DrainQuietlyAsync(Task<string> task)
    {
        try
        {
            await task.WaitAsync(TimeSpan.FromMilliseconds(500)).ConfigureAwait(false);
        }
        catch
        {
            // ignore
        }
    }

    /// <summary>解析 CLI 的 JSON 输出（容忍前后空白、BOM，以及前后夹了少量日志行的情况）。</summary>
    public static bool TryParseState(string? stdout, out FushiPlayerState? state, out string? error)
    {
        state = null;
        error = null;
        if (string.IsNullOrWhiteSpace(stdout))
        {
            error = "empty output";
            return false;
        }

        var text = stdout.Trim().TrimStart('\uFEFF').Trim();
        if (!text.StartsWith("{", StringComparison.Ordinal) || !text.EndsWith("}", StringComparison.Ordinal))
        {
            var first = text.IndexOf('{');
            var last = text.LastIndexOf('}');
            if (first < 0 || last <= first)
            {
                error = "stdout is not a JSON object";
                return false;
            }

            text = text.Substring(first, last - first + 1);
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text);
        }
        catch (JsonException ex)
        {
            error = "invalid JSON: " + SanitizeForLog(ex.Message, 200);
            return false;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                error = "JSON root is not an object";
                return false;
            }

            state = new FushiPlayerState
            {
                Active = ReadBool(root, "active"),
                Ready = ReadBool(root, "ready"),
                BookUid = ReadString(root, "bookUid"),
                Title = ReadString(root, "title"),
                Playing = ReadBool(root, "playing"),
                PositionMs = Math.Max(0, ReadLong(root, "positionMs")),
                DurationMs = Math.Max(0, ReadLong(root, "durationMs")),
                Speed = ReadDouble(root, "speed"),
                Volume = ReadDouble(root, "volume"),
                SubtitlePath = ReadString(root, "subtitle"),
                SecondarySubtitlePath = ReadString(root, "secondarySubtitle"),
                Cue = ReadString(root, "cue"),
            };
            return true;
        }
    }

    private static bool TryGetProperty(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.TryGetProperty(name, out value))
        {
            return true;
        }

        foreach (var property in obj.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string ReadString(JsonElement obj, string name)
    {
        if (!TryGetProperty(obj, name, out var value))
        {
            return "";
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? "",
            JsonValueKind.Null or JsonValueKind.Undefined => "",
            _ => "",
        };
    }

    private static bool ReadBool(JsonElement obj, string name)
    {
        if (!TryGetProperty(obj, name, out var value))
        {
            return false;
        }

        switch (value.ValueKind)
        {
            case JsonValueKind.True:
                return true;
            case JsonValueKind.False:
                return false;
            case JsonValueKind.Number:
                return value.TryGetDouble(out var d) && Math.Abs(d) > double.Epsilon;
            case JsonValueKind.String:
                return bool.TryParse(value.GetString(), out var b) && b;
            default:
                return false;
        }
    }

    private static long ReadLong(JsonElement obj, string name)
    {
        if (!TryGetProperty(obj, name, out var value))
        {
            return 0;
        }

        switch (value.ValueKind)
        {
            case JsonValueKind.Number:
                if (value.TryGetInt64(out var l))
                {
                    return l;
                }

                if (value.TryGetDouble(out var d) && !double.IsNaN(d) && !double.IsInfinity(d))
                {
                    return (long)Math.Round(d, MidpointRounding.AwayFromZero);
                }

                return 0;
            case JsonValueKind.String:
                if (long.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                {
                    return parsed;
                }

                if (double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedDouble)
                    && !double.IsNaN(parsedDouble) && !double.IsInfinity(parsedDouble))
                {
                    return (long)Math.Round(parsedDouble, MidpointRounding.AwayFromZero);
                }

                return 0;
            default:
                return 0;
        }
    }

    private static double ReadDouble(JsonElement obj, string name)
    {
        if (!TryGetProperty(obj, name, out var value))
        {
            return 0;
        }

        switch (value.ValueKind)
        {
            case JsonValueKind.Number:
                return value.TryGetDouble(out var d) ? d : 0;
            case JsonValueKind.String:
                return double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
            default:
                return 0;
        }
    }
}
