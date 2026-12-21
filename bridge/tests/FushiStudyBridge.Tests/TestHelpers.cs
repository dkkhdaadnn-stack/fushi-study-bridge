using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using FushiStudyBridge.Core;

namespace FushiStudyBridge.Tests;

internal sealed class TempDir : IDisposable
{
    public string Path { get; }

    private TempDir(string path)
    {
        Path = path;
    }

    public static TempDir Create(string prefix = "fushi-bridge-test-")
    {
        var path = System.IO.Path.Combine(TestPaths.TempRoot, prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return new TempDir(path);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, true);
            }
        }
        catch
        {
            // 临时目录清理失败不影响测试结论。
        }
    }
}

/// <summary>
/// 测试临时目录放在解决方案内的 .test-tmp/ 下：某些受限执行环境会阻止子进程写 %TEMP%，
/// 但允许写工作区；放在工作区也更便于清理与排查。.test-tmp 已加入 .gitignore。
/// </summary>
internal static class TestPaths
{
    public static string WorkspaceRoot { get; } = FindRoot();

    public static string TempRoot { get; } = Ensure(Path.Combine(WorkspaceRoot, ".test-tmp"));

    private static string FindRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)); d != null; d = d.Parent)
        {
            if (File.Exists(Path.Combine(d.FullName, "FushiStudyBridge.sln")))
            {
                return d.FullName;
            }
        }

        return AppContext.BaseDirectory;
    }

    private static string Ensure(string path)
    {
        Directory.CreateDirectory(path);
        return path;
    }
}

internal sealed record BalloonRecord(string Title, string Message, BridgeBalloonKind Kind, BridgeBalloonCategory Category);

internal sealed class FakeUi : IBridgeUi
{
    private readonly object _gate = new();
    private readonly List<BalloonRecord> _balloons = new();
    private readonly List<string> _clipboard = new();

    public bool ClipboardSucceeds { get; set; } = true;

    public List<BalloonRecord> Balloons
    {
        get
        {
            lock (_gate)
            {
                return _balloons.ToList();
            }
        }
    }

    public List<string> ClipboardWrites
    {
        get
        {
            lock (_gate)
            {
                return _clipboard.ToList();
            }
        }
    }

    public void ShowBalloon(
        string title,
        string message,
        BridgeBalloonKind kind = BridgeBalloonKind.Info,
        BridgeBalloonCategory category = BridgeBalloonCategory.Action)
    {
        lock (_gate)
        {
            _balloons.Add(new BalloonRecord(title, message, kind, category));
        }
    }

    public Task<bool> CopyToClipboardAsync(string text)
    {
        if (!ClipboardSucceeds)
        {
            return Task.FromResult(false);
        }

        lock (_gate)
        {
            _clipboard.Add(text);
        }

        return Task.FromResult(true);
    }

    public bool HasBalloonContaining(string text)
    {
        return Balloons.Any(b => b.Title.Contains(text, StringComparison.Ordinal) || b.Message.Contains(text, StringComparison.Ordinal));
    }

    public void Clear()
    {
        lock (_gate)
        {
            _balloons.Clear();
            _clipboard.Clear();
        }
    }
}

internal static class Wait
{
    public static async Task<bool> UntilAsync(Func<bool> condition, int timeoutMs = 5000)
    {
        var stopwatch = Stopwatch.StartNew();
        while (true)
        {
            if (condition())
            {
                return true;
            }

            if (stopwatch.ElapsedMilliseconds >= timeoutMs)
            {
                return false;
            }

            await Task.Delay(15);
        }
    }

    public static async Task UntilOrThrowAsync(Func<bool> condition, string what, int timeoutMs = 5000)
    {
        if (!await UntilAsync(condition, timeoutMs))
        {
            throw new TimeoutException($"等待超时：{what}");
        }
    }
}

internal static class TestEnv
{
    public static IDisposable Set(string name, string? value)
    {
        var old = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(name, value);
        return new Restore(name, old);
    }

    private sealed class Restore : IDisposable
    {
        private readonly string _name;
        private readonly string? _old;
        private bool _restored;

        public Restore(string name, string? old)
        {
            _name = name;
            _old = old;
        }

        public void Dispose()
        {
            if (_restored)
            {
                return;
            }

            _restored = true;
            Environment.SetEnvironmentVariable(_name, _old);
        }
    }
}

/// <summary>日志文件在 BridgeLogger 运行期间保持打开；读取时必须带 FileShare.ReadWrite，否则 Windows 会拒绝共享。</summary>
internal static class LogFileReader
{
    public static string Read(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            return "";
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}

internal static class FakeCliFixture
{
    public static string ExePath { get; } = Locate();

    private static string Locate()
    {
        var baseDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var root = TestPaths.WorkspaceRoot;
        if (!File.Exists(Path.Combine(root, "FushiStudyBridge.sln")))
        {
            throw new InvalidOperationException("找不到解决方案根目录（FushiStudyBridge.sln）。");
        }

        var parts = baseDir.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
        var binIndex = Array.LastIndexOf(parts, "bin");
        var config = binIndex >= 0 && binIndex + 1 < parts.Length ? parts[binIndex + 1] : "Release";
        var exe = Path.Combine(root, "tests", "FakeFushiCli", "bin", config, "net6.0", "FakeFushiCli.exe");
        if (!File.Exists(exe))
        {
            throw new InvalidOperationException($"fake fushi_cli 尚未构建：{exe}。请用同一 Configuration 构建整个解决方案。");
        }

        return exe;
    }
}

internal sealed class ServerHarness : IAsyncDisposable
{
    private ServerHarness(TempDir dir, BridgeLogger logger, BridgeWebSocketServer server, string token)
    {
        Dir = dir;
        Logger = logger;
        Server = server;
        Token = token;
    }

    public TempDir Dir { get; }

    public BridgeLogger Logger { get; }

    public BridgeWebSocketServer Server { get; }

    public string Token { get; }

    public int Port => Server.Port;

    public static async Task<ServerHarness> StartAsync(string? token = null, Action<BridgeWebSocketServer>? configure = null)
    {
        var dir = TempDir.Create("server-");
        var logger = new BridgeLogger(Path.Combine(dir.Path, "logs", "bridge.log"));
        var server = new BridgeWebSocketServer(logger);
        configure?.Invoke(server);
        var actualToken = token ?? BridgeSettings.GenerateToken();
        await server.StartAsync(0, actualToken);
        return new ServerHarness(dir, logger, server, actualToken);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await Server.StopAsync();
        }
        catch
        {
            // ignore
        }

        Logger.Dispose();
        Dir.Dispose();
    }
}

internal sealed class WsClosedException : Exception
{
    public WsClosedException(int closeCode, string reason) : base($"WebSocket closed: {closeCode} {reason}")
    {
        CloseCode = closeCode;
        Reason = reason;
    }

    public int CloseCode { get; }

    public string Reason { get; }
}

internal sealed class WsFrame
{
    public bool Fin { get; init; }

    public int Opcode { get; init; }

    public bool Masked { get; init; }

    public byte[] Payload { get; init; } = Array.Empty<byte>();

    public string Text => Encoding.UTF8.GetString(Payload);
}

/// <summary>
/// 测试用的独立 WebSocket 客户端：自己实现握手与掩码帧编解码（不复用被测服务的 framing 代码）。
/// </summary>
internal sealed class RawWsClient : IAsyncDisposable
{
    public const string DefaultKeyBase64 = "MDEyMzQ1Njc4OWFiY2RlZg=="; // "0123456789abcdef"

    private readonly TcpClient _client;
    private readonly NetworkStream _stream;
    private readonly byte[] _buffer = new byte[8192];
    private int _start;
    private int _end;

    private RawWsClient(TcpClient client)
    {
        _client = client;
        _stream = client.GetStream();
    }

    public int LastStatusCode { get; private set; }

    public string LastHandshakeResponse { get; private set; } = "";

    public string? SecWebSocketAccept { get; private set; }

    public string? SecWebSocketProtocol { get; private set; }

    public string? SecWebSocketExtensions { get; private set; }

    public static async Task<RawWsClient> ConnectAsync(
        int port,
        string target,
        Func<string, string>? customizeRequest = null,
        string? origin = "chrome-extension://abcdefghijklmnopabcdefghijklmnop",
        int timeoutMs = 5000)
    {
        var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port).WaitAsync(TimeSpan.FromMilliseconds(timeoutMs));
        client.NoDelay = true;
        var ws = new RawWsClient(client);

        var request = new StringBuilder();
        request.Append($"GET {target} HTTP/1.1\r\n");
        request.Append($"Host: 127.0.0.1:{port}\r\n");
        request.Append("Upgrade: websocket\r\n");
        request.Append("Connection: keep-alive, Upgrade\r\n");
        request.Append($"Sec-WebSocket-Key: {DefaultKeyBase64}\r\n");
        request.Append("Sec-WebSocket-Version: 13\r\n");
        request.Append("Sec-WebSocket-Extensions: permessage-deflate; client_max_window_bits\r\n");
        if (origin != null)
        {
            request.Append($"Origin: {origin}\r\n");
        }

        request.Append("\r\n");
        var text = customizeRequest != null ? customizeRequest(request.ToString()) : request.ToString();
        await ws.WriteRawAsync(text, timeoutMs);

        var headerText = await ws.ReadHeaderBlockAsync(timeoutMs);
        ws.LastHandshakeResponse = headerText;
        var lines = headerText.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
        var statusParts = lines[0].Split(' ', 3);
        ws.LastStatusCode = int.Parse(statusParts[1]);
        for (var i = 1; i < lines.Length; i++)
        {
            var colon = lines[i].IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            var name = lines[i].Substring(0, colon).Trim();
            var value = lines[i].Substring(colon + 1).Trim();
            if (name.Equals("Sec-WebSocket-Accept", StringComparison.OrdinalIgnoreCase))
            {
                ws.SecWebSocketAccept = value;
            }
            else if (name.Equals("Sec-WebSocket-Protocol", StringComparison.OrdinalIgnoreCase))
            {
                ws.SecWebSocketProtocol = value;
            }
            else if (name.Equals("Sec-WebSocket-Extensions", StringComparison.OrdinalIgnoreCase))
            {
                ws.SecWebSocketExtensions = value;
            }
        }

        return ws;
    }

    public async Task SendTextAsync(string text, bool fin = true)
    {
        await SendFrameAsync(0x1, Encoding.UTF8.GetBytes(text), fin);
    }

    public async Task SendPingAsync(byte[]? payload = null)
    {
        await SendFrameAsync(0x9, payload ?? Array.Empty<byte>(), true);
    }

    public async Task SendPongAsync(byte[]? payload = null)
    {
        await SendFrameAsync(0xA, payload ?? Array.Empty<byte>(), true);
    }

    public async Task SendCloseAsync(int code = 1000, string reason = "")
    {
        var reasonBytes = Encoding.UTF8.GetBytes(reason);
        var payload = new byte[2 + reasonBytes.Length];
        BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(0, 2), (ushort)code);
        reasonBytes.CopyTo(payload.AsSpan(2));
        await SendFrameAsync(0x8, payload, true);
    }

    public async Task SendRawFrameAsync(bool fin, int opcode, byte[] payload, bool masked = true, byte[]? maskOverride = null, int rsv = 0)
    {
        var buffer = new List<byte>(payload.Length + 14);
        buffer.Add((byte)((fin ? 0x80 : 0) | ((rsv & 0x7) << 4) | (opcode & 0x0F)));
        var maskBit = masked ? 0x80 : 0;
        var length = payload.Length;
        if (length < 126)
        {
            buffer.Add((byte)(maskBit | length));
        }
        else if (length <= 65535)
        {
            buffer.Add((byte)(maskBit | 126));
            buffer.Add((byte)((length >> 8) & 0xFF));
            buffer.Add((byte)(length & 0xFF));
        }
        else
        {
            buffer.Add((byte)(maskBit | 127));
            for (var shift = 56; shift >= 0; shift -= 8)
            {
                buffer.Add((byte)(((ulong)length >> shift) & 0xFF));
            }
        }

        byte[]? mask = null;
        if (masked)
        {
            mask = maskOverride ?? RandomNumberGenerator.GetBytes(4);
            buffer.AddRange(mask);
        }

        var output = new byte[buffer.Count + length];
        buffer.CopyTo(output, 0);
        for (var i = 0; i < length; i++)
        {
            output[buffer.Count + i] = masked && mask != null ? (byte)(payload[i] ^ mask[i & 3]) : payload[i];
        }

        await _stream.WriteAsync(output);
        await _stream.FlushAsync();
    }

    private async Task SendFrameAsync(int opcode, byte[] payload, bool fin = true)
    {
        await SendRawFrameAsync(fin, opcode, payload, masked: true);
    }

    public async Task<WsFrame> ReadFrameAsync(int timeoutMs = 5000)
    {
        using var cts = new CancellationTokenSource(timeoutMs);
        try
        {
            return await ReadFrameCoreAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException($"等待 WebSocket 帧超时（{timeoutMs} ms）");
        }
    }

    public async Task<string> ReadTextAsync(int timeoutMs = 5000)
    {
        while (true)
        {
            var frame = await ReadFrameAsync(timeoutMs);
            if (frame.Opcode == 0x9)
            {
                await SendPongAsync(frame.Payload);
                continue;
            }

            if (frame.Opcode == 0xA)
            {
                continue;
            }

            if (frame.Opcode == 0x8)
            {
                var (code, reason) = ParseClosePayload(frame.Payload);
                throw new WsClosedException(code, reason);
            }

            if (frame.Opcode == 0x1)
            {
                if (frame.Masked)
                {
                    throw new InvalidOperationException("服务端发送的帧不应带掩码。");
                }

                if (!frame.Fin)
                {
                    throw new InvalidOperationException("服务端发送了未预期的分片文本帧。");
                }

                return frame.Text;
            }

            throw new InvalidOperationException($"意外的 opcode：{frame.Opcode}");
        }
    }

    public async Task<(int Code, string Reason)> WaitForCloseAsync(int timeoutMs = 5000)
    {
        while (true)
        {
            var frame = await ReadFrameAsync(timeoutMs);
            if (frame.Opcode == 0x9)
            {
                await SendPongAsync(frame.Payload);
                continue;
            }

            if (frame.Opcode == 0xA)
            {
                continue;
            }

            if (frame.Opcode == 0x8)
            {
                return ParseClosePayload(frame.Payload);
            }

            if (frame.Opcode == 0x1)
            {
                // 忽略 close 之前还在路上的文本（例如 ready）。
                continue;
            }

            throw new InvalidOperationException($"等待 close 时收到意外 opcode：{frame.Opcode}");
        }
    }

    public static (int Code, string Reason) ParseClosePayload(byte[] payload)
    {
        if (payload.Length < 2)
        {
            return (1005, "");
        }

        var code = BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(0, 2));
        var reason = payload.Length > 2 ? Encoding.UTF8.GetString(payload, 2, payload.Length - 2) : "";
        return (code, reason);
    }

    private async Task WriteRawAsync(string text, int timeoutMs)
    {
        using var cts = new CancellationTokenSource(timeoutMs);
        var bytes = Encoding.ASCII.GetBytes(text);
        await _stream.WriteAsync(bytes, cts.Token);
        await _stream.FlushAsync(cts.Token);
    }

    private async Task<string> ReadHeaderBlockAsync(int timeoutMs)
    {
        using var cts = new CancellationTokenSource(timeoutMs);
        using var ms = new MemoryStream();
        try
        {
            while (ms.Length < 64 * 1024)
            {
                var b = await ReadByteCoreAsync(cts.Token);
                if (b < 0)
                {
                    break;
                }

                ms.WriteByte((byte)b);
                var arr = ms.ToArray();
                if (arr.Length >= 4 && arr[^4] == 13 && arr[^3] == 10 && arr[^2] == 13 && arr[^1] == 10)
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException("等待 WebSocket 握手响应超时");
        }

        return Encoding.ASCII.GetString(ms.ToArray());
    }

    private async Task<WsFrame> ReadFrameCoreAsync(CancellationToken ct)
    {
        var b0 = await ReadByteCoreAsync(ct);
        if (b0 < 0)
        {
            throw new EndOfStreamException("服务端关闭了连接");
        }

        var b1 = await ReadByteCoreAsync(ct);
        if (b1 < 0)
        {
            throw new EndOfStreamException("服务端关闭了连接");
        }

        var fin = (b0 & 0x80) != 0;
        var opcode = b0 & 0x0F;
        var masked = (b1 & 0x80) != 0;
        long length = b1 & 0x7F;
        if (length == 126)
        {
            var ext = await ReadExactCoreAsync(2, ct);
            length = (ext[0] << 8) | ext[1];
        }
        else if (length == 127)
        {
            var ext = await ReadExactCoreAsync(8, ct);
            ulong value = 0;
            foreach (var b in ext)
            {
                value = (value << 8) | b;
            }

            length = (long)value;
        }

        byte[]? mask = null;
        if (masked)
        {
            mask = await ReadExactCoreAsync(4, ct);
        }

        var payload = await ReadExactCoreAsync((int)length, ct);
        if (masked && mask != null)
        {
            for (var i = 0; i < payload.Length; i++)
            {
                payload[i] ^= mask[i & 3];
            }
        }

        return new WsFrame { Fin = fin, Opcode = opcode, Masked = masked, Payload = payload };
    }

    private async Task<int> ReadByteCoreAsync(CancellationToken ct)
    {
        if (_start >= _end)
        {
            _start = 0;
            _end = await _stream.ReadAsync(_buffer.AsMemory(), ct);
            if (_end <= 0)
            {
                return -1;
            }
        }

        return _buffer[_start++];
    }

    private async Task<byte[]> ReadExactCoreAsync(int count, CancellationToken ct)
    {
        var result = new byte[count];
        var filled = 0;
        while (filled < count)
        {
            if (_start < _end)
            {
                var take = Math.Min(_end - _start, count - filled);
                Buffer.BlockCopy(_buffer, _start, result, filled, take);
                _start += take;
                filled += take;
                continue;
            }

            if (_end <= 0)
            {
                // 之前的 ReadByteCore 遇到 EOF 后再次读取。
                throw new EndOfStreamException("服务端关闭了连接");
            }

            _start = 0;
            _end = await _stream.ReadAsync(_buffer.AsMemory(), ct);
            if (_end <= 0)
            {
                _end = 0;
                throw new EndOfStreamException("服务端关闭了连接");
            }
        }

        return result;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _stream.DisposeAsync();
        }
        catch
        {
            // ignore
        }

        try
        {
            _client.Close();
        }
        catch
        {
            // ignore
        }
    }
}

internal sealed class RawHttpResponse
{
    public int StatusCode { get; init; }

    public string Raw { get; init; } = "";

    public string HeaderText { get; init; } = "";

    public string Body { get; init; } = "";
}

internal static class RawHttp
{
    public static async Task<RawHttpResponse> SendAsync(int port, string requestText, int timeoutMs = 5000)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port).WaitAsync(TimeSpan.FromMilliseconds(timeoutMs));
        client.NoDelay = true;
        using var stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes(requestText));
        await stream.FlushAsync();

        using var ms = new MemoryStream();
        var buffer = new byte[4096];
        using var cts = new CancellationTokenSource(timeoutMs);
        while (ms.Length < 1024 * 1024)
        {
            int read;
            try
            {
                read = await stream.ReadAsync(buffer, cts.Token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (IOException)
            {
                break;
            }

            if (read <= 0)
            {
                break;
            }

            ms.Write(buffer, 0, read);
        }

        var raw = Encoding.UTF8.GetString(ms.ToArray());
        var split = raw.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        var headerText = split >= 0 ? raw.Substring(0, split) : raw;
        var body = split >= 0 ? raw.Substring(split + 4) : "";
        var firstLine = headerText.Split('\n').FirstOrDefault()?.Trim() ?? "";
        var statusParts = firstLine.Split(' ', 3);
        int.TryParse(statusParts.Length > 1 ? statusParts[1] : "0", out var status);
        return new RawHttpResponse { StatusCode = status, Raw = raw, HeaderText = headerText, Body = body };
    }

    public static string ValidUpgradeRequest(int port, string target, string? keyBase64 = null, string method = "GET")
    {
        return $"{method} {target} HTTP/1.1\r\n"
               + $"Host: 127.0.0.1:{port}\r\n"
               + "Upgrade: websocket\r\n"
               + "Connection: Upgrade\r\n"
               + $"Sec-WebSocket-Key: {keyBase64 ?? RawWsClient.DefaultKeyBase64}\r\n"
               + "Sec-WebSocket-Version: 13\r\n"
               + "\r\n";
    }
}
