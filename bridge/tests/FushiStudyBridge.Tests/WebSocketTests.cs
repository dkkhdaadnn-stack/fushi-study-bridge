using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using FushiStudyBridge.Core;

namespace FushiStudyBridge.Tests;

internal static class WebSocketTests
{
    public static void Register(List<TestCase> tests)
    {
        tests.Add(new TestCase("WebSocket: RFC accept key and handshake evaluation (accept + reject codes)", PureHandshakeEvaluation));
        tests.Add(new TestCase("WebSocket: live upgrade 101, correct Sec-WebSocket-Accept, unmasked ready frame", LiveUpgradeAndReady));
        tests.Add(new TestCase("WebSocket: over-the-wire rejections (401/404/405/400/426) and reconnect", WireRejectionsAndReconnect));
        tests.Add(new TestCase("WebSocket: hello, ping→pong, ack/result/set-notifications events, unknown/malformed data ignored", MessagingAndEvents));
        tests.Add(new TestCase("WebSocket: fragmented text with interleaved ping; 16-bit and 64-bit length payloads", FragmentationAndLengths));
        tests.Add(new TestCase("WebSocket: protocol errors close with 1002/1003/1007", ProtocolErrors));
        tests.Add(new TestCase("WebSocket: prompt only to helloed clients (newest); no welcome queue; reconnect", PromptDeliveryRules));
        tests.Add(new TestCase("WebSocket: keepalive detects silent dead extension and closes 1001", KeepAliveTimeout));
        tests.Add(new TestCase("WebSocket: port-in-use failure, double start, restart, loopback-only bind", ServerLifecycle));
    }

    private static string MakeToken() => "0123456789abcdef0123456789abcdef";

    private static async Task PureHandshakeEvaluation()
    {
        await Task.CompletedTask;
        // RFC 6455 示例。
        Assert.Equal("s3pPLMBiTxaQ9kYGzzhZRbK+xOo=", WebSocketHandshake.ComputeAcceptKey("dGhlIHNhbXBsZSBub25jZQ=="));

        const string token = "a1b2c3d4e5f60718293a4b5c6d7e8f90";
        const string rfcKey = "dGhlIHNhbXBsZSBub25jZQ==";
        var valid = RawHttp.ValidUpgradeRequest(47831, "/ws?token=" + token, rfcKey);
        var ok = WebSocketHandshake.Evaluate(valid, token);
        Assert.True(ok.Accepted, ok.Error);
        Assert.Equal(101, ok.StatusCode);
        Assert.Equal("GET", ok.Method);
        Assert.Equal("/ws", ok.Path);
        Assert.Equal("s3pPLMBiTxaQ9kYGzzhZRbK+xOo=", ok.AcceptKey);
        Assert.Contains("HTTP/1.1 101 Switching Protocols", ok.ResponseText);
        Assert.Contains("Upgrade: websocket\r\n", ok.ResponseText);
        Assert.Contains("Connection: Upgrade\r\n", ok.ResponseText);
        Assert.Contains("Sec-WebSocket-Accept: s3pPLMBiTxaQ9kYGzzhZRbK+xOo=\r\n", ok.ResponseText);
        Assert.DoesNotContain("Sec-WebSocket-Extensions", ok.ResponseText);
        Assert.DoesNotContain(token, ok.ResponseText);

        // 额外 query 参数、Connection 多 token、大小写不敏感、无 Origin 均可。
        var extra = valid.Replace("/ws?token=" + token, "/ws?foo=bar&token=" + token + "&x=1")
            .Replace("Connection: Upgrade", "Connection: keep-alive, Upgrade")
            .Replace("Upgrade: websocket", "Upgrade: WebSocket");
        Assert.True(WebSocketHandshake.Evaluate(extra, token).Accepted);

        // 缺少 Upgrade / Connection / 版本 / key
        Assert.Equal(400, WebSocketHandshake.Evaluate(valid.Replace("Upgrade: websocket\r\n", ""), token).StatusCode);
        Assert.Equal(400, WebSocketHandshake.Evaluate(valid.Replace("Connection: Upgrade\r\n", "Connection: keep-alive\r\n"), token).StatusCode);
        Assert.Equal(400, WebSocketHandshake.Evaluate(valid.Replace("Sec-WebSocket-Key: " + rfcKey + "\r\n", ""), token).StatusCode);
        Assert.Equal(400, WebSocketHandshake.Evaluate(valid.Replace("Sec-WebSocket-Key: " + rfcKey, "Sec-WebSocket-Key: not-base64!!!"), token).StatusCode);
        Assert.Equal(400, WebSocketHandshake.Evaluate(valid.Replace("Sec-WebSocket-Key: " + rfcKey, "Sec-WebSocket-Key: AAAA"), token).StatusCode);

        var wrongVersion = WebSocketHandshake.Evaluate(valid.Replace("Sec-WebSocket-Version: 13", "Sec-WebSocket-Version: 8"), token);
        Assert.False(wrongVersion.Accepted);
        Assert.Equal(426, wrongVersion.StatusCode);
        Assert.Contains("Sec-WebSocket-Version: 13", wrongVersion.ResponseText);

        // token 严格匹配（大小写敏感、缺失、错误）
        Assert.Equal(401, WebSocketHandshake.Evaluate(valid, token.ToUpperInvariant()).StatusCode);
        Assert.Equal(401, WebSocketHandshake.Evaluate(valid.Replace(token, "wrong"), token).StatusCode);
        Assert.Equal(401, WebSocketHandshake.Evaluate(RawHttp.ValidUpgradeRequest(47831, "/ws"), token).StatusCode);
        Assert.Equal(401, WebSocketHandshake.Evaluate(valid, "").StatusCode);
        Assert.Equal(401, WebSocketHandshake.Evaluate(valid, null).StatusCode);

        // 路径 / 方法 / 请求行
        Assert.Equal(404, WebSocketHandshake.Evaluate(valid.Replace("/ws?token=", "/other?token="), token).StatusCode);
        Assert.Equal(404, WebSocketHandshake.Evaluate(valid.Replace("/ws?token=", "/ws/?token="), token).StatusCode);
        var post = WebSocketHandshake.Evaluate(RawHttp.ValidUpgradeRequest(47831, "/ws?token=" + token, method: "POST"), token);
        Assert.Equal(405, post.StatusCode);
        Assert.Contains("Allow: GET", post.ResponseText);
        Assert.Equal(400, WebSocketHandshake.Evaluate("garbage\r\n\r\n", token).StatusCode);
        Assert.Equal(400, WebSocketHandshake.Evaluate("GET /ws?token=" + token + " HTTP/1.1\r\nBadHeader\r\n\r\n", token).StatusCode);
        Assert.Equal(400, WebSocketHandshake.Evaluate(RawHttp.ValidUpgradeRequest(47831, "http://127.0.0.1:47831/ws?token=" + token), token).StatusCode);

        // 拒绝响应里不应回显 token。
        var unauthorized = WebSocketHandshake.Evaluate(valid, "different-token-that-is-also-32hex!!");
        Assert.False(unauthorized.Accepted);
        Assert.DoesNotContain(token, unauthorized.ResponseText);
        Assert.Contains("Content-Length:", unauthorized.ResponseText);
    }

    private static async Task LiveUpgradeAndReady()
    {
        await using var harness = await ServerHarness.StartAsync();
        await using var ws = await RawWsClient.ConnectAsync(harness.Port, "/ws?token=" + harness.Token, origin: null);
        Assert.Equal(101, ws.LastStatusCode);
        Assert.Equal(WebSocketHandshake.ComputeAcceptKey(RawWsClient.DefaultKeyBase64), ws.SecWebSocketAccept);
        Assert.Null(ws.SecWebSocketExtensions, "不得接受 permessage-deflate 扩展。");
        Assert.Null(ws.SecWebSocketProtocol);
        Assert.Contains("Upgrade: websocket", ws.LastHandshakeResponse);

        var frame = await ws.ReadFrameAsync();
        Assert.True(frame.Fin);
        Assert.Equal(0x1, frame.Opcode);
        Assert.False(frame.Masked, "服务端发出的帧必须是未加掩码的。");
        using var doc = JsonDocument.Parse(frame.Text);
        Assert.Equal("ready", doc.RootElement.GetProperty("type").GetString());
        Assert.Equal("FushiStudyBridge", doc.RootElement.GetProperty("server").GetString());
        Assert.Equal("0.2.0", doc.RootElement.GetProperty("version").GetString());

        Assert.False(harness.Server.HasHelloedClient, "仅握手、未 hello 不应算已连接扩展。");
        Assert.Equal(0, harness.Server.HelloedClientCount);

        await ws.SendTextAsync("{\"type\":\"hello\",\"version\":\"0.2.0\"}");
        await Wait.UntilOrThrowAsync(() => harness.Server.HasHelloedClient, "hello 后服务器应标记已连接");
        Assert.Equal(1, harness.Server.HelloedClientCount);

        await ws.SendTextAsync("{\"type\":\"ping\"}");
        var pongText = await ws.ReadTextAsync();
        using var pongDoc = JsonDocument.Parse(pongText);
        Assert.Equal("pong", pongDoc.RootElement.GetProperty("type").GetString());
        Assert.Equal("{\"type\":\"pong\"}", pongText);
    }

    private static async Task WireRejectionsAndReconnect()
    {
        await using var harness = await ServerHarness.StartAsync();
        var token = harness.Token;
        var port = harness.Port;

        var requests = new (string Name, string Request, int Expected)[]
        {
            ("wrong token", RawHttp.ValidUpgradeRequest(port, "/ws?token=wrong"), 401),
            ("missing token", RawHttp.ValidUpgradeRequest(port, "/ws"), 401),
            ("uppercase token", RawHttp.ValidUpgradeRequest(port, "/ws?token=" + token.ToUpperInvariant()), 401),
            ("wrong path", RawHttp.ValidUpgradeRequest(port, "/other?token=" + token), 404),
            ("POST", RawHttp.ValidUpgradeRequest(port, "/ws?token=" + token, method: "POST"), 405),
            ("missing Upgrade", RawHttp.ValidUpgradeRequest(port, "/ws?token=" + token).Replace("Upgrade: websocket\r\n", ""), 400),
            ("missing Connection", RawHttp.ValidUpgradeRequest(port, "/ws?token=" + token).Replace("Connection: Upgrade\r\n", "Connection: keep-alive\r\n"), 400),
            ("old version", RawHttp.ValidUpgradeRequest(port, "/ws?token=" + token).Replace("Sec-WebSocket-Version: 13", "Sec-WebSocket-Version: 8"), 426),
            ("missing key", RawHttp.ValidUpgradeRequest(port, "/ws?token=" + token).Replace("Sec-WebSocket-Key: " + RawWsClient.DefaultKeyBase64 + "\r\n", ""), 400),
            ("bad key", RawHttp.ValidUpgradeRequest(port, "/ws?token=" + token, keyBase64: "AAAA"), 400),
        };

        foreach (var (name, request, expected) in requests)
        {
            var response = await RawHttp.SendAsync(port, request);
            Assert.Equal(expected, response.StatusCode, $"{name} 的 HTTP 状态码不符。响应：{response.Raw.Substring(0, Math.Min(200, response.Raw.Length))}");
            Assert.DoesNotContain("Sec-WebSocket-Accept", response.Raw, $"{name} 不应完成升级。");
            Assert.DoesNotContain(token, response.Raw, $"{name} 的响应不应回显 token。");
        }

        // 旧版本响应应提示 13。
        var wrongVersion = await RawHttp.SendAsync(port, RawHttp.ValidUpgradeRequest(port, "/ws?token=" + token).Replace("Sec-WebSocket-Version: 13", "Sec-WebSocket-Version: 8"));
        Assert.Contains("Sec-WebSocket-Version: 13", wrongVersion.HeaderText);

        // 拒绝之后服务仍可正常接受连接（可重连）。
        await using (var ws = await RawWsClient.ConnectAsync(port, "/ws?token=" + token))
        {
            Assert.Equal(101, ws.LastStatusCode);
            var ready = await ws.ReadTextAsync();
            Assert.Contains("\"type\":\"ready\"", ready);
            await ws.SendTextAsync("{\"type\":\"hello\",\"version\":\"0.2.0\"}");
            await Wait.UntilOrThrowAsync(() => harness.Server.HasHelloedClient, "重新连接后 hello 应生效");
        }

        await Wait.UntilOrThrowAsync(() => !harness.Server.HasHelloedClient, "断开后应回到等待扩展状态");
        await using var ws2 = await RawWsClient.ConnectAsync(port, "/ws?token=" + token);
        Assert.Equal(101, ws2.LastStatusCode);
        await ws2.ReadTextAsync();
        await ws2.SendTextAsync("{\"type\":\"hello\",\"version\":\"0.2.0\"}");
        await Wait.UntilOrThrowAsync(() => harness.Server.HasHelloedClient, "第二次重连也应成功");
    }

    private static async Task MessagingAndEvents()
    {
        await using var harness = await ServerHarness.StartAsync();
        var events = new ConcurrentQueue<BridgeInboundMessage>();
        harness.Server.MessageReceived += message => events.Enqueue(message);

        await using var ws = await RawWsClient.ConnectAsync(harness.Port, "/ws?token=" + harness.Token);
        await ws.ReadTextAsync(); // ready
        await ws.SendTextAsync("{\"type\":\"hello\",\"version\":\"0.2.0\"}");
        await Wait.UntilOrThrowAsync(() => events.Any(e => e.Kind == BridgeInboundKind.Hello), "应收到 hello 事件");
        await Wait.UntilOrThrowAsync(() => harness.Server.HasHelloedClient, "hello 后已连接");

        await ws.SendTextAsync("{\"type\":\"ack\",\"id\":\"task-123\",\"kind\":\"accepted\"}");
        await ws.SendTextAsync("{\"type\":\"result\",\"id\":\"task-123\",\"ok\":false,\"state\":\"error\",\"detail\":\"输入框未找到，请手动处理\"}");
        await Wait.UntilOrThrowAsync(() => events.Any(e => e.Kind == BridgeInboundKind.Result), "应收到 result 事件");

        var list = events.ToList();
        var hello = list.First(e => e.Kind == BridgeInboundKind.Hello);
        Assert.Equal("0.2.0", hello.Version);
        Assert.True(hello.ConnectionId > 0);

        var ack = list.First(e => e.Kind == BridgeInboundKind.Ack);
        Assert.Equal("task-123", ack.Id);
        Assert.Equal("accepted", ack.AckKind);

        var result = list.First(e => e.Kind == BridgeInboundKind.Result);
        Assert.Equal("task-123", result.Id);
        Assert.Equal(false, result.Ok);
        Assert.Equal("error", result.State);
        Assert.Equal("输入框未找到，请手动处理", result.Detail);

        // 扩展设置页的“右下角弹窗通知”开关：false/true 都交给上层；缺失或非法 enabled 仍可解析为 null 供上层忽略。
        await ws.SendTextAsync("{\"type\":\"set-notifications\",\"enabled\":false}");
        await Wait.UntilOrThrowAsync(() => events.Any(e => e.Kind == BridgeInboundKind.SetNotifications && e.Enabled == false), "应收到 set-notifications(false) 事件");
        var prefOff = events.First(e => e.Kind == BridgeInboundKind.SetNotifications);
        Assert.Equal("set-notifications", prefOff.Type);
        Assert.Equal(false, prefOff.Enabled);

        await ws.SendTextAsync("{\"type\":\"set-notifications\",\"enabled\":true}");
        await Wait.UntilOrThrowAsync(() => events.Any(e => e.Kind == BridgeInboundKind.SetNotifications && e.Enabled == true), "应收到 set-notifications(true) 事件");

        await ws.SendTextAsync("{\"type\":\"set-notifications\",\"enabled\":\"maybe\"}");
        await Wait.UntilOrThrowAsync(() => events.Any(e => e.Kind == BridgeInboundKind.SetNotifications && e.Enabled == null), "非法 enabled 应解析为 null 而不是 true/false");
        await ws.SendTextAsync("{\"type\":\"set-notifications\"}");
        Assert.True(harness.Server.HasHelloedClient, "通知偏好消息不应影响 hello 状态。");

        // 未知 type / 非法 JSON / 非对象 JSON 全部忽略，连接保持可用。
        await ws.SendTextAsync("{\"type\":\"mystery\",\"whatever\":1}");
        await ws.SendTextAsync("{broken json");
        await ws.SendTextAsync("[1,2,3]");
        await ws.SendTextAsync("\"just a string\"");
        await ws.SendTextAsync("{\"noType\":true}");
        await ws.SendTextAsync("{\"type\":\"result\",\"ok\":\"maybe\",\"state\":\"sent\"}");
        await Wait.UntilOrThrowAsync(() => events.Any(e => e.Kind == BridgeInboundKind.Result && e.State == "sent"), "宽容解析 result 字段");

        await ws.SendTextAsync("{\"type\":\"ping\"}");
        var pong = await ws.ReadTextAsync();
        Assert.Equal("{\"type\":\"pong\"}", pong);
        Assert.True(harness.Server.HasHelloedClient, "忽略坏消息后连接仍应保持 hello 状态。");
    }

    private static async Task FragmentationAndLengths()
    {
        await using var harness = await ServerHarness.StartAsync();
        await using var ws = await RawWsClient.ConnectAsync(harness.Port, "/ws?token=" + harness.Token);
        await ws.ReadTextAsync(); // ready

        // 分片文本：'{"type":"pi' + 'ng"}'，中间夹一个 WS ping 控制帧。
        var first = Encoding.UTF8.GetBytes("{\"type\":\"pi");
        var second = Encoding.UTF8.GetBytes("ng\"}");
        await ws.SendRawFrameAsync(fin: false, opcode: 0x1, payload: first);
        await ws.SendRawFrameAsync(fin: true, opcode: 0x9, payload: new byte[] { 1, 2, 3, 4 });
        var pongFrame = await ws.ReadFrameAsync();
        Assert.Equal(0xA, pongFrame.Opcode);
        Assert.True(pongFrame.Fin);
        Assert.SequenceEqual(new byte[] { 1, 2, 3, 4 }, pongFrame.Payload);
        await ws.SendRawFrameAsync(fin: true, opcode: 0x0, payload: second);
        Assert.Equal("{\"type\":\"pong\"}", await ws.ReadTextAsync());

        // 126（16 位长度）载荷：带一大段填充的 hello。
        var hello16 = "{\"type\":\"hello\",\"version\":\"0.2.0\",\"pad\":\"" + new string('x', 300) + "\"}";
        Assert.True(Encoding.UTF8.GetByteCount(hello16) > 125 && Encoding.UTF8.GetByteCount(hello16) < 65536);
        await ws.SendTextAsync(hello16);
        await Wait.UntilOrThrowAsync(() => harness.Server.HasHelloedClient, "16 位长度帧的 hello 应生效");

        // 127（64 位长度）载荷：70KB 的 hello 文本（JSON 合法）。
        var hello64 = "{\"type\":\"hello\",\"version\":\"0.2.0\",\"pad\":\"" + new string('y', 70000) + "\"}";
        Assert.True(Encoding.UTF8.GetByteCount(hello64) > 65535);
        await ws.SendTextAsync(hello64);
        await ws.SendTextAsync("{\"type\":\"ping\"}");
        Assert.Equal("{\"type\":\"pong\"}", await ws.ReadTextAsync());

        // 分片大消息：把 hello 拆成多块（含跨分片 UTF-8 多字节字符）。
        var helloLarge = "{\"type\":\"hello\",\"version\":\"0.2.0\",\"note\":\"" + new string('あ', 1000) + "\"}";
        var bytes = Encoding.UTF8.GetBytes(helloLarge);
        var chunkSize = 7; // 故意跨 UTF-8 序列与代理边界
        var offset = 0;
        var firstChunk = true;
        while (offset < bytes.Length)
        {
            var take = Math.Min(chunkSize, bytes.Length - offset);
            var chunk = bytes.AsSpan(offset, take).ToArray();
            var isLast = offset + take >= bytes.Length;
            await ws.SendRawFrameAsync(fin: isLast, opcode: firstChunk ? 0x1 : 0x0, payload: chunk);
            firstChunk = false;
            offset += take;
        }

        await ws.SendTextAsync("{\"type\":\"ping\"}");
        Assert.Equal("{\"type\":\"pong\"}", await ws.ReadTextAsync());
        Assert.True(harness.Server.HasHelloedClient);
    }

    private static async Task ProtocolErrors()
    {
        await using var harness = await ServerHarness.StartAsync();
        var port = harness.Port;
        var token = harness.Token;

        async Task<int> CloseCodeFor(Func<RawWsClient, Task> sendBadFrame)
        {
            var ws = await RawWsClient.ConnectAsync(port, "/ws?token=" + token);
            try
            {
                await ws.ReadTextAsync(); // ready
                await sendBadFrame(ws);
                var (code, _) = await ws.WaitForCloseAsync(3000);
                return code;
            }
            finally
            {
                await ws.DisposeAsync();
            }
        }

        // 未加掩码的客户端文本帧 → 1002
        Assert.Equal(1002, await CloseCodeFor(async ws => await ws.SendRawFrameAsync(true, 0x1, Encoding.UTF8.GetBytes("{\"type\":\"ping\"}"), masked: false)));

        // RSV1 置位（未协商任何扩展）→ 1002
        Assert.Equal(1002, await CloseCodeFor(async ws => await ws.SendRawFrameAsync(true, 0x1, Encoding.UTF8.GetBytes("{\"type\":\"ping\"}"), masked: true, rsv: 1)));

        // 二进制帧 → 1003
        Assert.Equal(1003, await CloseCodeFor(async ws => await ws.SendRawFrameAsync(true, 0x2, new byte[] { 1, 2, 3 })));

        // 非法 UTF-8 文本 → 1007
        Assert.Equal(1007, await CloseCodeFor(async ws => await ws.SendRawFrameAsync(true, 0x1, new byte[] { 0xFF, 0xFE, 0xFD })));

        // 分片中的非法续帧（没有起始帧）→ 1002
        Assert.Equal(1002, await CloseCodeFor(async ws => await ws.SendRawFrameAsync(true, 0x0, Encoding.UTF8.GetBytes("x"))));

        // 分片文本中又插入新的文本帧 → 1002
        Assert.Equal(1002, await CloseCodeFor(async ws =>
        {
            await ws.SendRawFrameAsync(false, 0x1, Encoding.UTF8.GetBytes("a"));
            await ws.SendRawFrameAsync(true, 0x1, Encoding.UTF8.GetBytes("b"));
        }));

        // 控制帧不得分片 → 1002
        Assert.Equal(1002, await CloseCodeFor(async ws => await ws.SendRawFrameAsync(false, 0x9, Array.Empty<byte>())));

        // 每个错误连接关闭后，服务仍可接受新的正常连接。
        await Wait.UntilOrThrowAsync(() => harness.Server.ConnectionCount == 0, "协议错误后连接应被清理");
        await using var good = await RawWsClient.ConnectAsync(port, "/ws?token=" + token);
        await good.ReadTextAsync();
        await good.SendTextAsync("{\"type\":\"hello\",\"version\":\"0.2.0\"}");
        await Wait.UntilOrThrowAsync(() => harness.Server.HasHelloedClient, "协议错误后仍可正常连接");
    }

    private static async Task PromptDeliveryRules()
    {
        await using var harness = await ServerHarness.StartAsync();
        var server = harness.Server;

        var prompt1 = BridgeJson.CreatePrompt(Guid.NewGuid().ToString("D"), "完整的提示词文本", "context", "作品名", "現在の字幕", 12345);
        Assert.False(await server.SendPromptAsync(prompt1), "没有任何连接时应返回 false（由上层复制剪贴板）。");

        var ws1 = await RawWsClient.ConnectAsync(harness.Port, "/ws?token=" + harness.Token);
        await ws1.ReadTextAsync(); // ready
        Assert.False(await server.SendPromptAsync(prompt1), "已握手但未 hello 不应投递。");

        await ws1.SendTextAsync("{\"type\":\"hello\",\"version\":\"0.2.0\"}");
        await Wait.UntilOrThrowAsync(() => server.HasHelloedClient, "ws1 hello");
        Assert.True(await server.SendPromptAsync(prompt1));

        using (var doc = JsonDocument.Parse(await ws1.ReadTextAsync()))
        {
            var root = doc.RootElement;
            Assert.Equal("prompt", root.GetProperty("type").GetString());
            Assert.Equal(prompt1.Id, root.GetProperty("id").GetString());
            Assert.True(Guid.TryParse(root.GetProperty("id").GetString(), out _));
            Assert.Equal("完整的提示词文本", root.GetProperty("text").GetString());
            var meta = root.GetProperty("meta");
            Assert.Equal("context", meta.GetProperty("mode").GetString());
            Assert.Equal("作品名", meta.GetProperty("title").GetString());
            Assert.Equal("現在の字幕", meta.GetProperty("cue").GetString());
            Assert.Equal(12345, meta.GetProperty("positionMs").GetInt64());
            Assert.Equal("video", meta.GetProperty("playbackMode").GetString());
        }

        // 第二个 hello 的客户端加入后，prompt 只发给最近连接的那个。
        var ws2 = await RawWsClient.ConnectAsync(harness.Port, "/ws?token=" + harness.Token);
        await ws2.ReadTextAsync();
        await ws2.SendTextAsync("{\"type\":\"hello\",\"version\":\"0.2.0\"}");
        await Wait.UntilOrThrowAsync(() => server.HelloedClientCount == 2, "两个客户端均应 hello");

        var prompt2 = BridgeJson.CreatePrompt(Guid.NewGuid().ToString("D"), "第二个提示词", "current", "作品名", "字幕2", 999);
        Assert.True(await server.SendPromptAsync(prompt2));

        using (var doc2 = JsonDocument.Parse(await ws2.ReadTextAsync()))
        {
            Assert.Equal(prompt2.Id, doc2.RootElement.GetProperty("id").GetString());
            Assert.Equal("current", doc2.RootElement.GetProperty("meta").GetProperty("mode").GetString());
        }

        // ws1 不应收到 prompt：发一个应用层 ping，读到的下一条文本应是 pong。
        await ws1.SendTextAsync("{\"type\":\"ping\"}");
        var nextOnWs1 = await ws1.ReadTextAsync();
        Assert.Equal("{\"type\":\"pong\"}", nextOnWs1, "旧连接不应收到发给最新连接的 prompt。");

        // close 握手 → 断开 → 重新连接后可继续接收，不排队。
        await ws1.SendCloseAsync(1000, "bye");
        var (closeCode, _) = await ws1.WaitForCloseAsync(3000);
        Assert.Equal(1000, closeCode);
        await ws1.DisposeAsync();
        await Wait.UntilOrThrowAsync(() => server.HelloedClientCount == 1, "ws1 关闭后只剩 ws2");

        // ws2 异常断开（不发 close 直接关闭 TCP）。
        await ws2.DisposeAsync();
        await Wait.UntilOrThrowAsync(() => !server.HasHelloedClient, "ws2 断开后应回到等待扩展");

        // 断开期间不排队：SendPromptAsync 返回 false。
        Assert.False(await server.SendPromptAsync(BridgeJson.CreatePrompt(Guid.NewGuid().ToString("D"), "断开时不应排队", "current", "t", "c", 0)));

        await using var ws3 = await RawWsClient.ConnectAsync(harness.Port, "/ws?token=" + harness.Token);
        await ws3.ReadTextAsync();
        await ws3.SendTextAsync("{\"type\":\"hello\",\"version\":\"0.2.0\"}");
        await Wait.UntilOrThrowAsync(() => server.HasHelloedClient, "ws3 hello");

        var prompt3 = BridgeJson.CreatePrompt(Guid.NewGuid().ToString("D"), "重连后收到的提示词", "context", "t", "c", 7);
        Assert.True(await server.SendPromptAsync(prompt3));
        using (var doc3 = JsonDocument.Parse(await ws3.ReadTextAsync()))
        {
            Assert.Equal(prompt3.Id, doc3.RootElement.GetProperty("id").GetString());
            Assert.Equal("重连后收到的提示词", doc3.RootElement.GetProperty("text").GetString());
        }

        // 停止服务后发送返回 false（不抛异常）。
        await server.StopAsync();
        Assert.False(await server.SendPromptAsync(prompt3));
    }

    private static async Task KeepAliveTimeout()
    {
        await using var harness = await ServerHarness.StartAsync(configure: server =>
        {
            server.KeepAliveInterval = TimeSpan.FromMilliseconds(100);
            server.KeepAliveTimeout = TimeSpan.FromMilliseconds(350);
        });

        var ws = await RawWsClient.ConnectAsync(harness.Port, "/ws?token=" + harness.Token);
        try
        {
            await ws.ReadTextAsync(); // ready
            await ws.SendTextAsync("{\"type\":\"hello\",\"version\":\"0.2.0\"}");
            await Wait.UntilOrThrowAsync(() => harness.Server.HasHelloedClient, "hello");

            // 之后既不读也不回 pong（故意不调用 ReadTextAsync，因为它会自动回 pong）。
            var closeCode = 0;
            var sawPing = false;
            while (true)
            {
                var frame = await ws.ReadFrameAsync(4000);
                if (frame.Opcode == 0x9)
                {
                    sawPing = true;
                    continue; // 故意不回 pong
                }

                if (frame.Opcode == 0x8)
                {
                    closeCode = RawWsClient.ParseClosePayload(frame.Payload).Code;
                    break;
                }
            }

            Assert.True(sawPing, "服务端应发送 WebSocket ping 作为 keepalive。");
            Assert.Equal(1001, closeCode);
            await Wait.UntilOrThrowAsync(() => !harness.Server.HasHelloedClient, "keepalive 超时后应清理 hello 状态");
            Assert.Contains("判定失效", LogFileReader.Read(harness.Logger.LogFilePath));
        }
        finally
        {
            await ws.DisposeAsync();
        }
    }

    private static async Task ServerLifecycle()
    {
        await using var harness = await ServerHarness.StartAsync();
        Assert.True(harness.Server.IsRunning);

        // 已运行时再次 StartAsync → InvalidOperationException。
        await Assert.ThrowsAsync<InvalidOperationException>(() => harness.Server.StartAsync(0, harness.Token));

        // 端口被占用 → BridgeServerStartException，信息可读，不留下半启动状态。
        using var otherDir = TempDir.Create("server-port-");
        var otherLogger = new BridgeLogger(Path.Combine(otherDir.Path, "logs", "bridge.log"));
        var other = new BridgeWebSocketServer(otherLogger);
        try
        {
            var occupied = await Assert.ThrowsAsync<BridgeServerStartException>(() => other.StartAsync(harness.Port, MakeToken()));
            Assert.Contains("已被占用", occupied.Message);
            Assert.Contains(harness.Port.ToString(), occupied.Message);
            Assert.False(other.IsRunning);
            Assert.Equal(0, other.ConnectionCount);

            // 参数校验
            await Assert.ThrowsAsync<ArgumentException>(() => other.StartAsync(0, ""));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => other.StartAsync(-1, MakeToken()));
        }
        finally
        {
            other.Dispose();
            otherLogger.Dispose();
        }

        // 同实例停止后可重启（新端口），并再次接受连接。
        var oldPort = harness.Port;
        await harness.Server.StopAsync();
        Assert.False(harness.Server.IsRunning);
        Assert.Equal(0, harness.Server.ConnectionCount);
        await harness.Server.StartAsync(0, MakeToken());
        Assert.True(harness.Server.IsRunning);
        Assert.True(harness.Server.Port > 0);
        Assert.True(oldPort > 0);
        await using (var ws = await RawWsClient.ConnectAsync(harness.Server.Port, "/ws?token=" + MakeToken()))
        {
            Assert.Equal(101, ws.LastStatusCode);
            Assert.Contains("\"ready\"", await ws.ReadTextAsync());
        }

        // 仅绑定回环：从本机非回环 IPv4 连接应失败（若机器没有非回环 IPv4 则跳过该断言）。
        var lanIp = NetworkInterfaceAddresses().FirstOrDefault(ip => !IPAddress.IsLoopback(ip));
        if (lanIp != null)
        {
            using var probe = new TcpClient();
            var connected = false;
            try
            {
                using var cts = new CancellationTokenSource(1200);
                await probe.ConnectAsync(lanIp, harness.Server.Port, cts.Token);
                connected = true;
            }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException)
            {
                connected = false;
            }

            Assert.False(connected, $"服务不应在非回环地址 {lanIp} 上可达。");
        }
    }

    private static List<IPAddress> NetworkInterfaceAddresses()
    {
        var addresses = new List<IPAddress>();
        try
        {
            foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up)
                {
                    continue;
                }

                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
                    {
                        addresses.Add(ua.Address);
                    }
                }
            }
        }
        catch
        {
            // ignore
        }

        return addresses;
    }
}
