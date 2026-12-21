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

    /// <summary>是否显示 Windows 右下角托盘气泡通知（弹窗设置总开关，由托盘菜单“弹窗设置”维护；默认开启）。</summary>
    public bool ShowBalloonNotifications { get; set; } = true;

    /// <summary>发送结果：已发送、排队、扩展已处理、未连接时提示词已复制。</summary>
    public bool ShowBalloonSendStatus { get; set; } = true;

    /// <summary>操作成功提示：保存提示词/快捷键/弹窗设置、复制配对地址、重新加载设置完成。</summary>
    public bool ShowBalloonActions { get; set; } = true;

    /// <summary>提醒与警告：没有字幕、Fushi 未就绪、超时、快捷键部分未生效、服务未启动等。</summary>
    public bool ShowBalloonWarnings { get; set; } = true;

    /// <summary>失败与错误：发送失败、读取/剪贴板/保存失败、服务启动失败、意外错误等。</summary>
    public bool ShowBalloonErrors { get; set; } = true;

    /// <summary>启动提示：首次启动的配对与使用引导。</summary>
    public bool ShowBalloonStartup { get; set; } = true;

    /// <summary>总开关与分类开关是否都允许显示该类型的气泡。</summary>
    public bool IsBalloonCategoryEnabled(BridgeBalloonCategory category)
    {
        if (!ShowBalloonNotifications)
        {
            return false;
        }

        return category switch
        {
            BridgeBalloonCategory.SendStatus => ShowBalloonSendStatus,
            BridgeBalloonCategory.Action => ShowBalloonActions,
            BridgeBalloonCategory.Warning => ShowBalloonWarnings,
            BridgeBalloonCategory.Error => ShowBalloonErrors,
            BridgeBalloonCategory.Startup => ShowBalloonStartup,
            _ => true,
        };
    }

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
            ShowBalloonSendStatus = ShowBalloonSendStatus,
            ShowBalloonActions = ShowBalloonActions,
            ShowBalloonWarnings = ShowBalloonWarnings,
            ShowBalloonErrors = ShowBalloonErrors,
            ShowBalloonStartup = ShowBalloonStartup,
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
