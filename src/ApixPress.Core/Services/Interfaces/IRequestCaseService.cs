using ApixPress.App.Models.DTOs;
using Azrng.Core.Results;

namespace ApixPress.App.Services.Interfaces;

public interface IRequestCaseService
{
    Task<IReadOnlyList<RequestCaseDto>> GetCasesAsync(string projectId, CancellationToken cancellationToken);

    Task<IReadOnlyList<RequestCaseDto>> GetCaseDetailsAsync(string projectId, CancellationToken cancellationToken);

    Task<RequestCaseDto?> GetDetailAsync(string projectId, string id, CancellationToken cancellationToken);

    Task<IResultModel<RequestCaseDto>> SaveAsync(RequestCaseDto requestCase, CancellationToken cancellationToken);

    /// <summary>在指定父路径下新建目录，父路径为空表示根目录；目录层级最多两级。</summary>
    Task<IResultModel<RequestCaseDto>> CreateFolderAsync(string projectId, string parentFolderPath, string name, CancellationToken cancellationToken);

    Task<IResultModel<int>> SaveRangeAsync(IEnumerable<RequestCaseDto> requestCases, CancellationToken cancellationToken);

    /// <summary>同步导入接口；preservedEndpointIds 用于本次导入选择跳过的冲突接口。</summary>
    Task<ImportedHttpInterfaceSyncResultDto> SyncImportedHttpInterfacesAsync(
        string projectId,
        IReadOnlyList<ApiEndpointDto> endpoints,
        CancellationToken cancellationToken,
        IReadOnlySet<string>? preservedEndpointIds = null);

    Task<IResultModel<RequestCaseDto>> DuplicateAsync(string projectId, string id, CancellationToken cancellationToken);

    /// <summary>
    /// 移动 HTTP 接口：targetFolderPath 为目标目录（空串为根目录）；
    /// targetInterfaceId + insertAfter 指定在同级目录内的插入位置（null 表示追加到末尾）。
    /// 其下用例随接口一起移动。
    /// </summary>
    Task<IResultModel<bool>> MoveInterfaceAsync(string projectId, string interfaceId, string targetFolderPath, string? targetInterfaceId, bool insertAfter, CancellationToken cancellationToken);

    /// <summary>移动目录到指定父目录或在同级目录内重排，并同步更新所有后代路径。</summary>
    Task<IResultModel<bool>> MoveFolderAsync(string projectId, string folderId, string targetParentPath, string? targetSiblingFolderId, bool insertAfter, CancellationToken cancellationToken);

    Task<IResultModel<bool>> DeleteAsync(string projectId, string id, CancellationToken cancellationToken);

    Task DeleteRangeAsync(string projectId, IReadOnlyList<string> ids, CancellationToken cancellationToken);
}
