using System.Globalization;

namespace FushiStudyBridge.Core;

[Flags]
public enum HotkeyModifiers : uint
{
    None = 0,
    Alt = 0x0001,
    Control = 0x0002,
    Shift = 0x0004,
    Windows = 0x0008,
}

/// <summary>
/// 解析后的全局热键。键盘热键走 Win32 RegisterHotKey（<see cref="VirtualKey"/> 为虚拟键码）；
/// 鼠标侧键（Mouse4 / Mouse5）由托盘助手的低级鼠标钩子处理（<see cref="MouseButton"/> 为 XBUTTON1 / XBUTTON2）。
/// </summary>
public sealed record HotkeySpec(HotkeyModifiers Modifiers, uint VirtualKey, string KeyName, int MouseButton = 0)
{
    public const uint ModNoRepeat = 0x4000;

    /// <summary>true 表示这是鼠标侧键绑定（Mouse4 / Mouse5），不是 RegisterHotKey 键盘热键。</summary>
    public bool IsMouse => MouseButton != 0;

    /// <summary>传给 RegisterHotKey 的 fsModifiers：修饰键 + MOD_NOREPEAT（抑制按住时的自动重复）。</summary>
    public uint Win32Modifiers => (uint)Modifiers | ModNoRepeat;

    public string CanonicalText
    {
        get
        {
            var parts = new List<string>(5);
            if ((Modifiers & HotkeyModifiers.Control) != 0)
            {
                parts.Add("Ctrl");
            }

            if ((Modifiers & HotkeyModifiers.Alt) != 0)
            {
                parts.Add("Alt");
            }

            if ((Modifiers & HotkeyModifiers.Shift) != 0)
            {
                parts.Add("Shift");
            }

            if ((Modifiers & HotkeyModifiers.Windows) != 0)
            {
                parts.Add("Win");
            }

            parts.Add(KeyName);
            return string.Join("+", parts);
        }
    }

    public override string ToString() => CanonicalText;
}

/// <summary>
/// 热键文本解析：修饰键（Ctrl/Control、Alt、Shift、Win/Windows，大小写不敏感，顺序任意）
/// + 按键（A–Z、0–9、F1–F24、Space、Enter、Esc、方向键及常见符号键名）。按键必须写在最后。
/// 键盘热键至少需要一个修饰键；鼠标侧键 Mouse4（后退）/ Mouse5（前进）可单独使用，也可搭配修饰键。
/// </summary>
public static class HotkeyParser
{
    public const string ModifierRequirementMessage =
        "键盘热键至少需要一个修饰键（Ctrl / Alt / Shift / Win）；鼠标侧键 Mouse4 / Mouse5 可单独使用或搭配修饰键。";

    public const int MouseButtonBack = 1;
    public const int MouseButtonForward = 2;

    private static readonly Dictionary<string, int> MouseButtonAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Mouse4"] = MouseButtonBack,
        ["XButton1"] = MouseButtonBack,
        ["MouseBack"] = MouseButtonBack,
        ["MouseSide1"] = MouseButtonBack,
        ["SideButton1"] = MouseButtonBack,
        ["侧键1"] = MouseButtonBack,
        ["Mouse5"] = MouseButtonForward,
        ["XButton2"] = MouseButtonForward,
        ["MouseForward"] = MouseButtonForward,
        ["MouseSide2"] = MouseButtonForward,
        ["SideButton2"] = MouseButtonForward,
        ["侧键2"] = MouseButtonForward,
    };

    private static readonly Dictionary<string, HotkeyModifiers> ModifierAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Ctrl"] = HotkeyModifiers.Control,
        ["Control"] = HotkeyModifiers.Control,
        ["Alt"] = HotkeyModifiers.Alt,
        ["Shift"] = HotkeyModifiers.Shift,
        ["Win"] = HotkeyModifiers.Windows,
        ["Windows"] = HotkeyModifiers.Windows,
    };

    private static readonly Dictionary<string, (uint VirtualKey, string Name)> NamedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Space"] = (0x20, "Space"),
        ["Enter"] = (0x0D, "Enter"),
        ["Return"] = (0x0D, "Enter"),
        ["Tab"] = (0x09, "Tab"),
        ["Esc"] = (0x1B, "Escape"),
        ["Escape"] = (0x1B, "Escape"),
        ["Backspace"] = (0x08, "Backspace"),
        ["Delete"] = (0x2E, "Delete"),
        ["Del"] = (0x2E, "Delete"),
        ["Insert"] = (0x2D, "Insert"),
        ["Ins"] = (0x2D, "Insert"),
        ["Home"] = (0x24, "Home"),
        ["End"] = (0x23, "End"),
        ["PageUp"] = (0x21, "PageUp"),
        ["PgUp"] = (0x21, "PageUp"),
        ["PageDown"] = (0x22, "PageDown"),
        ["PgDn"] = (0x22, "PageDown"),
        ["Left"] = (0x25, "Left"),
        ["Up"] = (0x26, "Up"),
        ["Right"] = (0x27, "Right"),
        ["Down"] = (0x28, "Down"),
        ["Minus"] = (0xBD, "Minus"),
        ["Equals"] = (0xBB, "Equals"),
        ["Comma"] = (0xBC, "Comma"),
        ["Period"] = (0xBE, "Period"),
        ["Slash"] = (0xBF, "Slash"),
        ["Backquote"] = (0xC0, "Backquote"),
        ["LeftBracket"] = (0xDB, "LeftBracket"),
        ["Backslash"] = (0xDC, "Backslash"),
        ["RightBracket"] = (0xDD, "RightBracket"),
        ["Quote"] = (0xDE, "Quote"),
        ["Semicolon"] = (0xBA, "Semicolon"),
    };

    public static bool TryParse(string? text, out HotkeySpec? spec, out string error)
    {
        spec = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "热键不能为空（如需禁用，请把配置项留空）。";
            return false;
        }

        var tokens = text.Split('+').Select(part => part.Trim()).ToArray();
        if (tokens.Any(token => token.Length == 0))
        {
            error = $"热键格式无效：{text.Trim()}（+ 号两侧都需要名称，且不能有连续的 +）。";
            return false;
        }

        var modifiers = HotkeyModifiers.None;
        string? keyName = null;
        uint virtualKey = 0;
        var mouseButton = 0;

        for (var i = 0; i < tokens.Length; i++)
        {
            var token = tokens[i];
            if (ModifierAliases.TryGetValue(token, out var modifier))
            {
                if (keyName != null)
                {
                    error = $"修饰键 {token} 必须写在按键之前。";
                    return false;
                }

                if ((modifiers & modifier) != 0)
                {
                    error = $"修饰键重复：{token}。";
                    return false;
                }

                modifiers |= modifier;
                continue;
            }

            if (keyName != null)
            {
                error = $"无法识别或多余的按键：{token}（按键名必须放在最后）。";
                return false;
            }

            if (i == tokens.Length - 1 && MouseButtonAliases.TryGetValue(token, out var resolvedMouseButton))
            {
                mouseButton = resolvedMouseButton;
                keyName = MouseButtonName(resolvedMouseButton);
                virtualKey = 0;
                continue;
            }

            if (!TryResolveKey(token, out virtualKey, out var resolvedName))
            {
                if (MouseButtonAliases.ContainsKey(token))
                {
                    error = $"鼠标侧键 {token} 必须放在热键的最后。";
                    return false;
                }

                error = $"无法识别的按键：{token}。";
                return false;
            }

            keyName = resolvedName;
            if (i != tokens.Length - 1)
            {
                error = $"按键 {token} 必须放在热键的最后。";
                return false;
            }
        }

        if (keyName == null)
        {
            error = modifiers == HotkeyModifiers.None
                ? "热键不能为空。"
                : "热键缺少按键（例如 G、F9、Space）。";
            return false;
        }

        if (modifiers == HotkeyModifiers.None && mouseButton == 0)
        {
            error = ModifierRequirementMessage;
            return false;
        }

        spec = new HotkeySpec(modifiers, virtualKey, keyName, mouseButton);
        error = "";
        return true;
    }

    public static HotkeySpec Parse(string text)
    {
        if (!TryParse(text, out var spec, out var error))
        {
            throw new FormatException(error);
        }

        return spec!;
    }

    /// <summary>
    /// 从按键录制器得到的修饰键 + Win32 虚拟键码构建规范热键（供快捷键编辑器使用）。
    /// 支持的按键集合与 <see cref="TryParse"/> 完全一致。
    /// </summary>
    public static bool TryFromKeyCode(HotkeyModifiers modifiers, uint virtualKey, out HotkeySpec? spec, out string error)
    {
        spec = null;
        if (modifiers == HotkeyModifiers.None)
        {
            error = ModifierRequirementMessage;
            return false;
        }

        string? keyName = null;
        if (virtualKey is >= 0x41 and <= 0x5A)
        {
            keyName = ((char)virtualKey).ToString();
        }
        else if (virtualKey is >= 0x30 and <= 0x39)
        {
            keyName = ((char)virtualKey).ToString();
        }
        else if (virtualKey is >= 0x70 and <= 0x87)
        {
            keyName = "F" + (virtualKey - 0x70 + 1).ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            foreach (var named in NamedKeys.Values)
            {
                if (named.VirtualKey == virtualKey)
                {
                    keyName = named.Name;
                    break;
                }
            }
        }

        if (keyName == null)
        {
            error = $"该按键不支持用作全局热键（虚拟键码 0x{virtualKey:X}）。请使用 A–Z、0–9、F1–F24 或常用符号键。";
            return false;
        }

        spec = new HotkeySpec(modifiers, virtualKey, keyName);
        error = "";
        return true;
    }

    /// <summary>从鼠标侧键录制器（XBUTTON1=1 / XBUTTON2=2）与当时的修饰键构建规范热键。</summary>
    public static bool TryFromMouseButton(HotkeyModifiers modifiers, int mouseButton, out HotkeySpec? spec, out string error)
    {
        spec = null;
        if (mouseButton is not (MouseButtonBack or MouseButtonForward))
        {
            error = $"不支持的鼠标侧键（按钮 {mouseButton}）；仅支持后退侧键 Mouse4 与前进侧键 Mouse5。";
            return false;
        }

        spec = new HotkeySpec(modifiers, 0, MouseButtonName(mouseButton), mouseButton);
        error = "";
        return true;
    }

    /// <summary>鼠标侧键的规范名称：XBUTTON1 → Mouse4（后退），XBUTTON2 → Mouse5（前进）。</summary>
    public static string MouseButtonName(int mouseButton) => mouseButton switch
    {
        MouseButtonBack => "Mouse4",
        MouseButtonForward => "Mouse5",
        _ => throw new ArgumentOutOfRangeException(nameof(mouseButton), mouseButton, "不支持的鼠标侧键。"),
    };

    private static bool TryResolveKey(string token, out uint virtualKey, out string keyName)
    {
        virtualKey = 0;
        keyName = "";

        if (token.Length == 1)
        {
            var upper = char.ToUpperInvariant(token[0]);
            if (upper is >= 'A' and <= 'Z')
            {
                virtualKey = upper;
                keyName = upper.ToString();
                return true;
            }

            if (upper is >= '0' and <= '9')
            {
                virtualKey = upper;
                keyName = upper.ToString();
                return true;
            }
        }

        var upperToken = token.ToUpperInvariant();
        if (upperToken.Length >= 2 && upperToken.Length <= 3
            && upperToken[0] == 'F'
            && int.TryParse(upperToken.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out var functionNumber)
            && functionNumber is >= 1 and <= 24)
        {
            virtualKey = (uint)(0x70 + functionNumber - 1);
            keyName = "F" + functionNumber.ToString(CultureInfo.InvariantCulture);
            return true;
        }

        if (NamedKeys.TryGetValue(token, out var named))
        {
            virtualKey = named.VirtualKey;
            keyName = named.Name;
            return true;
        }

        return false;
    }
}
