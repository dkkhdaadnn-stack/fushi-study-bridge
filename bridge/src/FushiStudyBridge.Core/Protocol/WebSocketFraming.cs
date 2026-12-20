using System.Buffers.Binary;
using System.Text;

namespace FushiStudyBridge.Core;

internal static class WebSocketOpcode
{
    public const int Continuation = 0x0;
    public const int Text = 0x1;
    public const int Binary = 0x2;
    public const int Close = 0x8;
    public const int Ping = 0x9;
    public const int Pong = 0xA;
}

/// <summary>WebSocket 协议层错误：携带应回给对端的 Close code。</summary>
internal sealed class WsProtocolException : Exception
{
    public WsProtocolException(int closeCode, string message) : base(message)
    {
        CloseCode = closeCode;
    }

    public int CloseCode { get; }
}

/// <summary>服务端帧编码（服务端 → 客户端不加掩码，FIN=1）。</summary>
internal static class WebSocketFraming
{
    public const int MaxMessageBytes = 1024 * 1024;
    public const int MaxControlPayloadBytes = 125;

    public static byte[] BuildFrame(int opcode, ReadOnlySpan<byte> payload, bool fin = true)
    {
        var length = payload.Length;
        var headerLength = length < 126 ? 2 : (length <= 0xFFFF ? 4 : 10);
        var frame = new byte[headerLength + length];
        frame[0] = (byte)((fin ? 0x80 : 0x00) | (opcode & 0x0F));
        if (length < 126)
        {
            frame[1] = (byte)length;
        }
        else if (length <= 0xFFFF)
        {
            frame[1] = 126;
            BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(2, 2), (ushort)length);
        }
        else
        {
            frame[1] = 127;
            BinaryPrimitives.WriteUInt64BigEndian(frame.AsSpan(2, 8), (ulong)length);
        }

        payload.CopyTo(frame.AsSpan(headerLength));
        return frame;
    }

    public static byte[] BuildClosePayload(int closeCode, string? reason = null)
    {
        var reasonBytes = string.IsNullOrEmpty(reason) ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(reason);
        if (reasonBytes.Length > MaxControlPayloadBytes - 2)
        {
            // 按字节截断，避免拆开 UTF-8 序列。
            var cut = MaxControlPayloadBytes - 2;
            while (cut > 0 && (reasonBytes[cut] & 0xC0) == 0x80)
            {
                cut--;
            }

            var trimmed = new byte[cut];
            Array.Copy(reasonBytes, trimmed, cut);
            reasonBytes = trimmed;
        }

        var payload = new byte[2 + reasonBytes.Length];
        BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(0, 2), (ushort)closeCode);
        reasonBytes.CopyTo(payload.AsSpan(2));
        return payload;
    }

    public static bool IsValidCloseCode(int code)
    {
        if (code < 1000 || code >= 5000)
        {
            return false;
        }

        return code is not (1004 or 1005 or 1006 or 1015 or 1016 or 1100 or 1101 or 1102 or 1103 or 1104);
    }
}
