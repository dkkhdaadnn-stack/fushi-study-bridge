using System.Drawing;
using System.Windows.Forms;
using FushiStudyBridge.Core;

namespace FushiStudyBridge.App;

/// <summary>
/// 托盘应用主体：NotifyIcon + 菜单、单实例、设置加载/重载、全局热键、本地 WebSocket 服务与 orchestrator 的装配。
/// 任何失败都走日志 + 气泡提示，不弹模态框、不静默退出。
/// </summary>
internal sealed class TrayApplicationContext : ApplicationContext
{
    private readonly string _dataDir;
    private readonly BridgeLogger _logger;
    private readonly SettingsStore _store;
    private readonly WinFormsUiBridge _ui;
    private readonly BridgeWebSocketServer _server;
    private readonly FushiClient _client;
    private readonly BridgeOrchestrator _orchestrator;
    private readonly HotkeyManager _hotkeys;
    private readonly Icon _appIcon;
    private readonly NotifyIcon _notifyIcon;
    private readonly TrayMenu _menu;
    private readonly System.Windows.Forms.Timer _startupTimer;
    private readonly List<StartupNote> _startupNotes = new();
    private readonly bool _createdNew;

    private BridgeSettings _settings;
    private string? _serverError;
    private bool _shutdown;
    private bool _reloading;
    private bool _startupFinished;
    private string? _announcedVersionMismatchKey;
    private VersionMismatchNotice? _versionMismatch;

    private sealed record StartupNote(string Message, BridgeBalloonKind Kind, BridgeBalloonCategory Category);

    private sealed record VersionMismatchNotice(string ExtensionVersion, string Header, string Tooltip, string Balloon, string Log);

    public TrayApplicationContext(string dataDir, BridgeLogger logger, string? dataDirArgumentError = null)
    {
        _dataDir = dataDir;
        _logger = logger;
        _store = new SettingsStore(_dataDir, _logger);
        var load = _store.LoadOrCreate();
        _settings = load.Settings;
        _createdNew = load.CreatedNew;

        if (dataDirArgumentError != null)
        {
            _logger.Warn(dataDirArgumentError);
            _startupNotes.Add(new StartupNote(dataDirArgumentError, BridgeBalloonKind.Warning, BridgeBalloonCategory.Warning));
        }

        foreach (var warning in load.Warnings)
        {
            _logger.Warn("设置：" + warning);
            _startupNotes.Add(new StartupNote(
                warning,
                load.RecoveredFromInvalid ? BridgeBalloonKind.Error : BridgeBalloonKind.Warning,
                load.RecoveredFromInvalid ? BridgeBalloonCategory.Error : BridgeBalloonCategory.Warning));
        }

        _ui = new WinFormsUiBridge(_logger, () => _settings);

        _appIcon = TrayIconFactory.Create();
        _menu = new TrayMenu(
            sendContext: () => StartTrigger(BridgePromptMode.Context),
            sendCurrent: () => StartTrigger(BridgePromptMode.Current),
            copyPair: () => { _ = CopyPairingUrlAsync(); },
            reload: () => { _ = ReloadSettingsAsync(); },
            promptEditor: ShowPromptEditor,
            hotkeyEditor: ShowHotkeyEditor,
            traySettings: ShowTraySettings,
            exit: () =>
            {
                ShutdownCore();
                ExitThread();
            });
        _menu.Opening += (_, _) => RefreshMenuLabels();

        _notifyIcon = new NotifyIcon
        {
            Icon = _appIcon,
            Text = "Fushi Study Bridge · 等待扩展连接",
            Visible = true,
        };
        _notifyIcon.MouseUp += OnNotifyIconMouseUp;
        _ui.AttachNotifyIcon(_notifyIcon);

        _server = new BridgeWebSocketServer(_logger);
        _server.ConnectionStateChanged += OnServerConnectionStateChanged;
        _client = new FushiClient(_logger);
        _orchestrator = new BridgeOrchestrator(() => _settings, _client, _server, _ui, _logger);
        _hotkeys = new HotkeyManager(_logger);
        _hotkeys.Pressed += OnHotkeyPressed;

        var hotkeys = _hotkeys.Apply(_settings.Hotkey, _settings.HotkeyCurrent);
        if (hotkeys.Issues.Count > 0)
        {
            foreach (var issue in hotkeys.Issues)
            {
                _logger.Warn(issue);
            }

            _startupNotes.Add(new StartupNote(
                string.Join(" ", hotkeys.Issues) + " 仍可通过托盘菜单手动触发。",
                BridgeBalloonKind.Warning,
                BridgeBalloonCategory.Warning));
        }

        if (!TryStartServer(_settings.Port, _settings.Token, out var serverStartError))
        {
            _startupNotes.Add(new StartupNote(serverStartError ?? "本地服务启动失败。", BridgeBalloonKind.Error, BridgeBalloonCategory.Error));
        }

        RefreshMenuLabels();
        UpdateConnectionUi();

        if (_createdNew)
        {
            _startupNotes.Add(new StartupNote(BuildFirstRunHint(), BridgeBalloonKind.Info, BridgeBalloonCategory.Startup));
        }

        _startupTimer = new System.Windows.Forms.Timer { Interval = 700 };
        _startupTimer.Tick += OnStartupTimerTick;
        _startupTimer.Start();
    }

    private string BuildFirstRunHint()
    {
        var trigger = string.IsNullOrWhiteSpace(_settings.Hotkey)
            ? "托盘菜单的“发送当前字幕（带上下文）”"
            : $"热键 {_settings.Hotkey}";
        return $"已启动。按 {trigger} 发送当前字幕；右键托盘图标可复制配对地址，粘贴到浏览器扩展即可配对。";
    }

    private bool TryStartServer(int port, string token, out string? error)
    {
        error = null;
        try
        {
            _server.StartAsync(port, token).GetAwaiter().GetResult();
            _serverError = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            _serverError = ex.Message;
            _logger.Error("启动本地 WebSocket 服务失败：" + ex.Message);
            return false;
        }
    }

    private void OnStartupTimerTick(object? sender, EventArgs e)
    {
        _startupTimer.Stop();
        if (_shutdown)
        {
            return;
        }

        var visibleNotes = _startupNotes.Where(note => _settings.IsBalloonCategoryEnabled(note.Category)).ToList();
        if (visibleNotes.Count > 0)
        {
            var worst = BridgeBalloonKind.Info;
            var worstCategory = BridgeBalloonCategory.Startup;
            foreach (var note in visibleNotes)
            {
                if (note.Kind > worst)
                {
                    worst = note.Kind;
                    worstCategory = note.Category;
                }
            }

            var title = worst == BridgeBalloonKind.Info
                ? (_createdNew ? "Fushi Study Bridge 已启动" : "Fushi Study Bridge")
                : "Fushi Study Bridge 启动提示";
            var message = string.Join(" ", visibleNotes.Select(note => note.Message));
            _ui.ShowBalloon(title, message, worst, worstCategory);
        }

        _startupFinished = true;
        MaybeAnnounceVersionMismatch();
    }

    private void OnServerConnectionStateChanged()
    {
        _ui.Post(UpdateConnectionUi);
    }

    private void UpdateConnectionUi()
    {
        if (_shutdown)
        {
            return;
        }

        var count = _server.HelloedClientCount;
        var mismatch = count > 0 ? ComputeVersionMismatch() : null;
        _versionMismatch = mismatch;
        if (_serverError != null)
        {
            _notifyIcon.Text = Clip("Fushi Study Bridge · 服务未启动", 63);
            _menu.SetConnectionState(TrayConnectionState.ServerError);
        }
        else if (count > 0)
        {
            _notifyIcon.Text = Clip(mismatch?.Tooltip ?? "Fushi Study Bridge · 已连接扩展", 63);
            _menu.SetConnectionState(TrayConnectionState.Connected, count, mismatch?.Header);
        }
        else
        {
            _notifyIcon.Text = Clip("Fushi Study Bridge · 等待扩展连接", 63);
            _menu.SetConnectionState(TrayConnectionState.Waiting);
        }

        MaybeAnnounceVersionMismatch();
    }

    /// <summary>
    /// 根据已 hello 连接的扩展版本判断是否与助手版本不一致；旧版扩展优先提示重新加载扩展，
    /// 新版扩展优先提示升级助手。未报告版本或版本相同时返回 null。
    /// </summary>
    private VersionMismatchNotice? ComputeVersionMismatch()
    {
        foreach (var version in _server.HelloedClientVersions)
        {
            if (string.IsNullOrWhiteSpace(version))
            {
                continue;
            }

            var cmp = BridgeVersion.Compare(version, BridgeInfo.Version);
            if (cmp == 0)
            {
                continue;
            }

            if (cmp < 0)
            {
                return new VersionMismatchNotice(
                    version,
                    $"已连接扩展 {version} · 请重新加载扩展",
                    $"Fushi Study Bridge · 扩展 {version} 较旧，请重新加载扩展",
                    $"扩展 {version} 比托盘助手 {BridgeInfo.Version} 旧。请打开 edge://extensions，点一次「重新加载」；若仍提示，请安装新版扩展。",
                    $"扩展版本不一致：扩展 {version} 较旧，助手 {BridgeInfo.Version}。请在 edge://extensions 重新加载扩展。");
            }

            if (cmp > 0)
            {
                return new VersionMismatchNotice(
                    version,
                    $"已连接扩展 {version} · 请升级托盘助手",
                    $"Fushi Study Bridge · 扩展 {version} 较新，请升级助手",
                    $"扩展 {version} 比托盘助手 {BridgeInfo.Version} 新。请安装新版托盘助手（或重新加载与助手同版本的扩展文件）。",
                    $"扩展版本不一致：扩展 {version} 较新，助手 {BridgeInfo.Version}。请升级托盘助手或恢复与助手同版本的扩展。");
            }

            return new VersionMismatchNotice(
                version,
                $"已连接扩展 {version} · 版本与助手不一致",
                $"Fushi Study Bridge · 扩展 {version} 与助手版本不一致",
                $"扩展 {version} 与托盘助手 {BridgeInfo.Version} 版本不一致。请同步更新托盘助手与扩展，并在 edge://extensions 重新加载扩展。",
                $"扩展版本不一致：扩展 {version}，助手 {BridgeInfo.Version}（无法比较）。请同步更新并重新加载扩展。");
        }

        return null;
    }

    /// <summary>每个不一致的扩展版本在每个助手会话内只写一次 WARN + 弹一次提醒气泡（启动提示结束后才发）。</summary>
    private void MaybeAnnounceVersionMismatch()
    {
        if (_shutdown || !_startupFinished || _versionMismatch == null)
        {
            return;
        }

        var mismatch = _versionMismatch;
        if (_announcedVersionMismatchKey == mismatch.ExtensionVersion)
        {
            return;
        }

        _announcedVersionMismatchKey = mismatch.ExtensionVersion;
        _logger.Warn(mismatch.Log);
        _ui.ShowBalloon("扩展版本不一致", mismatch.Balloon, BridgeBalloonKind.Warning, BridgeBalloonCategory.Warning);
    }

    private void RefreshMenuLabels()
    {
        if (_shutdown)
        {
            return;
        }

        _menu.SetHotkeys(_settings.Hotkey, _settings.HotkeyCurrent);
        UpdateConnectionUi();
    }

    private void OnHotkeyPressed(BridgePromptMode mode)
    {
        StartTrigger(mode);
    }

    private void OnNotifyIconMouseUp(object? sender, MouseEventArgs e)
    {
        if (_shutdown || e.Button != MouseButtons.Right)
        {
            return;
        }

        _menu.ShowMenuAtCursor();
    }

    /// <summary>热键/菜单入口：不阻塞 UI 线程，CLI 读取与网络发送都在后台线程完成。</summary>
    private void StartTrigger(BridgePromptMode mode)
    {
        if (_shutdown)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await _orchestrator.TriggerAsync(mode).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.Error("触发流程发生未捕获异常", ex);
            }
        });
    }

    private async Task CopyPairingUrlAsync()
    {
        try
        {
            var url = AppPaths.BuildPairingUrl(_settings.Port, _settings.Token);
            var copied = await _ui.CopyToClipboardAsync(url).ConfigureAwait(true);
            if (!copied)
            {
                _ui.ShowBalloon("复制失败", "未能写入剪贴板，请稍后重试。", BridgeBalloonKind.Error, BridgeBalloonCategory.Error);
                return;
            }

            if (_serverError != null)
            {
                _ui.ShowBalloon(
                    "配对地址已复制",
                    "已复制，但本地服务当前未启动；请先解决端口占用问题或重新加载设置，再让扩展连接。",
                    BridgeBalloonKind.Warning,
                    BridgeBalloonCategory.Warning);
            }
            else
            {
                _ui.ShowBalloon(
                    "配对地址已复制",
                    "已复制，请粘贴到浏览器扩展的连接地址中；地址包含访问 token，请勿分享给他人。",
                    BridgeBalloonKind.Info,
                    BridgeBalloonCategory.Action);
            }
        }
        catch (Exception ex)
        {
            _logger.Error("复制配对地址失败", ex);
            _ui.ShowBalloon("复制失败", "复制配对地址时出错，详情见日志。", BridgeBalloonKind.Error, BridgeBalloonCategory.Error);
        }
    }

    private void ShowPromptEditor()
    {
        if (_shutdown)
        {
            return;
        }

        try
        {
            using var dialog = new PromptEditorDialog(_settings.PromptTemplate);
            if (dialog.ShowDialog() != DialogResult.OK)
            {
                _logger.Debug("自定义提示词对话框已取消。");
                return;
            }

            var updated = _settings.Clone();
            updated.PromptTemplate = dialog.PromptTemplateValue;
            if (!_store.Save(updated, out var error))
            {
                _ui.ShowBalloon(
                    "提示词保存失败",
                    error ?? $"未能写入 settings.json，请检查数据目录权限后重试：{_dataDir}",
                    BridgeBalloonKind.Error,
                    BridgeBalloonCategory.Error);
                return;
            }

            _settings = updated;
            RefreshMenuLabels();
            _logger.Info(
                $"自定义提示词已保存（templateChars={updated.PromptTemplate.Length}）。");
            _ui.ShowBalloon(
                "提示词已保存",
                "已立即生效。下次按热键将使用新的提示词。",
                BridgeBalloonKind.Info,
                BridgeBalloonCategory.Action);
        }
        catch (Exception ex)
        {
            _logger.Error("打开或保存自定义提示词失败", ex);
            _ui.ShowBalloon("自定义提示词失败", "打开或保存提示词时出错，详情见日志。", BridgeBalloonKind.Error, BridgeBalloonCategory.Error);
        }
    }

    private void ShowHotkeyEditor()
    {
        if (_shutdown)
        {
            return;
        }

        try
        {
            using var dialog = new HotkeyEditorDialog(_settings.Hotkey, _settings.HotkeyCurrent, _hotkeys);
            if (dialog.ShowDialog() != DialogResult.OK)
            {
                _logger.Debug("自定义快捷键对话框已取消。");
                return;
            }

            var updated = _settings.Clone();
            updated.Hotkey = dialog.ContextHotkeyValue;
            updated.HotkeyCurrent = dialog.CurrentHotkeyValue;
            if (!_store.Save(updated, out var error))
            {
                _ui.ShowBalloon(
                    "快捷键保存失败",
                    error ?? $"未能写入 settings.json，请检查数据目录权限后重试：{_dataDir}",
                    BridgeBalloonKind.Error,
                    BridgeBalloonCategory.Error);
                return;
            }

            _settings = updated;
            var applied = _hotkeys.Apply(updated.Hotkey, updated.HotkeyCurrent);
            RefreshMenuLabels();
            var contextLabel = string.IsNullOrWhiteSpace(updated.Hotkey) ? "已禁用" : updated.Hotkey;
            var currentLabel = string.IsNullOrWhiteSpace(updated.HotkeyCurrent) ? "已禁用" : updated.HotkeyCurrent;
            _logger.Info(
                $"自定义快捷键已保存：context={contextLabel}, current={currentLabel}, registered={applied.Registered.Count}, issues={applied.Issues.Count}。");

            if (applied.HasIssues)
            {
                _ui.ShowBalloon(
                    "快捷键已保存，但部分未生效",
                    Clip(string.Join(" ", applied.Issues), 250),
                    BridgeBalloonKind.Warning,
                    BridgeBalloonCategory.Warning);
            }
            else
            {
                _ui.ShowBalloon(
                    "快捷键已保存",
                    $"已立即生效。带上下文：{contextLabel}；仅当前句：{currentLabel}。",
                    BridgeBalloonKind.Info,
                    BridgeBalloonCategory.Action);
            }
        }
        catch (Exception ex)
        {
            _logger.Error("打开或保存自定义快捷键失败", ex);
            _ui.ShowBalloon("自定义快捷键失败", "打开或保存快捷键时出错，详情见日志。", BridgeBalloonKind.Error, BridgeBalloonCategory.Error);
        }
    }

    /// <summary>托盘菜单“弹窗设置”：总开关 + 按通知类型开关；保存后写回 settings.json 并立即生效。</summary>
    private void ShowTraySettings()
    {
        if (_shutdown)
        {
            return;
        }

        try
        {
            using var dialog = new TraySettingsDialog(_settings);
            if (dialog.ShowDialog() != DialogResult.OK)
            {
                _logger.Debug("弹窗设置对话框已取消。");
                return;
            }

            var wasEnabled = _settings.ShowBalloonNotifications;
            var wasSend = _settings.ShowBalloonSendStatus;
            var wasActions = _settings.ShowBalloonActions;
            var wasWarnings = _settings.ShowBalloonWarnings;
            var wasErrors = _settings.ShowBalloonErrors;
            var wasStartup = _settings.ShowBalloonStartup;
            var enabled = dialog.ShowBalloonNotificationsValue;
            var send = dialog.ShowBalloonSendStatusValue;
            var actions = dialog.ShowBalloonActionsValue;
            var warnings = dialog.ShowBalloonWarningsValue;
            var errors = dialog.ShowBalloonErrorsValue;
            var startup = dialog.ShowBalloonStartupValue;
            var updated = _settings.Clone();
            updated.ShowBalloonNotifications = enabled;
            updated.ShowBalloonSendStatus = send;
            updated.ShowBalloonActions = actions;
            updated.ShowBalloonWarnings = warnings;
            updated.ShowBalloonErrors = errors;
            updated.ShowBalloonStartup = startup;
            if (!_store.Save(updated, out var error))
            {
                _ui.ShowBalloon(
                    "弹窗设置保存失败",
                    error ?? $"未能写入 settings.json，请检查数据目录权限后重试：{_dataDir}",
                    BridgeBalloonKind.Error,
                    BridgeBalloonCategory.Error);
                return;
            }

            _settings = updated;
            var changed = wasEnabled != enabled || wasSend != send || wasActions != actions
                          || wasWarnings != warnings || wasErrors != errors || wasStartup != startup;
            static string OnOff(bool value) => value ? "开" : "关";
            _logger.Info(
                $"弹窗设置已保存：总开关={(enabled ? "开启" : "关闭")}，发送结果={OnOff(send)}，操作成功提示={OnOff(actions)}，" +
                $"提醒与警告={OnOff(warnings)}，失败与错误={OnOff(errors)}，启动提示={OnOff(startup)}（changed={changed}）。");
            if (enabled)
            {
                _ui.ShowBalloon(
                    "弹窗设置已保存",
                    wasEnabled ? "设置已保存，右下角弹窗通知保持开启。" : "右下角弹窗通知已开启。",
                    BridgeBalloonKind.Info,
                    BridgeBalloonCategory.Action);
            }
        }
        catch (Exception ex)
        {
            _logger.Error("打开或保存弹窗设置失败", ex);
            _ui.ShowBalloon(
                "弹窗设置失败",
                "打开或保存弹窗设置时出错，详情见日志。",
                BridgeBalloonKind.Error,
                BridgeBalloonCategory.Error);
        }
    }

    private async Task ReloadSettingsAsync()
    {
        if (_shutdown || _reloading)
        {
            return;
        }

        _reloading = true;
        try
        {
            _logger.Info("重新加载设置…");
            var old = _settings;
            var oldPort = old.Port;
            var oldToken = old.Token;

            var load = _store.LoadOrCreate();
            _settings = load.Settings;
            var notes = new List<string>();

            foreach (var warning in load.Warnings)
            {
                _logger.Warn("设置：" + warning);
                notes.Add(warning);
            }

            var hotkeys = _hotkeys.Apply(_settings.Hotkey, _settings.HotkeyCurrent);
            foreach (var issue in hotkeys.Issues)
            {
                _logger.Warn(issue);
                notes.Add(issue);
            }

            RefreshMenuLabels();

            var needsRestart = !_server.IsRunning
                               || oldPort != _settings.Port
                               || !string.Equals(oldToken, _settings.Token, StringComparison.Ordinal);
            if (needsRestart)
            {
                try
                {
                    await _server.StopAsync().ConfigureAwait(true);
                }
                catch (Exception ex)
                {
                    _logger.Warn("停止旧服务时出错：" + ex.GetType().Name);
                }

                if (_shutdown)
                {
                    return;
                }

                if (TryStartServer(_settings.Port, _settings.Token, out var startError))
                {
                    notes.Add($"本地服务已重新启动：127.0.0.1:{_settings.Port}。若端口或 token 有变化，请重新复制配对地址给扩展。");
                }
                else
                {
                    notes.Add(startError ?? "本地服务启动失败。");
                }
            }

            UpdateConnectionUi();

            var hasProblem = _serverError != null || load.RecoveredFromInvalid;
            var message = notes.Count > 0 ? string.Join(" ", notes) : "新的设置已生效。";
            var reloadKind = hasProblem ? BridgeBalloonKind.Error : (notes.Count > 0 ? BridgeBalloonKind.Warning : BridgeBalloonKind.Info);
            var reloadCategory = hasProblem ? BridgeBalloonCategory.Error
                : notes.Count > 0 ? BridgeBalloonCategory.Warning
                : BridgeBalloonCategory.Action;
            _ui.ShowBalloon(
                hasProblem ? "重新加载设置：需要处理" : "设置已重新加载",
                Clip(message, 250),
                reloadKind,
                reloadCategory);
            _logger.Info($"设置重新加载完成（port={_settings.Port}, serverRunning={_server.IsRunning}, hotkeys={hotkeys.Registered.Count}, warnings={notes.Count}）。");
        }
        catch (Exception ex)
        {
            _logger.Error("重新加载设置失败", ex);
            _ui.ShowBalloon("重新加载设置失败", "读取或应用设置时出错，详情见日志。", BridgeBalloonKind.Error, BridgeBalloonCategory.Error);
        }
        finally
        {
            _reloading = false;
        }
    }

    /// <summary>幂等清理：注销热键、停止服务、隐藏并释放托盘图标、写日志。可由菜单退出或 ApplicationContext.Dispose 调用。</summary>
    private void ShutdownCore()
    {
        if (_shutdown)
        {
            return;
        }

        _shutdown = true;
        _logger.Info("正在退出 Fushi Study Bridge…");

        try
        {
            _startupTimer.Stop();
            _startupTimer.Dispose();
        }
        catch
        {
            // ignore
        }

        try
        {
            _orchestrator.Dispose();
        }
        catch
        {
            // ignore
        }

        try
        {
            _hotkeys.Dispose();
        }
        catch
        {
            // ignore
        }

        try
        {
            _server.StopAsync().GetAwaiter().GetResult();
        }
        catch
        {
            // ignore
        }

        try
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
        }
        catch
        {
            // ignore
        }

        try
        {
            _ui.Dispose();
        }
        catch
        {
            // ignore
        }

        try
        {
            _menu.Dispose();
        }
        catch
        {
            // ignore
        }

        try
        {
            _appIcon.Dispose();
        }
        catch
        {
            // ignore
        }

        _logger.Info("Fushi Study Bridge 已退出。");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ShutdownCore();
        }

        base.Dispose(disposing);
    }

    private static string Clip(string? text, int maxChars)
    {
        var value = text ?? "";
        return value.Length <= maxChars ? value : value.Substring(0, maxChars - 1) + "…";
    }
}
