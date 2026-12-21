using System.Text;
using System.Text.Json;
using FushiStudyBridge.Core;

namespace FushiStudyBridge.Tests;

internal static class SettingsTests
{
    public static void Register(List<TestCase> tests)
    {
        tests.Add(new TestCase("Settings: first launch creates complete defaults with random 32-hex token", FirstLaunch));
        tests.Add(new TestCase("Settings: reload preserves token and custom fields", ReloadPreserves));
        tests.Add(new TestCase("Settings: invalid JSON is backed up and defaults restored", InvalidJsonRecovered));
        tests.Add(new TestCase("Settings: non-object JSON and empty file recover safely", NonObjectAndEmptyRecover));
        tests.Add(new TestCase("Settings: invalid fields are repaired with warnings", InvalidFieldsRepaired));
        tests.Add(new TestCase("Settings: valid edge values are accepted", ValidEdgeValues));
        tests.Add(new TestCase("Settings: partial file is completed and token generated", PartialFileCompleted));
        tests.Add(new TestCase("Settings: Save writes camelCase UTF-8 (no BOM) and round-trips", SaveRoundTrip));
        tests.Add(new TestCase("Settings: popup notification master + category toggles default on, round-trip, gate, and repair invalid values", NotificationPreferenceRoundTrip));
        tests.Add(new TestCase("Settings: unwritable data dir degrades gracefully without throwing", UnwritableDataDirDegrades));
        tests.Add(new TestCase("Paths: --data-dir overrides env; env overrides default", DataDirPrecedence));
        tests.Add(new TestCase("Paths: pairing URL and single-instance mutex name", PairingUrlAndMutex));
    }

    private static async Task FirstLaunch()
    {
        await Task.CompletedTask;
        using var temp = TempDir.Create();
        var dataDir = Path.Combine(temp.Path, "data");
        var store = new SettingsStore(dataDir);
        var result = store.LoadOrCreate();

        Assert.True(result.CreatedNew, "首次加载应标记 CreatedNew。");
        Assert.True(result.Saved, "首次加载应成功写出 settings.json。");
        Assert.Empty(result.Warnings);
        Assert.True(File.Exists(Path.Combine(dataDir, "settings.json")));

        var s = result.Settings;
        Assert.Equal(47831, s.Port);
        Assert.Matches("^[0-9a-f]{32}$", s.Token);
        Assert.Equal("", s.FushiCliPath);
        Assert.Equal("Ctrl+Alt+G", s.Hotkey);
        Assert.Equal("Ctrl+Alt+Shift+G", s.HotkeyCurrent);
        Assert.True(s.IncludeContext);
        Assert.Equal(1, s.ContextBefore);
        Assert.Equal(1, s.ContextAfter);
        Assert.False(s.FocusDeepSeek);
        Assert.True(s.ShowBalloonNotifications);
        Assert.True(s.ShowBalloonSendStatus);
        Assert.True(s.ShowBalloonActions);
        Assert.True(s.ShowBalloonWarnings);
        Assert.True(s.ShowBalloonErrors);
        Assert.True(s.ShowBalloonStartup);
        foreach (var category in Enum.GetValues<BridgeBalloonCategory>())
        {
            Assert.True(s.IsBalloonCategoryEnabled(category), $"{category} 默认应允许弹窗。");
        }
        Assert.Contains("{{title}}", s.PromptTemplate);
        Assert.Contains("{{cue}}", s.PromptTemplate);
        Assert.Contains("{{context}}", s.PromptTemplate);
        Assert.Contains("{{position}}", s.PromptTemplate);
        Assert.Contains("日语精读老师", s.PromptTemplate);
        Assert.Contains("自然翻译", s.PromptTemplate);
        Assert.Contains("语法拆解", s.PromptTemplate);
        Assert.Contains("重点词汇", s.PromptTemplate);
        Assert.Contains("易错", s.PromptTemplate);
        Assert.Contains("例句", s.PromptTemplate);

        var bytes = File.ReadAllBytes(Path.Combine(dataDir, "settings.json"));
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "settings.json 不应带 UTF-8 BOM。");
        var json = Encoding.UTF8.GetString(bytes);
        Assert.Contains("日语精读老师", json);
        Assert.DoesNotContain("pairingUrl", json);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal(47831, root.GetProperty("port").GetInt32());
        Assert.Equal(s.Token, root.GetProperty("token").GetString());
        Assert.Equal("", root.GetProperty("fushiCliPath").GetString());
        Assert.Equal("Ctrl+Alt+G", root.GetProperty("hotkey").GetString());
        Assert.Equal("Ctrl+Alt+Shift+G", root.GetProperty("hotkeyCurrent").GetString());
        Assert.True(root.GetProperty("includeContext").GetBoolean());
        Assert.Equal(1, root.GetProperty("contextBefore").GetInt32());
        Assert.Equal(1, root.GetProperty("contextAfter").GetInt32());
        Assert.False(root.GetProperty("focusDeepSeek").GetBoolean());
        Assert.True(root.GetProperty("showBalloonNotifications").GetBoolean());
        Assert.True(root.GetProperty("showBalloonSendStatus").GetBoolean());
        Assert.True(root.GetProperty("showBalloonActions").GetBoolean());
        Assert.True(root.GetProperty("showBalloonWarnings").GetBoolean());
        Assert.True(root.GetProperty("showBalloonErrors").GetBoolean());
        Assert.True(root.GetProperty("showBalloonStartup").GetBoolean());
        Assert.Contains("{{cue}}", root.GetProperty("promptTemplate").GetString());

        var reload = store.LoadOrCreate();
        Assert.False(reload.CreatedNew);
        Assert.Equal(s.Token, reload.Settings.Token, "重新加载必须保留 token。");
        Assert.Empty(reload.Warnings);

        // 两个独立数据目录的 token 不同。
        using var temp2 = TempDir.Create();
        var other = new SettingsStore(Path.Combine(temp2.Path, "data")).LoadOrCreate();
        Assert.NotEqual(s.Token, other.Settings.Token);
    }

    private static async Task ReloadPreserves()
    {
        await Task.CompletedTask;
        using var temp = TempDir.Create();
        var dataDir = Path.Combine(temp.Path, "data");
        var store = new SettingsStore(dataDir);
        var custom = new BridgeSettings
        {
            Port = 51234,
            Token = "0123456789abcdef0123456789abcdef",
            FushiCliPath = @"D:\Custom\Fushi\fushi_cli.exe",
            Hotkey = "Ctrl+Shift+F9",
            HotkeyCurrent = "Alt+Win+G",
            IncludeContext = false,
            ContextBefore = 3,
            ContextAfter = 0,
            FocusDeepSeek = true,
            ShowBalloonNotifications = false,
            ShowBalloonSendStatus = false,
            ShowBalloonActions = false,
            ShowBalloonWarnings = true,
            ShowBalloonErrors = false,
            ShowBalloonStartup = true,
            PromptTemplate = "标题：{{title}}\r\n当前：{{cue}}\r\n位置：{{position}}\r\n上下文：{{context}}",
        };
        Assert.True(store.Save(custom, out var error), error ?? "Save 应成功。");

        var reloaded = store.LoadOrCreate();
        Assert.Empty(reloaded.Warnings);
        Assert.Equal(51234, reloaded.Settings.Port);
        Assert.Equal(custom.Token, reloaded.Settings.Token);
        Assert.Equal(custom.FushiCliPath, reloaded.Settings.FushiCliPath);
        Assert.Equal("Ctrl+Shift+F9", reloaded.Settings.Hotkey);
        Assert.Equal("Alt+Win+G", reloaded.Settings.HotkeyCurrent);
        Assert.False(reloaded.Settings.IncludeContext);
        Assert.Equal(3, reloaded.Settings.ContextBefore);
        Assert.Equal(0, reloaded.Settings.ContextAfter);
        Assert.True(reloaded.Settings.FocusDeepSeek);
        Assert.False(reloaded.Settings.ShowBalloonNotifications);
        Assert.False(reloaded.Settings.ShowBalloonSendStatus);
        Assert.False(reloaded.Settings.ShowBalloonActions);
        Assert.True(reloaded.Settings.ShowBalloonWarnings);
        Assert.False(reloaded.Settings.ShowBalloonErrors);
        Assert.True(reloaded.Settings.ShowBalloonStartup);
        Assert.Equal(custom.PromptTemplate, reloaded.Settings.PromptTemplate);
    }

    private static async Task InvalidJsonRecovered()
    {
        await Task.CompletedTask;
        using var temp = TempDir.Create();
        var dataDir = Path.Combine(temp.Path, "data");
        Directory.CreateDirectory(dataDir);
        var settingsPath = Path.Combine(dataDir, "settings.json");
        const string garbage = "{ this is not valid json ]";
        File.WriteAllText(settingsPath, garbage, new UTF8Encoding(false));

        var store = new SettingsStore(dataDir);
        var result = store.LoadOrCreate();

        Assert.True(result.RecoveredFromInvalid);
        Assert.False(result.CreatedNew);
        Assert.NotEmpty(result.Warnings);
        Assert.Contains("备份", string.Join(" ", result.Warnings));
        var backups = Directory.GetFiles(dataDir, "settings.json.invalid-*.bak");
        Assert.Count(1, backups);
        Assert.Equal(garbage, File.ReadAllText(backups[0], Encoding.UTF8));
        Assert.Equal(backups[0], result.BackupPath);
        Assert.Matches("^[0-9a-f]{32}$", result.Settings.Token);
        Assert.Equal(47831, result.Settings.Port);
        Assert.Equal("Ctrl+Alt+G", result.Settings.Hotkey);

        // 恢复后文件可用，再加载不再报错。
        var json = File.ReadAllText(settingsPath, Encoding.UTF8);
        using (JsonDocument.Parse(json))
        {
        }

        var again = store.LoadOrCreate();
        Assert.False(again.RecoveredFromInvalid);
        Assert.Empty(again.Warnings);
        Assert.Equal(result.Settings.Token, again.Settings.Token);
    }

    private static async Task NonObjectAndEmptyRecover()
    {
        await Task.CompletedTask;
        using var temp = TempDir.Create();
        foreach (var content in new[] { "", "[]", "\"just a string\"", "null" })
        {
            var dataDir = Path.Combine(temp.Path, "case-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dataDir);
            File.WriteAllText(Path.Combine(dataDir, "settings.json"), content, new UTF8Encoding(false));
            var store = new SettingsStore(dataDir);
            var result = store.LoadOrCreate();
            Assert.True(result.RecoveredFromInvalid, $"内容 {content} 应触发恢复。");
            Assert.NotEmpty(result.Warnings);
            Assert.True(result.Saved, "恢复后应写出新的默认设置。");
            Assert.Matches("^[0-9a-f]{32}$", result.Settings.Token);
            Assert.Equal(47831, result.Settings.Port);
            Assert.NotNull(result.BackupPath);
            Assert.True(File.Exists(result.BackupPath));
        }
    }

    private static async Task InvalidFieldsRepaired()
    {
        await Task.CompletedTask;
        using var temp = TempDir.Create();
        var dataDir = Path.Combine(temp.Path, "data");
        Directory.CreateDirectory(dataDir);
        var raw = @"{
  ""port"": 70000,
  ""token"": ""abc"",
  ""fushiCliPath"": 123,
  ""hotkey"": 42,
  ""hotkeyCurrent"": null,
  ""includeContext"": ""yes"",
  ""contextBefore"": -5,
  ""contextAfter"": 99,
  ""focusDeepSeek"": ""no"",
  ""showBalloonNotifications"": ""off"",
  ""showBalloonSendStatus"": ""yes"",
  ""showBalloonActions"": 0,
  ""showBalloonWarnings"": null,
  ""showBalloonErrors"": ""off"",
  ""showBalloonStartup"": 1,
  ""promptTemplate"": ""   ""
}";
        File.WriteAllText(Path.Combine(dataDir, "settings.json"), raw, new UTF8Encoding(false));
        var store = new SettingsStore(dataDir);
        var result = store.LoadOrCreate();
        var s = result.Settings;

        Assert.NotEmpty(result.Warnings);
        var joined = string.Join(" | ", result.Warnings);
        Assert.Contains("port=70000", joined);
        Assert.Contains("token", joined);
        Assert.Contains("fushiCliPath", joined);
        Assert.Contains("hotkey", joined);
        Assert.Contains("includeContext", joined);
        Assert.Contains("contextBefore", joined);
        Assert.Contains("contextAfter", joined);
        Assert.Contains("focusDeepSeek", joined);
        Assert.Contains("showBalloonNotifications", joined);
        Assert.Contains("showBalloonSendStatus", joined);
        Assert.Contains("showBalloonActions", joined);
        Assert.Contains("showBalloonWarnings", joined);
        Assert.Contains("showBalloonErrors", joined);
        Assert.Contains("showBalloonStartup", joined);
        Assert.Contains("promptTemplate", joined);

        Assert.Equal(47831, s.Port);
        Assert.Matches("^[0-9a-f]{32}$", s.Token);
        Assert.NotEqual("abc", s.Token);
        Assert.Equal("", s.FushiCliPath);
        Assert.Equal("Ctrl+Alt+G", s.Hotkey);
        Assert.Equal("Ctrl+Alt+Shift+G", s.HotkeyCurrent);
        Assert.True(s.IncludeContext);
        Assert.Equal(0, s.ContextBefore);
        Assert.Equal(10, s.ContextAfter);
        Assert.False(s.FocusDeepSeek);
        Assert.True(s.ShowBalloonNotifications);
        Assert.True(s.ShowBalloonSendStatus);
        Assert.True(s.ShowBalloonActions);
        Assert.True(s.ShowBalloonWarnings);
        Assert.True(s.ShowBalloonErrors);
        Assert.True(s.ShowBalloonStartup);
        Assert.Equal(DefaultPromptTemplate.Text, s.PromptTemplate);
        Assert.True(result.Saved, "修复后应写回归一化设置。");

        var reload = store.LoadOrCreate();
        Assert.Empty(reload.Warnings);
        Assert.Equal(s.Token, reload.Settings.Token);
        Assert.Equal(0, reload.Settings.ContextBefore);
        Assert.Equal(10, reload.Settings.ContextAfter);
    }

    private static async Task ValidEdgeValues()
    {
        await Task.CompletedTask;
        using var temp = TempDir.Create();
        var dataDir = Path.Combine(temp.Path, "data");
        Directory.CreateDirectory(dataDir);
        var token = "ABCDEF0123456789ABCDEF0123456789";
        var raw = $@"{{
  ""port"": ""51234"",
  ""token"": ""{token}"",
  ""hotkey"": """",
  ""hotkeyCurrent"": """",
  ""contextBefore"": 2,
  ""contextAfter"": 0
}}";
        File.WriteAllText(Path.Combine(dataDir, "settings.json"), raw, new UTF8Encoding(false));
        var store = new SettingsStore(dataDir);
        var result = store.LoadOrCreate();
        Assert.Empty(result.Warnings);
        Assert.Equal(51234, result.Settings.Port);
        Assert.Equal(token, result.Settings.Token, "合法的自定义 token（大写十六进制）应原样保留。");
        Assert.Equal("", result.Settings.Hotkey, "空热键表示禁用，应保留。");
        Assert.Equal("", result.Settings.HotkeyCurrent);
        Assert.Equal(2, result.Settings.ContextBefore);
        Assert.Equal(0, result.Settings.ContextAfter);
        Assert.Equal(DefaultPromptTemplate.Text, result.Settings.PromptTemplate);
    }

    private static async Task PartialFileCompleted()
    {
        await Task.CompletedTask;
        using var temp = TempDir.Create();
        var dataDir = Path.Combine(temp.Path, "data");
        Directory.CreateDirectory(dataDir);
        File.WriteAllText(Path.Combine(dataDir, "settings.json"), "{\"port\": 50000}", new UTF8Encoding(false));
        var store = new SettingsStore(dataDir);
        var result = store.LoadOrCreate();
        Assert.False(result.CreatedNew);
        Assert.Equal(50000, result.Settings.Port);
        Assert.Matches("^[0-9a-f]{32}$", result.Settings.Token);
        Assert.Contains("token", string.Join(" ", result.Warnings));
        Assert.True(result.Saved);

        var json = File.ReadAllText(Path.Combine(dataDir, "settings.json"), Encoding.UTF8);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(result.Settings.Token, doc.RootElement.GetProperty("token").GetString());
        Assert.Equal("Ctrl+Alt+Shift+G", doc.RootElement.GetProperty("hotkeyCurrent").GetString());
        Assert.True(doc.RootElement.GetProperty("includeContext").GetBoolean());
        Assert.Equal(DefaultPromptTemplate.Text, doc.RootElement.GetProperty("promptTemplate").GetString());

        var again = store.LoadOrCreate();
        Assert.Empty(again.Warnings);
        Assert.Equal(result.Settings.Token, again.Settings.Token);
    }

    private static async Task SaveRoundTrip()
    {
        await Task.CompletedTask;
        using var temp = TempDir.Create();
        var dataDir = Path.Combine(temp.Path, "data");
        var store = new SettingsStore(dataDir);
        var settings = new BridgeSettings
        {
            Port = 49000,
            Token = "fedcba9876543210fedcba9876543210",
            PromptTemplate = "先生：「{{title}}」\r\n{{cue}}\r\n{{context}}\r\n{{position}}  \r\n\r\n\r\n",
            Hotkey = "Ctrl+Alt+K",
            HotkeyCurrent = "Ctrl+Shift+K",
            FushiCliPath = "C:\\工具\\fushi_cli.exe",
            ShowBalloonNotifications = false,
            ShowBalloonSendStatus = false,
            ShowBalloonActions = true,
            ShowBalloonWarnings = false,
            ShowBalloonErrors = true,
            ShowBalloonStartup = false,
        };
        Assert.True(store.Save(settings, out var error));
        Assert.Null(error);
        var bytes = File.ReadAllBytes(store.SettingsPath);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
        var json = Encoding.UTF8.GetString(bytes);
        Assert.Contains("工具", json);
        Assert.Contains("\"promptTemplate\"", json);
        Assert.Contains("\"showBalloonNotifications\": false", json);
        Assert.Contains("\"showBalloonSendStatus\": false", json);
        Assert.Contains("\"showBalloonActions\": true", json);
        Assert.Contains("\"showBalloonWarnings\": false", json);
        Assert.Contains("\"showBalloonErrors\": true", json);
        Assert.Contains("\"showBalloonStartup\": false", json);
        Assert.DoesNotContain("\"extraPrompt\"", json);
        Assert.DoesNotContain("pairingUrl", json);

        var loaded = store.LoadOrCreate().Settings;
        Assert.Equal(settings.Port, loaded.Port);
        Assert.Equal(settings.Token, loaded.Token);
        Assert.Equal(settings.PromptTemplate, loaded.PromptTemplate);
        Assert.Equal(settings.FushiCliPath, loaded.FushiCliPath);
        Assert.Equal(settings.Hotkey, loaded.Hotkey);
        Assert.Equal(settings.HotkeyCurrent, loaded.HotkeyCurrent);
        Assert.False(loaded.ShowBalloonNotifications);
        Assert.False(loaded.ShowBalloonSendStatus);
        Assert.True(loaded.ShowBalloonActions);
        Assert.False(loaded.ShowBalloonWarnings);
        Assert.True(loaded.ShowBalloonErrors);
        Assert.False(loaded.ShowBalloonStartup);

        // 调用方可以在 Save 后继续修改对象；磁盘上是保存时的快照。
        settings.Port = 49111;
        var loadedAgain = store.LoadOrCreate().Settings;
        Assert.Equal(49000, loadedAgain.Port);
    }

    private static async Task NotificationPreferenceRoundTrip()
    {
        await Task.CompletedTask;
        using var temp = TempDir.Create();
        var dataDir = Path.Combine(temp.Path, "data");
        Directory.CreateDirectory(dataDir);
        var settingsPath = Path.Combine(dataDir, "settings.json");
        var token = "0123456789abcdef0123456789abcdef";
        string[] keys =
        {
            "showBalloonNotifications",
            "showBalloonSendStatus",
            "showBalloonActions",
            "showBalloonWarnings",
            "showBalloonErrors",
            "showBalloonStartup",
        };

        // 旧版 settings.json 没有这些字段：总开关与五个分类全部默认开启，并补写进文件。
        File.WriteAllText(settingsPath, $"{{\"port\":47831,\"token\":\"{token}\"}}", new UTF8Encoding(false));
        var store = new SettingsStore(dataDir);
        var loaded = store.LoadOrCreate();
        Assert.Empty(loaded.Warnings);
        Assert.True(loaded.Settings.ShowBalloonNotifications);
        Assert.True(loaded.Settings.ShowBalloonSendStatus);
        Assert.True(loaded.Settings.ShowBalloonActions);
        Assert.True(loaded.Settings.ShowBalloonWarnings);
        Assert.True(loaded.Settings.ShowBalloonErrors);
        Assert.True(loaded.Settings.ShowBalloonStartup);
        using (var doc = JsonDocument.Parse(File.ReadAllText(settingsPath, Encoding.UTF8)))
        {
            foreach (var key in keys)
            {
                Assert.True(doc.RootElement.GetProperty(key).GetBoolean(), $"{key} 旧文件补全后应为 true。");
            }
        }

        // 总开关与分类开关各自独立保存；Clone 完整保留。
        var updated = loaded.Settings.Clone();
        updated.ShowBalloonNotifications = false;
        updated.ShowBalloonSendStatus = false;
        updated.ShowBalloonActions = false;
        updated.ShowBalloonWarnings = false;
        updated.ShowBalloonErrors = false;
        updated.ShowBalloonStartup = false;
        var cloned = updated.Clone();
        Assert.False(cloned.ShowBalloonNotifications);
        Assert.False(cloned.ShowBalloonSendStatus);
        Assert.False(cloned.ShowBalloonActions);
        Assert.False(cloned.ShowBalloonWarnings);
        Assert.False(cloned.ShowBalloonErrors);
        Assert.False(cloned.ShowBalloonStartup);
        Assert.True(store.Save(updated, out var error), error ?? "Save 应成功。");
        var reloaded = store.LoadOrCreate();
        Assert.Empty(reloaded.Warnings);
        Assert.False(reloaded.Settings.ShowBalloonNotifications);
        Assert.False(reloaded.Settings.ShowBalloonSendStatus);
        Assert.False(reloaded.Settings.ShowBalloonActions);
        Assert.False(reloaded.Settings.ShowBalloonWarnings);
        Assert.False(reloaded.Settings.ShowBalloonErrors);
        Assert.False(reloaded.Settings.ShowBalloonStartup);

        // 门控：总开关关闭时全部禁用；总开关开启时只按各自分类开关控制。
        foreach (var category in Enum.GetValues<BridgeBalloonCategory>())
        {
            Assert.False(reloaded.Settings.IsBalloonCategoryEnabled(category), "总开关关闭时任何分类都不应弹窗。");
        }

        var gate = reloaded.Settings.Clone();
        gate.ShowBalloonNotifications = true;
        gate.ShowBalloonSendStatus = false;
        gate.ShowBalloonActions = true;
        gate.ShowBalloonWarnings = false;
        gate.ShowBalloonErrors = true;
        gate.ShowBalloonStartup = false;
        Assert.False(gate.IsBalloonCategoryEnabled(BridgeBalloonCategory.SendStatus));
        Assert.True(gate.IsBalloonCategoryEnabled(BridgeBalloonCategory.Action));
        Assert.False(gate.IsBalloonCategoryEnabled(BridgeBalloonCategory.Warning));
        Assert.True(gate.IsBalloonCategoryEnabled(BridgeBalloonCategory.Error));
        Assert.False(gate.IsBalloonCategoryEnabled(BridgeBalloonCategory.Startup));
        gate.ShowBalloonNotifications = false;
        Assert.False(gate.IsBalloonCategoryEnabled(BridgeBalloonCategory.Action), "再次关闭总开关后，已开启的分类也应停用。");

        // 非法类型：逐个给出警告并回退默认 true，不崩溃；修复后写回文件。
        File.WriteAllText(
            settingsPath,
            $"{{\"port\":47831,\"token\":\"{token}\",\"showBalloonNotifications\":\"off\",\"showBalloonSendStatus\":\"yes\",\"showBalloonActions\":1,\"showBalloonWarnings\":null,\"showBalloonErrors\":[],\"showBalloonStartup\":\"no\"}}",
            new UTF8Encoding(false));
        var repaired = store.LoadOrCreate();
        Assert.True(repaired.Settings.ShowBalloonNotifications);
        Assert.True(repaired.Settings.ShowBalloonSendStatus);
        Assert.True(repaired.Settings.ShowBalloonActions);
        Assert.True(repaired.Settings.ShowBalloonWarnings);
        Assert.True(repaired.Settings.ShowBalloonErrors);
        Assert.True(repaired.Settings.ShowBalloonStartup);
        var warningText = string.Join(" ", repaired.Warnings);
        foreach (var key in keys)
        {
            Assert.Contains(key, warningText);
        }
        using (var doc = JsonDocument.Parse(File.ReadAllText(settingsPath, Encoding.UTF8)))
        {
            foreach (var key in keys)
            {
                Assert.True(doc.RootElement.GetProperty(key).GetBoolean(), $"{key} 非法值修复后应为 true。");
            }
        }
    }

    private static async Task UnwritableDataDirDegrades()
    {
        await Task.CompletedTask;
        using var temp = TempDir.Create();
        var blocker = Path.Combine(temp.Path, "i-am-a-file");
        File.WriteAllText(blocker, "x");
        var store = new SettingsStore(blocker);
        var result = store.LoadOrCreate();
        Assert.False(result.Saved);
        Assert.NotEmpty(result.Warnings);
        Assert.Matches("^[0-9a-f]{32}$", result.Settings.Token);
        Assert.Equal(47831, result.Settings.Port);

        Assert.False(store.Save(new BridgeSettings { Token = "0123456789abcdef0123456789abcdef" }, out var error));
        Assert.NotNull(error);
    }

    private static async Task DataDirPrecedence()
    {
        await Task.CompletedTask;
        var cwd = @"C:\work\place";
        var defaultDir = AppPaths.DefaultDataDir;
        var envDir = Path.Combine(cwd, "env-data");
        var argDir = Path.Combine(cwd, "arg-data");

        string? envValue = null;
        string? Lookup(string name) => name == BridgeInfo.DataDirEnvVar ? envValue : null;

        var resolvedDefault = AppPaths.ResolveDataDir(Array.Empty<string>(), out var error, Lookup, cwd);
        Assert.Null(error);
        Assert.Equal(defaultDir, resolvedDefault);

        envValue = envDir;
        var resolvedEnv = AppPaths.ResolveDataDir(Array.Empty<string>(), out error, Lookup, cwd);
        Assert.Null(error);
        Assert.Equal(envDir, resolvedEnv);

        var resolvedArg = AppPaths.ResolveDataDir(new[] { "--data-dir", "arg-data" }, out error, Lookup, cwd);
        Assert.Null(error);
        Assert.Equal(argDir, resolvedArg);

        envValue = "env-data";
        var resolvedEquals = AppPaths.ResolveDataDir(new[] { "--data-dir=arg-data" }, out error, Lookup, cwd);
        Assert.Null(error);
        Assert.Equal(argDir, resolvedEquals);

        envValue = null;
        var missing = AppPaths.ResolveDataDir(new[] { "--data-dir" }, out error, Lookup, cwd);
        Assert.Equal(defaultDir, missing);
        Assert.NotNull(error);
        Assert.Contains("--data-dir", error);

        envValue = null;
        var unrelated = AppPaths.ResolveDataDir(new[] { "--unknown", "x" }, out error, Lookup, cwd);
        Assert.Equal(defaultDir, unrelated);
        Assert.Null(error);

        // 真实进程环境变量也可用（通过默认重载）。
        var old = Environment.GetEnvironmentVariable(BridgeInfo.DataDirEnvVar);
        try
        {
            using var temp = TempDir.Create();
            Environment.SetEnvironmentVariable(BridgeInfo.DataDirEnvVar, temp.Path);
            var fromRealEnv = AppPaths.ResolveDataDir(Array.Empty<string>(), out var realError);
            Assert.Null(realError);
            Assert.Equal(Path.GetFullPath(temp.Path).TrimEnd(Path.DirectorySeparatorChar), fromRealEnv);
        }
        finally
        {
            Environment.SetEnvironmentVariable(BridgeInfo.DataDirEnvVar, old);
        }
    }

    private static async Task PairingUrlAndMutex()
    {
        await Task.CompletedTask;
        var token = "0123456789abcdef0123456789abcdef";
        Assert.Equal("ws://127.0.0.1:47831/ws?token=" + token, AppPaths.BuildPairingUrl(47831, token));
        var s = new BridgeSettings { Port = 47831, Token = token };
        Assert.Equal(AppPaths.BuildPairingUrl(47831, token), s.PairingUrl);

        var a = AppPaths.SingleInstanceMutexName(@"C:\Data\FushiStudyBridge");
        var b = AppPaths.SingleInstanceMutexName(@"c:\data\fushistudybridge\");
        var c = AppPaths.SingleInstanceMutexName(@"C:\Data\Other");
        Assert.StartsWith("Local\\FushiStudyBridge-", a);
        Assert.Equal(a, b);
        Assert.NotEqual(a, c);

        Assert.Equal(Path.Combine(@"C:\data", "settings.json"), AppPaths.SettingsFile(@"C:\data"));
        Assert.Equal(Path.Combine(@"C:\data", "logs", "bridge.log"), AppPaths.LogFile(@"C:\data"));
        Assert.Equal(Path.Combine(@"C:\data", "logs"), AppPaths.LogsDirectory(@"C:\data"));
    }
}
