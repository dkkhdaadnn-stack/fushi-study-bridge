namespace FushiStudyBridge.Core;

/// <summary>快捷键设置对话框与 settings.json 共用的校验/规范化规则。</summary>
public static class HotkeySettingsValidator
{
    /// <summary>空串/空白表示禁用该热键；否则必须能被 HotkeyParser 解析并规范化为 CanonicalText。</summary>
    public static bool TryNormalize(string? text, out string canonical, out string error)
    {
        canonical = (text ?? "").Trim();
        error = "";
        if (canonical.Length == 0)
        {
            return true;
        }

        if (!HotkeyParser.TryParse(canonical, out var spec, out error))
        {
            return false;
        }

        canonical = spec!.CanonicalText;
        error = "";
        return true;
    }

    /// <summary>同时校验两个快捷键并检查重复。两个都留空是允许的（均禁用，仍可用托盘菜单）。</summary>
    public static bool TryValidatePair(
        string? contextText,
        string? currentText,
        out string contextCanonical,
        out string currentCanonical,
        out string error)
    {
        contextCanonical = "";
        currentCanonical = "";
        error = "";

        if (!TryNormalize(contextText, out var context, out var contextError))
        {
            error = "带上下文快捷键无效：" + contextError;
            return false;
        }

        if (!TryNormalize(currentText, out var current, out var currentError))
        {
            error = "仅当前句快捷键无效：" + currentError;
            return false;
        }

        contextCanonical = context;
        currentCanonical = current;
        if (context.Length > 0 && current.Length > 0
            && string.Equals(context, current, StringComparison.OrdinalIgnoreCase))
        {
            error = "两个动作不能使用同一个快捷键，请换一个组合键。";
            return false;
        }

        return true;
    }
}
