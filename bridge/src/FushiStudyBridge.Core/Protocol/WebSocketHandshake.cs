using System.Security.Cryptography;
using System.Text;

namespace FushiStudyBridge.Core;

public sealed class HandshakeEvaluation
{
    public bool Accepted { get; init; }

    public int StatusCode { get; init; } = 400;

    public string ReasonPhrase { get; init; } = "Bad Request";

    /// <summary>仅用于日志/诊断的错误说明，绝不包含 token。</summary>
    public string? Error { get; init; }

    public string? AcceptKey { get; init; }

    /// <summary>完整 HTTP 响应（ASCII）。</summary>
    public string ResponseText { get; init; } = "";

    public string? Method { get; init; }

    public string? Path { get; init; }
}

/// <summary>
/// 手写的最小 HTTP/1.1 Upgrade 校验：
/// 只接受 GET /ws?token=... + Upgrade: websocket + Connection: Upgrade +
/// Sec-WebSocket-Version: 13 + 合法的 Sec-WebSocket-Key + token 匹配（常量时间比较）。
/// 不实现路由、静态文件或其他 HTTP 方法。
/// </summary>
public static class WebSocketHandshake
{
    public const string WebSocketGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
    public const string ExpectedPath = "/ws";
    public const int MaxHeaderBytes = 16 * 1024;

    public static string ComputeAcceptKey(string secWebSocketKey)
    {
        var input = Encoding.ASCII.GetBytes(secWebSocketKey + WebSocketGuid);
        var hash = SHA1.HashData(input);
        return Convert.ToBase64String(hash);
    }

    public static HandshakeEvaluation Evaluate(string? requestText, string? expectedToken)
    {
        if (string.IsNullOrEmpty(requestText))
        {
            return Reject(400, "Bad Request", "empty request", "Bad Request\n");
        }

        var text = requestText.Replace("\r\n", "\n", StringComparison.Ordinal);
        // 去掉结尾的空行（调用方可能带或不带 \r\n\r\n）。
        text = text.TrimEnd('\n');
        var lines = text.Split('\n');
        if (lines.Length == 0)
        {
            return Reject(400, "Bad Request", "empty request", "Bad Request\n");
        }

        var requestLine = lines[0].TrimEnd('\r');
        var parts = requestLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3 || !parts[2].StartsWith("HTTP/1.1", StringComparison.Ordinal))
        {
            return Reject(400, "Bad Request", "malformed request line", "Bad Request\n");
        }

        var method = parts[0];
        if (!string.Equals(method, "GET", StringComparison.Ordinal))
        {
            return Reject(
                405,
                "Method Not Allowed",
                "method not allowed",
                "Method Not Allowed\n",
                extraHeaders: "Allow: GET\r\n");
        }

        var target = parts[1];
        if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return Reject(400, "Bad Request", "absolute-form target not supported", "Bad Request\n");
        }

        var questionMark = target.IndexOf('?');
        var path = questionMark >= 0 ? target.Substring(0, questionMark) : target;
        var query = questionMark >= 0 ? target.Substring(questionMark + 1) : "";
        if (!string.Equals(path, ExpectedPath, StringComparison.Ordinal))
        {
            return Reject(404, "Not Found", "path is not /ws", "Not Found\n", path: path);
        }

        // Headers
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r');
            if (line.Length == 0)
            {
                break;
            }

            if (line[0] == ' ' || line[0] == '\t')
            {
                return Reject(400, "Bad Request", "obsolete folded header", "Bad Request\n", path: path);
            }

            var colon = line.IndexOf(':');
            if (colon <= 0)
            {
                return Reject(400, "Bad Request", "malformed header", "Bad Request\n", path: path);
            }

            var name = line.Substring(0, colon).Trim();
            var value = line.Substring(colon + 1).Trim();
            if (headers.TryGetValue(name, out var existing))
            {
                headers[name] = existing + ", " + value;
            }
            else
            {
                headers[name] = value;
            }
        }

        // token 校验（缺失/错误 → 401）。
        var providedToken = ExtractQueryParameter(query, "token");
        if (!TokensMatch(providedToken, expectedToken))
        {
            return Reject(401, "Unauthorized", "missing or invalid token", "Unauthorized\n", path: path);
        }

        // 升级相关头校验。
        if (!HeaderContainsToken(headers, "Upgrade", "websocket"))
        {
            return Reject(400, "Bad Request", "missing Upgrade: websocket", "Bad Request: Upgrade: websocket required\n", path: path);
        }

        if (!HeaderContainsToken(headers, "Connection", "upgrade"))
        {
            return Reject(400, "Bad Request", "missing Connection: Upgrade", "Bad Request: Connection: Upgrade required\n", path: path);
        }

        if (!headers.TryGetValue("Sec-WebSocket-Version", out var version) || version.Trim() != "13")
        {
            if (!headers.ContainsKey("Sec-WebSocket-Version"))
            {
                return Reject(400, "Bad Request", "missing Sec-WebSocket-Version", "Bad Request: Sec-WebSocket-Version: 13 required\n", path: path);
            }

            return Reject(
                426,
                "Upgrade Required",
                "unsupported Sec-WebSocket-Version",
                "Upgrade Required: Sec-WebSocket-Version: 13\n",
                extraHeaders: "Sec-WebSocket-Version: 13\r\n",
                path: path);
        }

        if (!headers.TryGetValue("Sec-WebSocket-Key", out var keyValue))
        {
            return Reject(400, "Bad Request", "missing Sec-WebSocket-Key", "Bad Request: Sec-WebSocket-Key required\n", path: path);
        }

        var key = keyValue.Trim();
        byte[] keyBytes;
        try
        {
            keyBytes = Convert.FromBase64String(key);
        }
        catch (FormatException)
        {
            return Reject(400, "Bad Request", "Sec-WebSocket-Key is not valid base64", "Bad Request: invalid Sec-WebSocket-Key\n", path: path);
        }

        if (keyBytes.Length != 16)
        {
            return Reject(400, "Bad Request", "Sec-WebSocket-Key must decode to 16 bytes", "Bad Request: invalid Sec-WebSocket-Key\n", path: path);
        }

        var acceptKey = ComputeAcceptKey(key);
        var response = "HTTP/1.1 101 Switching Protocols\r\n"
                       + "Upgrade: websocket\r\n"
                       + "Connection: Upgrade\r\n"
                       + $"Sec-WebSocket-Accept: {acceptKey}\r\n"
                       + "\r\n";

        return new HandshakeEvaluation
        {
            Accepted = true,
            StatusCode = 101,
            ReasonPhrase = "Switching Protocols",
            AcceptKey = acceptKey,
            ResponseText = response,
            Method = method,
            Path = path,
        };
    }

    private static bool TokensMatch(string? provided, string? expected)
    {
        if (string.IsNullOrEmpty(provided) || string.IsNullOrEmpty(expected))
        {
            return false;
        }

        var a = Encoding.UTF8.GetBytes(provided);
        var b = Encoding.UTF8.GetBytes(expected);
        if (a.Length != b.Length)
        {
            // 仍做一次固定时间比较，避免长度差异提前返回掩盖时序（长度本身不是秘密）。
            CryptographicOperations.FixedTimeEquals(a, a);
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(a, b);
    }

    private static string? ExtractQueryParameter(string query, string name)
    {
        if (string.IsNullOrEmpty(query))
        {
            return null;
        }

        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            var rawKey = eq >= 0 ? pair.Substring(0, eq) : pair;
            if (!string.Equals(rawKey, name, StringComparison.Ordinal))
            {
                continue;
            }

            var rawValue = eq >= 0 ? pair.Substring(eq + 1) : "";
            try
            {
                return Uri.UnescapeDataString(rawValue);
            }
            catch (UriFormatException)
            {
                return null;
            }
        }

        return null;
    }

    private static bool HeaderContainsToken(Dictionary<string, string> headers, string headerName, string token)
    {
        if (!headers.TryGetValue(headerName, out var value) || string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (string.Equals(part, token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static HandshakeEvaluation Reject(
        int statusCode,
        string reasonPhrase,
        string error,
        string body,
        string extraHeaders = "",
        string? path = null)
    {
        var bodyBytes = Encoding.UTF8.GetBytes(body);
        var response = $"HTTP/1.1 {statusCode} {reasonPhrase}\r\n"
                       + "Content-Type: text/plain; charset=utf-8\r\n"
                       + $"Content-Length: {bodyBytes.Length}\r\n"
                       + "Connection: close\r\n"
                       + "Cache-Control: no-store\r\n"
                       + extraHeaders
                       + "\r\n"
                       + body;
        return new HandshakeEvaluation
        {
            Accepted = false,
            StatusCode = statusCode,
            ReasonPhrase = reasonPhrase,
            Error = error,
            ResponseText = response,
            Path = path,
        };
    }
}
