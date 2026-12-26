using ApixPress.App.Services.Implementations;

namespace ApixPress.App.Tests.ViewModels;

public sealed partial class MainWindowViewModelTests
{
    [Fact]
    public async Task FeedbackOptions_RebuildAndRejectLateUnmaskedReport()
    {
        var reports = new ViewModelSharedTestDoubles.FakeFeedbackReportService { Markdown = "原文" };
        var clipboard = new ViewModelSharedTestDoubles.FakeClipboardService();
        using var window = CreateViewModel(feedbackReportService: reports, clipboardService: clipboard);
        await window.InitializeAsync();
        var settings = window.SettingsCenter;
        settings.FeedbackMaskNames = false;
        settings.ShowFeedbackSettingsCommand.Execute(null);
        Assert.Equal("原文", settings.FeedbackReportText);

        reports.BuildGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var old = settings.RefreshFeedbackReportCommand.ExecuteAsync(null);
        settings.FeedbackMaskNames = true;
        Assert.True(reports.LastOptions!.MaskNames);
        Assert.Empty(settings.FeedbackReportText);
        Assert.False(settings.CopyFeedbackReportCommand.CanExecute(null));
        Assert.False(settings.SaveFeedbackReportFileCommand.CanExecute(null));
        await settings.CopyFeedbackReportCommand.ExecuteAsync(null);
        Assert.Empty(clipboard.CopiedTexts);

        var gate = reports.BuildGate;
        reports.BuildGate = null;
        reports.Markdown = "已脱敏，无日志";
        settings.FeedbackIncludeLogs = false;
        Assert.False(reports.LastOptions!.IncludeLogs);
        gate.SetResult();
        await old;
        Assert.Equal("已脱敏，无日志", settings.FeedbackReportText);
        Assert.True(settings.SaveFeedbackReportFileCommand.CanExecute(null));
        await settings.CopyFeedbackReportCommand.ExecuteAsync(null);
        Assert.Equal("已脱敏，无日志", Assert.Single(clipboard.CopiedTexts));
    }

    [Fact]
    public async Task StorageStatus_ChangesOnlyForDirectoryEdits()
    {
        var store = new FakeAppShellSettingsService();
        using var window = CreateViewModel(shellSettingsService: store);
        await window.InitializeAsync();
        var settings = window.SettingsCenter;
        var initial = settings.StorageSettingsSaveStatus;
        settings.RequestTimeoutMilliseconds = 12345;
        await WaitUntilSavedAsync(() => store.CurrentSettings.RequestTimeoutMilliseconds == 12345);
        Assert.Equal(initial, settings.StorageSettingsSaveStatus);

        settings.StorageDirectoryPath = @"D:\Data";
        await WaitUntilSavedAsync(() => settings.StorageSettingsSaveStatus.StartsWith("已保存存储设置", StringComparison.Ordinal));
        Assert.Equal(settings.StorageDirectoryPath, store.CurrentSettings.StorageDirectoryPath);
        Assert.Contains("下次启动", settings.StorageSettingsSaveStatus);
    }

    [Theory]
    [InlineData("url")]
    [InlineData("user")]
    [InlineData("token")]
    public async Task SyncCredentials_ClearSnapshotActionsAndStatus(string field)
    {
        using var window = CreateViewModel();
        await window.InitializeAsync();
        var settings = window.SettingsCenter;
        await settings.TestSyncConnectionCommand.ExecuteAsync(null);
        await settings.RefreshSyncSnapshotsCommand.ExecuteAsync(null);
        var row = Assert.Single(settings.SyncSnapshotItems);
        await row.DeleteCommand.ExecuteAsync(null);
        Assert.True(settings.IsSyncConfirmOpen);
        settings.SyncLastAt = DateTime.Now.ToString("O");
        switch (field)
        {
            case "url": settings.SyncUrl = "https://example.test/dav/"; break;
            case "user": settings.SyncUser = "second"; break;
            case "token": settings.SyncToken = "replacement"; break;
        }

        Assert.Empty(settings.SyncLastAt);
        Assert.Empty(settings.SyncConnectionStatusText);
        Assert.Empty(settings.SyncSnapshotItems);
        Assert.False(settings.IsSyncSnapshotsLoaded);
        Assert.False(settings.IsSyncConfirmOpen);
        await row.PullCommand.ExecuteAsync(null);
        Assert.False(settings.IsSyncConfirmOpen);
    }

    [Fact]
    public async Task SyncSnapshots_IgnoresPreviousAccountEvenWhenServiceDoesNotHonorCancellation()
    {
        var sync = new ViewModelSharedTestDoubles.FakeSyncService { ListGate = new() };
        using var window = CreateViewModel(syncService: sync);
        await window.InitializeAsync();
        var settings = window.SettingsCenter;
        var load = settings.RefreshSyncSnapshotsCommand.ExecuteAsync(null);
        settings.SyncUser = "new-account";
        sync.ListGate.SetResult();
        await load;
        Assert.Empty(settings.SyncSnapshotItems);
        Assert.False(settings.IsSyncBusy);
        await settings.RefreshSyncSnapshotsCommand.ExecuteAsync(null);
        Assert.Equal("new-account", sync.LastRequest!.User);
        Assert.Single(settings.SyncSnapshotItems);
    }

    [Fact]
    public async Task SyncSnapshotErrors_RemainVisibleAlongsideRowsAndClearAfterRetry()
    {
        var sync = new ViewModelSharedTestDoubles.FakeSyncService { FailDelete = true };
        using var window = CreateViewModel(syncService: sync);
        await window.InitializeAsync();
        var settings = window.SettingsCenter;
        await settings.RefreshSyncSnapshotsCommand.ExecuteAsync(null);
        var row = Assert.Single(settings.SyncSnapshotItems);
        await row.PullCommand.ExecuteAsync(null);
        await settings.ConfirmSyncActionCommand.ExecuteAsync(null);
        Assert.True(settings.ShowSyncSnapshotsError);
        Assert.Contains("口令", settings.SyncSnapshotsErrorText);
        await row.DeleteCommand.ExecuteAsync(null);
        await settings.ConfirmSyncActionCommand.ExecuteAsync(null);
        Assert.True(settings.HasSyncSnapshots);
        Assert.True(settings.ShowSyncSnapshotsError);
        Assert.Contains("没有权限", settings.SyncSnapshotsErrorText);
        sync.FailDelete = false;
        await row.DeleteCommand.ExecuteAsync(null);
        await settings.ConfirmSyncActionCommand.ExecuteAsync(null);
        Assert.False(settings.ShowSyncSnapshotsError);
        Assert.True(settings.ShowSyncSnapshotsEmpty);
    }

    [Theory]
    [InlineData("https://new.test/dav/")]
    [InlineData("http://old.test/dav/")]
    [InlineData("https://old.test:8443/dav/")]
    [InlineData("")]
    public async Task ChangingServer_PausesAutomaticRequestsUntilExplicitlyEnabled(string url)
    {
        var store = new FakeAppShellSettingsService
        {
            CurrentSettings = new()
            {
                SyncEnabled = true, SyncUrl = "https://old.test/dav/", SyncUser = "user",
                SyncToken = "token", SyncBackupKey = "key"
            }
        };
        using var window = CreateViewModel(shellSettingsService: store);
        await window.InitializeAsync();
        var settings = window.SettingsCenter;
        settings.SyncUrl = "https://OLD.test/other/";
        Assert.True(settings.SyncEnabled);
        settings.SyncUrl = url;
        Assert.False(settings.SyncEnabled);
        Assert.Equal("token", settings.SyncToken);
        await WaitUntilSavedAsync(() => store.CurrentSettings.SyncServerChanged);
        Assert.False(AutoSyncService.IsDue(store.CurrentSettings, DateTime.Now));
        var sync = new ViewModelSharedTestDoubles.FakeSyncService();
        using var reopened = CreateViewModel(shellSettingsService: store, syncService: sync);
        await reopened.InitializeAsync();
        reopened.SettingsCenter.ShowSyncSettingsCommand.Execute(null);
        Assert.Null(sync.LastRequest);
        reopened.SettingsCenter.SyncEnabled = true;
        Assert.False(reopened.SettingsCenter.SyncServerChanged);
    }

    [Fact]
    public async Task PendingUpdate_OnlyInstallsOnceAndCannotCancelDuringRestart()
    {
        var updates = new FakeApplicationUpdateService { PendingUpdate = new() { TargetVersion = "2026.12.45" } };
        var host = new FakeWindowHostService();
        using var window = CreateViewModel(applicationUpdateService: updates, windowHostService: host);
        await window.InitializeAsync();
        var settings = window.SettingsCenter;
        // 主窗口在 Close 时同步检查 IsUpdating，命令结束后再断言会错过拦截。
        bool? updatingAtClose = null;
        host.OnMainWindowRequested = () => updatingAtClose = settings.IsUpdating;
        var install = settings.InstallPendingUpdateCommand.ExecuteAsync(null);
        Assert.True(settings.IsUpdating);
        Assert.False(settings.ShowCancelUpdateButton);
        Assert.False(settings.InstallPendingUpdateCommand.CanExecute(null));
        await settings.InstallPendingUpdateCommand.ExecuteAsync(null);
        await install;
        Assert.False(updatingAtClose);
        Assert.Equal(1, updates.ApplyCalls);
        Assert.Equal(0, updates.PrepareCalls);
    }

    [Fact]
    public async Task PendingUpdate_WhenLaunchFails_ShouldKeepWindowOpenAndAllowRetry()
    {
        var updates = new FakeApplicationUpdateService
        {
            PendingUpdate = new() { TargetVersion = "2026.12.45" },
            ApplyResult = Azrng.Core.Results.ResultModel<bool>.Failure("启动更新脚本失败")
        };
        var host = new FakeWindowHostService();
        using var window = CreateViewModel(applicationUpdateService: updates, windowHostService: host);
        await window.InitializeAsync();
        var settings = window.SettingsCenter;
        host.OnMainWindowRequested = () => Assert.Fail("脚本启动失败时不应请求关闭窗口");

        await settings.InstallPendingUpdateCommand.ExecuteAsync(null);

        Assert.False(settings.IsUpdating);
        Assert.True(settings.InstallPendingUpdateCommand.CanExecute(null));
        Assert.Contains("更新包已保留", settings.AboutUpdateStatus);
    }

    private static async Task WaitUntilSavedAsync(Func<bool> saved)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!saved())
            await Task.Delay(20, timeout.Token);
    }
}
