namespace ApixPress.App.Services.Interfaces;

/// <summary>
/// WebDAV 自动备份定时调度（DES-T145）：固定心跳 + 到点判定，只推不拉。
/// </summary>
public interface IAutoSyncService
{
    /// <summary>启动心跳定时器与启动补备判定（DB 初始化完成后调用）。</summary>
    void Start();

    /// <summary>停止心跳（窗口关闭时调用，进程退出兜底）。</summary>
    void Stop();

    /// <summary>一次自动备份结束（成功/失败都广播）：参数 = 是否成功 + 展示文案，供设置页刷新上次同步行与状态栏。</summary>
    event Action<bool, string>? UploadCompleted;
}
