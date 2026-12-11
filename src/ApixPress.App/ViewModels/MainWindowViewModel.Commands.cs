using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using ApixPress.App.Helpers;

namespace ApixPress.App.ViewModels;

public partial class MainWindowViewModel
{
    public async Task InitializeAsync()
    {
        if (_initialized || IsDisposed)
        {
            return;
        }

        _initialized = true;
        IsBusy = true;
        await SettingsCenter.InitializeAsync();
        await ProjectPanel.LoadProjectsAsync(autoSelect: false);
        StatusMessage = BrowserStatusText;
        IsBusy = false;
        NotifyShellState();
        _ = CheckStartupUpdateAsync();
    }

    /// <summary>
    /// 启动后台更新链：发现新版本后自动下载并登记待安装更新，下次启动（或设置中心点「重启安装」）时安装，
    /// 不打断当前使用。已有待安装登记时跳过检查，避免重复下载。
    /// </summary>
    private async Task CheckStartupUpdateAsync()
    {
        if (IsDisposed
            || !SettingsCenter.EnableUpdateReminder
            || !_applicationUpdateService.IsConfigured)
        {
            return;
        }

        try
        {
            var currentVersion = AppVersions.ResolveCurrentAppVersion();
            if (_applicationUpdateService.TryReadPendingUpdate(currentVersion) is { } pending)
            {
                // 上次下载好的包还没装（上次启动时安装被跳过或失败），同步到设置中心状态即可
                SettingsCenter.NotifyUpdatePackageStaged(pending);
                return;
            }

            var result = await _applicationUpdateService.CheckForUpdatesAsync(currentVersion, CancellationToken.None);
            if (IsDisposed || !result.IsSuccess || result.Data is not { HasUpdate: true } updateInfo)
            {
                return;
            }

            var latestVersion = string.IsNullOrWhiteSpace(updateInfo.LatestVersion)
                ? "新版本"
                : updateInfo.LatestVersion;
            PublishShellNotification(
                "发现新版本",
                $"正在后台下载 ApixPress {latestVersion} 更新包，完成后将在下次启动时自动安装。");

            var prepared = await _applicationUpdateService.PrepareUpdatePackageAsync(
                updateInfo, progress: null, CancellationToken.None);
            if (IsDisposed)
            {
                return;
            }

            if (!prepared.IsSuccess || prepared.Data is null)
            {
                PublishShellNotification(
                    "更新下载失败",
                    $"发现 ApixPress {latestVersion}，自动下载未成功（{prepared.Message}），可前往设置中心重试。");
                return;
            }

            _applicationUpdateService.WritePendingUpdate(prepared.Data);
            SettingsCenter.NotifyUpdatePackageStaged(prepared.Data);
            PublishShellNotification(
                "更新包已就绪",
                $"ApixPress {prepared.Data.TargetVersion} 更新包已就绪，下次启动自动安装；也可在设置中心立即重启安装。");
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            // Startup update checks must never interrupt application launch.
        }
    }

    private void PublishShellNotification(string title, string message)
    {
        ShellPanels.Notifications.Insert(0, new NotificationItemViewModel
        {
            Title = title,
            Message = message,
            RelativeTimeText = "刚刚",
            IsUnread = true
        });
        _appNotificationService.Show(title, message, NotificationType.Information, TimeSpan.FromSeconds(6));
        NotifyShellState();
    }
}
