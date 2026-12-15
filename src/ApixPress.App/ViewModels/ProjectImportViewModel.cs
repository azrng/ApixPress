using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using ApixPress.App.Helpers;
using ApixPress.App.Messages;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;
using ApixPress.App.ViewModels.Base;
using Avalonia.Controls.Notifications;
using Azrng.Core.Results;
using Irihi.Avalonia.Shared.Contracts;
using Ursa.Controls;

namespace ApixPress.App.ViewModels;

public partial class ProjectImportViewModel : ViewModelBase, IDialogContext
{
    private static class ImportDataModes
    {
        public const string File = "file";
        public const string Url = "url";
    }

    private static class ImportStatusStates
    {
        public const string Info = "info";
        public const string Success = "success";
        public const string Error = "error";
    }

    private readonly string _projectId;
    private readonly IApiWorkspaceService _apiWorkspaceService;
    private readonly IFilePickerService _filePickerService;
    private readonly IAppNotificationService _appNotificationService;
    private readonly IProjectDataExportService _projectDataExportService;
    private readonly Func<ProjectWorkspaceItemViewModel> _getProject;
    private readonly Func<IReadOnlyList<ApiEndpointDto>, IReadOnlySet<string>, Task> _syncImportedInterfacesAsync;
    private readonly Func<Task> _reloadSavedRequestsAsync;
    private readonly Func<string, Task<bool>> _applyImportedBaseUrlAsync;
    private readonly IMessenger _messenger;
    private readonly IDialogService _dialogService;
    private CancellationTokenSource? _importCancellationTokenSource;
    private PendingImportRequest? _pendingImportRequest;
    private bool _hasLoadedImportedDocuments;
    private string _lastExportOutputDirectory = string.Empty;
    private string _selectedImportFileSummary = string.Empty;
    private readonly HashSet<string> _skipPendingConflictKeys = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ImportOperationTextBundle SwaggerImportTextBundle = new(
        "Swagger 导入成功",
        "Swagger 导入失败",
        ImportTexts.PreviewFailureFallback,
        ImportTexts.ImportFailureFallback,
        ImportTexts.UnexpectedFailureFallback,
        ImportTexts.OverwritePendingShellStatus);
    private static readonly ImportOperationTextBundle ProjectPackageImportTextBundle = new(
        "项目数据包导入成功",
        "项目数据包导入失败",
        ImportTexts.PackagePreviewFailureFallback,
        ImportTexts.PackageImportFailureFallback,
        ImportTexts.PackageUnexpectedFailureFallback,
        ImportTexts.PackageOverwritePendingShellStatus);

    public ProjectImportViewModel(
        string projectId,
        IApiWorkspaceService apiWorkspaceService,
        IFilePickerService filePickerService,
        IAppNotificationService appNotificationService,
        IProjectDataExportService projectDataExportService,
        Func<ProjectWorkspaceItemViewModel> getProject,
        Func<IReadOnlyList<ApiEndpointDto>, IReadOnlySet<string>, Task> syncImportedInterfacesAsync,
        Func<Task> reloadSavedRequestsAsync,
        Func<string, Task<bool>> applyImportedBaseUrlAsync,
        IMessenger messenger,
        IDialogService dialogService)
    {
        _projectId = projectId;
        _apiWorkspaceService = apiWorkspaceService;
        _filePickerService = filePickerService;
        _appNotificationService = appNotificationService;
        _projectDataExportService = projectDataExportService;
        _getProject = getProject;
        _syncImportedInterfacesAsync = syncImportedInterfacesAsync;
        _reloadSavedRequestsAsync = reloadSavedRequestsAsync;
        _applyImportedBaseUrlAsync = applyImportedBaseUrlAsync;
        _messenger = messenger;
        _dialogService = dialogService;

        Delivery = new RequestCaseDeliveryViewModel(
            projectId,
            filePickerService,
            projectDataExportService,
            getProject,
            () => LoadImportedDocumentsAsync(manageBusyState: false, reloadSavedRequests: true),
            messenger,
            dialogService);

        ImportedApiDocuments.CollectionChanged += OnImportedApiDocumentsCollectionChanged;
    }

    public BatchObservableCollection<ProjectImportedDocumentItemViewModel> ImportedApiDocuments { get; } = [];

    public IReadOnlyList<string> RecentImportUrls => ImportedApiDocuments
        .Where(document => document.SourceTypeText == ImportTexts.SourceTypeUrl)
        .Select(document => document.SourceValueText)
        .Where(url => !string.IsNullOrWhiteSpace(url) && url != "-")
        .Distinct(StringComparer.Ordinal)
        .Take(10)
        .ToArray();

    public bool HasRecentImportUrls => RecentImportUrls.Count > 0;

    public RequestCaseDeliveryViewModel Delivery { get; }

    public bool IsImportFileMode => SelectedImportDataMode == ImportDataModes.File;
    public bool IsImportUrlMode => SelectedImportDataMode == ImportDataModes.Url;
    public bool CanEditImportData => !IsImportDataBusy;
    public bool ShowProjectImportDialogStatus => !string.IsNullOrWhiteSpace(ImportDataStatusText);
    public bool HasSelectedImportFile => !string.IsNullOrWhiteSpace(SelectedImportFilePath);
    public string SelectedImportFileName => HasSelectedImportFile ? Path.GetFileName(SelectedImportFilePath) : ImportTexts.UnselectedFileName;
    public string SelectedImportFileSummary => _selectedImportFileSummary;
    public bool HasImportedApiDocuments => ImportedApiDocuments.Count > 0;
    public bool ShowImportedApiDocumentsEmptyState => !IsImportDataBusy && !HasImportedApiDocuments;
    public bool ShowImportStatusInfo => ImportDataStatusState == ImportStatusStates.Info;
    public bool ShowImportStatusSuccess => ImportDataStatusState == ImportStatusStates.Success;
    public bool ShowImportStatusError => ImportDataStatusState == ImportStatusStates.Error;
    public string ImportedApiDocumentCountText => ImportedApiDocuments.Count.ToString();
    public bool HasPendingImportPreview => PendingImportPreview is not null;
    public string PendingImportOverwriteTitle => PendingImportPreview?.DocumentName ?? string.Empty;
    public bool HasImportConflicts => PendingImportPreview is { ConflictItems.Count: > 0 };
    public IReadOnlyList<ApiImportConflictDto> PendingImportConflicts =>
        PendingImportPreview?.ConflictItems ?? [];
    public string PendingImportOverwriteSummary
    {
        get
        {
            if (PendingImportPreview is null)
            {
                return string.Empty;
            }

            return ImportTexts.FormatPendingOverwriteSummary(
                PendingImportPreview.NewEndpointCount,
                PendingImportPreview.ConflictCount);
        }
    }

    public bool IsOverwriteImportSelected => !SkipSameNameInterfaces;

    [ObservableProperty]
    private bool skipSameNameInterfaces;

    public string PendingImportOverwriteDetailText
    {
        get
        {
            if (PendingImportPreview is null || PendingImportPreview.ConflictItems.Count == 0)
            {
                return string.Empty;
            }

            var displayedConflicts = PendingImportPreview.ConflictItems
                .Take(5)
                .Select(item => $"{item.Method} {item.Path} 现有：{item.ExistingDocumentName} / {item.ExistingEndpointName} -> 导入：{item.ImportedEndpointName}")
                .ToList();
            var lines = new List<string>
            {
                ImportTexts.OverwriteDetailPrefix
            };
            lines.AddRange(displayedConflicts);
            if (PendingImportPreview.ConflictItems.Count > displayedConflicts.Count)
            {
                lines.Add(ImportTexts.FormatAdditionalConflictItems(PendingImportPreview.ConflictItems.Count - displayedConflicts.Count));
            }

            return string.Join(Environment.NewLine, lines);
        }
    }

    public string DialogTitle => ImportTexts.DialogTitle;
    public string DialogNoticeText => ImportTexts.DialogNotice;
    public string FileModeTitle => ImportTexts.FileModeTitle;
    public string UrlModeTitle => ImportTexts.UrlModeTitle;
    public string PickFileButtonText => ImportTexts.PickFileButton;
    public string ImportSelectedSourceButtonText => IsImportFileMode
        ? ImportTexts.StartImportButton
        : ImportTexts.ImportUrlButton;
    public string UrlWatermark => ImportTexts.UrlWatermark;
    public string ImportUrlHistoryTooltip => ImportTexts.UrlHistoryTooltip;
    public string BusyOverlayDescription => ImportTexts.BusyOverlayDescription;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportSelectedSourceCommand))]
    private string selectedImportDataMode = ImportDataModes.File;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportSelectedSourceCommand))]
    private string selectedImportFilePath = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportSelectedSourceCommand))]
    private string importUrl = string.Empty;

    [ObservableProperty]
    private bool isImportUrlHistoryOpen;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportSelectedSourceCommand))]
    private bool isImportDataBusy;

    [ObservableProperty]
    private string importDataBusyText = ImportTexts.BusyProcessing;

    [ObservableProperty]
    private string importDataStatusText = ImportTexts.DefaultStatus;

    [ObservableProperty]
    private string importDataStatusState = ImportStatusStates.Info;

    // ── 导出数据卡片状态：三格式切换 + 备份四项范围（按项目持久化） ──

    /// <summary>当前导出格式 token（backup/html/markdown），随项目偏好恢复。</summary>
    [ObservableProperty]
    private string selectedExportFormat = ProjectDataExportFormats.Backup;

    [ObservableProperty]
    private bool exportIncludeInterfaces = true;

    [ObservableProperty]
    private bool exportIncludeRequestCases = true;

    [ObservableProperty]
    private bool exportIncludeEnvironments = true;

    /// <summary>请求历史默认不导出，与 T063 既定默认勾选一致。</summary>
    [ObservableProperty]
    private bool exportIncludeRequestHistory;

    public bool IsBackupExportFormat => SelectedExportFormat == ProjectDataExportFormats.Backup;
    public bool IsHtmlExportFormat => SelectedExportFormat == ProjectDataExportFormats.Html;
    public bool IsMarkdownExportFormat => SelectedExportFormat == ProjectDataExportFormats.Markdown;
    public string ExportActionButtonText => IsHtmlExportFormat
        ? ImportTexts.ExportHtmlButtonText
        : IsMarkdownExportFormat
            ? ImportTexts.ExportMarkdownButtonText
            : ImportTexts.ExportBackupButtonText;

    /// <summary>导入主弹窗异步关闭通道（覆盖确认弹窗使用独立上下文，见 ImportOverwriteConfirmDialogViewModel）。</summary>
    public event EventHandler<object?>? RequestClose;

    public void Close() => RequestClose?.Invoke(this, null);


    [ObservableProperty]
    private ApiImportPreviewDto? pendingImportPreview;

    protected override void DisposeManaged()
    {
        ImportedApiDocuments.CollectionChanged -= OnImportedApiDocumentsCollectionChanged;
        CancellationTokenSourceHelper.CancelAndDispose(ref _importCancellationTokenSource);
        ClearPendingImportConfirmation();
        Delivery.Dispose();
    }

    [RelayCommand]
    private async Task OpenDialogAsync()
    {
        await EnsureImportedDocumentsLoadedAsync();
        SelectedImportDataMode = ImportDataModes.File;
        ClearPendingImportConfirmation();
        SetImportDataStatus(string.Empty, ImportStatusStates.Info);
        _messenger.Send(new StatusMessageRequest(ImportTexts.OpenDialogStatus));
        await _dialogService.ShowDialogAsync<Views.Controls.ProjectImportDialogView>(this, DialogTitle);
    }

    [RelayCommand]
    private void CloseDialog()
    {
        DismissDialog();
        _messenger.Send(new StatusMessageRequest(ImportTexts.CloseDialogStatus));
    }

    /// <summary>关闭导入主弹窗；弹窗未打开时无订阅者，RequestClose 为空操作。</summary>
    public void DismissDialog()
    {
        RequestClose?.Invoke(this, DialogResult.None);
        ClearPendingImportConfirmation();
    }

    [RelayCommand]
    private void CancelImportData()
    {
        if (!IsImportDataBusy || _importCancellationTokenSource is null)
        {
            return;
        }

        _importCancellationTokenSource.Cancel();
        SetImportDataStatus("正在取消当前导入操作...", ImportStatusStates.Info);
        _messenger.Send(new StatusMessageRequest("正在取消当前导入操作..."));
    }

    public void ResetImportedDocuments()
    {
        ImportedApiDocuments.Clear();
        _hasLoadedImportedDocuments = false;
        SelectedImportFilePath = string.Empty;
        ImportUrl = string.Empty;
        SetImportDataStatus(ImportTexts.EmptyStateStatus, ImportStatusStates.Info);
        ClearPendingImportConfirmation();
        _skipPendingConflictKeys.Clear();
        SkipSameNameInterfaces = false;
    }

    [RelayCommand]
    private void ShowImportFileMode() => SelectImportMode(ImportDataModes.File);

    [RelayCommand]
    private void ShowImportUrlMode() => SelectImportMode(ImportDataModes.Url);

    private void SelectImportMode(string mode)
    {
        if (SelectedImportDataMode == mode)
        {
            // 重按当前分段时，复位 ToggleButton 在点击时更新的选中外观。
            OnPropertyChanged(nameof(IsImportFileMode));
            OnPropertyChanged(nameof(IsImportUrlMode));
            return;
        }

        SelectedImportDataMode = mode;
    }

    [RelayCommand]
    private void OpenRecentImportUrls()
    {
        if (!HasRecentImportUrls)
        {
            return;
        }

        if (IsImportUrlHistoryOpen)
        {
            IsImportUrlHistoryOpen = false;
            return;
        }

        IsImportUrlHistoryOpen = true;
    }

    [RelayCommand]
    private void ChooseOverwriteImport()
    {
        SkipSameNameInterfaces = false;
        OnPropertyChanged(nameof(IsOverwriteImportSelected));
    }

    [RelayCommand]
    private void ChooseSkipSameNameInterfaces()
    {
        SkipSameNameInterfaces = true;
        OnPropertyChanged(nameof(IsOverwriteImportSelected));
    }

    [RelayCommand]
    private async Task PickSwaggerImportFileAsync()
    {
        if (IsImportDataBusy)
        {
            return;
        }

        var filePath = await _filePickerService.PickSwaggerJsonFileAsync(CancellationToken.None);
        if (string.IsNullOrWhiteSpace(filePath))
        {
            SetImportDataStatus(ImportTexts.PickFileCancelledStatus, ImportStatusStates.Info);
            return;
        }

        SelectImportFile(filePath);
    }

    /// <summary>将选择或拖入的本地 JSON 文档设为当前导入来源。</summary>
    public void SelectImportFile(string? filePath)
    {
        if (IsImportDataBusy)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(filePath) ||
            !string.Equals(Path.GetExtension(filePath), ".json", StringComparison.OrdinalIgnoreCase))
        {
            SetImportDataStatus(ImportTexts.InvalidFileStatus, ImportStatusStates.Error);
            return;
        }

        SelectedImportFilePath = filePath;
        SetImportDataStatus(string.Empty, ImportStatusStates.Info);
        _messenger.Send(new StatusMessageRequest(ImportTexts.FormatSelectedFileStatus(SelectedImportFileName)));
    }

    /// <summary>移除当前选择，返回文件选择区。</summary>
    [RelayCommand]
    private void RemoveImportFile()
    {
        SelectedImportFilePath = string.Empty;
        SetImportDataStatus(string.Empty, ImportStatusStates.Info);
    }

    private bool CanImportSelectedSource() => !IsImportDataBusy &&
        (IsImportFileMode ? HasSelectedImportFile : !string.IsNullOrWhiteSpace(ImportUrl));

    /// <summary>按当前选中的来源模式启动导入。</summary>
    [RelayCommand(CanExecute = nameof(CanImportSelectedSource))]
    private Task ImportSelectedSourceAsync() => IsImportFileMode ? ImportSwaggerFileAsync() : ImportSwaggerUrlAsync();

    [RelayCommand]
    private async Task ImportSwaggerFileAsync()
    {
        if (!HasSelectedImportFile)
        {
            SetImportDataStatus(ImportTexts.MissingFileStatus, ImportStatusStates.Error);
            _messenger.Send(new StatusMessageRequest(ImportTexts.MissingFileShellStatus));
            return;
        }

        await ImportSwaggerAsync(
            cancellationToken => _apiWorkspaceService.PreviewImportFromFileAsync(_projectId, SelectedImportFilePath.Trim(), cancellationToken),
            cancellationToken => _apiWorkspaceService.ImportFromFileAsync(
                _projectId, SelectedImportFilePath.Trim(), cancellationToken, SkipSameNameInterfaces),
            document => ImportTexts.FormatFileImportSuccess(document.Name),
            ImportTexts.PreviewLocalBusyText,
            ImportTexts.ImportLocalBusyText,
            SwaggerImportTextBundle);
    }

    [RelayCommand]
    private async Task ImportSwaggerUrlAsync()
    {
        var importTargetUrl = ImportUrl.Trim();
        if (string.IsNullOrWhiteSpace(importTargetUrl))
        {
            SetImportDataStatus(ImportTexts.MissingUrlStatus, ImportStatusStates.Error);
            _messenger.Send(new StatusMessageRequest(ImportTexts.MissingUrlShellStatus));
            return;
        }

        if (!Uri.TryCreate(importTargetUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            SetImportDataStatus(ImportTexts.InvalidUrlStatus, ImportStatusStates.Error);
            return;
        }

        await ImportSwaggerAsync(
            cancellationToken => _apiWorkspaceService.PreviewImportFromUrlAsync(_projectId, importTargetUrl, cancellationToken),
            cancellationToken => _apiWorkspaceService.ImportFromUrlAsync(
                _projectId, importTargetUrl, cancellationToken, SkipSameNameInterfaces),
            document => ImportTexts.FormatUrlImportSuccess(document.Name),
            ImportTexts.PreviewUrlBusyText,
            ImportTexts.ImportUrlBusyText,
            SwaggerImportTextBundle);
    }

    [RelayCommand]
    private async Task ImportProjectDataPackageFileAsync()
    {
        if (IsImportDataBusy)
        {
            return;
        }

        var filePath = await _filePickerService.PickProjectDataPackageFileAsync(CancellationToken.None);
        if (string.IsNullOrWhiteSpace(filePath))
        {
            SetImportDataStatus(ImportTexts.PickPackageCancelledStatus, ImportStatusStates.Info);
            _messenger.Send(new StatusMessageRequest(ImportTexts.PickPackageCancelledStatus));
            return;
        }

        await ImportSwaggerAsync(
            cancellationToken => _projectDataExportService.PreviewImportPackageAsync(_projectId, filePath, cancellationToken),
            cancellationToken => _projectDataExportService.ImportPackageAsync(
                _projectId, filePath, cancellationToken, SkipSameNameInterfaces),
            document => ImportTexts.FormatPackageImportSuccess(document.Name),
            ImportTexts.PreviewPackageBusyText,
            ImportTexts.ImportPackageBusyText,
            ProjectPackageImportTextBundle);
    }

    [RelayCommand]
    private async Task RefreshImportedApiDocumentsAsync()
    {
        await LoadImportedDocumentsAsync();
        _messenger.Send(new StatusMessageRequest(HasImportedApiDocuments
            ? ImportTexts.FormatRefreshImportedDocumentsSuccess(ImportedApiDocuments.Count)
            : ImportTexts.EmptyRefreshStatus));
    }

    /// <summary>
    /// 等待覆盖确认弹窗结果：确认后执行待导入请求；取消或 chrome 关闭则清空待确认状态。
    /// 独立于预览流程等待，保证执行导入时 IsImportDataBusy 已由预览 finally 释放。
    /// </summary>
    private async Task AwaitOverwriteConfirmAndImportAsync()
    {
        var confirmResult = await _dialogService.ShowDialogAsync<Views.Controls.ImportOverwriteConfirmDialogView>(
            new ImportOverwriteConfirmDialogViewModel(this));
        if (confirmResult != DialogResult.OK)
        {
            ClearPendingImportConfirmation();
            SetImportDataStatus(ImportTexts.OverwriteCancelled, ImportStatusStates.Info);
            _messenger.Send(new StatusMessageRequest(ImportTexts.OverwriteCancelled));
            return;
        }

        _skipPendingConflictKeys.Clear();
        if (SkipSameNameInterfaces && PendingImportPreview is not null)
        {
            foreach (var conflict in PendingImportPreview.ConflictItems)
            {
                _skipPendingConflictKeys.Add(BuildImportConflictKey(conflict.Method, conflict.Path));
            }
        }

        await ConfirmImportOverwriteCoreAsync();
    }

    /// <summary>执行待导入请求（仅由覆盖确认编排调用）。</summary>
    private async Task ConfirmImportOverwriteCoreAsync()
    {
        if (_pendingImportRequest is null)
        {
            return;
        }

        var cancellationToken = CancellationTokenSourceHelper.Refresh(ref _importCancellationTokenSource).Token;
        ImportDataBusyText = _pendingImportRequest.ImportBusyText;
        IsImportDataBusy = true;
        try
        {
            await ExecuteImportAsync(
                _pendingImportRequest.ImportAction,
                _pendingImportRequest.BuildSuccessMessage,
                _pendingImportRequest.ImportBusyText,
                _pendingImportRequest.OperationTexts,
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            SetImportDataStatus("已取消刷新导入数据。", ImportStatusStates.Info);
        }
        catch (Exception exception)
        {
            HandleUnexpectedImportFailure(exception, _pendingImportRequest.OperationTexts);
        }
        finally
        {
            IsImportDataBusy = false;
        }
    }

    public async Task LoadImportedDocumentsAsync(bool manageBusyState = true, bool reloadSavedRequests = false)
    {
        if (IsDisposed)
        {
            return;
        }

        if (manageBusyState)
        {
            IsImportDataBusy = true;
        }

        var cancellationToken = CancellationTokenSourceHelper.Refresh(ref _importCancellationTokenSource).Token;
        try
        {
            var documentsTask = _apiWorkspaceService.GetDocumentsAsync(_projectId, cancellationToken);
            var endpointsTask = _apiWorkspaceService.GetProjectEndpointsAsync(_projectId, cancellationToken);
            await Task.WhenAll(documentsTask, endpointsTask);

            var documents = await documentsTask;
            var endpoints = await endpointsTask;
            var endpointCountByDocumentId = endpoints
                .GroupBy(item => item.DocumentId, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);

            if (reloadSavedRequests)
            {
                // 两种包已在事务中写入完整快照和子用例，导入后只重读列表。
                await _reloadSavedRequestsAsync();
            }
            else
            {
                // 文档表只有请求体模板，按它重建快照会丢掉禁用字段和文件引用。
                var packageDocumentIds = documents
                    .Where(item => item.SourceType is "APIXPKG" or "REQUEST_CASE_DELIVERY")
                    .Select(item => item.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var preservedEndpointIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var endpointsToSync = new List<ApiEndpointDto>();
                foreach (var endpoint in endpoints)
                {
                    var key = BuildImportConflictKey(endpoint.Method, endpoint.Path);
                    if (packageDocumentIds.Contains(endpoint.DocumentId) || _skipPendingConflictKeys.Contains(key))
                    {
                        preservedEndpointIds.Add($"swagger-import:{key}");
                    }
                    else
                    {
                        endpointsToSync.Add(endpoint);
                    }
                }

                await _syncImportedInterfacesAsync(endpointsToSync, preservedEndpointIds);
            }

            ImportedApiDocuments.ReplaceWith(documents.Select(document => new ProjectImportedDocumentItemViewModel
            {
                Id = document.Id,
                Name = document.Name,
                SourceTypeText = ResolveImportSourceTypeText(document.SourceType),
                SourceValueText = string.IsNullOrWhiteSpace(document.SourceValue) ? "-" : document.SourceValue,
                BaseUrlText = string.IsNullOrWhiteSpace(document.BaseUrl) ? ImportTexts.BaseUrlFallback : document.BaseUrl,
                ImportedAtText = document.ImportedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"),
                EndpointCount = endpointCountByDocumentId.TryGetValue(document.Id, out var endpointCount)
                    ? endpointCount
                    : 0
            }));
            _hasLoadedImportedDocuments = true;

            if (!HasImportedApiDocuments && ImportDataStatusState == ImportStatusStates.Info)
            {
                SetImportDataStatus(ImportTexts.EmptyStateStatus, ImportStatusStates.Info);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            SetImportDataStatus("已取消项目数据导出。", ImportStatusStates.Info);
            _messenger.Send(new StatusMessageRequest("已取消项目数据导出。"));
        }
        catch (Exception exception)
        {
            HandleUnexpectedImportFailure(exception, ImportTexts.RefreshAfterImportFailure);
        }
        finally
        {
            if (manageBusyState)
            {
                IsImportDataBusy = false;
            }
        }
    }

    /// <summary>切换导出格式；四项范围勾选在格式间保留，仅备份格式使用它们。</summary>
    [RelayCommand]
    private void SelectExportFormat(string formatToken)
    {
        SelectedExportFormat = ProjectDataExportFormats.ToToken(ProjectDataExportFormats.FromToken(formatToken));
    }

    /// <summary>打开项目时恢复该项目上次保存的导出偏好；失败时保持默认值，不阻塞工作区。</summary>
    public async Task LoadExportSettingsAsync()
    {
        var result = await _projectDataExportService.LoadExportSettingsAsync(_projectId, CancellationToken.None);
        if (!result.IsSuccess || result.Data is null)
        {
            return;
        }

        SelectedExportFormat = result.Data.Format;
        ExportIncludeInterfaces = result.Data.IncludeInterfaces;
        ExportIncludeRequestCases = result.Data.IncludeRequestCases;
        ExportIncludeEnvironments = result.Data.IncludeEnvironments;
        ExportIncludeRequestHistory = result.Data.IncludeRequestHistory;
        _lastExportOutputDirectory = result.Data.LastOutputDirectory;
    }

    [RelayCommand]
    private async Task ExportProjectDataAsync()
    {
        if (IsImportDataBusy)
        {
            return;
        }

        var project = _getProject();
        var format = ProjectDataExportFormats.FromToken(SelectedExportFormat);

        // 先保存当前偏好（含四项范围），用户取消文件选择也不丢失格式与勾选
        await SaveExportPreferencesAsync(lastOutputDirectory: null);

        string? targetPath = null;
        if (format == ProjectDataExportFormat.Markdown)
        {
            targetPath = await _filePickerService.PickStorageDirectoryAsync(CancellationToken.None);
        }
        else
        {
            var suggestedFileName = format == ProjectDataExportFormat.Html
                ? BuildSuggestedDocumentFileName(project.Name, "html")
                : BuildSuggestedExportFileName(project.Name);
            targetPath = format == ProjectDataExportFormat.Html
                ? await _filePickerService.SaveHtmlDocumentFileAsync(suggestedFileName, CancellationToken.None)
                : await _filePickerService.SaveProjectDataExportFileAsync(suggestedFileName, CancellationToken.None);
        }

        if (string.IsNullOrWhiteSpace(targetPath))
        {
            SetImportDataStatus(ImportTexts.ExportCancelledStatus, ImportStatusStates.Info);
            _messenger.Send(new StatusMessageRequest(ImportTexts.ExportCancelledStatus));
            return;
        }

        var cancellationToken = CancellationTokenSourceHelper.Refresh(ref _importCancellationTokenSource).Token;
        ImportDataBusyText = ImportTexts.ExportBusyProcessing;
        IsImportDataBusy = true;
        try
        {
            var exportResult = await _projectDataExportService.ExportAsync(new ProjectDataExportRequestDto
            {
                ProjectId = _projectId,
                ProjectName = project.Name,
                ProjectDescription = project.Description,
                Format = format,
                IncludeInterfaces = ExportIncludeInterfaces,
                IncludeRequestCases = ExportIncludeRequestCases,
                IncludeEnvironments = ExportIncludeEnvironments,
                IncludeRequestHistory = ExportIncludeRequestHistory,
                OutputFilePath = format == ProjectDataExportFormat.Markdown ? string.Empty : targetPath,
                OutputDirectoryPath = format == ProjectDataExportFormat.Markdown ? targetPath : string.Empty
            }, cancellationToken);

            if (!exportResult.IsSuccess || exportResult.Data is null)
            {
                var failureMessage = string.IsNullOrWhiteSpace(exportResult.Message)
                    ? ImportTexts.ExportFailureFallback
                    : exportResult.Message;
                SetImportDataStatus(failureMessage, ImportStatusStates.Error);
                _messenger.Send(new StatusMessageRequest(failureMessage));
                PublishGlobalNotification("项目数据导出失败", failureMessage, NotificationType.Error);
                return;
            }

            // 成功后才记录最近输出位置，取消不覆盖上次位置
            await SaveExportPreferencesAsync(Path.GetDirectoryName(exportResult.Data.OutputPath) ?? string.Empty);

            var successMessage = ImportTexts.FormatExportSuccess(exportResult.Data);
            SetImportDataStatus(successMessage, ImportStatusStates.Success);
            _messenger.Send(new StatusMessageRequest(successMessage));
            PublishGlobalNotification("项目数据导出成功", successMessage, NotificationType.Success);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            SetImportDataStatus("已取消当前导出操作。", ImportStatusStates.Info);
            _messenger.Send(new StatusMessageRequest("已取消当前导出操作。"));
        }
        catch (Exception exception)
        {
            var failureMessage = string.IsNullOrWhiteSpace(exception.Message)
                ? ImportTexts.ExportFailureFallback
                : $"{ImportTexts.ExportFailureFallback} {exception.Message}";
            SetImportDataStatus(failureMessage, ImportStatusStates.Error);
            _messenger.Send(new StatusMessageRequest(failureMessage));
            PublishGlobalNotification("项目数据导出失败", failureMessage, NotificationType.Error);
        }
        finally
        {
            IsImportDataBusy = false;
        }
    }

    private async Task SaveExportPreferencesAsync(string? lastOutputDirectory)
    {
        var settings = new ProjectDataExportSettingsDto
        {
            Format = SelectedExportFormat,
            IncludeInterfaces = ExportIncludeInterfaces,
            IncludeRequestCases = ExportIncludeRequestCases,
            IncludeEnvironments = ExportIncludeEnvironments,
            IncludeRequestHistory = ExportIncludeRequestHistory,
            // 未提供新位置时沿用缓存值，避免导出前保存把上次位置清空
            LastOutputDirectory = lastOutputDirectory ?? _lastExportOutputDirectory
        };
        var result = await _projectDataExportService.SaveExportSettingsAsync(_projectId, settings, CancellationToken.None);
        if (!result.IsSuccess)
        {
            _messenger.Send(new StatusMessageRequest(result.Message ?? "保存导出偏好失败。"));
            return;
        }

        if (!string.IsNullOrWhiteSpace(lastOutputDirectory))
        {
            _lastExportOutputDirectory = lastOutputDirectory;
        }
    }

    public async Task EnsureImportedDocumentsLoadedAsync()
    {
        if (_hasLoadedImportedDocuments)
        {
            return;
        }

        await LoadImportedDocumentsAsync();
    }

    partial void OnSelectedImportDataModeChanged(string value)
    {
        OnPropertyChanged(nameof(IsImportFileMode));
        OnPropertyChanged(nameof(IsImportUrlMode));
        OnPropertyChanged(nameof(ImportSelectedSourceButtonText));
        SetImportDataStatus(string.Empty, ImportStatusStates.Info);
    }

    partial void OnSelectedExportFormatChanged(string value)
    {
        OnPropertyChanged(nameof(IsBackupExportFormat));
        OnPropertyChanged(nameof(IsHtmlExportFormat));
        OnPropertyChanged(nameof(IsMarkdownExportFormat));
        OnPropertyChanged(nameof(ExportActionButtonText));
    }

    partial void OnIsImportDataBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanEditImportData));
        OnPropertyChanged(nameof(ShowImportedApiDocumentsEmptyState));
    }

    partial void OnSelectedImportFilePathChanged(string value)
    {
        _selectedImportFileSummary = string.Empty;
        if (!string.IsNullOrWhiteSpace(value))
        {
            try
            {
                var bytes = new FileInfo(value).Length;
                _selectedImportFileSummary = bytes < 1024 ? $"{bytes} B" : $"{bytes / 1024.0:N1} KB";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // 文件可能已被移动或当前不可访问，正式导入时会报告来源错误。
            }
        }

        OnPropertyChanged(nameof(HasSelectedImportFile));
        OnPropertyChanged(nameof(SelectedImportFileName));
        OnPropertyChanged(nameof(SelectedImportFileSummary));
    }

    partial void OnImportUrlChanged(string value)
    {
        if (IsImportUrlMode && ShowImportStatusError)
        {
            SetImportDataStatus(string.Empty, ImportStatusStates.Info);
        }
    }

    partial void OnImportDataStatusTextChanged(string value)
        => OnPropertyChanged(nameof(ShowProjectImportDialogStatus));

    partial void OnImportDataStatusStateChanged(string value)
    {
        OnPropertyChanged(nameof(ShowImportStatusInfo));
        OnPropertyChanged(nameof(ShowImportStatusSuccess));
        OnPropertyChanged(nameof(ShowImportStatusError));
    }

    partial void OnPendingImportPreviewChanged(ApiImportPreviewDto? value)
    {
        OnPropertyChanged(nameof(HasPendingImportPreview));
        OnPropertyChanged(nameof(PendingImportOverwriteTitle));
        OnPropertyChanged(nameof(PendingImportOverwriteSummary));
        OnPropertyChanged(nameof(PendingImportOverwriteDetailText));
        OnPropertyChanged(nameof(HasImportConflicts));
        OnPropertyChanged(nameof(PendingImportConflicts));
    }

    private void OnImportedApiDocumentsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(HasImportedApiDocuments));
        OnPropertyChanged(nameof(ShowImportedApiDocumentsEmptyState));
        OnPropertyChanged(nameof(ImportedApiDocumentCountText));
        OnPropertyChanged(nameof(RecentImportUrls));
        OnPropertyChanged(nameof(HasRecentImportUrls));
    }

    private static string BuildImportConflictKey(string method, string path)
    {
        return $"{method.Trim().ToUpperInvariant()} {path.Trim()}";
    }

    private async Task ImportSwaggerAsync(
        Func<CancellationToken, Task<IResultModel<ApiImportPreviewDto>>> previewAction,
        Func<CancellationToken, Task<IResultModel<ApiDocumentDto>>> importAction,
        Func<ApiDocumentDto, string> buildSuccessMessage,
        string previewBusyText,
        string importBusyText,
        ImportOperationTextBundle operationTexts)
    {
        if (IsImportDataBusy)
        {
            return;
        }

        var cancellationToken = CancellationTokenSourceHelper.Refresh(ref _importCancellationTokenSource).Token;
        ImportDataBusyText = previewBusyText;
        IsImportDataBusy = true;
        try
        {
            var previewResult = await PerfLog.MeasureAsync("导入·预检查", () => previewAction(cancellationToken));
            if (!previewResult.IsSuccess || previewResult.Data is null)
            {
                var failureMessage = string.IsNullOrWhiteSpace(previewResult.Message)
                    ? operationTexts.PreviewFailureFallback
                    : previewResult.Message;
                if (IsCancelledImportResult(previewResult.Code))
                {
                    SetImportDataStatus(failureMessage, ImportStatusStates.Info);
                    _messenger.Send(new StatusMessageRequest(failureMessage));
                    return;
                }

                SetImportDataStatus(failureMessage, ImportStatusStates.Error);
                _messenger.Send(new StatusMessageRequest(failureMessage));
                PublishGlobalNotification(operationTexts.FailureNotificationTitle, failureMessage, NotificationType.Error);
                return;
            }

            if (previewResult.Data.ConflictCount > 0)
            {
                _pendingImportRequest = new PendingImportRequest(importAction, buildSuccessMessage, importBusyText, operationTexts);
                PendingImportPreview = previewResult.Data;
                SetImportDataStatus(
                    ImportTexts.FormatOverwriteDetectedStatus(previewResult.Data.ConflictCount),
                    ImportStatusStates.Info);
                _messenger.Send(new StatusMessageRequest(operationTexts.OverwritePendingShellStatus));

                // 预览流程先结束（finally 释放 busy），确认弹窗单独等待用户决定后执行导入
                _ = AwaitOverwriteConfirmAndImportAsync();
                return;
            }

            await ExecuteImportAsync(importAction, buildSuccessMessage, importBusyText, operationTexts, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            SetImportDataStatus("已取消当前导入操作。", ImportStatusStates.Info);
            _messenger.Send(new StatusMessageRequest("已取消当前导入操作。"));
        }
        catch (Exception exception)
        {
            HandleUnexpectedImportFailure(exception, operationTexts);
        }
        finally
        {
            IsImportDataBusy = false;
        }
    }

    private async Task ExecuteImportAsync(
        Func<CancellationToken, Task<IResultModel<ApiDocumentDto>>> importAction,
        Func<ApiDocumentDto, string> buildSuccessMessage,
        string importBusyText,
        ImportOperationTextBundle operationTexts,
        CancellationToken cancellationToken)
    {
        ImportDataBusyText = importBusyText;
        var result = await PerfLog.MeasureAsync("导入·执行入库", () => importAction(cancellationToken));
            if (!result.IsSuccess || result.Data is null)
            {
                var failureMessage = string.IsNullOrWhiteSpace(result.Message)
                    ? operationTexts.ImportFailureFallback
                    : result.Message;
                if (IsCancelledImportResult(result.Code))
                {
                    ClearPendingImportConfirmation();
                    SetImportDataStatus(failureMessage, ImportStatusStates.Info);
                    _messenger.Send(new StatusMessageRequest(failureMessage));
                    return;
                }

                ClearPendingImportConfirmation();
                SetImportDataStatus(failureMessage, ImportStatusStates.Error);
                _messenger.Send(new StatusMessageRequest(failureMessage));
            PublishGlobalNotification(operationTexts.FailureNotificationTitle, failureMessage, NotificationType.Error);
            return;
        }

        if (result.Data.ImportSkipped)
        {
            ClearPendingImportConfirmation();
            SetImportDataStatus(ImportTexts.AllInterfacesSkipped, ImportStatusStates.Info);
            _messenger.Send(new StatusMessageRequest(ImportTexts.AllInterfacesSkipped));
            return;
        }

        ImportDataBusyText = ImportTexts.BusyRefreshResult;
        await LoadImportedDocumentsAsync(manageBusyState: false, reloadSavedRequests: result.Data.SourceType == "APIXPKG");
        var successMessage = buildSuccessMessage(result.Data);
        if (await TryApplyImportedBaseUrlAsync(result.Data))
        {
            successMessage += ImportTexts.BaseUrlSyncedSuffix;
        }

        ClearPendingImportConfirmation();
        SetImportDataStatus(successMessage, ImportStatusStates.Success);
        RequestClose?.Invoke(this, DialogResult.None);
        _messenger.Send(new StatusMessageRequest(successMessage));
        PublishGlobalNotification(operationTexts.SuccessNotificationTitle, successMessage, NotificationType.Success);
    }

    private async Task<bool> TryApplyImportedBaseUrlAsync(ApiDocumentDto document)
    {
        if (string.IsNullOrWhiteSpace(document.BaseUrl))
        {
            return false;
        }

        try
        {
            return await _applyImportedBaseUrlAsync(document.BaseUrl);
        }
        catch (Exception exception)
        {
            // BaseUrl 同步失败不影响导入结果，仅提示用户
            var warningMessage = $"文档 BaseUrl 同步失败：{exception.Message}";
            _messenger.Send(new StatusMessageRequest(warningMessage));
            return false;
        }
    }

    private void HandleUnexpectedImportFailure(Exception exception, ImportOperationTextBundle operationTexts)
    {
        ClearPendingImportConfirmation();

        var failureMessage = string.IsNullOrWhiteSpace(exception.Message)
            ? operationTexts.UnexpectedFailureFallback
            : $"{operationTexts.UnexpectedFailureFallback} {exception.Message}";

        SetImportDataStatus(failureMessage, ImportStatusStates.Error);
        _messenger.Send(new StatusMessageRequest(failureMessage));
        PublishGlobalNotification(operationTexts.FailureNotificationTitle, failureMessage, NotificationType.Error);
    }

    private void HandleUnexpectedImportFailure(Exception exception, string fallbackMessage)
    {
        ClearPendingImportConfirmation();

        var failureMessage = string.IsNullOrWhiteSpace(exception.Message)
            ? fallbackMessage
            : $"{fallbackMessage} {exception.Message}";

        SetImportDataStatus(failureMessage, ImportStatusStates.Error);
        _messenger.Send(new StatusMessageRequest(failureMessage));
        PublishGlobalNotification("Swagger 导入失败", failureMessage, NotificationType.Error);
    }

    private void PublishGlobalNotification(string title, string content, NotificationType type)
    {
        if (type == NotificationType.Success)
        {
            _appNotificationService.ShowSuccess(title, content);
            return;
        }

        if (type == NotificationType.Error)
        {
            _appNotificationService.ShowError(title, content);
            return;
        }

        _appNotificationService.Show(title, content, type);
    }

    private void SetImportDataStatus(string message, string statusState)
    {
        ImportDataStatusText = message;
        ImportDataStatusState = statusState;
    }

    private void ClearPendingImportConfirmation()
    {
        _pendingImportRequest = null;
        PendingImportPreview = null;
        _skipPendingConflictKeys.Clear();
        SkipSameNameInterfaces = false;
    }

    private static bool IsCancelledImportResult(string? code)
    {
        return !string.IsNullOrWhiteSpace(code)
            && code.Contains("cancel", StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveImportSourceTypeText(string sourceType)
    {
        if (string.Equals(sourceType, "APIXPKG", StringComparison.OrdinalIgnoreCase))
        {
            return ImportTexts.SourceTypeProjectPackage;
        }

        if (string.Equals(sourceType, "POSTMAN", StringComparison.OrdinalIgnoreCase))
        {
            return ImportTexts.SourceTypePostman;
        }

        return string.Equals(sourceType, "URL", StringComparison.OrdinalIgnoreCase)
            ? ImportTexts.SourceTypeUrl
            : ImportTexts.SourceTypeFile;
    }

    private static string BuildSuggestedExportFileName(string projectName)
    {
        var fallbackName = string.IsNullOrWhiteSpace(projectName) ? "project-data" : projectName.Trim();
        var invalidChars = Path.GetInvalidFileNameChars();
        var safeName = new string(fallbackName.Select(character => invalidChars.Contains(character) ? '-' : character).ToArray()).Trim();
        if (string.IsNullOrWhiteSpace(safeName))
        {
            safeName = "project-data";
        }

        return $"{safeName}-{DateTime.Now:yyyyMMdd-HHmmss}.apixpkg.json";
    }

    private static string BuildSuggestedDocumentFileName(string projectName, string extension)
    {
        var fallbackName = string.IsNullOrWhiteSpace(projectName) ? "project-data" : projectName.Trim();
        var invalidChars = Path.GetInvalidFileNameChars();
        var safeName = new string(fallbackName.Select(character => invalidChars.Contains(character) ? '-' : character).ToArray()).Trim();
        if (string.IsNullOrWhiteSpace(safeName))
        {
            safeName = "project-data";
        }

        return $"{safeName}-{DateTime.Now:yyyyMMdd-HHmmss}.{extension}";
    }

    private sealed class PendingImportRequest
    {
        public PendingImportRequest(
            Func<CancellationToken, Task<IResultModel<ApiDocumentDto>>> importAction,
            Func<ApiDocumentDto, string> buildSuccessMessage,
            string importBusyText,
            ImportOperationTextBundle operationTexts)
        {
            ImportAction = importAction;
            BuildSuccessMessage = buildSuccessMessage;
            ImportBusyText = importBusyText;
            OperationTexts = operationTexts;
        }

        public Func<CancellationToken, Task<IResultModel<ApiDocumentDto>>> ImportAction { get; }

        public Func<ApiDocumentDto, string> BuildSuccessMessage { get; }

        public string ImportBusyText { get; }

        public ImportOperationTextBundle OperationTexts { get; }
    }

    private sealed class ImportOperationTextBundle
    {
        public ImportOperationTextBundle(
            string successNotificationTitle,
            string failureNotificationTitle,
            string previewFailureFallback,
            string importFailureFallback,
            string unexpectedFailureFallback,
            string overwritePendingShellStatus)
        {
            SuccessNotificationTitle = successNotificationTitle;
            FailureNotificationTitle = failureNotificationTitle;
            PreviewFailureFallback = previewFailureFallback;
            ImportFailureFallback = importFailureFallback;
            UnexpectedFailureFallback = unexpectedFailureFallback;
            OverwritePendingShellStatus = overwritePendingShellStatus;
        }

        public string SuccessNotificationTitle { get; }

        public string FailureNotificationTitle { get; }

        public string PreviewFailureFallback { get; }

        public string ImportFailureFallback { get; }

        public string UnexpectedFailureFallback { get; }

        public string OverwritePendingShellStatus { get; }
    }
}
