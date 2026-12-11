namespace ApixPress.App.Models.DTOs;

/// <summary>拉取覆盖结果（CON-T145 §4）：覆盖成功后的回退点与重启要求。</summary>
public sealed class SyncRestoreResultDto
{
    /// <summary>覆盖后需重启应用生效。</summary>
    public bool RequiresRestart { get; init; }

    /// <summary>本机 pre-restore 兜底副本路径。</summary>
    public string LocalFallbackPath { get; init; } = string.Empty;

    /// <summary>回退点（覆盖前的本机现状）在云端的快照文件名。</summary>
    public string RollbackSnapshotName { get; init; } = string.Empty;
}
