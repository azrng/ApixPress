using Avalonia.Controls.Notifications;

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
        if (!IsDisposed && SettingsCenter.EnableUpdateReminder)
            _ = SettingsCenter.CheckStartupUpdateAsync(PublishShellNotification);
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
