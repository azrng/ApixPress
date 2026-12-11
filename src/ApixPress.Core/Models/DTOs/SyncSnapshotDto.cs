namespace ApixPress.App.Models.DTOs;

/// <summary>云端历史快照条目（CON-T145 §4）：文件名 / 上传时刻 / 字节数。</summary>
public sealed class SyncSnapshotDto
{
    public string Name { get; init; } = string.Empty;

    public DateTime UploadedAt { get; init; }

    public long SizeBytes { get; init; }
}
