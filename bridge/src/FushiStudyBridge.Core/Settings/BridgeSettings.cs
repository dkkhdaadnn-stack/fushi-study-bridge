using System.Text.RegularExpressions;

namespace FushiStudyBridge.Core;

/// <summary>与 docs/protocol.md 中 settings.json 对应的设置对象。</summary>
public sealed class BridgeSettings
{
    public const int MinPort = 1;
    public const int MaxPort = 65535;
    public const int MinContextCues = 0;
    public const int MaxContextCues = 10;
    public const int DefaultContextBefore = 1;
    public const int DefaultContextAfter = 1;

    public int Port { get; set; } = BridgeInfo.DefaultPort;

    public string Token { get; set; } = "";

    public string FushiCliPath { get; set; } = "";

    public string Hotkey { get; set; } = BridgeInfo.DefaultHotkey;

    public string HotkeyCurrent { get; set; } = BridgeInfo.DefaultHotkeyCurrent;

    public bool IncludeContext { get; set; } = true;

    public int ContextBefore { get; set; } = DefaultContextBefore;

    public int ContextAfter { get; set; } = DefaultContextAfter;

    public bool FocusDeepSeek { get; set; }

    /// <summary>是否显示 Windows 右下角托盘气泡通知（由托盘菜单“托盘设置…”维护；默认开启）。</summary>
    public bool ShowBalloonNotifications { get; set; } = true;

    public string PromptTemplate { get; set; } = DefaultPromptTemplate.Text;

    /// <summary>拼接好的扩展配对地址（不落盘，不写日志）。</summary>
    public string PairingUrl => AppPaths.BuildPairingUrl(Port, Token);

    public BridgeSettings Clone()
    {
        return new BridgeSettings
        {
            Port = Port,
            Token = Token,
            FushiCliPath = FushiCliPath,
            Hotkey = Hotkey,
            HotkeyCurrent = HotkeyCurrent,
            IncludeContext = IncludeContext,
            ContextBefore = ContextBefore,
            ContextAfter = ContextAfter,
            FocusDeepSeek = FocusDeepSeek,
            ShowBalloonNotifications = ShowBalloonNotifications,
            PromptTemplate = PromptTemplate,
        };
    }

    /// <summary>token 至少 32 个十六进制字符。</summary>
    public static bool IsValidToken(string? token)
        => !string.IsNullOrEmpty(token)
           && token.Length >= BridgeInfo.MinimumTokenLength
           && HexRegex.IsMatch(token);

    private static readonly Regex HexRegex = new("^[0-9a-fA-F]+$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>生成 32 位小写十六进制随机 token（16 字节密码学随机数）。</summary>
    public static string GenerateToken()
    {
        Span<byte> bytes = stackalloc byte[16];
        System.Security.Cryptography.RandomNumberGenerator.Fill(bytes);
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
