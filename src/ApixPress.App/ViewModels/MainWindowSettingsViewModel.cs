using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ApixPress.App.Helpers;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;
using ApixPress.App.ViewModels.Base;

namespace ApixPress.App.ViewModels;

public sealed partial class MainWindowSettingsViewModel : ViewModelBase
{
    private const string GeneralSection = "general";
    private const string ProxySection = "proxy";
    private const string StorageSection = "storage";
    private const string FeedbackSection = "feedback";
    private const string AboutSection = "about";

    // 更新就绪后到关窗的停留时间：给用户看到“即将自动重启”的缓冲，避免窗口瞬间消失又被当成异常退出
    private const int UpdateRestartDelayMilliseconds = 1500;

    private readonly IAppShellSettingsService _appShellSettingsService;
    private readonly IApplicationUpdateService _applicationUpdateService;
    private readonly IApplicationRestartService _applicationRestartService;
    private readonly IWindowHostService _windowHostService;
    private readonly IFilePickerService _filePickerService;
    private readonly ISystemDataService _systemDataService;
    private readonly IAccentPaletteService _accentPaletteService;
    private readonly IFeedbackReportService _feedbackReportService;
    private readonly IClipboardService _clipboardService;
    private readonly ISyncService _syncService;
    private readonly Action<string> _setStatusMessage;
    private readonly Action _notifyShellState;
    private readonly Action _clearSystemDataViews;
    private readonly SemaphoreSlim _shellSettingsSaveSemaphore = new(1, 1);
    private CancellationTokenSource? _shellSettingsSaveCancellationTokenSource;
    private bool _initialized;
    private string _savedStorageDirectory = string.Empty;
    private bool _isApplyingShellSettings;

    public MainWindowSettingsViewModel(
        IAppShellSettingsService appShellSettingsService,
        IApplicationUpdateService applicationUpdateService,
        IApplicationRestartService applicationRestartService,
        IWindowHostService windowHostService,
        IFilePickerService filePickerService,
        ISystemDataService systemDataService,
        IAccentPaletteService accentPaletteService,
        IFeedbackReportService feedbackReportService,
        IClipboardService clipboardService,
        ISyncService syncService,
        string currentAppVersion,
        Action<string> setStatusMessage,
        Action notifyShellState,
        Action clearSystemDataViews)
    {
        _appShellSettingsService = appShellSettingsService;
        _applicationUpdateService = applicationUpdateService;
        _applicationRestartService = applicationRestartService;
        _windowHostService = windowHostService;
        _filePickerService = filePickerService;
        _systemDataService = systemDataService;
        _accentPaletteService = accentPaletteService;
        Appearance = new AppAppearanceSettingsViewModel(
            new AppShellSettingsDto(),
            (skin, accent) => _accentPaletteService.ApplySkin(skin.Id, accent),
            SaveAppearanceAsync);
        var backgroundStore = new Services.Implementations.BackgroundImageStore();
        Appearance.BackgroundSettings = new BackgroundSettingsViewModel(
            async () =>
            {
                var files = await _filePickerService.PickOpenFilesAsync("选择背景图片", false);
                return files?.FirstOrDefault() is { } file ? await backgroundStore.ImportAsync(file.Path) : null;
            },
            async id => await backgroundStore.LoadAsync(id),
            async (id, overlay, showOnAdditionalPages) => (await _appShellSettingsService.UpdateAsync(
                current => current with
                {
                    BackgroundImageFileName = id,
                    BackgroundOverlayPercent = overlay,
                    BackgroundOnAdditionalPages = showOnAdditionalPages
                }, CancellationToken.None)).IsSuccess,
            backgroundStore.DeleteManaged,
            Services.Implementations.BackgroundImageStore.Presets);
        RequestProxy = new RequestProxySettingsViewModel(appShellSettingsService);
        _feedbackReportService = feedbackReportService;
        _clipboardService = clipboardService;
        _syncService = syncService;
        _setStatusMessage = setStatusMessage;
        _notifyShellState = notifyShellState;
        _clearSystemDataViews = clearSystemDataViews;
        CurrentAppVersion = currentAppVersion;
        FeedbackIssuesUrl = _feedbackReportService.IssuesUrl;
        UpdateChannelName = _applicationUpdateService.ChannelName;
        AboutUpdateStatus = _applicationUpdateService.IsConfigured
            ? $"当前通过 {UpdateChannelName} 检查更新。"
            : "尚未配置更新源，请先补充 appsettings.json 中的 Update 节点。";
        // 上次会话下载完但还没装的更新包：进入设置界面即可看到「重启安装」
        if (_applicationUpdateService.TryReadPendingUpdate(currentAppVersion) is { } pendingUpdate)
        {
            NotifyUpdatePackageStaged(pendingUpdate);
        }
    }

    public AppAppearanceSettingsViewModel Appearance { get; }

    public RequestProxySettingsViewModel RequestProxy { get; }

    private string _skinId = "classic-dark";

    public string CurrentAppVersion { get; }

    public string UpdateChannelName { get; }

    /// <summary>自定义更新渠道只展示名称，避免将用户引向无关发布页。</summary>
    public bool IsGitHubReleaseChannel => string.Equals(UpdateChannelName, "GitHub Releases", StringComparison.OrdinalIgnoreCase);

    public bool ShowGeneralSettingsSection => CurrentSettingsSection == GeneralSection;

    public bool ShowProxySettingsSection => CurrentSettingsSection == ProxySection;

    public bool ShowStorageSettingsSection => CurrentSettingsSection == StorageSection;

    public bool ShowFeedbackSettingsSection => CurrentSettingsSection == FeedbackSection;

    public bool ShowAboutSettingsSection => CurrentSettingsSection == AboutSection;

    public string CurrentSettingsTitle => CurrentSettingsSection switch
    {
        ProxySection => "网络代理",
        StorageSection => "存储",
        FeedbackSection => "反馈",
        AboutSection => "关于",
        SyncSection => "云同步",
        _ => "通用"
    };

    public string CurrentSettingsSubtitle => CurrentSettingsSection switch
    {
        ProxySection => "适用于调试请求和通过 URL 导入 OpenAPI 文档。",
        StorageSection => "设置数据库保存目录，并管理本地系统数据。",
        FeedbackSection => "生成诊断报告文本，粘贴到 GitHub Issue 反馈问题。",
        AboutSection => "查看版本信息和更新状态。",
        SyncSection => "把项目数据加密备份到你的 WebDAV 网盘，可随时拉回覆盖本机。",
        _ => "设置会自动保存到用户数据目录，并在后续请求中生效。"
    };

    public string CheckForUpdatesButtonText => IsUpdating
        ? "更新中..."
        : IsCheckingForUpdates ? "检查中..." : "检查更新";

    public string ClearSystemDataButtonText => IsClearingSystemData ? "清空中..." : "一键清空系统数据";

    public string DefaultStorageDirectoryPath => AppStoragePaths.DefaultStorageDirectory;

    public string EffectiveStorageDirectoryPath => string.IsNullOrWhiteSpace(StorageDirectoryPath)
        ? DefaultStorageDirectoryPath
        : AppStoragePaths.ResolveStorageDirectory(StorageDirectoryPath);

    public string StorageDirectoryModeText => string.IsNullOrWhiteSpace(StorageDirectoryPath)
        ? "当前使用默认存储目录"
        : "当前使用自定义存储目录";

    [ObservableProperty]
    private string currentSettingsSection = GeneralSection;

    [ObservableProperty]
    private decimal requestTimeoutMilliseconds = 30000;

    [ObservableProperty]
    private bool validateSslCertificate = true;

    [ObservableProperty]
    private bool autoFollowRedirects = true;

    [ObservableProperty]
    private bool sendNoCacheHeader;

    /// <summary>强调色预设标识（teal/blue/purple，T123 外观小节）。</summary>
    [ObservableProperty]
    private string accentTheme = "teal";

    public bool IsTealAccent => string.Equals(AccentTheme, "teal", StringComparison.OrdinalIgnoreCase);

    public bool IsBlueAccent => string.Equals(AccentTheme, "blue", StringComparison.OrdinalIgnoreCase);

    public bool IsPurpleAccent => string.Equals(AccentTheme, "purple", StringComparison.OrdinalIgnoreCase);

    partial void OnAccentThemeChanged(string value)
    {
        // 应用与保存同一入口：启动加载（_isApplyingShellSettings=true）时只应用不落盘
        if (!_isApplyingShellSettings && Appearance.SelectedSkin is { } skin)
            _accentPaletteService.ApplySkin(skin.Id, value);
        OnPropertyChanged(nameof(IsTealAccent));
        OnPropertyChanged(nameof(IsBlueAccent));
        OnPropertyChanged(nameof(IsPurpleAccent));
        TriggerShellSettingsSave();
    }

    [ObservableProperty]
    private string generalSettingsSaveStatus = "设置会自动保存到用户数据目录。";

    [ObservableProperty]
    private string storageDirectoryPath = string.Empty;

    [ObservableProperty]
    private string storageSettingsSaveStatus = "数据库目录修改后将在下次启动时生效。";

    [ObservableProperty]
    private string clearSystemDataStatus = "清空后会删除所有项目、接口、用例、环境与请求历史数据，应用会回到空项目状态。";

    [ObservableProperty]
    private bool isClearSystemDataConfirmDialogOpen;

    [ObservableProperty]
    private bool isSystemDataRestartPromptOpen;

    [ObservableProperty]
    private bool isClearingSystemData;

    [ObservableProperty]
    private bool isRestartingApplication;

    [ObservableProperty]
    private bool isCheckingForUpdates;

    [ObservableProperty]
    private string aboutUpdateStatus = "尚未检查更新。";

    [ObservableProperty]
    private string lastUpdateCheckText = "尚未检查";

    [ObservableProperty]
    private string latestAvailableVersion = "尚未检查";

    [ObservableProperty]
    private bool isUpdating;

    [ObservableProperty]
    private double updateProgressPercent;

    [ObservableProperty]
    private bool isUpdateProgressIndeterminate;

    [ObservableProperty]
    private string updateStageText = string.Empty;

    /// <summary>反馈报告脱敏开关（隐藏项目名与绝对路径，T142）。</summary>
    [ObservableProperty]
    private bool feedbackMaskNames = true;

    /// <summary>反馈报告是否附带最近日志尾部（T142）。</summary>
    [ObservableProperty]
    private bool feedbackIncludeLogs = true;

    /// <summary>生成的 Markdown 反馈报告全文（只读展示，可编辑副本由用户复制后自行修改）。</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CopyFeedbackReportCommand), nameof(SaveFeedbackReportFileCommand))]
    private string feedbackReportText = string.Empty;

    [ObservableProperty]
    private string feedbackStatusText = "报告在打开本页时自动生成。";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CopyFeedbackReportCommand), nameof(SaveFeedbackReportFileCommand))]
    private bool isBuildingFeedbackReport;

    /// <summary>GitHub 反馈地址（服务配置，用于按钮提示与打开）。</summary>
    [ObservableProperty]
    private string feedbackIssuesUrl = string.Empty;

    private string _feedbackSuggestedFileName = "apixpress-feedback.md";

    partial void OnFeedbackMaskNamesChanged(bool value) => FeedbackOptionsChanged();

    partial void OnFeedbackIncludeLogsChanged(bool value) => FeedbackOptionsChanged();

    private void FeedbackOptionsChanged()
    {
        if (_isApplyingShellSettings || IsDisposed)
            return;

        TriggerShellSettingsSave();
        if (ShowFeedbackSettingsSection || IsBuildingFeedbackReport || FeedbackReportText.Length > 0)
            _ = RefreshFeedbackReportAsync();
    }

    public string FeedbackReportActionButtonText => IsBuildingFeedbackReport ? "生成中..." : "刷新";

    partial void OnIsBuildingFeedbackReportChanged(bool value)
    {
        OnPropertyChanged(nameof(FeedbackReportActionButtonText));
        RefreshFeedbackReportCommand.NotifyCanExecuteChanged();
    }

    private CancellationTokenSource? _updateCancellationTokenSource;
    private CancellationTokenSource? _feedbackReportCancellationTokenSource;

    protected override void DisposeManaged()
    {
        Appearance.BackgroundSettings?.Dispose();
        CancellationTokenSourceHelper.CancelAndDispose(ref _shellSettingsSaveCancellationTokenSource);
        CancellationTokenSourceHelper.CancelAndDispose(ref _updateCancellationTokenSource);
        CancellationTokenSourceHelper.CancelAndDispose(ref _feedbackReportCancellationTokenSource);
        CancelSyncOperations();
    }

    public async Task InitializeAsync()
    {
        if (_initialized || IsDisposed)
        {
            return;
        }

        _initialized = true;
        await LoadShellSettingsAsync();
    }

    public void SelectGeneralSection()
    {
        if (IsDisposed)
        {
            return;
        }

        CurrentSettingsSection = GeneralSection;
    }

    public void SelectStorageSection()
    {
        if (IsDisposed)
        {
            return;
        }

        CurrentSettingsSection = StorageSection;
    }

    partial void OnCurrentSettingsSectionChanged(string value)
    {
        OnPropertyChanged(nameof(ShowGeneralSettingsSection));
        OnPropertyChanged(nameof(ShowProxySettingsSection));
        OnPropertyChanged(nameof(ShowStorageSettingsSection));
        OnPropertyChanged(nameof(ShowFeedbackSettingsSection));
        OnPropertyChanged(nameof(ShowAboutSettingsSection));
        OnPropertyChanged(nameof(ShowSyncSettingsSection));
        OnPropertyChanged(nameof(CurrentSettingsTitle));
        OnPropertyChanged(nameof(CurrentSettingsSubtitle));
        _notifyShellState();
    }

    partial void OnRequestTimeoutMillisecondsChanged(decimal value)
    {
        TriggerShellSettingsSave();
    }

    partial void OnValidateSslCertificateChanged(bool value)
    {
        TriggerShellSettingsSave();
    }

    partial void OnAutoFollowRedirectsChanged(bool value)
    {
        TriggerShellSettingsSave();
    }

    partial void OnSendNoCacheHeaderChanged(bool value)
    {
        TriggerShellSettingsSave();
    }

    partial void OnStorageDirectoryPathChanged(string value)
    {
        OnPropertyChanged(nameof(EffectiveStorageDirectoryPath));
        OnPropertyChanged(nameof(StorageDirectoryModeText));
        if (!_isApplyingShellSettings)
            StorageSettingsSaveStatus = value == _savedStorageDirectory
                ? "数据库目录未更改。"
                : "正在保存数据库目录…";
        TriggerShellSettingsSave();
    }

    partial void OnIsCheckingForUpdatesChanged(bool value)
    {
        CheckForUpdatesCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CheckForUpdatesButtonText));
        InstallPendingUpdateCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsUpdatingChanged(bool value)
    {
        CheckForUpdatesCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CheckForUpdatesButtonText));
        OnPropertyChanged(nameof(ShowCancelUpdateButton));
        OnPropertyChanged(nameof(InstallPendingUpdateButtonText));
        CancelUpdateCommand.NotifyCanExecuteChanged();
        InstallPendingUpdateCommand.NotifyCanExecuteChanged();
    }

    /// <summary>已下载完成、等待安装（下次启动或点「重启安装」）的目标版本；空串表示无待安装更新。</summary>
    [ObservableProperty]
    private string pendingUpdateVersion = string.Empty;

    public bool HasPendingUpdate => !string.IsNullOrEmpty(PendingUpdateVersion);

    partial void OnPendingUpdateVersionChanged(string value)
    {
        OnPropertyChanged(nameof(HasPendingUpdate));
        OnPropertyChanged(nameof(ShowCancelUpdateButton));
        CancelUpdateCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(InstallPendingUpdateButtonText));
        InstallPendingUpdateCommand.NotifyCanExecuteChanged();
    }

    public bool ShowCancelUpdateButton => IsUpdating && !HasPendingUpdate;

    public string InstallPendingUpdateButtonText => IsUpdating ? "正在重启…" : "重启安装";

    /// <summary>
    /// 刷新「已下载待安装」状态：启动后台下载完成、初始化发现有效登记或安装失败回退时调用。
    /// 只更新展示属性，不清除登记（登记失效由服务层校验负责）。
    /// </summary>
    private void NotifyUpdatePackageStaged(AppUpdateStagedPackageDto stagedPackage)
    {
        if (IsDisposed)
        {
            return;
        }

        PendingUpdateVersion = stagedPackage.TargetVersion;
        LatestAvailableVersion = stagedPackage.TargetVersion;
        AboutUpdateStatus = $"新版本 {stagedPackage.TargetVersion} 更新包已就绪，下次启动自动安装，也可点击「重启安装」立即更新。";
    }

    /// <summary>手动安装已登记的更新包：立即应用脚本并关窗，脚本覆盖安装目录后自动重启新版本。</summary>
    [RelayCommand(CanExecute = nameof(CanInstallPendingUpdate))]
    private async Task InstallPendingUpdateAsync()
    {
        if (!CanInstallPendingUpdate())
        {
            return;
        }

        var pending = _applicationUpdateService.TryReadPendingUpdate(CurrentAppVersion);
        if (pending is null)
        {
            PendingUpdateVersion = string.Empty;
            const string invalidMessage = "待安装更新包已失效，请重新检查更新。";
            AboutUpdateStatus = invalidMessage;
            PublishStatus(invalidMessage);
            return;
        }

        IsUpdating = true;
        IsUpdateProgressIndeterminate = true;
        UpdateStageText = "正在应用更新...";
        try
        {
            if (!_applicationUpdateService.TryApplyPendingUpdate(pending))
            {
                const string failedMessage = "启动更新脚本失败，更新包已保留，下次启动时会再次尝试安装。";
                UpdateStageText = string.Empty;
                IsUpdateProgressIndeterminate = false;
                AboutUpdateStatus = failedMessage;
                PublishStatus(failedMessage);
                return;
            }

            var readyMessage = $"更新已就绪（{pending.TargetVersion}），即将退出并自动重启...";
            UpdateStageText = readyMessage;
            AboutUpdateStatus = readyMessage;
            PublishStatus(readyMessage);

            await Task.Delay(UpdateRestartDelayMilliseconds, CancellationToken.None);
        }
        finally
        {
            IsUpdating = false;
            IsUpdateProgressIndeterminate = false;
        }

        // 主窗口会同步拦截更新期间的关窗，脚本启动成功后须先解除保护再退出。
        _windowHostService.MainWindow?.Close();
    }

    private bool CanInstallPendingUpdate() =>
        HasPendingUpdate && !IsUpdating && !IsCheckingForUpdates && !IsRestartingApplication && !IsDisposed;

    partial void OnIsClearingSystemDataChanged(bool value)
    {
        OnPropertyChanged(nameof(ClearSystemDataButtonText));
    }

    partial void OnIsRestartingApplicationChanged(bool value)
    {
        OnPropertyChanged(nameof(RestartApplicationButtonText));
        InstallPendingUpdateCommand.NotifyCanExecuteChanged();
    }

    public string RestartApplicationButtonText => IsRestartingApplication ? "重启中..." : "立即重启";

    [RelayCommand]
    private void ShowGeneralSettings()
    {
        SelectGeneralSection();
    }

    [RelayCommand]
    private void ShowProxySettings()
    {
        if (!IsDisposed)
        {
            CurrentSettingsSection = ProxySection;
        }
    }

    /// <summary>外观小节的强调色色块点击（T123）：切预设并触发自动保存。</summary>
    [RelayCommand]
    private void SelectAccentTheme(string? theme)
    {
        if (!string.IsNullOrWhiteSpace(theme))
        {
            AccentTheme = theme;
        }
    }

    [RelayCommand]
    private void ShowStorageSettings()
    {
        SelectStorageSection();
    }

    [RelayCommand]
    private void ShowAboutSettings()
    {
        CurrentSettingsSection = AboutSection;
    }

    [RelayCommand]
    private void ShowFeedbackSettings()
    {
        if (IsDisposed)
        {
            return;
        }

        CurrentSettingsSection = FeedbackSection;
        // 进入本页时自动刷新一次：报告内容（环境/设置/日志）以打开时刻为准
        if (!IsBuildingFeedbackReport)
        {
            _ = RefreshFeedbackReportAsync();
        }
    }

    [RelayCommand(CanExecute = nameof(CanRefreshFeedbackReport))]
    private async Task RefreshFeedbackReportAsync()
    {
        if (IsDisposed)
        {
            return;
        }

        // 先撤下旧报告，再生成新内容，避免切换脱敏选项后仍能导出原文。
        var cancellationToken = CancellationTokenSourceHelper.Refresh(ref _feedbackReportCancellationTokenSource).Token;
        IsBuildingFeedbackReport = true;
        FeedbackReportText = string.Empty;
        FeedbackStatusText = "正在生成反馈报告…";
        try
        {
            var result = await _feedbackReportService.BuildReportAsync(
                CurrentAppVersion,
                new FeedbackReportOptionsDto
                {
                    MaskNames = FeedbackMaskNames,
                    IncludeLogs = FeedbackIncludeLogs
                },
                cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (result.IsSuccess && result.Data is { } report)
            {
                FeedbackReportText = report.Markdown;
                _feedbackSuggestedFileName = report.SuggestedFileName;
                FeedbackStatusText = FeedbackMaskNames
                    ? $"已生成 {DateTime.Now:HH:mm:ss}，项目与文件名称已替换。"
                    : $"已生成 {DateTime.Now:HH:mm:ss}。";
            }
            else
            {
                FeedbackStatusText = result.Message;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (!cancellationToken.IsCancellationRequested)
                FeedbackStatusText = $"生成反馈报告失败：{exception.Message}";
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested)
                IsBuildingFeedbackReport = false;
        }
    }

    private bool CanRefreshFeedbackReport() => !IsBuildingFeedbackReport;

    private bool CanExportFeedbackReport() =>
        !IsDisposed && !IsBuildingFeedbackReport && !string.IsNullOrEmpty(FeedbackReportText);

    [RelayCommand(CanExecute = nameof(CanExportFeedbackReport))]
    private async Task CopyFeedbackReportAsync()
    {
        if (!CanExportFeedbackReport())
        {
            return;
        }

        var source = _feedbackReportCancellationTokenSource;
        var copied = await _clipboardService.CopyTextAsync(FeedbackReportText, CancellationToken.None);
        if (source != _feedbackReportCancellationTokenSource)
            return;
        FeedbackStatusText = copied
            ? $"已复制反馈内容 {DateTime.Now:HH:mm:ss}，粘贴到 GitHub Issue 即可。"
            : "复制失败，剪贴板不可用。";
    }

    [RelayCommand(CanExecute = nameof(CanExportFeedbackReport))]
    private async Task SaveFeedbackReportFileAsync()
    {
        if (!CanExportFeedbackReport())
        {
            return;
        }

        var source = _feedbackReportCancellationTokenSource;
        var filePath = await _filePickerService.SaveFeedbackReportFileAsync(
            _feedbackSuggestedFileName, CancellationToken.None);
        if (string.IsNullOrWhiteSpace(filePath) || source != _feedbackReportCancellationTokenSource || !CanExportFeedbackReport())
        {
            return;
        }

        var result = await _feedbackReportService.SaveReportAsync(filePath, FeedbackReportText, CancellationToken.None);
        if (source != _feedbackReportCancellationTokenSource)
            return;
        FeedbackStatusText = result.IsSuccess
            ? $"已保存到 {filePath}"
            : result.Message;
    }

    [RelayCommand]
    private void OpenFeedbackIssues()
    {
        if (IsDisposed)
        {
            return;
        }

        var result = _feedbackReportService.OpenIssuesPage();
        if (!result.IsSuccess)
        {
            FeedbackStatusText = result.Message;
        }
    }

    [RelayCommand]
    private void OpenFeedbackLogDirectory()
    {
        if (IsDisposed)
        {
            return;
        }

        var result = _feedbackReportService.OpenLogDirectory();
        if (!result.IsSuccess)
        {
            FeedbackStatusText = result.Message;
        }
    }

    [RelayCommand]
    private async Task ChooseStorageDirectoryAsync()
    {
        if (IsDisposed)
        {
            return;
        }

        var directory = await _filePickerService.PickStorageDirectoryAsync(CancellationToken.None);
        if (string.IsNullOrWhiteSpace(directory))
        {
            StorageSettingsSaveStatus = "未选择目录，当前数据库存储设置保持不变。";
            return;
        }

        StorageDirectoryPath = directory;
        PublishStatus("已更新数据库存储目录，下次启动后生效。");
    }

    [RelayCommand]
    private void ResetStorageDirectory()
    {
        if (IsDisposed)
        {
            return;
        }

        StorageDirectoryPath = string.Empty;
        PublishStatus("已恢复默认数据库存储目录。");
    }

    [RelayCommand]
    private void RequestClearSystemData()
    {
        if (IsDisposed)
        {
            return;
        }

        IsClearSystemDataConfirmDialogOpen = true;
    }

    [RelayCommand]
    private void CancelClearSystemData()
    {
        if (IsDisposed || IsClearingSystemData)
        {
            return;
        }

        IsClearSystemDataConfirmDialogOpen = false;
        ClearSystemDataStatus = "已取消清空系统数据。";
    }

    [RelayCommand]
    private async Task ConfirmClearSystemDataAsync()
    {
        if (IsDisposed || IsClearingSystemData)
        {
            return;
        }

        IsClearingSystemData = true;
        ClearSystemDataStatus = "正在清空所有系统数据...";

        try
        {
            var result = await _systemDataService.ClearAllAsync(CancellationToken.None);
            if (!result.IsSuccess)
            {
                var failedMessage = $"清空系统数据失败：{result.Message}";
                ClearSystemDataStatus = failedMessage;
                PublishStatus(failedMessage);
                return;
            }

            _clearSystemDataViews();
            IsClearSystemDataConfirmDialogOpen = false;
            IsSystemDataRestartPromptOpen = true;
            var successMessage = "已清空所有系统数据，建议重启应用以释放全部运行状态。";
            ClearSystemDataStatus = successMessage;
            PublishStatus(successMessage);
        }
        finally
        {
            IsClearingSystemData = false;
        }
    }

    [RelayCommand]
    private void DismissSystemDataRestartPrompt()
    {
        if (IsDisposed || IsRestartingApplication)
        {
            return;
        }

        IsSystemDataRestartPromptOpen = false;
        PublishStatus("已稍后重启，系统数据已清空。");
    }

    [RelayCommand]
    private async Task RestartApplicationAsync()
    {
        if (IsDisposed || IsRestartingApplication)
        {
            return;
        }

        IsRestartingApplication = true;
        PublishStatus("正在重启 ApixPress...");

        try
        {
            var result = await _applicationRestartService.RestartAsync(CancellationToken.None);
            if (!result.IsSuccess)
            {
                var failedMessage = $"重启失败：{result.Message}";
                PublishStatus(failedMessage);
                ClearSystemDataStatus = failedMessage;
                return;
            }

            _windowHostService.MainWindow?.Close();
        }
        finally
        {
            IsRestartingApplication = false;
        }
    }

    /// <summary>启动时沿用设置中心的检查和下载状态，下载完成后仅登记，等待用户重启。</summary>
    internal async Task CheckStartupUpdateAsync(Action<string, string> notify)
    {
        if (!_applicationUpdateService.IsConfigured)
            return;

        try
        {
            await CheckAndPrepareUpdateAsync(notify);
        }
        catch (Exception)
        {
            // 启动检查不能打断主窗口初始化，失败后仍允许手动重试。
            if (!IsDisposed)
                AboutUpdateStatus = "后台更新未完成，请重新检查更新。";
        }
    }

    private bool CanCheckForUpdates() => !IsCheckingForUpdates && !IsUpdating && !IsDisposed;

    /// <summary>手动检查更新，已有就绪包时保留「重启安装」入口。</summary>
    [RelayCommand(CanExecute = nameof(CanCheckForUpdates))]
    private Task CheckForUpdatesAsync() => CheckAndPrepareUpdateAsync(startupNotification: null);

    private async Task CheckAndPrepareUpdateAsync(Action<string, string>? startupNotification)
    {
        // 两个入口都在界面线程进入，首次等待前占用检查状态，直到下载、登记或安装结束。
        if (!CanCheckForUpdates())
            return;

        void ShowStatus(string message)
        {
            AboutUpdateStatus = message;
            if (startupNotification is null)
                PublishStatus(message);
        }

        IsCheckingForUpdates = true;
        try
        {
            if (_applicationUpdateService.TryReadPendingUpdate(CurrentAppVersion) is { } pending)
            {
                NotifyUpdatePackageStaged(pending);
                return;
            }

            PendingUpdateVersion = string.Empty;
            if (!_applicationUpdateService.IsConfigured)
            {
                ShowStatus("尚未配置更新源，请先补充 appsettings.json 中的 Update 节点。");
                return;
            }

            ShowStatus($"正在检查 {UpdateChannelName} 更新...");
            var checkResult = await _applicationUpdateService.CheckForUpdatesAsync(CurrentAppVersion, CancellationToken.None);
            if (IsDisposed)
                return;

            LastUpdateCheckText = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            if (!checkResult.IsSuccess || checkResult.Data is not { } updateInfo)
            {
                ShowStatus(WithManualDownloadHint($"检查更新失败：{checkResult.Message}"));
                return;
            }

            LatestAvailableVersion = updateInfo.LatestVersion;
            if (!updateInfo.HasUpdate)
            {
                ShowStatus($"当前已是最新版本 {updateInfo.CurrentVersion}。");
                return;
            }

            ShowStatus($"发现新版本 {updateInfo.LatestVersion}，开始下载更新包...");
            startupNotification?.Invoke("发现新版本",
                $"正在后台下载 ApixPress {updateInfo.LatestVersion} 更新包，完成后将在下次启动时自动安装。");
            await RunUpdateFlowAsync(updateInfo, startupNotification);
        }
        finally
        {
            IsCheckingForUpdates = false;
        }
    }

    private async Task RunUpdateFlowAsync(AppUpdateCheckResultDto updateInfo, Action<string, string>? startupNotification)
    {
        IsUpdating = true;
        UpdateStageText = "正在下载更新包...";
        UpdateProgressPercent = 0;
        IsUpdateProgressIndeterminate = false;
        CancellationTokenSourceHelper.CancelAndDispose(ref _updateCancellationTokenSource);
        var source = new CancellationTokenSource();
        _updateCancellationTokenSource = source;
        var cancellationToken = source.Token;
        var progress = new Progress<AppUpdateProgressDto>(value =>
        {
            // 已排队的进度回调不能覆盖后续任务的状态。
            if (_updateCancellationTokenSource == source && !IsDisposed && IsUpdating)
                ApplyUpdateProgress(value);
        });

        try
        {
            var prepared = await _applicationUpdateService.PrepareUpdatePackageAsync(updateInfo, progress, cancellationToken);
            if (IsDisposed)
                return;

            if (cancellationToken.IsCancellationRequested)
            {
                ReportUpdateAborted("已取消更新。");
                return;
            }

            if (startupNotification is not null)
            {
                if (!prepared.IsSuccess || prepared.Data is null)
                {
                    AboutUpdateStatus = WithManualDownloadHint($"自动下载未成功（{prepared.Message}）");
                    startupNotification("更新下载失败", AboutUpdateStatus);
                    return;
                }

                _applicationUpdateService.WritePendingUpdate(prepared.Data);
                NotifyUpdatePackageStaged(prepared.Data);
                startupNotification("更新包已就绪", AboutUpdateStatus);
                return;
            }

            if (!prepared.IsSuccess || prepared.Data is null)
            {
                ReportUpdateAborted(WithManualDownloadHint(prepared.Message));
                return;
            }

            var applyingMessage = "更新包已就绪，正在应用更新...";
            UpdateStageText = applyingMessage;
            AboutUpdateStatus = applyingMessage;
            PublishStatus(applyingMessage);

            var applied = await _applicationUpdateService.ApplyStagedUpdateAsync(prepared.Data, cancellationToken);
            if (!applied.IsSuccess)
            {
                ReportUpdateAborted(applied.Message);
                return;
            }

            // 脚本已启动，更新进入不可取消阶段；取消按钮随 IsUpdating 复位而禁用
            IsUpdating = false;

            var readyMessage = $"更新已就绪（{updateInfo.LatestVersion}），即将退出并自动重启...";
            UpdateStageText = readyMessage;
            AboutUpdateStatus = readyMessage;
            PublishStatus(readyMessage);

            // 短暂停留让用户看到完成状态：窗口瞬间消失会再次造成“程序消失”的错觉
            await Task.Delay(UpdateRestartDelayMilliseconds, CancellationToken.None);
            _windowHostService.MainWindow?.Close();
        }
        finally
        {
            IsUpdating = false;
            CancellationTokenSourceHelper.CancelAndDispose(ref _updateCancellationTokenSource);
        }
    }

    /// <summary>取消进行中的更新：中断下载并让服务端清理临时工作区。</summary>
    [RelayCommand(CanExecute = nameof(CanCancelUpdate))]
    private void CancelUpdate()
    {
        _updateCancellationTokenSource?.Cancel();
    }

    private bool CanCancelUpdate() => ShowCancelUpdateButton && !IsDisposed;

    /// <summary>更新流程中止时区分“用户取消”与“真实失败”，避免把主动取消当错误弹给用户。</summary>
    private string WithManualDownloadHint(string message) => IsGitHubReleaseChannel
        ? $"{message.TrimEnd('。')}。请在“设置 → 关于”中点击 GitHub Releases 手动下载。"
        : message;

    private void ReportUpdateAborted(string serviceMessage)
    {
        var isCancelled = _updateCancellationTokenSource is { IsCancellationRequested: true };
        var message = isCancelled ? "已取消更新。" : serviceMessage;
        UpdateStageText = string.Empty;
        UpdateProgressPercent = 0;
        AboutUpdateStatus = message;
        PublishStatus(message);
    }

    private void ApplyUpdateProgress(AppUpdateProgressDto progress)
    {
        if (progress.Stage != AppUpdateProgressStage.Downloading)
        {
            IsUpdateProgressIndeterminate = false;
            UpdateStageText = progress.Stage switch
            {
                AppUpdateProgressStage.Verifying => "校验安装包哈希...",
                AppUpdateProgressStage.Extracting => "解压安装包...",
                _ => "正在准备更新..."
            };
            return;
        }

        if (progress.TotalBytes is { } totalBytes and > 0)
        {
            IsUpdateProgressIndeterminate = false;
            var percent = Math.Round(progress.ReceivedBytes * 100.0 / totalBytes, 1);
            UpdateProgressPercent = percent;
            UpdateStageText = $"下载更新包 {percent:0.0}%（{FormatMegabytes(progress.ReceivedBytes)}/{FormatMegabytes(totalBytes)}）";
            return;
        }

        // 服务端未返回 Content-Length：进度条退化为不确定态，只展示已下载量
        IsUpdateProgressIndeterminate = true;
        UpdateStageText = $"下载更新包 {FormatMegabytes(progress.ReceivedBytes)}";
    }

    private static string FormatMegabytes(long bytes)
    {
        return $"{bytes / 1024.0 / 1024.0:0.0} MB";
    }

    private async Task LoadShellSettingsAsync()
    {
        _isApplyingShellSettings = true;
        try
        {
            var result = await _appShellSettingsService.LoadAsync(CancellationToken.None);
            var settings = result.Data ?? new AppShellSettingsDto();
            RequestProxy.Load(settings);

            _skinId = settings.SkinId;
            _savedStorageDirectory = settings.StorageDirectoryPath;
            StorageDirectoryPath = settings.StorageDirectoryPath;
            RequestTimeoutMilliseconds = settings.RequestTimeoutMilliseconds;
            ValidateSslCertificate = settings.ValidateSslCertificate;
            AutoFollowRedirects = settings.AutoFollowRedirects;
            SendNoCacheHeader = settings.SendNoCacheHeader;
            AccentTheme = string.IsNullOrWhiteSpace(settings.AccentTheme)
                ? "teal"
                : settings.AccentTheme;
            Appearance.Load(settings);
            if (Appearance.BackgroundSettings is { } background)
                await background.LoadAsync(settings.BackgroundImageFileName, settings.BackgroundOverlayPercent,
                    settings.BackgroundOnAdditionalPages);
            FeedbackMaskNames = settings.FeedbackMaskNames;
            FeedbackIncludeLogs = settings.FeedbackIncludeLogs;
            ApplySyncSettings(settings);
            GeneralSettingsSaveStatus = result.IsSuccess
                ? "设置会自动保存到用户数据目录。"
                : "设置读取失败，已回退默认值。";
            StorageSettingsSaveStatus = result.IsSuccess
                ? "数据库目录修改后将在下次启动时生效。"
                : "设置读取失败，已回退默认存储目录。";
        }
        finally
        {
            _isApplyingShellSettings = false;
        }
    }

    private async Task<bool> SaveAppearanceAsync(AppShellSettingsDto appearance)
    {
        _skinId = appearance.SkinId;
        _isApplyingShellSettings = true;
        try
        {
            AccentTheme = appearance.AccentTheme;
        }
        finally
        {
            _isApplyingShellSettings = false;
        }

        try
        {
            var result = await _appShellSettingsService.UpdateAsync(
                current => current with { SkinId = appearance.SkinId, AccentTheme = appearance.AccentTheme },
                CancellationToken.None);
            return result.IsSuccess;
        }
        catch (Exception)
        {
            GeneralSettingsSaveStatus = "外观设置未保存。";
            return false;
        }
    }

    private void TriggerShellSettingsSave()
    {
        if (_isApplyingShellSettings || !_initialized || IsDisposed)
        {
            return;
        }

        var cancellationToken = CancellationTokenSourceHelper.Refresh(ref _shellSettingsSaveCancellationTokenSource).Token;
        _ = SaveShellSettingsDeferredAsync(cancellationToken);
    }

    private async Task SaveShellSettingsDeferredAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(250, cancellationToken);
            await SaveShellSettingsAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            GeneralSettingsSaveStatus = $"自动保存失败：{exception.Message}";
            if (StorageDirectoryPath != _savedStorageDirectory)
                StorageSettingsSaveStatus = GeneralSettingsSaveStatus;
        }
    }

    private async Task<bool> SaveShellSettingsAsync(CancellationToken cancellationToken)
    {
        await _shellSettingsSaveSemaphore.WaitAsync(cancellationToken);
        try
        {
            var directory = StorageDirectoryPath;
            var result = await _appShellSettingsService.UpdateAsync(current => current with
            {
                StorageDirectoryPath = directory,
                RequestTimeoutMilliseconds = (int)RequestTimeoutMilliseconds,
                ValidateSslCertificate = ValidateSslCertificate,
                AutoFollowRedirects = AutoFollowRedirects,
                SendNoCacheHeader = SendNoCacheHeader,
                SkinId = _skinId,
                AccentTheme = AccentTheme,
                FeedbackMaskNames = FeedbackMaskNames,
                FeedbackIncludeLogs = FeedbackIncludeLogs,
                SyncEnabled = SyncEnabled,
                SyncServerChanged = SyncServerChanged,
                SyncUrl = SyncUrl.Trim(),
                SyncUser = SyncUser.Trim(),
                SyncToken = SyncToken,
                SyncBackupKey = SyncBackupKey,
                SyncIntervalMinutes = SyncIntervalMinutes,
                SyncKeepCount = (int)Math.Max(1, SyncKeepCount),
                SyncIncludeHistory = SyncIncludeHistory,
                SyncLastAt = SyncLastAt,
                SyncLastOk = SyncLastOk,
                SyncLastError = SyncLastError
            }, cancellationToken);

            if (!result.IsSuccess)
                cancellationToken.ThrowIfCancellationRequested();
            GeneralSettingsSaveStatus = result.IsSuccess
                ? $"已自动保存 {DateTime.Now:HH:mm:ss}"
                : $"保存失败：{result.Message}";
            if (directory != _savedStorageDirectory)
            {
                if (result.IsSuccess)
                    _savedStorageDirectory = directory;
                if (directory == StorageDirectoryPath)
                    StorageSettingsSaveStatus = result.IsSuccess
                        ? $"已保存存储设置 {DateTime.Now:HH:mm:ss}，下次启动后生效。"
                        : GeneralSettingsSaveStatus;
            }
            _notifyShellState();
            return result.IsSuccess;
        }
        finally
        {
            _shellSettingsSaveSemaphore.Release();
        }
    }

    private void PublishStatus(string message)
    {
        _setStatusMessage(message);
        _notifyShellState();
    }
}
