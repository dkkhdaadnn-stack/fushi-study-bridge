using System.Text;

namespace FushiStudyBridge.Core;

/// <summary>
/// 极简本地日志：线程安全、单文件滚动（bridge.log → bridge.log.1）、写失败绝不抛出。
/// 约定：调用方绝不把字幕正文、完整提示词或 token 传进来。
/// </summary>
public sealed class BridgeLogger : IDisposable
{
    private readonly object _gate = new();
    private readonly string? _filePath;
    private readonly long _maxBytes;
    private StreamWriter? _writer;
    private bool _disposed;

    public BridgeLogger(string? filePath, long maxBytes = 1024 * 1024)
    {
        _filePath = string.IsNullOrWhiteSpace(filePath) ? null : filePath;
        _maxBytes = Math.Max(1024, maxBytes);
    }

    /// <summary>不落盘的日志器（测试或日志文件不可用时使用）。</summary>
    public static BridgeLogger Null { get; } = new(null);

    public string? LogFilePath => _filePath;

    public static BridgeLogger CreateForDataDir(string dataDir, long maxBytes = 1024 * 1024)
        => new(AppPaths.LogFile(dataDir), maxBytes);

    public void Debug(string message) => Write("DEBUG", message);

    public void Info(string message) => Write("INFO", message);

    public void Warn(string message) => Write("WARN", message);

    public void Error(string message) => Write("ERROR", message);

    public void Error(string message, Exception? exception) => Write("ERROR", message, exception);

    private void Write(string level, string message, Exception? exception = null)
    {
        if (_filePath == null || _disposed)
        {
            return;
        }

        try
        {
            var line = new StringBuilder(192);
            line.Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"));
            line.Append(" [").Append(level).Append("] ");
            line.Append(SingleLine(message));
            if (exception != null)
            {
                line.Append(" | ").Append(exception.GetType().FullName).Append(": ").Append(SingleLine(exception.Message));
            }

            line.Append(Environment.NewLine);
            var text = line.ToString();

            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                try
                {
                    EnsureWriter();
                    if (_writer == null)
                    {
                        return;
                    }

                    if (_writer.BaseStream.Length > 0 && _writer.BaseStream.Length + text.Length > _maxBytes)
                    {
                        RollOver();
                        EnsureWriter();
                    }

                    _writer?.Write(text);
                    _writer?.Flush();
                }
                catch
                {
                    // 日志失败绝不能影响主流程。关闭 writer，下次再试。
                    TryCloseWriter();
                }
            }
        }
        catch
        {
            // 吞掉一切日志异常。
        }
    }

    private static string SingleLine(string? value)
        => (value ?? "").Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Trim();

    private void EnsureWriter()
    {
        if (_writer != null || _filePath == null)
        {
            return;
        }

        var dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var stream = new FileStream(_filePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
    }

    private void RollOver()
    {
        TryCloseWriter();
        if (_filePath == null)
        {
            return;
        }

        var rolled = _filePath + ".1";
        try
        {
            if (File.Exists(_filePath))
            {
                File.Move(_filePath, rolled, overwrite: true);
            }
        }
        catch
        {
            // 例如日志被占用；退而求其次清空当前文件以继续写。
            try
            {
                if (File.Exists(rolled))
                {
                    File.Delete(rolled);
                }
            }
            catch
            {
                // ignore
            }

            try
            {
                File.WriteAllText(_filePath, "", new UTF8Encoding(false));
            }
            catch
            {
                // ignore
            }
        }
    }

    private void TryCloseWriter()
    {
        try
        {
            _writer?.Dispose();
        }
        catch
        {
            // ignore
        }

        _writer = null;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            TryCloseWriter();
        }
    }
}
