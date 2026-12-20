namespace FushiStudyBridge.Core;

public sealed class SubtitleReadResult
{
    public bool Ok { get; init; }

    public IReadOnlyList<SubtitleCue> Cues { get; init; } = Array.Empty<SubtitleCue>();

    public string Format { get; init; } = "";

    public string EncodingName { get; init; } = "";

    public string? Error { get; init; }
}

/// <summary>
/// 只读字幕文件：自动按扩展名/内容选择 SRT 或 ASS 解析器；失败只返回 Error，不抛异常。
/// 绝不写入字幕文件或 Fushi 目录。
/// </summary>
public static class SubtitleFile
{
    public static SubtitleReadResult TryRead(string? path, BridgeLogger? logger = null)
    {
        logger ??= BridgeLogger.Null;
        if (string.IsNullOrWhiteSpace(path))
        {
            return new SubtitleReadResult { Error = "未提供字幕文件路径" };
        }

        try
        {
            if (!File.Exists(path))
            {
                logger.Warn($"字幕文件不存在（仅影响上下文，仍会发送当前句）：{path}");
                return new SubtitleReadResult { Error = "字幕文件不存在" };
            }

            var read = TextFileReader.ReadAllText(path);
            if (!read.Ok)
            {
                logger.Warn($"读取字幕文件失败（仅影响上下文）：{read.Error}");
                return new SubtitleReadResult { Error = read.Error };
            }

            var format = DetectFormat(path, read.Text);
            var cues = format == "ass" ? AssParser.Parse(read.Text) : SrtParser.Parse(read.Text);
            if (cues.Count == 0)
            {
                logger.Warn($"字幕文件中没有可解析的台词（format={format}, encoding={read.EncodingName}）：{Path.GetFileName(path)}");
                return new SubtitleReadResult
                {
                    Ok = false,
                    Format = format,
                    EncodingName = read.EncodingName,
                    Error = "字幕文件为空或无法解析",
                };
            }

            logger.Info($"已读取字幕文件 {Path.GetFileName(path)}：{cues.Count} 条（format={format}, encoding={read.EncodingName}）");
            return new SubtitleReadResult
            {
                Ok = true,
                Cues = cues,
                Format = format,
                EncodingName = read.EncodingName,
            };
        }
        catch (Exception ex)
        {
            logger.Warn($"读取字幕文件时出错（仅影响上下文）：{ex.GetType().Name}: {ex.Message}");
            return new SubtitleReadResult { Error = $"读取字幕文件出错：{ex.GetType().Name}" };
        }
    }

    public static string DetectFormat(string path, string content)
    {
        var extension = Path.GetExtension(path)?.ToLowerInvariant();
        if (extension is ".ass" or ".ssa")
        {
            return "ass";
        }

        if (extension == ".srt")
        {
            return "srt";
        }

        var text = content ?? "";
        if (text.Contains("[Events]", StringComparison.OrdinalIgnoreCase)
            && text.Contains("Dialogue:", StringComparison.OrdinalIgnoreCase))
        {
            return "ass";
        }

        return "srt";
    }
}
