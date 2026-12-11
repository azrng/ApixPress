using ApixPress.App.Models.DTOs;
using Azrng.Core.Results;

namespace ApixPress.App.Services.Interfaces;

/// <summary>
/// WebDAV 云同步编排契约（DES-T145 / CON-T145 §4）：自动只推 + 手动拉取覆盖，快照加密上云。
/// 凭据由调用方注入；服务不持久化凭据，不做任何自动写本机数据的操作（拉取仅由用户显式发起）。
/// </summary>
public interface ISyncService
{
    /// <summary>测试连接：对根目录 PROPFIND Depth:0；401/403 归为认证失败。</summary>
    Task<IResultModel<bool>> TestConnectionAsync(SyncRequestDto request, CancellationToken cancellationToken);

    /// <summary>生成快照 → 加密 → 上传 → 成功后清理超保留数量旧快照。</summary>
    Task<IResultModel<SyncSnapshotDto>> UploadAsync(SyncRequestDto request, CancellationToken cancellationToken);

    /// <summary>列出云端历史快照（按时间倒序）。</summary>
    Task<IResultModel<IReadOnlyList<SyncSnapshotDto>>> ListAsync(SyncRequestDto request, CancellationToken cancellationToken);

    /// <summary>拉取覆盖：先上传本机现状回退点（失败即中止）→ 下载 → 解密与完整性校验 → 本机兜底副本 → 原子覆盖 → 要求重启。</summary>
    Task<IResultModel<SyncRestoreResultDto>> PullAsync(SyncRequestDto request, CancellationToken cancellationToken);

    /// <summary>删除云端指定快照（不存在视为成功）。</summary>
    Task<IResultModel<bool>> DeleteAsync(SyncRequestDto request, CancellationToken cancellationToken);
}
