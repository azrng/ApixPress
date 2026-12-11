using ApixPress.App.Models.DTOs;
using Azrng.Core.Results;

namespace ApixPress.App.Services.Interfaces;

public interface IAppShellSettingsService
{
    Task<IResultModel<AppShellSettingsDto>> LoadAsync(CancellationToken cancellationToken);

    Task<IResultModel<AppShellSettingsDto>> SaveAsync(AppShellSettingsDto settings, CancellationToken cancellationToken);

    /// <summary>在同一写入锁内基于最新设置更新，避免与其他设置写入互相覆盖。</summary>
    Task<IResultModel<AppShellSettingsDto>> UpdateAsync(
        Func<AppShellSettingsDto, AppShellSettingsDto> update, CancellationToken cancellationToken);
}
