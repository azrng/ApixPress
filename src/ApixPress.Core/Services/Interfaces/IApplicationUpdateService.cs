using ApixPress.App.Models.DTOs;
using Azrng.Core.Results;

namespace ApixPress.App.Services.Interfaces;

public interface IApplicationUpdateService
{
    string ChannelName { get; }

    bool IsConfigured { get; }

    Task<IResultModel<AppUpdateCheckResultDto>> CheckForUpdatesAsync(string currentVersion, CancellationToken cancellationToken);

    /// <summary>在当前主进程内下载更新包并校验哈希、解压到临时工作区；进度通过 progress 上报给界面，可随时取消。</summary>
    Task<IResultModel<AppUpdateStagedPackageDto>> PrepareUpdatePackageAsync(
        AppUpdateCheckResultDto updateInfo,
        IProgress<AppUpdateProgressDto>? progress,
        CancellationToken cancellationToken);

    /// <summary>基于已就绪的更新包生成替换脚本并隐藏启动：等待当前进程退出后覆盖安装目录并自动重启主程序。</summary>
    Task<IResultModel<bool>> ApplyStagedUpdateAsync(AppUpdateStagedPackageDto stagedPackage, CancellationToken cancellationToken);

    /// <summary>
    /// 读取上次会话留下的待安装更新包登记（启动时下载完成后持久化在工作区）。
    /// 登记缺失、解压目录被清理或目标版本不高于当前版本时视为失效：清理登记并返回 null。
    /// </summary>
    AppUpdateStagedPackageDto? TryReadPendingUpdate(string currentVersion);

    /// <summary>持久化待安装更新登记（原子写入暂存根目录），并清理暂存根目录内其它版本的遗留工作区。</summary>
    void WritePendingUpdate(AppUpdateStagedPackageDto stagedPackage);

    /// <summary>清除待安装更新登记与其工作区（登记失效、安装完成后由新版本启动时调用）。</summary>
    void ClearPendingUpdate();

    /// <summary>
    /// 为已登记的待安装更新生成替换脚本并隐藏启动：等待本进程退出后覆盖安装目录并拉起新版本。
    /// 成功返回 true 时调用方应立即退出以释放文件锁；登记保留以支持安装失败后下次启动重试。
    /// </summary>
    bool TryApplyPendingUpdate(AppUpdateStagedPackageDto pendingUpdate);
}
