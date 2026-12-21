namespace FushiStudyBridge.Core;

/// <summary>协议与产品级常量。值以 docs/protocol.md 为准。</summary>
public static class BridgeInfo
{
    public const string ServerName = "FushiStudyBridge";
    public const string Version = "0.4.4";
    public const string AppDisplayName = "Fushi Study Bridge";

    public const string DataDirEnvVar = "FUSHI_STUDY_BRIDGE_DATA_DIR";
    public const string FushiCliEnvVar = "FUSHI_STUDY_BRIDGE_FUSHI_CLI";
    public const string DataDirArg = "--data-dir";

    public const int DefaultPort = 47831;
    public const string DefaultHost = "127.0.0.1";
    public const string WebSocketPath = "/ws";
    public const string DefaultHotkey = "Ctrl+Alt+G";
    public const string DefaultHotkeyCurrent = "Ctrl+Alt+Shift+G";
    public const string DefaultDataDirName = "FushiStudyBridge";

    /// <summary>token 至少 32 个十六进制字符。</summary>
    public const int MinimumTokenLength = 32;
}
