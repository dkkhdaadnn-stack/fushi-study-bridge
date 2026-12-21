using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;

namespace FushiStudyBridge.Core;

/// <summary>
/// 一条已通过 HTTP Upgrade 的 WebSocket 连接。负责 ready、帧收发、掩码校验、分片重组、
/// close/ping/pong、UTF-8 校验、应用层 hello/ping/ack/result 分发以及 keepalive。
/// </summary>
internal sealed class BridgeConnection
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private readonly TcpClient _client;
    private readonly NetworkStream _stream;
    private readonly NetworkReader _reader;
    private readonly BridgeLogger _logger;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly CancellationTokenSource _lifetimeCts = new();
    private readonly TimeSpan _keepAliveInterval;
    private readonly TimeSpan _keepAliveTimeout;
    private readonly Action<BridgeConnection> _onHelloed;
    private readonly Action<BridgeConnection> _onClosed;
    private readonly Action<BridgeInboundMessage> _onMessage;

    private long _lastReceiveUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private int _helloed;
    private int _closed;
    private int _closeSent;
    private int _closedNotified;

    public BridgeConnection(
        long id,
        TcpClient client,
        NetworkStream stream,
        NetworkReader reader,
        BridgeLogger logger,
        TimeSpan keepAliveInterval,
        TimeSpan keepAliveTimeout,
        Action<BridgeConnection> onHelloed,
        Action<BridgeConnection> onClosed,
        Action<BridgeInboundMessage> onMessage)
    {
        Id = id;
        _client = client;
        _stream = stream;
        _reader = reader;
        _logger = logger;
        _keepAliveInterval = keepAliveInterval;
        _keepAliveTimeout = keepAliveTimeout;
        _onHelloed = onHelloed;
        _onClosed = onClosed;
        _onMessage = onMessage;
        ConnectedAt = DateTimeOffset.UtcNow;
        RemoteEndPoint = SafeRemoteEndPoint(client);
    }

    public long Id { get; }

    public DateTimeOffset ConnectedAt { get; }

    public string RemoteEndPoint { get; }

    public string? ClientVersion { get; private set; }

    public bool IsHelloed => Volatile.Read(ref _helloed) == 1;

    public bool IsClosed => Volatile.Read(ref _closed) == 1;

    public async Task RunAsync(CancellationToken serverCt)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(serverCt, _lifetimeCts.Token);
        var ct = lifetime.Token;
        var keepAliveTask = KeepAliveLoopAsync(ct);
        try
        {
            // 握手通过后立即发送 ready。
            await SendTextAsync(BridgeJson.ReadyMessage, ct).ConfigureAwait(false);
            await ReadLoopAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // 服务停止或连接被关闭。
        }
        catch (WsProtocolException ex)
        {
            _logger.Warn($"WebSocket 协议错误（连接 #{Id}）：{ex.Message}；回复 close {ex.CloseCode}。");
            try
            {
                await SendCloseAsync(ex.CloseCode, "protocol error", CancellationToken.None).ConfigureAwait(false);
                await Task.Delay(30, CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                // ignore
            }
        }
        catch (EndOfStreamException)
        {
            _logger.Debug($"扩展连接 #{Id} 已关闭（EOF）。");
        }
        catch (IOException ex)
        {
            _logger.Debug($"扩展连接 #{Id} IO 结束：{ex.GetType().Name}");
        }
        catch (ObjectDisposedException)
        {
            // ignore
        }
        catch (SocketException ex)
        {
            _logger.Debug($"扩展连接 #{Id} Socket 结束：{ex.SocketErrorCode}");
        }
        catch (Exception ex)
        {
            _logger.Warn($"扩展连接 #{Id} 异常结束：{ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            try
            {
                lifetime.Cancel();
            }
            catch
            {
                // ignore
            }

            Abort();
            try
            {
                await keepAliveTask.WaitAsync(TimeSpan.FromMilliseconds(1000)).ConfigureAwait(false);
            }
            catch
            {
                // ignore
            }

            NotifyClosedOnce();
        }
    }

    /// <summary>发送一条文本帧；连接已关闭时抛 InvalidOperationException，由调用方回退剪贴板。</summary>
    public async Task SendTextAsync(string text, CancellationToken ct = default)
    {
        if (IsClosed)
        {
            throw new InvalidOperationException("连接已关闭");
        }

        var frame = WebSocketFraming.BuildFrame(WebSocketOpcode.Text, Encoding.UTF8.GetBytes(text));
        await SendFrameLockedAsync(frame, ct).ConfigureAwait(false);
    }

    /// <summary>服务端主动关闭（例如服务停止或 keepalive 超时）：尽量发 close 帧再断开。</summary>
    public async Task CloseFromServerAsync(int closeCode, string reason)
    {
        if (IsClosed)
        {
            return;
        }

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
            await SendCloseAsync(closeCode, reason, cts.Token).ConfigureAwait(false);
            await Task.Delay(20, CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            // ignore
        }

        Abort();
    }

    /// <summary>立即关闭底层 socket（幂等）。读取/keepalive 循环会随之结束。</summary>
    public void Abort()
    {
        if (Interlocked.Exchange(ref _closed, 1) == 1)
        {
            return;
        }

        try
        {
            _lifetimeCts.Cancel();
        }
        catch
        {
            // ignore
        }

        try
        {
            _stream.Dispose();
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

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        MemoryStream? fragments = null;
        while (true)
        {
            var frame = await ReadFrameAsync(ct).ConfigureAwait(false);
            Interlocked.Exchange(ref _lastReceiveUnixMs, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

            switch (frame.Opcode)
            {
                case WebSocketOpcode.Ping:
                    await SendControlFrameAsync(WebSocketOpcode.Pong, frame.Payload, ct).ConfigureAwait(false);
                    break;

                case WebSocketOpcode.Pong:
                    // 收到 pong 已刷新 _lastReceiveUnixMs；无需其他处理。
                    break;

                case WebSocketOpcode.Close:
                    await HandleCloseFrameAsync(frame.Payload).ConfigureAwait(false);
                    return;

                case WebSocketOpcode.Text:
                    if (fragments != null)
                    {
                        throw new WsProtocolException(1002, "received a new text frame while a fragmented message is in progress");
                    }

                    if (frame.Fin)
                    {
                        await HandleTextMessageAsync(frame.Payload).ConfigureAwait(false);
                    }
                    else
                    {
                        fragments = new MemoryStream();
                        fragments.Write(frame.Payload, 0, frame.Payload.Length);
                    }

                    break;

                case WebSocketOpcode.Continuation:
                    if (fragments == null)
                    {
                        throw new WsProtocolException(1002, "unexpected continuation frame");
                    }

                    if (fragments.Length + frame.Payload.Length > WebSocketFraming.MaxMessageBytes)
                    {
                        throw new WsProtocolException(1009, "message too big");
                    }

                    fragments.Write(frame.Payload, 0, frame.Payload.Length);
                    if (frame.Fin)
                    {
                        var bytes = fragments.ToArray();
                        fragments.Dispose();
                        fragments = null;
                        await HandleTextMessageAsync(bytes).ConfigureAwait(false);
                    }

                    break;

                case WebSocketOpcode.Binary:
                    throw new WsProtocolException(1003, "binary frames are not supported");

                default:
                    throw new WsProtocolException(1002, "unknown opcode");
            }
        }
    }

    private readonly record struct Frame(bool Fin, int Opcode, byte[] Payload);

    private async ValueTask<Frame> ReadFrameAsync(CancellationToken ct)
    {
        var b0 = await _reader.ReadByteAsync(ct).ConfigureAwait(false);
        if (b0 < 0)
        {
            throw new EndOfStreamException("连接已关闭");
        }

        var b1 = await _reader.ReadByteAsync(ct).ConfigureAwait(false);
        if (b1 < 0)
        {
            throw new EndOfStreamException("连接已关闭");
        }

        var fin = (b0 & 0x80) != 0;
        var rsv = b0 & 0x70;
        var opcode = b0 & 0x0F;
        var masked = (b1 & 0x80) != 0;
        long length = b1 & 0x7F;

        if (rsv != 0)
        {
            throw new WsProtocolException(1002, "RSV bits must be zero (no extensions negotiated)");
        }

        if (!masked)
        {
            throw new WsProtocolException(1002, "client frames must be masked");
        }

        if (length == 126)
        {
            var extended = await _reader.ReadExactAsync(2, ct).ConfigureAwait(false);
            length = BinaryPrimitives.ReadUInt16BigEndian(extended);
        }
        else if (length == 127)
        {
            var extended = await _reader.ReadExactAsync(8, ct).ConfigureAwait(false);
            var value = BinaryPrimitives.ReadUInt64BigEndian(extended);
            if ((value & 0x8000000000000000UL) != 0)
            {
                throw new WsProtocolException(1002, "invalid 64-bit payload length");
            }

            if (value > (ulong)WebSocketFraming.MaxMessageBytes)
            {
                throw new WsProtocolException(1009, "message too big");
            }

            length = (long)value;
        }

        var isControl = opcode >= 0x8;
        if (isControl && (!fin || length > WebSocketFraming.MaxControlPayloadBytes))
        {
            throw new WsProtocolException(1002, "invalid control frame");
        }

        if (length > WebSocketFraming.MaxMessageBytes)
        {
            throw new WsProtocolException(1009, "message too big");
        }

        var mask = await _reader.ReadExactAsync(4, ct).ConfigureAwait(false);
        var payload = await _reader.ReadExactAsync((int)length, ct).ConfigureAwait(false);
        for (var i = 0; i < payload.Length; i++)
        {
            payload[i] ^= mask[i & 3];
        }

        return new Frame(fin, opcode, payload);
    }

    private async Task HandleCloseFrameAsync(byte[] payload)
    {
        if (payload.Length == 1)
        {
            throw new WsProtocolException(1002, "close frame payload length must be 0 or >= 2");
        }

        byte[] reply;
        if (payload.Length == 0)
        {
            reply = Array.Empty<byte>();
        }
        else
        {
            var code = BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(0, 2));
            if (!WebSocketFraming.IsValidCloseCode(code))
            {
                throw new WsProtocolException(1002, $"invalid close code {code}");
            }

            try
            {
                StrictUtf8.GetString(payload, 2, payload.Length - 2);
            }
            catch (DecoderFallbackException)
            {
                throw new WsProtocolException(1007, "close reason is not valid UTF-8");
            }

            reply = WebSocketFraming.BuildClosePayload(code, null);
        }

        if (Interlocked.Exchange(ref _closeSent, 1) == 0)
        {
            try
            {
                await SendFrameLockedAsync(WebSocketFraming.BuildFrame(WebSocketOpcode.Close, reply), CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                // 对端可能已断开。
            }
        }

        _logger.Debug($"扩展连接 #{Id} 收到 close 帧，已回应并关闭。");
    }

    private async Task HandleTextMessageAsync(byte[] utf8)
    {
        string text;
        try
        {
            text = StrictUtf8.GetString(utf8);
        }
        catch (DecoderFallbackException)
        {
            throw new WsProtocolException(1007, "text frame is not valid UTF-8");
        }

        if (!BridgeJson.TryParseInbound(text, Id, out var message, out var error) || message == null)
        {
            _logger.Warn($"连接 #{Id} 收到无效 JSON 文本帧（已忽略）：{Sanitize(error, 160)}");
            return;
        }

        switch (message.Kind)
        {
            case BridgeInboundKind.Ping:
                await SendTextAsync(BridgeJson.PongMessage, CancellationToken.None).ConfigureAwait(false);
                return;

            case BridgeInboundKind.Hello:
                ClientVersion = Sanitize(message.Version, 100);
                var becameHelloed = Interlocked.Exchange(ref _helloed, 1) == 0;
                _logger.Info($"扩展 hello（连接 #{Id}，version={(string.IsNullOrEmpty(ClientVersion) ? "未提供" : ClientVersion)}）");
                if (becameHelloed)
                {
                    try
                    {
                        _onHelloed(this);
                    }
                    catch (Exception ex)
                    {
                        _logger.Warn($"处理 hello 回调时出错：{ex.GetType().Name}");
                    }
                }

                break;

            case BridgeInboundKind.Ack:
            case BridgeInboundKind.Result:
            case BridgeInboundKind.SetNotifications:
                break;

            default:
                _logger.Debug($"连接 #{Id} 收到未知类型消息（已忽略）：type={Sanitize(message.Type, 40)}");
                return;
        }

        try
        {
            _onMessage(message);
        }
        catch (Exception ex)
        {
            _logger.Warn($"处理入站消息时出错（连接 #{Id}）：{ex.GetType().Name}");
        }
    }

    private async Task KeepAliveLoopAsync(CancellationToken ct)
    {
        if (_keepAliveInterval <= TimeSpan.Zero)
        {
            return;
        }

        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(_keepAliveInterval, ct).ConfigureAwait(false);
                if (IsClosed)
                {
                    return;
                }

                var last = Interlocked.Read(ref _lastReceiveUnixMs);
                var idleMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - last;
                if (idleMs > (long)_keepAliveTimeout.TotalMilliseconds)
                {
                    _logger.Warn($"扩展连接 #{Id} 超过 {_keepAliveTimeout.TotalSeconds:0.##} 秒没有任何消息，判定失效并关闭。");
                    await CloseFromServerAsync(1001, "keepalive timeout").ConfigureAwait(false);
                    return;
                }

                await SendControlFrameAsync(WebSocketOpcode.Ping, Array.Empty<byte>(), ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // normal
        }
        catch (Exception ex)
        {
            if (!IsClosed)
            {
                _logger.Debug($"连接 #{Id} keepalive 结束：{ex.GetType().Name}");
            }
        }
    }

    private async Task SendControlFrameAsync(int opcode, byte[] payload, CancellationToken ct)
    {
        var frame = WebSocketFraming.BuildFrame(opcode, payload);
        await SendFrameLockedAsync(frame, ct).ConfigureAwait(false);
    }

    private async Task SendCloseAsync(int code, string? reason, CancellationToken ct)
    {
        if (Interlocked.Exchange(ref _closeSent, 1) == 1)
        {
            return;
        }

        var payload = WebSocketFraming.BuildClosePayload(code, reason);
        await SendFrameLockedAsync(WebSocketFraming.BuildFrame(WebSocketOpcode.Close, payload), ct).ConfigureAwait(false);
    }

    private async Task SendFrameLockedAsync(byte[] frame, CancellationToken ct)
    {
        await _sendLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (IsClosed)
            {
                throw new InvalidOperationException("连接已关闭");
            }

            await _stream.WriteAsync(frame.AsMemory(), ct).ConfigureAwait(false);
            await _stream.FlushAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private void NotifyClosedOnce()
    {
        if (Interlocked.Exchange(ref _closedNotified, 1) == 1)
        {
            return;
        }

        try
        {
            _onClosed(this);
        }
        catch (Exception ex)
        {
            _logger.Warn($"处理连接关闭回调时出错：{ex.GetType().Name}");
        }
    }

    private static string SafeRemoteEndPoint(TcpClient client)
    {
        try
        {
            return client.Client.RemoteEndPoint?.ToString() ?? "loopback";
        }
        catch
        {
            return "loopback";
        }
    }

    private static string Sanitize(string? text, int maxChars)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        var flat = text.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');
        flat = new string(flat.Where(ch => !char.IsControl(ch)).ToArray());
        return flat.Length <= maxChars ? flat : flat.Substring(0, maxChars) + "…";
    }
}
