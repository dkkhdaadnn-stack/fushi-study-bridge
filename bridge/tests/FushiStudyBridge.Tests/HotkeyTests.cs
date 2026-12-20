using FushiStudyBridge.Core;

namespace FushiStudyBridge.Tests;

internal static class HotkeyTests
{
    public static void Register(List<TestCase> tests)
    {
        tests.Add(new TestCase("Hotkey: defaults Ctrl+Alt+G and Ctrl+Alt+Shift+G", Defaults));
        tests.Add(new TestCase("Hotkey: aliases, order-insensitive modifiers, case-insensitive keys, canonical text", AliasesAndCanonical));
        tests.Add(new TestCase("Hotkey: A-Z, 0-9, F1-F24 and named keys map to correct virtual keys", KeysMapping));
        tests.Add(new TestCase("Hotkey: invalid specs are rejected with actionable errors", InvalidSpecs));
        tests.Add(new TestCase("Hotkey: Win32 modifiers include MOD_NOREPEAT; record equality", Win32ModifiersAndEquality));
        tests.Add(new TestCase("Hotkey: TryFromKeyCode round-trips captureable keys and rejects invalid input", CaptureKeyNames));
        tests.Add(new TestCase("Hotkey: settings validator canonicalizes, allows empty, rejects duplicates/invalid", SettingsValidator));
        tests.Add(new TestCase("Hotkey: single Ctrl/Alt/Shift plus key (incl. editing shortcuts) is accepted everywhere", SingleModifierCombos));
    }

    private static async Task Defaults()
    {
        await Task.CompletedTask;
        Assert.True(HotkeyParser.TryParse("Ctrl+Alt+G", out var spec, out var error));
        Assert.Equal("", error);
        Assert.NotNull(spec);
        Assert.Equal(HotkeyModifiers.Control | HotkeyModifiers.Alt, spec!.Modifiers);
        Assert.Equal((uint)'G', spec.VirtualKey);
        Assert.Equal("G", spec.KeyName);
        Assert.Equal("Ctrl+Alt+G", spec.CanonicalText);
        Assert.Equal("Ctrl+Alt+G", spec.ToString());

        Assert.True(HotkeyParser.TryParse("Ctrl+Alt+Shift+G", out var current, out error));
        Assert.Equal(HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift, current!.Modifiers);
        Assert.Equal((uint)'G', current.VirtualKey);
        Assert.Equal("Ctrl+Alt+Shift+G", current.CanonicalText);
        Assert.NotEqual(spec, current);

        // 与设置默认值保持一致。
        Assert.True(HotkeyParser.TryParse(BridgeInfo.DefaultHotkey, out var def, out _));
        Assert.Equal("Ctrl+Alt+G", def!.CanonicalText);
        Assert.True(HotkeyParser.TryParse(BridgeInfo.DefaultHotkeyCurrent, out var defCur, out _));
        Assert.Equal("Ctrl+Alt+Shift+G", defCur!.CanonicalText);
    }

    private static async Task AliasesAndCanonical()
    {
        await Task.CompletedTask;
        Assert.True(HotkeyParser.TryParse("ctrl+alt+g", out var lower, out _));
        Assert.Equal("Ctrl+Alt+G", lower!.CanonicalText);
        Assert.Equal((uint)'G', lower.VirtualKey);

        Assert.True(HotkeyParser.TryParse("Shift+Control+Alt+g", out var reordered, out _));
        Assert.Equal("Ctrl+Alt+Shift+G", reordered!.CanonicalText);

        Assert.True(HotkeyParser.TryParse("windows+shift+space", out var winSpace, out _));
        Assert.Equal("Shift+Win+Space", winSpace!.CanonicalText);
        Assert.Equal((uint)0x20, winSpace.VirtualKey);

        Assert.True(HotkeyParser.TryParse("WIN+CTRL+0", out var ctrlWinZero, out _));
        Assert.Equal("Ctrl+Win+0", ctrlWinZero!.CanonicalText);
        Assert.Equal((uint)'0', ctrlWinZero.VirtualKey);

        Assert.True(HotkeyParser.TryParse("  Alt + Ctrl + F12  ", out var spaced, out _));
        Assert.Equal("Ctrl+Alt+F12", spaced!.CanonicalText);
        Assert.Equal("F12", spaced.KeyName);

        Assert.True(HotkeyParser.TryParse("Alt+Esc", out var esc, out _));
        Assert.Equal("Escape", esc!.KeyName);
        Assert.Equal("Alt+Escape", esc.CanonicalText);

        Assert.True(HotkeyParser.TryParse("Ctrl+Alt+Del", out var del, out _));
        Assert.Equal("Delete", del!.KeyName);
        Assert.Equal("Ctrl+Alt+Delete", del.CanonicalText);

        Assert.True(HotkeyParser.TryParse("Ctrl+Alt+PgUp", out var pgup, out _));
        Assert.Equal("PageUp", pgup!.KeyName);
        Assert.Equal("Ctrl+Alt+PageUp", pgup.CanonicalText);
    }

    private static async Task KeysMapping()
    {
        await Task.CompletedTask;
        for (var c = 'A'; c <= 'Z'; c++)
        {
            Assert.True(HotkeyParser.TryParse("Ctrl+" + c, out var spec, out var error), $"Ctrl+{c}: {error}");
            Assert.Equal((uint)c, spec!.VirtualKey);
            Assert.Equal(c.ToString(), spec.KeyName);
            Assert.Equal("Ctrl+" + c, spec.CanonicalText);
        }

        for (var d = '0'; d <= '9'; d++)
        {
            Assert.True(HotkeyParser.TryParse("Alt+" + d, out var spec, out _));
            Assert.Equal((uint)d, spec!.VirtualKey);
        }

        for (var n = 1; n <= 24; n++)
        {
            Assert.True(HotkeyParser.TryParse("Ctrl+Shift+F" + n, out var spec, out var error), $"F{n}: {error}");
            Assert.Equal((uint)(0x70 + n - 1), spec!.VirtualKey);
            Assert.Equal("F" + n, spec.KeyName);
            Assert.Equal("Ctrl+Shift+F" + n, spec.CanonicalText);
        }

        var named = new (string Name, uint Vk, string Canonical)[]
        {
            ("Space", 0x20, "Space"),
            ("Enter", 0x0D, "Enter"),
            ("Return", 0x0D, "Enter"),
            ("Tab", 0x09, "Tab"),
            ("Escape", 0x1B, "Escape"),
            ("Backspace", 0x08, "Backspace"),
            ("Delete", 0x2E, "Delete"),
            ("Insert", 0x2D, "Insert"),
            ("Home", 0x24, "Home"),
            ("End", 0x23, "End"),
            ("PageUp", 0x21, "PageUp"),
            ("PageDown", 0x22, "PageDown"),
            ("Left", 0x25, "Left"),
            ("Up", 0x26, "Up"),
            ("Right", 0x27, "Right"),
            ("Down", 0x28, "Down"),
            ("Minus", 0xBD, "Minus"),
            ("Equals", 0xBB, "Equals"),
            ("Comma", 0xBC, "Comma"),
            ("Period", 0xBE, "Period"),
            ("Slash", 0xBF, "Slash"),
            ("Backquote", 0xC0, "Backquote"),
            ("LeftBracket", 0xDB, "LeftBracket"),
            ("Backslash", 0xDC, "Backslash"),
            ("RightBracket", 0xDD, "RightBracket"),
            ("Quote", 0xDE, "Quote"),
            ("Semicolon", 0xBA, "Semicolon"),
        };

        foreach (var (name, vk, canonical) in named)
        {
            Assert.True(HotkeyParser.TryParse("Ctrl+" + name, out var spec, out var error), $"{name}: {error}");
            Assert.Equal(vk, spec!.VirtualKey, name);
            Assert.Equal("Ctrl+" + canonical, spec.CanonicalText, name);
        }
    }

    private static async Task InvalidSpecs()
    {
        await Task.CompletedTask;
        var invalid = new[]
        {
            null,
            "",
            "   ",
            "G",
            "F12",
            "Space",
            "Ctrl",
            "Ctrl+Alt",
            "Ctrl+Shift",
            "Ctrl+Alt+",
            "Ctrl+Alt++G",
            "Ctrl+Alt+G+",
            "Ctrl+Alt+G+Shift",
            "Ctrl+Alt+F25",
            "Ctrl+Alt+F0",
            "Ctrl+Alt+UnknownKey",
            "Hyper+G",
            "Ctrl+Ctrl+G",
            "Ctrl+Alt+Control+G",
            "Ctrl+Alt+G+G",
        };

        foreach (var text in invalid)
        {
            var ok = HotkeyParser.TryParse(text, out var spec, out var error);
            Assert.False(ok, $"“{text ?? "<null>"}” 不应解析成功。");
            Assert.Null(spec);
            Assert.True(!string.IsNullOrWhiteSpace(error), $"“{text ?? "<null>"}” 应给出错误说明。");
        }

        var missingModifier = Assert.Throws<FormatException>(() => HotkeyParser.Parse("G"));
        Assert.Contains("修饰键", missingModifier.Message);

        Assert.False(HotkeyParser.TryParse("Ctrl+Alt", out _, out var missingKeyError));
        Assert.Contains("缺少按键", missingKeyError);

        Assert.False(HotkeyParser.TryParse("Ctrl+Alt+F25", out _, out var f25Error));
        Assert.Contains("F25", f25Error);
    }

    private static async Task Win32ModifiersAndEquality()
    {
        await Task.CompletedTask;
        Assert.True(HotkeyParser.TryParse("Ctrl+Alt+G", out var a, out _));
        Assert.True(HotkeyParser.TryParse("ctrl + alt + g", out var b, out _));
        Assert.Equal(a, b);
        Assert.Equal(a!.GetHashCode(), b!.GetHashCode());

        Assert.Equal((uint)(0x0002 | 0x0001 | 0x4000), a.Win32Modifiers);
        Assert.Equal((uint)(HotkeyModifiers.Control | HotkeyModifiers.Alt), (uint)a.Modifiers);

        Assert.True(HotkeyParser.TryParse("Win+Shift+Alt+Ctrl+F24", out var all, out _));
        Assert.Equal("Ctrl+Alt+Shift+Win+F24", all!.CanonicalText);
        Assert.Equal((uint)(0x0002 | 0x0001 | 0x0004 | 0x0008 | 0x4000), all.Win32Modifiers);
    }

    private static async Task CaptureKeyNames()
    {
        await Task.CompletedTask;
        Assert.True(HotkeyParser.TryFromKeyCode(HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x47, out var g, out _));
        Assert.Equal("Ctrl+Alt+G", g!.CanonicalText);
        Assert.True(HotkeyParser.TryFromKeyCode(HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift, 0x7B, out var f12, out _));
        Assert.Equal("Ctrl+Alt+Shift+F12", f12!.CanonicalText);
        Assert.True(HotkeyParser.TryFromKeyCode(HotkeyModifiers.Control, 0x30, out var digit, out _));
        Assert.Equal("Ctrl+0", digit!.CanonicalText);
        Assert.True(HotkeyParser.TryFromKeyCode(HotkeyModifiers.Alt, 0x20, out var space, out _));
        Assert.Equal("Alt+Space", space!.CanonicalText);
        Assert.True(HotkeyParser.TryFromKeyCode(HotkeyModifiers.Control, 0xBD, out var minus, out _));
        Assert.Equal("Ctrl+Minus", minus!.CanonicalText);
        Assert.True(HotkeyParser.TryFromKeyCode(HotkeyModifiers.Control, 0xBF, out var slash, out _));
        Assert.Equal("Ctrl+Slash", slash!.CanonicalText);

        Assert.False(HotkeyParser.TryFromKeyCode(HotkeyModifiers.None, 0x47, out var noMod, out var noModError));
        Assert.Null(noMod);
        Assert.Contains("修饰键", noModError);

        Assert.False(HotkeyParser.TryFromKeyCode(HotkeyModifiers.Control, 0x60, out var numpad, out var unsupportedError));
        Assert.Null(numpad);
        Assert.Contains("不支持", unsupportedError);
    }

    private static async Task SettingsValidator()
    {
        await Task.CompletedTask;
        Assert.True(HotkeySettingsValidator.TryValidatePair(
            " ctrl + alt + k ",
            "Ctrl+Shift+K",
            out var context,
            out var current,
            out var error));
        Assert.Equal("", error);
        Assert.Equal("Ctrl+Alt+K", context);
        Assert.Equal("Ctrl+Shift+K", current);

        Assert.True(HotkeySettingsValidator.TryValidatePair("", "   ", out context, out current, out error));
        Assert.Equal("", context);
        Assert.Equal("", current);
        Assert.Equal("", error);

        Assert.False(HotkeySettingsValidator.TryValidatePair("Ctrl+Alt+K", "ctrl+alt+k", out _, out _, out error));
        Assert.Contains("同一个快捷键", error);

        Assert.False(HotkeySettingsValidator.TryValidatePair("G", "Ctrl+Alt+K", out _, out _, out error));
        Assert.Contains("带上下文", error);
        Assert.Contains("修饰键", error);

        Assert.False(HotkeySettingsValidator.TryValidatePair("Ctrl+Alt+K", "Ctrl+Alt+F25", out _, out _, out error));
        Assert.Contains("仅当前句", error);

        Assert.True(HotkeySettingsValidator.TryNormalize("shift + win + z", out var normalized, out _));
        Assert.Equal("Shift+Win+Z", normalized);
    }

    private static async Task SingleModifierCombos()
    {
        await Task.CompletedTask;
        // 用户反馈的场景：单个 Ctrl 加其他键应能录制、通过校验并规范化。
        // Ctrl+A/C/V/X/Z 曾因 TextBox 在 KeyDown 之前吞掉编辑快捷键而录制失败。
        var cases = new (HotkeyModifiers Modifiers, uint VirtualKey, string Expected)[]
        {
            (HotkeyModifiers.Control, 'K', "Ctrl+K"),
            (HotkeyModifiers.Control, 'A', "Ctrl+A"),
            (HotkeyModifiers.Control, 'C', "Ctrl+C"),
            (HotkeyModifiers.Control, 'V', "Ctrl+V"),
            (HotkeyModifiers.Control, 'X', "Ctrl+X"),
            (HotkeyModifiers.Control, 'Z', "Ctrl+Z"),
            (HotkeyModifiers.Control, 'Y', "Ctrl+Y"),
            (HotkeyModifiers.Control, 'E', "Ctrl+E"),
            (HotkeyModifiers.Control, 'J', "Ctrl+J"),
            (HotkeyModifiers.Control, 'L', "Ctrl+L"),
            (HotkeyModifiers.Control, 'R', "Ctrl+R"),
            (HotkeyModifiers.Control, 0x08, "Ctrl+Backspace"),
            (HotkeyModifiers.Control, 0x2E, "Ctrl+Delete"),
            (HotkeyModifiers.Shift, 'K', "Shift+K"),
            (HotkeyModifiers.Alt, 'K', "Alt+K"),
        };

        foreach (var c in cases)
        {
            Assert.True(HotkeyParser.TryFromKeyCode(c.Modifiers, c.VirtualKey, out var spec, out var error));
            Assert.Equal("", error);
            Assert.Equal(c.Expected, spec!.CanonicalText);
            Assert.True(HotkeyParser.TryParse(c.Expected, out var parsed, out _));
            Assert.Equal(spec, parsed);
            Assert.Equal((uint)c.Modifiers | HotkeySpec.ModNoRepeat, spec.Win32Modifiers);

            Assert.True(HotkeySettingsValidator.TryValidatePair(c.Expected, "Ctrl+Alt+Shift+F12", out var context, out var current, out var pairError));
            Assert.Equal("", pairError);
            Assert.Equal(c.Expected, context);
            Assert.Equal("Ctrl+Alt+Shift+F12", current);
        }
    }
}
