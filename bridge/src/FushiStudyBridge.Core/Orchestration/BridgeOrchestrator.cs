using System.Text;

namespace FushiStudyBridge.Core;

public enum TriggerStatus
{
    Sent = 0,
    Copied,
    Debounced,
    Failed,
}

public sealed class TriggerResult
{
    public TriggerStatus Status { get; init; }

    public string Message { get; init; } = "";

    public string? PromptId { get; init; }

    public string? Mode { get; init; }

    public string? UserMessage { get; init; }
}

/// <summary>
/// 一次热键/菜单触发的完整业务流程：
/// 读 Fushi 状态 → 清洗 → 读字幕文件选上下文 → 拼 prompt → 发给已 hello 的扩展，否则复制到剪贴板并气泡提示。
/// 全部错误都转成托盘通知/日志，不弹模态框；日志绝不写入字幕正文、提示词或 token。
/// </summary>
public sealed class BridgeOrchestrator : IDisposable
{
    private readonly Func<BridgeSettings> _settingsProvider;
    private readonly FushiClient _client;
    private readonly BridgeWebSocketServer _server;
    private readonly IBridgeUi _ui;
    private readonly BridgeLogger _logger;
    private readonly Func<long> _clockMs;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _debounceLock = new();
    private long _lastTriggerMs = long.MinValue / 2;
    private bool _disposed;

    public BridgeOrchestrator(
        Func<BridgeSettings> settingsProvider,
        FushiClient client,
        BridgeWebSocketServer server,
        IBridgeUi ui,
        BridgeLogger? logger = null,
        Func<long>? clockMs = null)
    {
        _settingsProvider = settingsProvider ?? throw new ArgumentNullException(nameof(settingsProvider));
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _server = server ?? throw new ArgumentNullException(nameof(server));
        _ui = ui ?? throw new ArgumentNullException(nameof(ui));
        _logger = logger ?? BridgeLogger.Null;
        _clockMs = clockMs ?? (() => Environment.TickCount64);
        _server.MessageReceived += HandleInbound;
    }

    /// <summary>去抖窗口（毫秒），默认 400ms；同一窗口内的第二次触发直接忽略。</summary>
    public int DebounceMs { get; set; } = 400;

    public async Task<TriggerResult> TriggerAsync(BridgePromptMode mode, CancellationToken ct = default)
    {
        var modeName = BridgePromptModes.ToProtocol(mode);
        if (_disposed)
        {
            return new TriggerResult { Status = TriggerStatus.Failed, Mode = modeName, Message = "程序正在退出。" };
        }

        var now = _clockMs();
        lock (_debounceLock)
        {
            if (now >= _lastTriggerMs && now - _lastTriggerMs < DebounceMs)
            {
                _logger.Debug($"忽略触发（{DebounceMs} ms 去抖窗口内）：mode={modeName}");
                return new TriggerResult { Status = TriggerStatus.Debounced, Mode = modeName, Message = "按键过快，已忽略。" };
            }

            _lastTriggerMs = now;
        }

        try
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new TriggerResult { Status = TriggerStatus.Failed, Mode = modeName, Message = "已取消。" };
        }

        try
        {
            if (_disposed)
            {
                return new TriggerResult { Status = TriggerStatus.Failed, Mode = modeName, Message = "程序正在退出。" };
            }

            BridgeSettings settings;
            try
            {
                settings = _settingsProvider() ?? new BridgeSettings();
            }
            catch (Exception ex)
            {
                _logger.Error("读取当前设置失败", ex);
                return new TriggerResult { Status = TriggerStatus.Failed, Mode = modeName, Message = "读取设置失败，详情见日志。" };
            }

            return await RunTriggerAsync(mode, settings, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new TriggerResult { Status = TriggerStatus.Failed, Mode = modeName, Message = "已取消。" };
        }
        catch (Exception ex)
        {
            _logger.Error("处理触发时发生意外错误", ex);
            SafeBalloon("发生错误", "处理当前字幕时发生意外错误，详情见日志。", BridgeBalloonKind.Error, BridgeBalloonCategory.Error);
            return new TriggerResult { Status = TriggerStatus.Failed, Mode = modeName, Message = "处理当前字幕时发生意外错误，详情见日志。" };
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<TriggerResult> RunTriggerAsync(BridgePromptMode mode, BridgeSettings settings, CancellationToken ct)
    {
        var modeName = BridgePromptModes.ToProtocol(mode);
        _logger.Info($"收到触发：mode={modeName}（{(mode == BridgePromptMode.Context ? "带上下文" : "仅当前句")}）。");

        var query = await _client.QueryPlayerAsync(settings.FushiCliPath, ct).ConfigureAwait(false);
        if (!query.Ok || query.State == null)
        {
            _logger.Warn($"本次触发未生成提示词：error={query.Error}");
            var kind = query.Error is FushiQueryError.NotActive or FushiQueryError.NotReady or FushiQueryError.EmptyCue
                ? BridgeBalloonKind.Warning
                : BridgeBalloonKind.Error;
            var category = kind == BridgeBalloonKind.Warning ? BridgeBalloonCategory.Warning : BridgeBalloonCategory.Error;
            SafeBalloon(BalloonTitleFor(query.Error), query.UserMessage, kind, category);
            return new TriggerResult
            {
                Status = TriggerStatus.Failed,
                Mode = modeName,
                Message = query.UserMessage,
                UserMessage = query.UserMessage,
            };
        }

        var state = query.State;
        var title = SubtitleCleaner.Clean(state.Title).Replace("\n", " ", StringComparison.Ordinal).Trim();
        var cue = SubtitleCleaner.Clean(state.Cue);
        if (cue.Length == 0)
        {
            // FushiClient 已拦截；这里是防御性检查。
            SafeBalloon("当前没有字幕", "当前时刻没有字幕。请确认字幕已加载，或等字幕出现后再按热键。", BridgeBalloonKind.Warning, BridgeBalloonCategory.Warning);
            return new TriggerResult { Status = TriggerStatus.Failed, Mode = modeName, Message = "当前没有字幕。" };
        }

        SubtitleContextSelection? selection = null;
        var wantContext = mode == BridgePromptMode.Context && settings.IncludeContext;
        if (wantContext)
        {
            var subtitlePath = !string.IsNullOrWhiteSpace(state.SubtitlePath) ? state.SubtitlePath : state.SecondarySubtitlePath;
            if (!string.IsNullOrWhiteSpace(subtitlePath))
            {
                var read = SubtitleFile.TryRead(subtitlePath, _logger);
                if (read.Ok && read.Cues.Count > 0)
                {
                    selection = SubtitleContextResolver.Resolve(read.Cues, state.PositionMs, cue, settings.ContextBefore, settings.ContextAfter);
                    if (selection.Index >= 0)
                    {
                        _logger.Info($"上下文选择：第 {selection.Index + 1} 条，match={selection.MatchKind}，前 {selection.Before.Count} 条、后 {selection.After.Count} 条。");
                    }
                    else
                    {
                        _logger.Info("上下文选择：字幕文件中未找到当前句，仅发送当前句。");
                    }
                }
                else
                {
                    _logger.Warn($"字幕文件不可用于上下文（{read.Error ?? "无可用台词"}），仅发送当前句。");
                }
            }
            else
            {
                _logger.Info("CLI 未提供字幕文件路径，仅发送当前句。");
            }
        }

        var build = PromptBuilder.Build(new PromptRequest
        {
            Template = settings.PromptTemplate,
            Title = state.Title,
            Cue = state.Cue,
            PositionMs = state.PositionMs,
            DurationMs = state.DurationMs,
            RequestedMode = mode,
            IncludeContext = settings.IncludeContext,
            Context = selection,
        });

        var envelope = BridgeJson.CreatePrompt(
            Guid.NewGuid().ToString("D"),
            build.Text,
            build.Mode,
            title,
            cue,
            state.PositionMs);

        var sent = false;
        try
        {
            sent = await _server.SendPromptAsync(envelope, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warn($"向扩展发送 prompt 时出错，将回退到剪贴板：{ex.GetType().Name}");
        }

        if (sent)
        {
            _logger.Info($"prompt 已交给扩展：id={envelope.Id}, mode={build.Mode}, textChars={build.Text.Length}, contextCues={build.BeforeCount + build.AfterCount}, truncated={build.Truncated}。");
            return new TriggerResult
            {
                Status = TriggerStatus.Sent,
                Mode = build.Mode,
                PromptId = envelope.Id,
                Message = "已发送给 DeepSeek 扩展。",
            };
        }

        var copied = await _ui.CopyToClipboardAsync(envelope.Text).ConfigureAwait(false);
        if (copied)
        {
            _logger.Info($"未连接扩展，prompt 已复制到剪贴板：id={envelope.Id}, mode={build.Mode}, textChars={build.Text.Length}。");
            SafeBalloon(
                "提示词已复制",
                "未连接 DeepSeek 扩展，提示词已复制，可手动粘贴到 chat.deepseek.com 的输入框后发送。",
                BridgeBalloonKind.Info,
                BridgeBalloonCategory.SendStatus);
            return new TriggerResult
            {
                Status = TriggerStatus.Copied,
                Mode = build.Mode,
                PromptId = envelope.Id,
                Message = "提示词已复制，可手动粘贴。",
            };
        }

        _logger.Warn("提示词既未能发送到扩展，也未能写入剪贴板。");
            SafeBalloon(
                "未能复制提示词",
                "当前未连接 DeepSeek 扩展，且写入剪贴板失败（可能被其他程序临时占用）。请重试，或查看日志。",
                BridgeBalloonKind.Error,
                BridgeBalloonCategory.Error);
        return new TriggerResult
        {
            Status = TriggerStatus.Failed,
            Mode = build.Mode,
            PromptId = envelope.Id,
            Message = "写入剪贴板失败。",
        };
    }

    /// <summary>服务器线程回调：记录 ack/result，并在 result 时用气泡通知（不阻塞、不记录 detail 到日志）。</summary>
    private void HandleInbound(BridgeInboundMessage message)
    {
        try
        {
            switch (message.Kind)
            {
                case BridgeInboundKind.Hello:
                    _logger.Info($"入站消息：hello（连接 #{message.ConnectionId}, version={Clip(SingleLine(message.Version), 60)}）。");
                    break;

                case BridgeInboundKind.Ack:
                    _logger.Info($"入站消息：ack（id={Clip(SingleLine(message.Id), 80)}, kind={Clip(SingleLine(message.AckKind), 40)}）。");
                    break;

                case BridgeInboundKind.Result:
                {
                    var stateName = (message.State ?? "").Trim().ToLowerInvariant();
                    _logger.Info($"入站消息：result（id={Clip(SingleLine(message.Id), 80)}, ok={message.Ok?.ToString() ?? "?"}, state={Clip(SingleLine(stateName), 30)}）。");
                    var failed = message.Ok == false || stateName == "error";
                    if (failed)
                    {
                        var detail = string.IsNullOrWhiteSpace(message.Detail)
                            ? "扩展未能把提示词发送到 DeepSeek。请查看 DeepSeek 标签页后重试。"
                            : Clip(SingleLine(message.Detail), 240);
                        SafeBalloon("发送到 DeepSeek 失败", detail, BridgeBalloonKind.Error, BridgeBalloonCategory.Error);
                    }
                    else if (stateName == "sent")
                    {
                        SafeBalloon("已发送到 DeepSeek", "提示词已填入输入框并发送。", BridgeBalloonKind.Info, BridgeBalloonCategory.SendStatus);
                    }
                    else if (stateName == "queued")
                    {
                        SafeBalloon("DeepSeek 正忙，已排队", "提示词已进入扩展队列，稍后会自动发送。", BridgeBalloonKind.Info, BridgeBalloonCategory.SendStatus);
                    }
                    else
                    {
                        SafeBalloon("扩展已处理", "扩展返回了结果，请查看 DeepSeek 标签页。", BridgeBalloonKind.Info, BridgeBalloonCategory.SendStatus);
                    }

                    break;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Warn($"处理入站消息失败：{ex.GetType().Name}");
        }
    }

    private void SafeBalloon(string title, string message, BridgeBalloonKind kind, BridgeBalloonCategory category)
    {
        try
        {
            _ui.ShowBalloon(title, message, kind, category);
        }
        catch (Exception ex)
        {
            _logger.Warn($"显示托盘通知失败：{ex.GetType().Name}");
        }
    }

    private static string BalloonTitleFor(FushiQueryError error) => error switch
    {
        FushiQueryError.CliNotFound => "未找到 fushi_cli.exe",
        FushiQueryError.Timeout => "读取字幕超时",
        FushiQueryError.ProcessFailed => "无法读取 Fushi 状态",
        FushiQueryError.InvalidOutput => "无法解析 Fushi 状态",
        FushiQueryError.NotActive => "没有正在播放的视频",
        FushiQueryError.NotReady => "Fushi 尚未就绪",
        FushiQueryError.EmptyCue => "当前没有字幕",
        _ => "无法读取字幕",
    };

    private static string Clip(string? text, int maxChars)
    {
        var value = text ?? "";
        return value.Length <= maxChars ? value : value.Substring(0, maxChars) + "…";
    }

    private static string SingleLine(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (ch is '\r' or '\n' or '\t')
            {
                sb.Append(' ');
            }
            else if (!char.IsControl(ch))
            {
                sb.Append(ch);
            }
        }

        return sb.ToString().Trim();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _server.MessageReceived -= HandleInbound;
    }
}
