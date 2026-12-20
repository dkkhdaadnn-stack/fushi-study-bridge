namespace FushiStudyBridge.Core;

/// <summary>带缓冲的网络读取器。握手阶段按字节/直到 \r\n\r\n 读取，之后按帧精确读取；剩余字节自动留给后续读取。</summary>
internal sealed class NetworkReader
{
    private readonly Stream _stream;
    private readonly byte[] _buffer;
    private int _start;
    private int _end;

    public NetworkReader(Stream stream, int bufferSize = 8192)
    {
        _stream = stream ?? throw new ArgumentNullException(nameof(stream));
        _buffer = new byte[Math.Max(256, bufferSize)];
    }

    public async ValueTask<int> ReadByteAsync(CancellationToken ct)
    {
        if (_start >= _end)
        {
            _start = 0;
            _end = await _stream.ReadAsync(_buffer.AsMemory(), ct).ConfigureAwait(false);
            if (_end <= 0)
            {
                return -1;
            }
        }

        return _buffer[_start++];
    }

    public async ValueTask<byte[]> ReadExactAsync(int count, CancellationToken ct)
    {
        if (count <= 0)
        {
            return Array.Empty<byte>();
        }

        var result = new byte[count];
        var filled = 0;
        while (filled < count)
        {
            var buffered = _end - _start;
            if (buffered > 0)
            {
                var take = Math.Min(buffered, count - filled);
                Buffer.BlockCopy(_buffer, _start, result, filled, take);
                _start += take;
                filled += take;
                continue;
            }

            var remaining = count - filled;
            if (remaining >= 4096)
            {
                var read = await _stream.ReadAsync(result.AsMemory(filled, remaining), ct).ConfigureAwait(false);
                if (read <= 0)
                {
                    throw new EndOfStreamException("连接已关闭");
                }

                filled += read;
            }
            else
            {
                _start = 0;
                _end = await _stream.ReadAsync(_buffer.AsMemory(), ct).ConfigureAwait(false);
                if (_end <= 0)
                {
                    throw new EndOfStreamException("连接已关闭");
                }
            }
        }

        return result;
    }

    /// <summary>读取直到出现 \r\n\r\n（含）。超过 maxBytes 或 EOF 返回 null。</summary>
    public async ValueTask<byte[]?> ReadHeaderBlockAsync(int maxBytes, CancellationToken ct)
    {
        using var ms = new MemoryStream(512);
        var window = 0;
        while (ms.Length < maxBytes)
        {
            var b = await ReadByteAsync(ct).ConfigureAwait(false);
            if (b < 0)
            {
                return null;
            }

            ms.WriteByte((byte)b);
            window = (window << 8) | b;
            if (ms.Length >= 4 && window == 0x0D0A0D0A)
            {
                return ms.ToArray();
            }
        }

        return null;
    }
}
