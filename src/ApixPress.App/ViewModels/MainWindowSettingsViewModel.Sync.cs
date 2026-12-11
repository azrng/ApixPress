using System.Collections.ObjectModel;
using ApixPress.App.Helpers;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ApixPress.App.ViewModels;

/// <summary>
/// 设置中心「云同步」分区（T145 / DES-T145）：WebDAV 凭据表单 + 自动备份开关 +
/// 立即备份 / 历史快照列表 / 拉取覆盖确认。凭据随设置自动保存，操作状态仅内存展示。
/// </summary>
public sealed partial class MainWindowSettingsViewModel
{
    private const string SyncSection = "sync";

    private CancellationTokenSource? _syncCancellationTokenSource;

    /// <summary>自动备份间隔档位（DES-T145：30 分钟 / 1 小时 / 3 小时 / 每天）。</summary>
    public sealed record SyncIntervalOption(int Minutes, string Label);

    public static IReadOnlyList<SyncIntervalOption> SyncIntervalOptions { get; } =
    [
        new(30, "30 分钟"),
        new(60, "1 小时"),
        new(180, "3 小时"),
        new(1440, "每天")
    ];

    public bool ShowSyncSettingsSection => CurrentSettingsSection == SyncSection;

    [ObservableProperty]
    private bool syncEnabled;

    [ObservableProperty]
    private string syncUrl = string.Empty;

    [ObservableProperty]
    private string syncUser = string.Empty;

    [ObservableProperty]
    private string syncToken = string.Empty;

    [ObservableProperty]
    private string syncBackupKey = string.Empty;

    [ObservableProperty]
    private int syncIntervalMinutes = 60;

    [ObservableProperty]
    private decimal syncKeepCount = 10;

    [ObservableProperty]
    private bool syncIncludeHistory;

    /// <summary>上次备份结束时刻（ISO 8601，随设置持久化；内存态供状态行展示）。</summary>
    [ObservableProperty]
    private string syncLastAt = string.Empty;

    [ObservableProperty]
    private bool syncLastOk;

    [ObservableProperty]
    private string syncLastError = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSyncSnapshots))]
    private bool isSyncSnapshotsLoaded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSyncSnapshotsError))]
    [NotifyPropertyChangedFor(nameof(ShowSyncSnapshotsEmpty))]
    private bool isSyncSnapshotsLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSyncSnapshotsError))]
    [NotifyPropertyChangedFor(nameof(ShowSyncSnapshotsEmpty))]
    private string syncSnapshotsErrorText = string.Empty;

    [ObservableProperty]
    private bool isTestingSyncConnection;

    [ObservableProperty]
    private string syncConnectionStatusText = string.Empty;

    [ObservableProperty]
    private bool isUploadingSync;

    [ObservableProperty]
    private bool isPullingSync;

    [ObservableProperty]
    private bool isSyncConfirmOpen;

    [ObservableProperty]
    private string syncConfirmMessage = string.Empty;

    /// <summary>确认浮层当前动作：true=拉取覆盖，false=删除快照。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SyncConfirmTitle))]
    [NotifyPropertyChangedFor(nameof(SyncConfirmActionText))]
    private bool isSyncConfirmPull;

    [ObservableProperty]
    private bool isPullRestartPromptOpen;

    /// <summary>拉取成功后给出的云端回退点文件名（重启提示文案用）。</summary>
    public string SyncRollbackSnapshotName { get; private set; } = string.Empty;

    public string SyncConfirmTitle => IsSyncConfirmPull ? "确认拉取云端快照？" : "确认删除云端快照？";

    public string SyncConfirmActionText => IsSyncConfirmPull ? "确认拉取" : "确认删除";

    public string SyncUploadButtonText => IsUploadingSync ? "备份中..." : "立即备份";

    public string SyncTestConnectionButtonText => IsTestingSyncConnection ? "测试中..." : "测试连接";

    public bool HasSyncSnapshots => SyncSnapshotItems.Count > 0;

    /// <summary>快照区错误占位可见（有错误文案、不在加载且列表无行）。</summary>
    public bool ShowSyncSnapshotsError => !IsSyncSnapshotsLoading && !string.IsNullOrEmpty(SyncSnapshotsErrorText) && !HasSyncSnapshots;

    /// <summary>快照区空态占位可见（非加载、无错误、无行项）。</summary>
    public bool ShowSyncSnapshotsEmpty => !IsSyncSnapshotsLoading && string.IsNullOrEmpty(SyncSnapshotsErrorText) && !HasSyncSnapshots;

    public string SyncStatusText
    {
        get
        {
            if (string.IsNullOrWhiteSpace(SyncLastAt) || !DateTime.TryParse(SyncLastAt, out var lastAt))
            {
                return "尚未执行过自动备份。";
            }

            return SyncLastOk
                ? $"上次备份成功：{lastAt:yyyy-MM-dd HH:mm}。"
                : $"上次备份失败：{lastAt:yyyy-MM-dd HH:mm}，{SyncLastError}";
        }
    }

    public ObservableCollection<SyncSnapshotItemViewModel> SyncSnapshotItems { get; } = [];

    partial void OnSyncEnabledChanged(bool value) => TriggerShellSettingsSave();

    partial void OnSyncUrlChanged(string value) => TriggerShellSettingsSave();

    partial void OnSyncUserChanged(string value) => TriggerShellSettingsSave();

    partial void OnSyncTokenChanged(string value) => TriggerShellSettingsSave();

    partial void OnSyncBackupKeyChanged(string value) => TriggerShellSettingsSave();

    partial void OnSyncIntervalMinutesChanged(int value) => TriggerShellSettingsSave();

    partial void OnSyncKeepCountChanged(decimal value) => TriggerShellSettingsSave();

    partial void OnSyncIncludeHistoryChanged(bool value) => TriggerShellSettingsSave();

    partial void OnIsUploadingSyncChanged(bool value) => OnPropertyChanged(nameof(SyncUploadButtonText));

    partial void OnIsTestingSyncConnectionChanged(bool value) => OnPropertyChanged(nameof(SyncTestConnectionButtonText));

    partial void OnSyncLastAtChanged(string value) => OnPropertyChanged(nameof(SyncStatusText));

    partial void OnSyncLastOkChanged(bool value) => OnPropertyChanged(nameof(SyncStatusText));

    partial void OnSyncLastErrorChanged(string value) => OnPropertyChanged(nameof(SyncStatusText));

    /// <summary>
    /// 订阅自动备份完成广播（MainWindow 启动时调用一次）：把 AutoSyncService 写入设置的
    /// 最新结果回灌到内存状态行并广播状态栏；回调用 UI 调度器封回主线程改绑定属性。
    /// </summary>
    internal void AttachAutoSync(IAutoSyncService autoSyncService)
    {
        autoSyncService.UploadCompleted += OnAutoSyncCompleted;
    }

    private void OnAutoSyncCompleted(bool ok, string message)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (IsDisposed)
            {
                return;
            }

            SyncLastAt = DateTime.Now.ToString("O");
            SyncLastOk = ok;
            SyncLastError = ok ? string.Empty : message;
            PublishStatus($"云同步：{message}");
        });
    }

    /// <summary>由 LoadShellSettingsAsync 在 _isApplyingShellSettings 保护下调用：回填凭据与状态。</summary>
    internal void ApplySyncSettings(AppShellSettingsDto settings)
    {
        SyncEnabled = settings.SyncEnabled;
        SyncUrl = settings.SyncUrl;
        SyncUser = settings.SyncUser;
        SyncToken = settings.SyncToken;
        SyncBackupKey = settings.SyncBackupKey;
        SyncIntervalMinutes = settings.SyncIntervalMinutes is 30 or 60 or 180 or 1440
            ? settings.SyncIntervalMinutes
            : 60;
        SyncKeepCount = Math.Max(1, settings.SyncKeepCount);
        SyncIncludeHistory = settings.SyncIncludeHistory;
        SyncLastAt = settings.SyncLastAt;
        SyncLastOk = settings.SyncLastOk;
        SyncLastError = settings.SyncLastError;
    }

    [RelayCommand]
    private void ShowSyncSettings()
    {
        if (IsDisposed)
        {
            return;
        }

        CurrentSettingsSection = SyncSection;
        if (!IsSyncSnapshotsLoaded && !IsSyncSnapshotsLoading && !string.IsNullOrWhiteSpace(SyncUrl))
        {
            _ = RefreshSyncSnapshotsAsync();
        }
    }

    private SyncRequestDto BuildSyncRequest(string snapshotName = "") => new()
    {
        Url = SyncUrl.Trim(),
        User = SyncUser.Trim(),
        Token = SyncToken,
        BackupKey = SyncBackupKey,
        KeepCount = (int)Math.Max(1, SyncKeepCount),
        IncludeHistory = SyncIncludeHistory,
        SnapshotName = snapshotName
    };

    [RelayCommand]
    private async Task TestSyncConnectionAsync()
    {
        if (IsTestingSyncConnection || IsDisposed)
        {
            return;
        }

        IsTestingSyncConnection = true;
        SyncConnectionStatusText = "正在连接...";
        var cancellationToken = CancellationTokenSourceHelper.Refresh(ref _syncCancellationTokenSource).Token;
        try
        {
            var result = await _syncService.TestConnectionAsync(BuildSyncRequest(), cancellationToken);
            SyncConnectionStatusText = result.IsSuccess
                ? "连接成功。"
                : $"连接失败：{result.Message}";
        }
        catch (OperationCanceledException)
        {
            SyncConnectionStatusText = string.Empty;
        }
        finally
        {
            IsTestingSyncConnection = false;
        }
    }

    [RelayCommand]
    private async Task UploadNowAsync()
    {
        if (IsUploadingSync || IsDisposed)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(SyncBackupKey))
        {
            SyncConnectionStatusText = "上传前请先设置备份口令。";
            return;
        }

        IsUploadingSync = true;
        var cancellationToken = CancellationTokenSourceHelper.Refresh(ref _syncCancellationTokenSource).Token;
        try
        {
            var result = await _syncService.UploadAsync(BuildSyncRequest(), cancellationToken);
            if (result.IsSuccess && result.Data is { } snapshot)
            {
                SyncLastAt = snapshot.UploadedAt.ToString("O");
                SyncLastOk = true;
                SyncLastError = string.Empty;
                TriggerShellSettingsSave();
                SyncSnapshotItems.Insert(0, new SyncSnapshotItemViewModel(this, snapshot));
                IsSyncSnapshotsLoaded = true;
                NotifySnapshotCollectionChanged();
                SyncConnectionStatusText = $"备份完成：{snapshot.Name}";
                PublishStatus($"云同步：备份完成 {snapshot.UploadedAt:HH:mm:ss}");
            }
            else
            {
                SyncLastAt = DateTime.Now.ToString("O");
                SyncLastOk = false;
                SyncLastError = result.Message;
                TriggerShellSettingsSave();
                SyncConnectionStatusText = $"备份失败：{result.Message}";
            }
        }
        catch (OperationCanceledException)
        {
            SyncConnectionStatusText = "备份已取消。";
        }
        finally
        {
            IsUploadingSync = false;
        }
    }

    [RelayCommand]
    private Task RefreshSyncSnapshotsAsync() => LoadSnapshotsCoreAsync();

    private async Task LoadSnapshotsCoreAsync()
    {
        if (IsSyncSnapshotsLoading || IsDisposed)
        {
            return;
        }

        IsSyncSnapshotsLoading = true;
        SyncSnapshotsErrorText = string.Empty;
        var cancellationToken = CancellationTokenSourceHelper.Refresh(ref _syncCancellationTokenSource).Token;
        try
        {
            var result = await _syncService.ListAsync(BuildSyncRequest(), cancellationToken);
            if (result.IsSuccess)
            {
                SyncSnapshotItems.Clear();
                foreach (var snapshot in result.Data ?? [])
                {
                    SyncSnapshotItems.Add(new SyncSnapshotItemViewModel(this, snapshot));
                }

                IsSyncSnapshotsLoaded = true;
            }
            else
            {
                SyncSnapshotsErrorText = $"历史快照读取失败：{result.Message}";
                PublishStatus(SyncSnapshotsErrorText);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            IsSyncSnapshotsLoading = false;
            NotifySnapshotCollectionChanged();
        }
    }

    /// <summary>快照行「拉取」入口：进入卡片内确认浮层（不直接执行）。</summary>
    internal Task RequestPullAsync(SyncSnapshotDto snapshot)
    {
        if (IsPullingSync || IsDisposed)
        {
            return Task.CompletedTask;
        }

        PendingSyncSnapshot = snapshot;
        IsSyncConfirmPull = true;
        SyncConfirmMessage =
            $"将用云端快照「{snapshot.Name}」整体覆盖本地项目数据。\n" +
            "覆盖前会先把本机现状上传为回退点；覆盖后需要重启应用生效。";
        IsSyncConfirmOpen = true;
        return Task.CompletedTask;
    }

    /// <summary>快照行「删除」入口：进入卡片内确认浮层。</summary>
    internal Task RequestDeleteAsync(SyncSnapshotDto snapshot)
    {
        if (IsDisposed)
        {
            return Task.CompletedTask;
        }

        PendingSyncSnapshot = snapshot;
        IsSyncConfirmPull = false;
        SyncConfirmMessage = $"将从云端删除快照「{snapshot.Name}」，此操作不可撤销。";
        IsSyncConfirmOpen = true;
        return Task.CompletedTask;
    }

    private SyncSnapshotDto? PendingSyncSnapshot { get; set; }

    [RelayCommand]
    private void CancelSyncConfirm()
    {
        IsSyncConfirmOpen = false;
        PendingSyncSnapshot = null;
    }

    [RelayCommand]
    private async Task ConfirmSyncActionAsync()
    {
        if (!IsSyncConfirmOpen || PendingSyncSnapshot is not { } snapshot || IsDisposed)
        {
            return;
        }

        IsSyncConfirmOpen = false;
        var cancellationToken = CancellationTokenSourceHelper.Refresh(ref _syncCancellationTokenSource).Token;
        if (IsSyncConfirmPull)
        {
            if (string.IsNullOrWhiteSpace(SyncBackupKey))
            {
                SyncSnapshotsErrorText = "拉取前请先设置备份口令。";
                return;
            }

            IsPullingSync = true;
            try
            {
                var result = await _syncService.PullAsync(BuildSyncRequest(snapshot.Name), cancellationToken);
                if (result.IsSuccess && result.Data is { } restore)
                {
                    SyncRollbackSnapshotName = restore.RollbackSnapshotName;
                    IsPullRestartPromptOpen = restore.RequiresRestart;
                    PublishStatus($"云同步：已拉取 {snapshot.Name}，重启后生效");
                }
                else
                {
                    SyncSnapshotsErrorText = $"拉取失败：{result.Message}（本机数据未被改动）";
                }
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                IsPullingSync = false;
            }
        }
        else
        {
            var result = await _syncService.DeleteAsync(BuildSyncRequest(snapshot.Name), cancellationToken);
            if (result.IsSuccess)
            {
                var item = SyncSnapshotItems.FirstOrDefault(x => x.Snapshot.Name == snapshot.Name);
                if (item is not null)
                {
                    SyncSnapshotItems.Remove(item);
                    NotifySnapshotCollectionChanged();
                }
            }
            else
            {
                SyncSnapshotsErrorText = $"删除失败：{result.Message}";
            }
        }

        PendingSyncSnapshot = null;
    }

    [RelayCommand]
    private void DismissPullRestartPrompt()
    {
        IsPullRestartPromptOpen = false;
    }

    private void NotifySnapshotCollectionChanged()
    {
        OnPropertyChanged(nameof(HasSyncSnapshots));
        OnPropertyChanged(nameof(ShowSyncSnapshotsError));
        OnPropertyChanged(nameof(ShowSyncSnapshotsEmpty));
    }

    internal void CancelSyncOperations()
    {
        CancellationTokenSourceHelper.CancelAndDispose(ref _syncCancellationTokenSource);
    }
}

/// <summary>「云同步」历史快照行项：展示 + 拉取/删除回调（经父 VM 走服务与确认浮层）。</summary>
public sealed class SyncSnapshotItemViewModel
{
    private readonly MainWindowSettingsViewModel _owner;

    public SyncSnapshotItemViewModel(MainWindowSettingsViewModel owner, SyncSnapshotDto snapshot)
    {
        _owner = owner;
        Snapshot = snapshot;
    }

    public SyncSnapshotDto Snapshot { get; }

    public string Name => Snapshot.Name;

    public string MetaText => $"{Snapshot.UploadedAt:yyyy-MM-dd HH:mm:ss} · {FormatSize(Snapshot.SizeBytes)}";

    public IAsyncRelayCommand PullCommand => new AsyncRelayCommand(() => _owner.RequestPullAsync(Snapshot));

    public IAsyncRelayCommand DeleteCommand => new AsyncRelayCommand(() => _owner.RequestDeleteAsync(Snapshot));

    private static string FormatSize(long bytes) =>
        bytes >= 1024 * 1024 ? $"{bytes / 1024.0 / 1024.0:0.##} MB" : $"{bytes / 1024.0:0.#} KB";
}
