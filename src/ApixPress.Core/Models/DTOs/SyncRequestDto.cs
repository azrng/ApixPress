namespace ApixPress.App.Models.DTOs;

/// <summary>
/// WebDAV 云同步操作入参（DES-T145）：连接三要素 + 备份口令由调用方（设置页 VM）注入，
/// 服务层不持久化、不缓存凭据。
/// </summary>
public sealed class SyncRequestDto
{
    public string Url { get; init; } = string.Empty;

    public string User { get; init; } = string.Empty;

    /// <summary>WebDAV 应用密码。</summary>
    public string Token { get; init; } = string.Empty;

    /// <summary>快照加密口令（拉取/上传必需；列表与删除不需要，但统一随请求注入无碍）。</summary>
    public string BackupKey { get; init; } = string.Empty;

    /// <summary>云端保留快照数，最小 1。</summary>
    public int KeepCount { get; init; } = 10;

    /// <summary>快照是否包含请求历史。</summary>
    public bool IncludeHistory { get; init; }

    /// <summary>目标快照文件名（拉取/删除时必填）。</summary>
    public string SnapshotName { get; init; } = string.Empty;
}
