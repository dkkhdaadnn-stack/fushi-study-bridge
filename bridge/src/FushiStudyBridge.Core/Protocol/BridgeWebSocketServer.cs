using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace FushiStudyBridge.Core;

public sealed class BridgeServerStartException : Exception
{
    public BridgeServerStartException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}

/// <summary>
/// 仅回环（127.0.0.1）的本地 WebSocket 服务，手写 HTTP Upgrade 与 WebSocket 帧处理，不依赖 HttpListener 或第三方库。
/// 握手成功后立即发送 ready；应用层 ping 自动回 pong；hello 后才算“已连接扩展”。
/// 连接断开/异常不会影响 accept 循环，可随时重连。发送 prompt 只选最近 hello 的一条连接，不排队。
/// </summary>
public sealed class BridgeWebSocketServer : IDisposable, IAsyncDisposable
{
    private readonly BridgeLogger _logger;
    private readonly object _gate = new();
    private readonly ConcurrentDictionary<long, BridgeConnection> _connections = new();

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoop;
    private long _nextConnectionId;
    private bool _running;

    public BridgeWebSocketServer(BridgeLogger? logger = null)
    {
        _logger = logger ?? BridgeLogger.Null;
    }

    public TimeSpan HandshakeTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>服务端 WebSocket ping 间隔；&lt;= 0 关闭 keepalive。默认 20 秒。</summary>
    public TimeSpan KeepAliveInterval { get; set; } = TimeSpan.FromSeconds(20);

    /// <summary>超过此时间没有收到任何帧（包括 pong/应用层 ping）则判定连接失效。默认 75 秒。</summary>
    public TimeSpan KeepAliveTimeout { get; set; } = TimeSpan.FromSeconds(75);

    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _running;
            }
        }
    }

    /// <summary>实际绑定的端口（StartAsync 传入 0 时由系统分配临时端口）。</summary>
    public int Port { get; private set; }

    public int HelloedClientCount => _connections.Values.Count(c => c.IsHelloed && !c.IsClosed);

    public bool HasHelloedClient => HelloedClientCount > 0;

    /// <summary>当前已 hello 且仍存活的连接所报告的扩展版本（去重、升序；未报告版本的连接为空字符串）。</summary>
    public IReadOnlyList<string> HelloedClientVersions =>
        _connections.Values
            .Where(c => c.IsHelloed && !c.IsClosed)
            .Select(c => c.ClientVersion ?? string.Empty)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(v => v, StringComparer.Ordinal)
            .ToArray();

    public int ConnectionCount => _connections.Count;

    /// <summary>在任意线程触发（连接线程）；订阅者需自行 marshal 到 UI 线程。</summary>
    public event Action? ConnectionStateChanged;

    public event Action<BridgeInboundMessage>? MessageReceived;

    public Task StartAsync(int port, string token, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (port < 0 || port > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "端口必须在 0–65535 之间。");
        }

        if (string.IsNullOrWhiteSpace(token))
        {
            throw new ArgumentException("token 不能为空。", nameof(token));
        }

        lock (_gate)
        {
            if (_running)
            {
                throw new InvalidOperationException("WebSocket 服务已在运行。");
            }

            var listener = new TcpListener(IPAddress.Loopback, port);
            try
            {
                listener.Server.ExclusiveAddressUse = true;
                listener.Start(32);
            }
            catch (SocketException ex)
            {
                try
                {
                    listener.Stop();
                }
                catch
                {
                    // ignore
                }

                var message = ex.SocketErrorCode == SocketError.AddressAlreadyInUse
                    ? $"本地端口 {port} 已被占用，无法启动配对服务。请关闭占用该端口的程序，或在 settings.json 中修改 port 后点击“重新加载设置”。"
                    : $"无法在 127.0.0.1:{port} 启动本地配对服务：{ex.Message}";
                _logger.Error($"WebSocket 服务启动失败（port={port}, socketError={ex.SocketErrorCode}）。");
                throw new BridgeServerStartException(message, ex);
            }
            catch
            {
                try
                {
                    listener.Stop();
                }
                catch
                {
                    // ignore
                }

                throw;
            }

            _listener = listener;
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            _cts = new CancellationTokenSource();
            _running = true;
            var tokenForLoop = _cts.Token;
            var expectedToken = token;
            _acceptLoop = Task.Run(() => AcceptLoopAsync(listener, tokenForLoop, expectedToken));
        }

        _logger.Info($"WebSocket 服务已监听 ws://127.0.0.1:{Port}/ws（仅回环，token 已启用）。");
        return Task.CompletedTask;
    }

    /// <summary>
    /// 把 prompt 发给最近完成 hello 的连接；发送失败会尝试下一条 hello 过的连接。
    /// 没有任何 hello 连接（或全部发送失败）时返回 false，由调用方复制到剪贴板；绝不排队。
    /// </summary>
    public async Task<bool> SendPromptAsync(PromptEnvelope prompt, CancellationToken ct = default)
    {
        if (prompt == null)
        {
            throw new ArgumentNullException(nameof(prompt));
        }

        var json = BridgeJson.Serialize(prompt);
        var candidates = _connections.Values
            .Where(c => c.IsHelloed && !c.IsClosed)
            .OrderByDescending(c => c.ConnectedAt)
            .ThenByDescending(c => c.Id)
            .ToList();

        foreach (var connection in candidates)
        {
            try
            {
                await connection.SendTextAsync(json, ct).ConfigureAwait(false);
                _logger.Info($"prompt 已发送到扩展：id={prompt.Id}, mode={prompt.Meta.Mode}, 连接 #{connection.Id}, textChars={prompt.Text.Length}");
                return true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.Warn($"向扩展连接 #{connection.Id} 发送 prompt 失败：{ex.GetType().Name}");
            }
        }

        _logger.Info(candidates.Count == 0
            ? "没有已完成 hello 的扩展连接，prompt 未发送（将由上层复制到剪贴板）。"
            : "向所有扩展连接发送 prompt 均失败（将由上层复制到剪贴板）。");
        return false;
    }

    public async Task StopAsync()
    {
        TcpListener? listener;
        CancellationTokenSource? cts;
        Task? acceptLoop;
        lock (_gate)
        {
            if (!_running && _listener == null && _cts == null)
            {
                return;
            }

            _running = false;
            listener = _listener;
            cts = _cts;
            acceptLoop = _acceptLoop;
            _listener = null;
            _cts = null;
            _acceptLoop = null;
        }

        var connections = _connections.Values.ToList();
        foreach (var connection in connections)
        {
            try
            {
                await connection.CloseFromServerAsync(1001, "server stopping").ConfigureAwait(false);
            }
            catch
            {
                // ignore
            }
        }

        try
        {
            cts?.Cancel();
        }
        catch
        {
            // ignore
        }

        try
        {
            listener?.Stop();
        }
        catch
        {
            // ignore
        }

        if (acceptLoop != null)
        {
            try
            {
                await acceptLoop.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch
            {
                // ignore
            }
        }

        foreach (var connection in connections)
        {
            try
            {
                connection.Abort();
            }
            catch
            {
                // ignore
            }
        }

        // 给连接处理协程一点时间完成回调与移除。
        await Task.Delay(30, CancellationToken.None).ConfigureAwait(false);
        cts?.Dispose();
        _logger.Info("WebSocket 服务已停止。");
    }

    public void Dispose()
    {
        try
        {
            StopAsync().GetAwaiter().GetResult();
        }
        catch
        {
            // ignore
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct, string expectedToken)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException ex) when (ct.IsCancellationRequested
                                              || ex.SocketErrorCode is SocketError.OperationAborted or SocketError.Interrupted or SocketError.NotSocket)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.Error("接受 WebSocket 连接时出错", ex);
                try
                {
                    await Task.Delay(100, ct).ConfigureAwait(false);
                }
                catch
                {
                    break;
                }

                continue;
            }

            _ = Task.Run(() => HandleClientAsync(client, ct, expectedToken));
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken serverCt, string expectedToken)
    {
        long connectionId = 0;
        NetworkStream? stream = null;
        try
        {
            client.NoDelay = true;
            stream = client.GetStream();
            var reader = new NetworkReader(stream);
            var remote = SafeRemoteEndPoint(client);

            byte[]? headerBlock;
            using (var handshakeCts = CancellationTokenSource.CreateLinkedTokenSource(serverCt))
            {
                handshakeCts.CancelAfter(HandshakeTimeout);
                try
                {
                    headerBlock = await reader.ReadHeaderBlockAsync(WebSocketHandshake.MaxHeaderBytes, handshakeCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    _logger.Warn($"WebSocket 握手超时或服务正在停止（来自 {remote}），关闭连接。");
                    return;
                }
                catch (IOException ex)
                {
                    _logger.Debug($"读取 WebSocket 握手失败（来自 {remote}）：{ex.GetType().Name}");
                    return;
                }
            }

            if (headerBlock == null)
            {
                _logger.Warn($"WebSocket 握手请求无效或请求头过大（来自 {remote}），关闭连接。");
                return;
            }

            var requestText = Encoding.ASCII.GetString(headerBlock);
            var evaluation = WebSocketHandshake.Evaluate(requestText, expectedToken);
            var responseBytes = Encoding.UTF8.GetBytes(evaluation.ResponseText);
            await stream.WriteAsync(responseBytes, serverCt).ConfigureAwait(false);
            await stream.FlushAsync(serverCt).ConfigureAwait(false);

            if (!evaluation.Accepted)
            {
                _logger.Warn($"拒绝 WebSocket 握手：status={evaluation.StatusCode}, reason={evaluation.Error}, path={evaluation.Path ?? "?"}（来自 {remote}）");
                return;
            }

            connectionId = Interlocked.Increment(ref _nextConnectionId);
            var connection = new BridgeConnection(
                connectionId,
                client,
                stream,
                reader,
                _logger,
                KeepAliveInterval,
                KeepAliveTimeout,
                OnConnectionHelloed,
                OnConnectionClosed,
                OnConnectionMessage);
            _connections[connectionId] = connection;
            _logger.Info($"WebSocket 握手成功：连接 #{connectionId}（来自 {remote}）。等待扩展 hello。");
            await connection.RunAsync(serverCt).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // 服务停止。
        }
        catch (ObjectDisposedException)
        {
            // 服务停止或连接关闭。
        }
        catch (IOException ex)
        {
            _logger.Debug($"WebSocket 连接处理 IO 结束：{ex.GetType().Name}");
        }
        catch (SocketException ex)
        {
            _logger.Debug($"WebSocket 连接处理 Socket 结束：{ex.SocketErrorCode}");
        }
        catch (Exception ex)
        {
            _logger.Error("处理 WebSocket 连接时出现未预期错误", ex);
        }
        finally
        {
            if (connectionId != 0)
            {
                _connections.TryRemove(connectionId, out _);
            }

            try
            {
                client.Close();
            }
            catch
            {
                // ignore
            }
        }
    }

    private void OnConnectionHelloed(BridgeConnection connection)
    {
        _logger.Info($"扩展已连接（连接 #{connection.Id}，version={(string.IsNullOrEmpty(connection.ClientVersion) ? "未提供" : connection.ClientVersion)}），当前已就绪客户端 {HelloedClientCount} 个。");
        RaiseConnectionStateChanged();
    }

    private void OnConnectionClosed(BridgeConnection connection)
    {
        var wasHelloed = connection.IsHelloed;
        _connections.TryRemove(connection.Id, out _);
        if (wasHelloed)
        {
            _logger.Info($"扩展连接 #{connection.Id} 已断开；当前已就绪客户端 {HelloedClientCount} 个。");
        }
        else
        {
            _logger.Info($"WebSocket 连接 #{connection.Id} 已关闭。");
        }

        RaiseConnectionStateChanged();
    }

    private void OnConnectionMessage(BridgeInboundMessage message)
    {
        var handler = MessageReceived;
        if (handler == null)
        {
            return;
        }

        try
        {
            handler(message);
        }
        catch (Exception ex)
        {
            _logger.Warn($"处理入站消息的订阅者抛出异常：{ex.GetType().Name}: {ex.Message}");
        }
    }

    private void RaiseConnectionStateChanged()
    {
        var handler = ConnectionStateChanged;
        if (handler == null)
        {
            return;
        }

        foreach (var subscriber in handler.GetInvocationList())
        {
            try
            {
                ((Action)subscriber)();
            }
            catch (Exception ex)
            {
                _logger.Warn($"ConnectionStateChanged 订阅者抛出异常：{ex.GetType().Name}");
            }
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
}
