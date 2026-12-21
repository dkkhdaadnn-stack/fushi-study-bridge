using System.Globalization;

namespace FushiStudyBridge.Core;

/// <summary>
/// 三段式版本（major.minor.patch，可带 -/+ 预发布后缀）比较，用于提示扩展与助手的版本不一致。
/// 任一侧不可解析时返回 null，由调用方按“版本不一致（无法比较）”处理。
/// </summary>
public static class BridgeVersion
{
    public static int? Compare(string? left, string? right)
    {
        if (!TryParse(left, out var l) || !TryParse(right, out var r))
        {
            return null;
        }

        var c = l.Major.CompareTo(r.Major);
        if (c != 0) return c;
        c = l.Minor.CompareTo(r.Minor);
        if (c != 0) return c;
        return l.Patch.CompareTo(r.Patch);
    }

    private static bool TryParse(string? text, out (int Major, int Minor, int Patch) version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var core = text.Trim();
        var suffix = core.IndexOfAny(new[] { '-', '+' });
        if (suffix >= 0) core = core[..suffix];
        var parts = core.Split('.');
        if (parts.Length != 3) return false;
        if (!TryPart(parts[0], out var major) || !TryPart(parts[1], out var minor) || !TryPart(parts[2], out var patch))
        {
            return false;
        }

        version = (major, minor, patch);
        return true;
    }

    private static bool TryPart(string part, out int value)
    {
        value = 0;
        return part.Length > 0 && int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }
}
