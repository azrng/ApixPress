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
    [NotifyPropertyChangedFor(nameof(SyncSnapshotsEmptyText))]
    private bool isSyncSnapshotsLoaded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSyncSnapshotsError))]
    [NotifyPropertyChangedFor(nameof(ShowSyncSnapshotsEmpty))]
    [NotifyPropertyChangedFor(nameof(IsSyncBusy))]
    private bool isSyncSnapshotsLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSyncSnapshotsError))]
    [NotifyPropertyChangedFor(nameof(ShowSyncSnapshotsEmpty))]
    private string syncSnapshotsErrorText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSyncBusy))]
    private bool isTestingSyncConnection;

    [ObservableProperty]
    private string syncConnectionStatusText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSyncWriting), nameof(IsSyncBusy))]
    private bool isUploadingSync;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSyncWriting), nameof(IsSyncBusy))]
    private bool isChangingSyncSnapshot;

    public bool IsSyncWriting => IsUploadingSync || IsChangingSyncSnapshot;

    public bool IsSyncBusy => IsSyncWriting || IsTestingSyncConnection || IsSyncSnapshotsLoading;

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

    public string SyncSnapshotsEmptyText => IsSyncSnapshotsLoaded
        ? "云端暂无历史快照。"
        : "填写凭据后，点击「刷新」读取云端快照。";

    public bool ShowSyncSnapshotsError => !IsSyncSnapshotsLoading && !string.IsNullOrEmpty(SyncSnapshotsErrorText);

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

    [ObservableProperty]
    private bool syncServerChanged;

    partial void OnSyncEnabledChanged(bool value)
    {
        if (value && !_isApplyingShellSettings)
            SyncServerChanged = false;
        TriggerShellSettingsSave();
    }

    partial void OnSyncUrlChanged(string? oldValue, string newValue)
    {
        if (_isApplyingShellSettings || IsDisposed)
            return;

        // 同站点目录调整保留定时备份。编辑途中地址暂时无效时，也要先暂停以免沿用旧密码。
        if ((SyncEnabled || !string.IsNullOrEmpty(SyncToken))
            && Uri.TryCreate(oldValue, UriKind.Absolute, out var previous) && previous.Host.Length > 0
            && (!Uri.TryCreate(newValue, UriKind.Absolute, out var next)
                || Uri.Compare(previous, next, UriComponents.SchemeAndServer, UriFormat.UriEscaped,
                    StringComparison.OrdinalIgnoreCase) != 0))
        {
            SyncServerChanged = true;
            SyncEnabled = false;
        }

        SyncCredentialsChanged();
    }

    partial void OnSyncUserChanged(string value) => SyncCredentialsChanged();

    partial void OnSyncTokenChanged(string value) => SyncCredentialsChanged();

    private void SyncCredentialsChanged()
    {
        if (_isApplyingShellSettings || IsDisposed)
            return;

        // 输入期间不向新地址发送旧凭据，等用户刷新或重新进入云同步页。
        CancelSyncOperations();
        IsSyncSnapshotsLoading = false;
        IsTestingSyncConnection = false;
        CancelSyncConfirm();
        SyncConfirmMessage = string.Empty;
        SyncConnectionStatusText = string.Empty;
        SyncSnapshotsErrorText = string.Empty;
        SyncSnapshotItems.Clear();
        IsSyncSnapshotsLoaded = false;
        NotifySnapshotCollectionChanged();
        SyncLastAt = string.Empty;
        SyncLastError = string.Empty;
        SyncLastOk = false;
        TriggerShellSettingsSave();
    }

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
        Avalonia.Threading.Dispatcher.UIThread.Post(async () =>
        {
            if (IsDisposed)
                return;

            // 广播到达时可能尚在保存新凭据，只显示与当前表单匹配的已落盘结果。
            var saved = await _appShellSettingsService.LoadAsync(CancellationToken.None);
            if (IsDisposed || saved.Data is not { } current || current.SyncUrl != SyncUrl.Trim()
                || current.SyncUser != SyncUser.Trim() || current.SyncToken != SyncToken
                || string.IsNullOrEmpty(current.SyncLastAt) || current.SyncLastOk != ok)
                return;

            SyncLastAt = current.SyncLastAt;
            SyncLastOk = current.SyncLastOk;
            SyncLastError = current.SyncLastError;
            PublishStatus($"云同步：{message}");
        });
    }

    /// <summary>由 LoadShellSettingsAsync 在 _isApplyingShellSettings 保护下调用：回填凭据与状态。</summary>
    internal void ApplySyncSettings(AppShellSettingsDto settings)
    {
        SyncServerChanged = settings.SyncServerChanged;
        SyncEnabled = settings.SyncEnabled && !SyncServerChanged;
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
        if (!SyncServerChanged && !IsSyncSnapshotsLoaded && !IsSyncBusy && !string.IsNullOrWhiteSpace(SyncUrl)
            && !string.IsNullOrWhiteSpace(SyncUser) && !string.IsNullOrWhiteSpace(SyncToken))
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
        if (IsSyncBusy || IsDisposed)
        {
            return;
        }

        IsTestingSyncConnection = true;
        SyncConnectionStatusText = "正在连接...";
        var cancellationToken = CancellationTokenSourceHelper.Refresh(ref _syncCancellationTokenSource).Token;
        try
        {
            var result = await _syncService.TestConnectionAsync(BuildSyncRequest(), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            SyncConnectionStatusText = result.IsSuccess
                ? "连接成功。"
                : $"连接失败：{result.Message}";
        }
        catch (OperationCanceledException)
        {
            if (!cancellationToken.IsCancellationRequested)
                SyncConnectionStatusText = string.Empty;
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested)
                IsTestingSyncConnection = false;
        }
    }

    [RelayCommand]
    private async Task UploadNowAsync()
    {
        if (IsSyncBusy || IsDisposed)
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
            cancellationToken.ThrowIfCancellationRequested();
            if (result.IsSuccess && result.Data is { } snapshot)
            {
                SyncLastAt = snapshot.UploadedAt.ToString("O");
                SyncLastOk = true;
                SyncLastError = string.Empty;
                TriggerShellSettingsSave();
                SyncSnapshotItems.Insert(0, new SyncSnapshotItemViewModel(this, snapshot));
                SyncSnapshotsErrorText = string.Empty;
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
            if (!cancellationToken.IsCancellationRequested)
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
        if (IsSyncBusy || IsDisposed)
        {
            return;
        }

        CancelSyncConfirm();
        IsSyncSnapshotsLoading = true;
        SyncSnapshotsErrorText = string.Empty;
        var cancellationToken = CancellationTokenSourceHelper.Refresh(ref _syncCancellationTokenSource).Token;
        try
        {
            var result = await _syncService.ListAsync(BuildSyncRequest(), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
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
            if (!cancellationToken.IsCancellationRequested)
            {
                IsSyncSnapshotsLoading = false;
                NotifySnapshotCollectionChanged();
            }
        }
    }

    private bool CanActOnSnapshot(SyncSnapshotDto snapshot) =>
        !IsDisposed && !IsSyncBusy && SyncSnapshotItems.Any(item => ReferenceEquals(item.Snapshot, snapshot));

    /// <summary>快照行「拉取」入口：进入卡片内确认浮层（不直接执行）。</summary>
    internal Task RequestPullAsync(SyncSnapshotDto snapshot)
    {
        if (!CanActOnSnapshot(snapshot))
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
        if (!CanActOnSnapshot(snapshot))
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
        if (!IsSyncConfirmOpen || PendingSyncSnapshot is not { } snapshot || !CanActOnSnapshot(snapshot))
        {
            return;
        }

        CancelSyncConfirm();
        SyncSnapshotsErrorText = string.Empty;
        if (IsSyncConfirmPull && string.IsNullOrWhiteSpace(SyncBackupKey))
        {
            SyncSnapshotsErrorText = "拉取前请先设置备份口令。";
            return;
        }

        IsChangingSyncSnapshot = true;
        var cancellationToken = CancellationTokenSourceHelper.Refresh(ref _syncCancellationTokenSource).Token;
        try
        {
            if (IsSyncConfirmPull)
            {
                var result = await _syncService.PullAsync(BuildSyncRequest(snapshot.Name), cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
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
                return;
            }

            var resultDelete = await _syncService.DeleteAsync(BuildSyncRequest(snapshot.Name), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (resultDelete.IsSuccess)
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
                SyncSnapshotsErrorText = $"删除失败：{resultDelete.Message}";
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            IsChangingSyncSnapshot = false;
        }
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
