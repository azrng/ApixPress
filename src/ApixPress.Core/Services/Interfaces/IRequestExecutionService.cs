using ApixPress.App.Models.DTOs;
using Azrng.Core.Results;

namespace ApixPress.App.Services.Interfaces;

public interface IRequestExecutionService
{
    Task<IResultModel<ResponseSnapshotDto>> SendAsync(
        RequestSnapshotDto request,
        ProjectEnvironmentDto environment,
        CancellationToken cancellationToken);

    /// <summary>收到响应头后先等待回调完成，再读取正文预览。</summary>
    Task<IResultModel<ResponseSnapshotDto>> SendAsync(
        RequestSnapshotDto request,
        ProjectEnvironmentDto environment,
        Func<ResponseSnapshotDto, Task>? onHeadersReceived,
        CancellationToken cancellationToken) => SendAsync(request, environment, cancellationToken);

    Task<IResultModel<ResponseSnapshotDto>> SendAsync(
        RequestSnapshotDto request,
        ProjectEnvironmentDto environment,
        RequestAuthExecutionContext authentication,
        Func<ResponseSnapshotDto, Task>? onHeadersReceived,
        CancellationToken cancellationToken) => SendAsync(request, environment, onHeadersReceived, cancellationToken);
}
