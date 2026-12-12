namespace ApixPress.App.Models.DTOs;

public sealed class ResponseSnapshotDto : IDisposable
{
    public string? FileName { get; init; }
    public bool IsFileTooLarge { get; init; }

    // 临时文件只允许被当前响应区取走一次。历史快照不持有文件句柄或本机路径。
    private Stream? _fileContent;

    [System.Text.Json.Serialization.JsonIgnore]
    public Stream? FileContent { init => _fileContent = value; }

    public Stream? TakeFileContent() => Interlocked.Exchange(ref _fileContent, null);
    public void Dispose() => TakeFileContent()?.Dispose();

    public int? StatusCode { get; init; }
    public long DurationMs { get; init; }
    public long SizeBytes { get; init; }
    public long CapturedSizeBytes { get; init; }
    public bool IsContentTruncated { get; init; }
    public bool IsBodyPreviewAvailable { get; init; } = true;
    public string Content { get; init; } = string.Empty;
    public string ErrorMessage { get; init; } = string.Empty;
    public string RequestSummary { get; init; } = string.Empty;
    public List<ResponseHeaderDto> Headers { get; init; } = [];

    /// <summary>实际发送的请求快照；仅请求成功发出时填充，历史记录与失败结果可能为空</summary>
    public ActualRequestSnapshotDto? ActualRequest { get; init; }
}
