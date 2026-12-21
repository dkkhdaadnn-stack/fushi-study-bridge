using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FushiStudyBridge.Core;

public sealed class PromptMeta
{
    [JsonPropertyName("mode")]
    public string Mode { get; init; } = "context";

    [JsonPropertyName("title")]
    public string Title { get; init; } = "";

    [JsonPropertyName("cue")]
    public string Cue { get; init; } = "";

    [JsonPropertyName("positionMs")]
    public long PositionMs { get; init; }

    [JsonPropertyName("playbackMode")]
    public string PlaybackMode { get; init; } = "video";
}

/// <summary>助手 → 扩展的 prompt 消息（协议字段：type/id/text/meta）。</summary>
public sealed class PromptEnvelope
{
    [JsonPropertyName("type")]
    public string Type { get; init; } = "prompt";

    [JsonPropertyName("id")]
    public string Id { get; init; } = "";

    [JsonPropertyName("text")]
    public string Text { get; init; } = "";

    [JsonPropertyName("meta")]
    public PromptMeta Meta { get; init; } = new();
}

public enum BridgeInboundKind
{
    Unknown = 0,
    Hello,
    Ping,
    Ack,
    Result,
    SetNotifications,
}

/// <summary>扩展 → 助手的已识别消息（ping 由服务器自动回 pong；hello 会更新连接状态）。</summary>
public sealed class BridgeInboundMessage
{
    public BridgeInboundKind Kind { get; init; } = BridgeInboundKind.Unknown;

    public string Type { get; init; } = "";

    public string? Id { get; init; }

    public string? State { get; init; }

    public bool? Ok { get; init; }

    public string? Detail { get; init; }

    public string? Version { get; init; }

    public string? AckKind { get; init; }

    public bool? Enabled { get; init; }

    public long ConnectionId { get; init; }
}

public static class BridgeJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
    };

    public static string ReadyMessage =>
        $"{{\"type\":\"ready\",\"server\":\"{BridgeInfo.ServerName}\",\"version\":\"{BridgeInfo.Version}\"}}";

    public const string PongMessage = "{\"type\":\"pong\"}";

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    public static PromptEnvelope CreatePrompt(string id, string text, string mode, string title, string cue, long positionMs)
        => new()
        {
            Type = "prompt",
            Id = id,
            Text = text,
            Meta = new PromptMeta
            {
                Mode = mode,
                Title = title,
                Cue = cue,
                PositionMs = positionMs,
                PlaybackMode = "video",
            },
        };

    /// <summary>
    /// 解析文本帧为入站消息。要求是 UTF-8 JSON 对象；字段缺失/类型不对时尽量宽容，不抛异常。
    /// 未知 type 返回 Kind=Unknown（调用方忽略）。JSON 非法或根不是对象时返回 false。
    /// </summary>
    public static bool TryParseInbound(string? text, long connectionId, out BridgeInboundMessage? message, out string? error)
    {
        message = null;
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "empty text frame";
            return false;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text);
        }
        catch (JsonException ex)
        {
            error = "invalid JSON: " + ex.Message;
            return false;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                error = "JSON frame is not an object";
                return false;
            }

            var type = ReadString(root, "type") ?? "";
            switch (type)
            {
                case "hello":
                    message = new BridgeInboundMessage
                    {
                        Kind = BridgeInboundKind.Hello,
                        Type = type,
                        Version = ReadString(root, "version"),
                        ConnectionId = connectionId,
                    };
                    return true;
                case "ping":
                    message = new BridgeInboundMessage { Kind = BridgeInboundKind.Ping, Type = type, ConnectionId = connectionId };
                    return true;
                case "ack":
                    message = new BridgeInboundMessage
                    {
                        Kind = BridgeInboundKind.Ack,
                        Type = type,
                        Id = ReadId(root, "id"),
                        AckKind = ReadString(root, "kind"),
                        ConnectionId = connectionId,
                    };
                    return true;
                case "result":
                    message = new BridgeInboundMessage
                    {
                        Kind = BridgeInboundKind.Result,
                        Type = type,
                        Id = ReadId(root, "id"),
                        State = ReadString(root, "state"),
                        Ok = ReadBool(root, "ok"),
                        Detail = ReadString(root, "detail"),
                        ConnectionId = connectionId,
                    };
                    return true;
                case "set-notifications":
                    message = new BridgeInboundMessage
                    {
                        Kind = BridgeInboundKind.SetNotifications,
                        Type = type,
                        Enabled = ReadBool(root, "enabled"),
                        ConnectionId = connectionId,
                    };
                    return true;
                default:
                    message = new BridgeInboundMessage { Kind = BridgeInboundKind.Unknown, Type = type, ConnectionId = connectionId };
                    return true;
            }
        }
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

    private static string? ReadString(JsonElement obj, string name)
    {
        if (!TryGetProperty(obj, name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            _ => null,
        };
    }

    private static string? ReadId(JsonElement obj, string name)
    {
        if (!TryGetProperty(obj, name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null,
        };
    }

    private static bool? ReadBool(JsonElement obj, string name)
    {
        if (!TryGetProperty(obj, name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String when bool.TryParse(value.GetString(), out var parsed) => parsed,
            _ => null,
        };
    }
}
