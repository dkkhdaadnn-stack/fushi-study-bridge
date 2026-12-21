using System.Globalization;
using System.Security;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FushiStudyBridge.Core;

/// <summary>一次设置加载的结果：始终返回可用设置，错误通过 Warnings 暴露，不抛异常。</summary>
public sealed class SettingsLoadResult
{
    public BridgeSettings Settings { get; init; } = new();

    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();

    public bool CreatedNew { get; init; }

    public bool RecoveredFromInvalid { get; init; }

    public bool Saved { get; init; }

    public string? BackupPath { get; init; }

    public string FilePath { get; init; } = "";
}

/// <summary>
/// settings.json 的读取/生成/原子写入。位于 %LOCALAPPDATA%\FushiStudyBridge\settings.json，
/// 可用 FUSHI_STUDY_BRIDGE_DATA_DIR 或 --data-dir 隔离数据目录。
/// </summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly object _gate = new();
    private readonly string _dataDir;
    private readonly string _settingsPath;
    private readonly BridgeLogger _logger;
    private readonly Func<string> _tokenGenerator;

    public SettingsStore(string dataDir, BridgeLogger? logger = null, Func<string>? tokenGenerator = null)
    {
        _dataDir = dataDir ?? throw new ArgumentNullException(nameof(dataDir));
        _settingsPath = AppPaths.SettingsFile(dataDir);
        _logger = logger ?? BridgeLogger.Null;
        _tokenGenerator = tokenGenerator ?? BridgeSettings.GenerateToken;
    }

    public string DataDir => _dataDir;

    public string SettingsPath => _settingsPath;

    /// <summary>
    /// 首次启动生成默认设置；文件损坏时备份后恢复默认值；字段缺失/越界时修复并给出警告。
    /// 无论文件系统出了什么问题都不抛异常。
    /// </summary>
    public SettingsLoadResult LoadOrCreate()
    {
        lock (_gate)
        {
            var warnings = new List<string>();

            try
            {
                Directory.CreateDirectory(_dataDir);
            }
            catch (Exception ex) when (IsFileSystemError(ex))
            {
                var message = $"无法创建数据目录 {_dataDir}：{ex.Message}";
                warnings.Add(message);
                _logger.Warn(message);
                var fallback = new BridgeSettings { Token = NewToken() };
                return new SettingsLoadResult
                {
                    Settings = fallback,
                    Warnings = warnings,
                    Saved = false,
                    FilePath = _settingsPath,
                };
            }

            if (!File.Exists(_settingsPath))
            {
                var fresh = new BridgeSettings { Token = NewToken() };
                var saved = SaveInternal(fresh, warnings);
                _logger.Info($"首次启动：已生成默认设置 {_settingsPath}（port={fresh.Port}）");
                return new SettingsLoadResult
                {
                    Settings = fresh,
                    Warnings = warnings,
                    CreatedNew = true,
                    Saved = saved,
                    FilePath = _settingsPath,
                };
            }

            string raw;
            try
            {
                raw = File.ReadAllText(_settingsPath, Encoding.UTF8);
            }
            catch (Exception ex) when (IsFileSystemError(ex))
            {
                var message = $"无法读取设置文件 {_settingsPath}：{ex.Message}。本次使用内存中的默认设置（未覆盖原文件）。";
                warnings.Add(message);
                _logger.Warn(message);
                return new SettingsLoadResult
                {
                    Settings = new BridgeSettings { Token = NewToken() },
                    Warnings = warnings,
                    Saved = false,
                    FilePath = _settingsPath,
                };
            }

            JsonDocument? document = null;
            try
            {
                document = JsonDocument.Parse(raw, new JsonDocumentOptions
                {
                    CommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true,
                });
            }
            catch (JsonException)
            {
                // handled below
            }

            if (document == null || document.RootElement.ValueKind != JsonValueKind.Object)
            {
                document?.Dispose();
                return RecoverFromInvalid(warnings);
            }

            using (document)
            {
                var root = document.RootElement;
                var settings = new BridgeSettings();

                // port
                if (TryGetProperty(root, "port", out var portElement))
                {
                    if (TryReadInt(portElement, out var port))
                    {
                        if (port < BridgeSettings.MinPort || port > BridgeSettings.MaxPort)
                        {
                            warnings.Add($"port={port} 超出范围（1–65535），已使用默认端口 {BridgeInfo.DefaultPort}。");
                            settings.Port = BridgeInfo.DefaultPort;
                        }
                        else
                        {
                            settings.Port = port;
                        }
                    }
                    else
                    {
                        warnings.Add($"port 不是有效整数，已使用默认端口 {BridgeInfo.DefaultPort}。");
                    }
                }

                // token
                string? token = null;
                var tokenProvided = TryGetProperty(root, "token", out var tokenElement)
                                    && tokenElement.ValueKind == JsonValueKind.String;
                if (tokenProvided)
                {
                    token = tokenElement.GetString()?.Trim();
                }

                if (BridgeSettings.IsValidToken(token))
                {
                    settings.Token = token!;
                }
                else
                {
                    settings.Token = NewToken();
                    warnings.Add(tokenProvided && !string.IsNullOrWhiteSpace(token)
                        ? "token 不符合“至少 32 位十六进制字符”的要求，已重新生成。请重新复制配对地址到扩展。"
                        : "设置中缺少有效 token，已生成新的配对 token。请复制配对地址到扩展。");
                }

                // fushiCliPath
                if (TryGetProperty(root, "fushiCliPath", out var cliElement))
                {
                    if (cliElement.ValueKind == JsonValueKind.String)
                    {
                        settings.FushiCliPath = (cliElement.GetString() ?? "").Trim();
                    }
                    else if (cliElement.ValueKind != JsonValueKind.Null)
                    {
                        warnings.Add("fushiCliPath 应为字符串，已忽略并改为自动查找 fushi_cli.exe。");
                    }
                }

                // hotkey / hotkeyCurrent（空字符串表示禁用该热键）
                settings.Hotkey = ReadHotkey(root, "hotkey", BridgeInfo.DefaultHotkey, warnings, "hotkey");
                settings.HotkeyCurrent = ReadHotkey(root, "hotkeyCurrent", BridgeInfo.DefaultHotkeyCurrent, warnings, "hotkeyCurrent");

                // includeContext
                if (TryGetProperty(root, "includeContext", out var contextElement))
                {
                    if (contextElement.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    {
                        settings.IncludeContext = contextElement.GetBoolean();
                    }
                    else
                    {
                        warnings.Add("includeContext 应为 true/false，已使用默认值 true。");
                    }
                }

                settings.ContextBefore = ReadContextCount(root, "contextBefore", BridgeSettings.DefaultContextBefore, warnings);
                settings.ContextAfter = ReadContextCount(root, "contextAfter", BridgeSettings.DefaultContextAfter, warnings);

                // focusDeepSeek（目前仅保留给扩展选项）
                if (TryGetProperty(root, "focusDeepSeek", out var focusElement))
                {
                    if (focusElement.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    {
                        settings.FocusDeepSeek = focusElement.GetBoolean();
                    }
                    else
                    {
                        warnings.Add("focusDeepSeek 应为 true/false，已使用默认值 false。");
                    }
                }

                // 弹窗设置（总开关 + 按类型开关；缺省全部开启，旧版 settings.json 自动补全）
                settings.ShowBalloonNotifications = ReadBoolSetting(root, "showBalloonNotifications", true, warnings, "右下角弹窗通知总开关");
                settings.ShowBalloonSendStatus = ReadBoolSetting(root, "showBalloonSendStatus", true, warnings, "发送结果提醒");
                settings.ShowBalloonActions = ReadBoolSetting(root, "showBalloonActions", true, warnings, "操作成功提示");
                settings.ShowBalloonWarnings = ReadBoolSetting(root, "showBalloonWarnings", true, warnings, "提醒与警告");
                settings.ShowBalloonErrors = ReadBoolSetting(root, "showBalloonErrors", true, warnings, "失败与错误");
                settings.ShowBalloonStartup = ReadBoolSetting(root, "showBalloonStartup", true, warnings, "启动提示");

                // promptTemplate
                if (TryGetProperty(root, "promptTemplate", out var templateElement))
                {
                    if (templateElement.ValueKind == JsonValueKind.String)
                    {
                        var template = templateElement.GetString() ?? "";
                        if (string.IsNullOrWhiteSpace(template))
                        {
                            warnings.Add("promptTemplate 为空，已使用默认的中文精读提示词模板。");
                        }
                        else
                        {
                            settings.PromptTemplate = template;
                        }
                    }
                    else if (templateElement.ValueKind != JsonValueKind.Null)
                    {
                        warnings.Add("promptTemplate 应为字符串，已使用默认的中文精读提示词模板。");
                    }
                }

                foreach (var warning in warnings)
                {
                    _logger.Warn("设置：" + warning);
                }

                // 把补全/规范化后的设置写回，保证 token 与默认字段真正落盘。
                var saved = SaveInternal(settings, warnings);
                _logger.Info(
                    $"已加载设置 {_settingsPath}（port={settings.Port}, includeContext={settings.IncludeContext}, " +
                    $"contextBefore={settings.ContextBefore}, contextAfter={settings.ContextAfter}, saved={saved}）");

                return new SettingsLoadResult
                {
                    Settings = settings,
                    Warnings = warnings,
                    Saved = saved,
                    FilePath = _settingsPath,
                };
            }
        }
    }

    /// <summary>原子写入设置（临时文件 + 替换）。失败返回 false 并给出 error，不抛异常。</summary>
    public bool Save(BridgeSettings settings, out string? error)
    {
        if (settings == null)
        {
            error = "设置对象为空。";
            return false;
        }

        lock (_gate)
        {
            var warnings = new List<string>();
            var ok = SaveInternal(settings, warnings);
            error = warnings.Count == 0 ? null : string.Join(" ", warnings);
            return ok;
        }
    }

    private SettingsLoadResult RecoverFromInvalid(List<string> warnings)
    {
        string? backupPath = null;
        try
        {
            backupPath = _settingsPath + ".invalid-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".bak";
            File.Copy(_settingsPath, backupPath, overwrite: true);
        }
        catch (Exception ex) when (IsFileSystemError(ex))
        {
            backupPath = null;
            warnings.Add($"设置文件不是有效的 JSON 对象，且备份失败（{ex.Message}）；未覆盖原文件，本次使用内存中的默认设置。");
            _logger.Warn(warnings[^1]);
            return new SettingsLoadResult
            {
                Settings = new BridgeSettings { Token = NewToken() },
                Warnings = warnings,
                RecoveredFromInvalid = true,
                Saved = false,
                FilePath = _settingsPath,
            };
        }

        warnings.Add($"设置文件不是有效的 JSON 对象，已备份为 {Path.GetFileName(backupPath)} 并恢复默认设置。");
        _logger.Warn("设置：" + warnings[^1]);
        var fresh = new BridgeSettings { Token = NewToken() };
        var saved = SaveInternal(fresh, warnings);
        return new SettingsLoadResult
        {
            Settings = fresh,
            Warnings = warnings,
            RecoveredFromInvalid = true,
            Saved = saved,
            BackupPath = backupPath,
            FilePath = _settingsPath,
        };
    }

    private bool SaveInternal(BridgeSettings settings, List<string> warnings)
    {
        var tempPath = _settingsPath + ".tmp";
        try
        {
            Directory.CreateDirectory(_dataDir);
            var dto = SettingsDto.From(settings);
            var json = JsonSerializer.Serialize(dto, WriteOptions) + "\n";
            File.WriteAllText(tempPath, json, new UTF8Encoding(false));
            File.Move(tempPath, _settingsPath, overwrite: true);
            return true;
        }
        catch (Exception ex) when (IsFileSystemError(ex))
        {
            var message = $"无法写入设置文件 {_settingsPath}：{ex.Message}";
            warnings.Add(message);
            _logger.Warn(message);
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch
            {
                // ignore
            }

            return false;
        }
    }

    private string NewToken()
    {
        string generated;
        try
        {
            generated = _tokenGenerator();
        }
        catch
        {
            generated = BridgeSettings.GenerateToken();
        }

        if (!BridgeSettings.IsValidToken(generated))
        {
            generated = BridgeSettings.GenerateToken();
        }

        return generated;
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

    private static bool TryReadInt(JsonElement element, out int value)
    {
        value = 0;
        switch (element.ValueKind)
        {
            case JsonValueKind.Number:
                if (element.TryGetInt32(out value))
                {
                    return true;
                }

                if (element.TryGetDouble(out var d) && d >= int.MinValue && d <= int.MaxValue && Math.Abs(d % 1) < double.Epsilon)
                {
                    value = (int)d;
                    return true;
                }

                return false;
            case JsonValueKind.String:
                return int.TryParse(element.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
            default:
                return false;
        }
    }

    private static string ReadHotkey(JsonElement root, string name, string defaultValue, List<string> warnings, string fieldLabel)
    {
        if (!TryGetProperty(root, name, out var element))
        {
            return defaultValue;
        }

        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                // 空字符串是合法的“禁用该热键”。
                return (element.GetString() ?? "").Trim();
            case JsonValueKind.Null:
                return defaultValue;
            default:
                warnings.Add($"{fieldLabel} 应为字符串（例如 {defaultValue}），已使用默认值 {defaultValue}。");
                return defaultValue;
        }
    }

    private static bool ReadBoolSetting(JsonElement root, string name, bool defaultValue, List<string> warnings, string label)
    {
        if (!TryGetProperty(root, name, out var element))
        {
            return defaultValue;
        }

        if (element.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            return element.GetBoolean();
        }

        warnings.Add($"{name} 应为 true/false，已使用默认值 {(defaultValue ? "true" : "false")}（{label}）。");
        return defaultValue;
    }

    private static int ReadContextCount(JsonElement root, string name, int defaultValue, List<string> warnings)
    {
        if (!TryGetProperty(root, name, out var element))
        {
            return defaultValue;
        }

        if (!TryReadInt(element, out var value))
        {
            warnings.Add($"{name} 不是有效整数，已使用默认值 {defaultValue}。");
            return defaultValue;
        }

        var clamped = Math.Clamp(value, BridgeSettings.MinContextCues, BridgeSettings.MaxContextCues);
        if (clamped != value)
        {
            warnings.Add($"{name}={value} 超出范围（0–{BridgeSettings.MaxContextCues}），已调整为 {clamped}。");
        }

        return clamped;
    }

    private static bool IsFileSystemError(Exception ex)
        => ex is IOException or UnauthorizedAccessException or SecurityException or NotSupportedException or ArgumentException;

    private sealed class SettingsDto
    {
        [JsonPropertyName("port")]
        public int Port { get; set; }

        [JsonPropertyName("token")]
        public string Token { get; set; } = "";

        [JsonPropertyName("fushiCliPath")]
        public string FushiCliPath { get; set; } = "";

        [JsonPropertyName("hotkey")]
        public string Hotkey { get; set; } = "";

        [JsonPropertyName("hotkeyCurrent")]
        public string HotkeyCurrent { get; set; } = "";

        [JsonPropertyName("includeContext")]
        public bool IncludeContext { get; set; }

        [JsonPropertyName("contextBefore")]
        public int ContextBefore { get; set; }

        [JsonPropertyName("contextAfter")]
        public int ContextAfter { get; set; }

        [JsonPropertyName("focusDeepSeek")]
        public bool FocusDeepSeek { get; set; }

        [JsonPropertyName("showBalloonNotifications")]
        public bool ShowBalloonNotifications { get; set; } = true;

        [JsonPropertyName("showBalloonSendStatus")]
        public bool ShowBalloonSendStatus { get; set; } = true;

        [JsonPropertyName("showBalloonActions")]
        public bool ShowBalloonActions { get; set; } = true;

        [JsonPropertyName("showBalloonWarnings")]
        public bool ShowBalloonWarnings { get; set; } = true;

        [JsonPropertyName("showBalloonErrors")]
        public bool ShowBalloonErrors { get; set; } = true;

        [JsonPropertyName("showBalloonStartup")]
        public bool ShowBalloonStartup { get; set; } = true;

        [JsonPropertyName("promptTemplate")]
        public string PromptTemplate { get; set; } = "";

        public static SettingsDto From(BridgeSettings settings) => new()
        {
            Port = settings.Port,
            Token = settings.Token,
            FushiCliPath = settings.FushiCliPath,
            Hotkey = settings.Hotkey,
            HotkeyCurrent = settings.HotkeyCurrent,
            IncludeContext = settings.IncludeContext,
            ContextBefore = settings.ContextBefore,
            ContextAfter = settings.ContextAfter,
            FocusDeepSeek = settings.FocusDeepSeek,
            ShowBalloonNotifications = settings.ShowBalloonNotifications,
            ShowBalloonSendStatus = settings.ShowBalloonSendStatus,
            ShowBalloonActions = settings.ShowBalloonActions,
            ShowBalloonWarnings = settings.ShowBalloonWarnings,
            ShowBalloonErrors = settings.ShowBalloonErrors,
            ShowBalloonStartup = settings.ShowBalloonStartup,
            PromptTemplate = settings.PromptTemplate,
        };
    }
}
