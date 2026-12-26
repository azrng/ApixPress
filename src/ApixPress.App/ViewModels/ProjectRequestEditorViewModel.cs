using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using ApixPress.App.Messages;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Implementations;
using ApixPress.App.Services.Interfaces;
using ApixPress.App.ViewModels.Base;
using Irihi.Avalonia.Shared.Contracts;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Text.RegularExpressions;

namespace ApixPress.App.ViewModels;

public partial class ProjectRequestEditorViewModel : ViewModelBase, IDialogContext
{
    private const int ResolvedPreviewUrlLengthLimit = 4096;
    private readonly ProjectTabWorkspaceContext _workspaceContext;
    private readonly IDialogService _dialogService;
    private readonly IClipboardService _clipboardService;
    private readonly IMessenger? _messenger;
    private RequestWorkspaceTabViewModel? _subscribedWorkspaceTab;
    private bool _snapshotRefreshPending;

    private string _currentEditorTitle = "新建...";
    private string _currentEditorDescription = "从下方卡片中选择要创建的工作内容。";
    private string _currentEditorPrimaryActionText = "保存";
    private string _currentEditorUrlWatermark = "输入请求地址";
    private string _currentHttpInterfaceBaseUrl = string.Empty;
    private string _currentHttpInterfaceDisplayName = "未命名接口";
    private bool _isQuickRequestEditor;
    private bool _isHttpInterfaceEditor;
    private bool _isHttpDebugEditorMode;
    private bool _isHttpDocumentPreviewMode;
    private RequestEditorContentMode _currentContentMode;
    private bool _showHttpWorkbenchContent;
    private bool _showHttpDocumentPreviewContent;
    private bool _showSaveHttpCaseAction;
    private bool _isEditingHttpCase;
    private string _currentHttpCaseContextText = "接口模式";
    private string _currentHttpSaveStateText = "新建";
    private bool _isNewHttpInterface;
    private bool _hasCurrentHttpUnsavedChanges;
    private string _currentEditorBaseUrlCaption = string.Empty;
    private bool _hasResolvedRequestPreview;
    private string _resolvedRequestPreviewText = string.Empty;
    private bool _hasDocumentExampleError;
    public bool HasDocumentExampleError => _hasDocumentExampleError;
    private string _queryCountHint = string.Empty;
    private string _headerCountHint = string.Empty;
    private IReadOnlyList<RequestKeyValueDto> _documentQuery = [];
    private IReadOnlyList<RequestKeyValueDto> _documentHeaders = [];
    private bool _hasMatchingDocumentResponse;
    private bool _hasHttpDocumentParameters;
    private bool _hasHttpDocumentHeaders;
    private bool _hasHttpDocumentRequestDetails;
    private bool _showHttpDocumentRequestEmpty = true;
    private string _currentHttpDocumentBodyModeText = "无";
    private string _currentHttpDocumentUrl = string.Empty;
    private string _currentHttpDocumentResponseSummary = "等待调试后生成响应示例";
    private bool _hasHttpDocumentBodyPreview;
    private string _currentHttpDocumentBodyPreview = "{ }";
    private string _currentHttpDocumentCurlSnippet = string.Empty;
    private bool _canGenerateRequestCode;
    private string _currentResponseValidationResultText = "尚未发送";

    internal ProjectRequestEditorViewModel(
        ProjectTabWorkspaceContext workspaceContext,
        IDialogService dialogService,
        IClipboardService clipboardService,
        IMessenger? messenger = null)
    {
        _workspaceContext = workspaceContext;
        _dialogService = dialogService;
        _clipboardService = clipboardService;
        _messenger = messenger;
    }

    public RequestConfigTabViewModel ConfigTab => ResolveWorkspaceTabOrFallback().ConfigTab;
    public ResponseSectionViewModel ResponseSection => ResolveWorkspaceTabOrFallback().ResponseSection;

    public IReadOnlyList<string> HttpMethods { get; internal set; } = ["GET", "POST", "PUT", "DELETE", "PATCH"];

    // 方法选择器按语义着色用的样式类名（GET 绿 / POST 橙 / PUT 蓝 / DELETE 红 / PATCH 青）
    public string MethodColorClass => SelectedMethod?.ToUpperInvariant() switch
    {
        "GET" => "HttpMethodGet",
        "POST" => "HttpMethodPost",
        "PUT" => "HttpMethodPut",
        "DELETE" => "HttpMethodDelete",
        "PATCH" => "HttpMethodPatch",
        _ => string.Empty
    };

    public string ResponsePlaceholderHint
    {
        get
        {
            if (ResponseSection.NeedsResend)
                return "可在「请求历史」中查看上次结果。";
            if (!string.IsNullOrWhiteSpace(RequestUrl))
                return "点击「发送」查看响应。";
            return IsQuickRequestEditor ? "填写完整地址后点击「发送」。" : "填写接口路径后点击「发送」。";
        }
    }

    public string CurrentEditorTitle => _currentEditorTitle;
    public string CurrentEditorDescription => _currentEditorDescription;
    public string CurrentEditorPrimaryActionText => _currentEditorPrimaryActionText;
    public string CurrentEditorUrlWatermark => _currentEditorUrlWatermark;
    public string CurrentHttpInterfaceBaseUrl => _currentHttpInterfaceBaseUrl;
    // 用例仅展示当前归属，不能把父接口的新名称写回用例草稿。
    public string CurrentHttpInterfaceName
    {
        get => ActiveWorkspaceTab?.InterfaceDisplayName ?? string.Empty;
        set
        {
            if (string.IsNullOrEmpty(ActiveWorkspaceTab?.EditingCaseId)) SetEditorRequestName(value);
        }
    }

    public string CurrentHttpInterfaceDisplayName => _currentHttpInterfaceDisplayName;

    public string CurrentQuickRequestName
    {
        get => ActiveWorkspaceTab?.ResolveRequestName() ?? string.Empty;
        set => SetEditorRequestName(value);
    }

    public bool IsQuickRequestEditor => _isQuickRequestEditor;
    public bool IsHttpInterfaceEditor => _isHttpInterfaceEditor;
    public bool IsHttpDebugEditorMode => _isHttpDebugEditorMode;
    public bool IsHttpDocumentPreviewMode => _isHttpDocumentPreviewMode;
    public RequestEditorContentMode CurrentContentMode => _currentContentMode;
    public bool ShowHttpWorkbenchContent => _showHttpWorkbenchContent;
    public bool ShowHttpDocumentPreviewContent => _showHttpDocumentPreviewContent;
    public bool ShowSaveHttpCaseAction => _showSaveHttpCaseAction;
    public bool IsEditingHttpCase => _isEditingHttpCase;
    public string CurrentHttpCaseContextText => _currentHttpCaseContextText;
    public bool IsNewHttpInterface => _isNewHttpInterface;
    public string CurrentHttpSaveStateText => _currentHttpSaveStateText;
    public bool HasCurrentHttpUnsavedChanges => _hasCurrentHttpUnsavedChanges;
    public string CurrentEditorBaseUrlCaption => _currentEditorBaseUrlCaption;
    public bool HasResolvedRequestPreview => _hasResolvedRequestPreview;
    public string ResolvedRequestPreviewText => _resolvedRequestPreviewText;
    public string QueryCountHint => _queryCountHint;
    public string HeaderCountHint => _headerCountHint;
    public IReadOnlyList<RequestKeyValueDto> DocumentQuery => _documentQuery;
    public IReadOnlyList<RequestKeyValueDto> DocumentHeaders => _documentHeaders;
    public bool HasMatchingDocumentResponse => _hasMatchingDocumentResponse;
    public bool HasHttpDocumentParameters => _hasHttpDocumentParameters;
    public bool HasHttpDocumentHeaders => _hasHttpDocumentHeaders;
    public bool HasHttpDocumentRequestDetails => _hasHttpDocumentRequestDetails;
    public bool ShowHttpDocumentRequestEmpty => _showHttpDocumentRequestEmpty;
    public string CurrentHttpDocumentBodyModeText => _currentHttpDocumentBodyModeText;
    public string CurrentHttpDocumentUrl => _currentHttpDocumentUrl;
    public string CurrentHttpDocumentResponseSummary => _currentHttpDocumentResponseSummary;
    public string CurrentHttpDocumentBodyPreview => _currentHttpDocumentBodyPreview;

    /// <summary>是否已有真实响应正文可作响应示例；未调试时展示空态占位</summary>
    public bool HasHttpDocumentBodyPreview => _hasHttpDocumentBodyPreview;
    public string CurrentHttpDocumentCurlSnippet => _currentHttpDocumentCurlSnippet;
    public bool CanGenerateRequestCode => _canGenerateRequestCode;
    public string CurrentRequestCodeTitle => RequestCodeTitle;
    public string CurrentRequestCodeLanguageTitle => SelectedRequestCodeLanguage == 1 ? "C#" : "Shell";
    public string CurrentRequestCodeCurlCommand => RequestCodeCurlCommand;
    public string CurrentRequestCodeWgetCommand => RequestCodeWgetCommand;
    public string CurrentRequestCodePowerShellCommand => RequestCodePowerShellCommand;
    public string CurrentRequestCodeCSharpCommand => RequestCodeCSharpCommand;
    public bool IsShellRequestCodeLanguageSelected => SelectedRequestCodeLanguage == 0;
    public bool IsCSharpRequestCodeLanguageSelected => SelectedRequestCodeLanguage == 1;
    public string CurrentResponseValidationResultText => _currentResponseValidationResultText;

    public string SelectedMethod
    {
        get => ActiveWorkspaceTab?.SelectedMethod ?? "GET";
        set
        {
            if (ActiveWorkspaceTab is null || ActiveWorkspaceTab.SelectedMethod == value)
            {
                return;
            }

            ActiveWorkspaceTab.SelectedMethod = value;
            NotifyStateChanged();
        }
    }

    public string RequestUrl
    {
        get => ActiveWorkspaceTab?.RequestUrl ?? string.Empty;
        set
        {
            var normalizedValue = NormalizeRequestUrlInput(value);
            if (ActiveWorkspaceTab is null || ActiveWorkspaceTab.RequestUrl == normalizedValue)
            {
                return;
            }

            ActiveWorkspaceTab.RequestUrl = normalizedValue;
            // 每键路径：立即只广播廉价绑定，全量重算（URL 变量替换、curl 片段）并入 200ms 防抖
            NotifyWorkspaceEditorChanged();
        }
    }

    public string CurrentInterfaceFolderPath
    {
        get => ActiveWorkspaceTab?.InterfaceFolderPath ?? "根目录";
        set
        {
            if (ActiveWorkspaceTab is null || ActiveWorkspaceTab.InterfaceFolderPath == value)
            {
                return;
            }

            ActiveWorkspaceTab.InterfaceFolderPath = value;
            NotifyStateChanged();
        }
    }

    public string CurrentHttpCaseName
    {
        get => string.IsNullOrWhiteSpace(ActiveWorkspaceTab?.HttpCaseName) ? "未创建用例" : ActiveWorkspaceTab.HttpCaseName;
        set
        {
            if (ActiveWorkspaceTab is null || ActiveWorkspaceTab.HttpCaseName == value)
            {
                return;
            }

            ActiveWorkspaceTab.HttpCaseName = value;
            // 每键路径：立即只广播廉价绑定，全量重算并入 200ms 防抖（与 RequestUrl 一致）
            NotifyWorkspaceEditorChanged();
        }
    }

    /// <summary>弹窗是否处于打开态：控制内容随请求状态的实时刷新与强制收起。</summary>
    private bool _isRequestCodeDialogOpen;

    /// <summary>生成代码弹窗异步关闭通道：状态失效强制关闭与手动关闭共用。</summary>
    public event EventHandler<object?>? RequestClose;

    public void Close() => RequestClose?.Invoke(this, null);

    [ObservableProperty]
    private string requestCodeTitle = string.Empty;

    [ObservableProperty]
    private string requestCodeCurlCommand = string.Empty;

    [ObservableProperty]
    private string requestCodeWgetCommand = string.Empty;

    [ObservableProperty]
    private string requestCodePowerShellCommand = string.Empty;

    [ObservableProperty]
    private int selectedRequestCodeTab;

    [ObservableProperty]
    private int selectedRequestCodeLanguage;

    [ObservableProperty]
    private string requestCodeCSharpCommand = string.Empty;

    [RelayCommand]
    private async Task OpenRequestCodeDialogAsync()
    {
        if (!CanGenerateRequestCode)
        {
            return;
        }

        var configTab = ConfigTab;
        if (configTab.AuthPanel is { IsInherited: true } auth)
            await auth.RefreshInheritanceAsync();
        if (!ReferenceEquals(ConfigTab, configTab))
            return;
        RefreshRequestCodeDialogContent();
        SelectedRequestCodeLanguage = 0;
        SelectedRequestCodeTab = 0;
        // 内容区保留动态请求信息，同时启用 chrome 关闭钮；底部关闭按钮继续保留
        _isRequestCodeDialogOpen = true;
        try
        {
            await _dialogService.ShowDialogAsync<Views.Controls.RequestCodeDialogView>(this, showCloseButton: true);
        }
        finally
        {
            _isRequestCodeDialogOpen = false;
        }
    }

    [RelayCommand]
    private void CloseRequestCodeDialog()
    {
        RequestClose?.Invoke(this, null);
        RequestCodeCopiedHint = string.Empty;
        ClearRequestCodeDialogContent();
    }

    /// <summary>底栏复制反馈文案：复制成功/失败后展示，切换语言、页签或关闭时清除。</summary>
    [ObservableProperty]
    private string requestCodeCopiedHint = string.Empty;

    /// <summary>复制当前选中语言与页签的生成代码到剪贴板，结果以底栏提示反馈。</summary>
    [RelayCommand(CanExecute = nameof(CanCopyRequestCode))]
    private async Task CopyRequestCodeAsync()
    {
        var code = ResolveCurrentRequestCodeText();
        if (!CanCopyRequestCode || string.IsNullOrEmpty(code))
        {
            return;
        }

        var copied = await _clipboardService.CopyTextAsync(code);
        RequestCodeCopiedHint = copied ? "已复制到剪贴板" : "复制失败，请手动选择代码复制。";
    }

    /// <summary>按当前语言与页签解析复制目标文本，供复制命令与测试共用。</summary>
    internal string ResolveCurrentRequestCodeText()
    {
        if (SelectedRequestCodeLanguage == 1)
        {
            return RequestCodeCSharpCommand;
        }

        return SelectedRequestCodeTab switch
        {
            1 => RequestCodeWgetCommand,
            2 => RequestCodePowerShellCommand,
            _ => RequestCodeCurlCommand
        };
    }

    /// <summary>复制响应正文到剪贴板：CommandParameter 传入目标响应区（工作台当前标签或历史详情所选记录）。</summary>
    [RelayCommand]
    private async Task CopyResponseBodyAsync(ResponseSectionViewModel? responseSection)
    {
        await CopyResponseTextAsync(
            responseSection?.CopyableBodyText,
            emptyHint: "当前没有可复制的响应正文。",
            successHint: "响应正文已复制到剪贴板。");
    }

    /// <summary>复制响应 Headers（“名称: 值”逐行文本）到剪贴板。</summary>
    [RelayCommand]
    private async Task CopyResponseHeadersAsync(ResponseSectionViewModel? responseSection)
    {
        await CopyResponseTextAsync(
            responseSection?.HeadersText,
            emptyHint: "当前响应没有可复制的 Headers。",
            successHint: "响应 Headers 已复制到剪贴板。");
    }

    /// <summary>复制菜单所在响应对应的实际请求。</summary>
    [RelayCommand]
    private async Task CopyResponseCurlAsync(ResponseSectionViewModel? responseSection)
    {
        var message = "没有可复制的实际请求。";
        var curl = responseSection?.BuildResponseCurl(out message);
        await CopyResponseTextAsync(curl, emptyHint: message, successHint: message);
    }

    /// <summary>复制文本并通过状态栏反馈结果：内容为空提示不可复制，剪贴板写入失败提示手动复制。</summary>
    private async Task CopyResponseTextAsync(string? text, string emptyHint, string successHint)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            _messenger?.Send(new StatusMessageRequest(emptyHint));
            return;
        }

        var copied = await _clipboardService.CopyTextAsync(text);
        _messenger?.Send(new StatusMessageRequest(
            copied ? successHint : "复制失败，请在正文或 Headers 中手动选择文本复制。"));
    }

    [RelayCommand]
    private void ShowHttpDebugEditorMode()
    {
        if (ActiveWorkspaceTab is null || !ActiveWorkspaceTab.IsHttpInterfaceTab)
        {
            return;
        }

        ActiveWorkspaceTab.HttpEditorViewIndex = 0;
        NotifyStateChanged();
    }

    [RelayCommand]
    private void ShowHttpDocumentPreviewMode()
    {
        if (ActiveWorkspaceTab is null || !ActiveWorkspaceTab.IsHttpInterfaceTab)
        {
            return;
        }

        if (ActiveWorkspaceTab.ConfigTab.AuthPanel is { IsInherited: true } auth)
            _ = auth.RefreshInheritanceAsync();
        ActiveWorkspaceTab.HttpEditorViewIndex = 1;
        NotifyStateChanged();
    }

    [RelayCommand]
    private void ShowShellRequestCodeLanguage()
    {
        SelectedRequestCodeLanguage = 0;
    }

    [RelayCommand]
    private void ShowCSharpRequestCodeLanguage()
    {
        SelectedRequestCodeLanguage = 1;
    }

    public void NotifyStateChanged()
    {
        if (IsDisposed || DeferSnapshotRefresh())
        {
            return;
        }

        _computedStateDebounceTimer?.Stop();
        _snapshotRefreshPending = false;
        EnsureActiveWorkspaceSubscriptions();
        OnPropertyChanged(nameof(ConfigTab));
        OnPropertyChanged(nameof(ResponseSection));
        OnPropertyChanged(nameof(CurrentHttpInterfaceName));
        OnPropertyChanged(nameof(CurrentQuickRequestName));
        RefreshComputedState();
        RefreshRequestCodeDialogTail();
        OnPropertyChanged(nameof(SelectedMethod));
        OnPropertyChanged(nameof(MethodColorClass));
        OnPropertyChanged(nameof(RequestUrl));
        OnPropertyChanged(nameof(ResponsePlaceholderHint));
        OnPropertyChanged(nameof(CurrentInterfaceFolderPath));
        OnPropertyChanged(nameof(CurrentHttpCaseName));
        OnPropertyChanged(nameof(IsEditingHttpCase));
        OnPropertyChanged(nameof(CurrentHttpCaseContextText));
        OnPropertyChanged(nameof(CurrentHttpSaveStateText));
        OnPropertyChanged(nameof(HasCurrentHttpUnsavedChanges));
    }

    /// <summary>生成代码对话框跟随请求状态刷新的尾逻辑，立即刷新与防抖刷新共用。</summary>
    private void RefreshRequestCodeDialogTail()
    {
        if (!CanGenerateRequestCode)
        {
            // 生成条件失效时强制收起弹窗（未打开时无订阅者，为空操作）
            RequestClose?.Invoke(this, null);
            ClearRequestCodeDialogContent();
            return;
        }

        // 仅弹窗打开时跟随请求状态重算，未打开不承担每键生成成本
        if (_isRequestCodeDialogOpen)
        {
            RefreshRequestCodeDialogContent();
        }
    }

    /// <summary>
    /// 编辑态内容变化的轻量刷新：立即广播廉价绑定属性（URL、名称等换绑即时生效），
    /// 全量重算（预览、curl 片段）合并进 200ms 防抖。用于标签订阅链每键触发的路径，
    /// 避免与 setter 自身的即时刷新形成每键两次全量重算。
    /// </summary>
    public void NotifyWorkspaceEditorChanged()
    {
        if (IsDisposed || DeferSnapshotRefresh())
        {
            return;
        }

        if (_snapshotRefreshPending)
        {
            // 回填结束立即发布完整状态，用户输入仍走原有防抖。
            NotifyStateChanged();
            return;
        }

        EnsureActiveWorkspaceSubscriptions();
        OnPropertyChanged(nameof(ConfigTab));
        OnPropertyChanged(nameof(ResponseSection));
        OnPropertyChanged(nameof(CurrentHttpInterfaceName));
        OnPropertyChanged(nameof(CurrentQuickRequestName));
        OnPropertyChanged(nameof(SelectedMethod));
        OnPropertyChanged(nameof(MethodColorClass));
        OnPropertyChanged(nameof(RequestUrl));
        OnPropertyChanged(nameof(ResponsePlaceholderHint));
        OnPropertyChanged(nameof(CurrentInterfaceFolderPath));
        OnPropertyChanged(nameof(CurrentHttpCaseName));
        OnPropertyChanged(nameof(IsEditingHttpCase));
        OnPropertyChanged(nameof(CurrentHttpCaseContextText));
        RefreshHttpSaveState();
        ScheduleComputedStateRefresh();
    }

    private RequestWorkspaceTabViewModel? ActiveWorkspaceTab => _workspaceContext.GetActiveWorkspaceTab();

    private bool DeferSnapshotRefresh()
    {
        if (ActiveWorkspaceTab?.IsApplyingState != true)
        {
            return false;
        }

        _snapshotRefreshPending = true;
        return true;
    }

    private RequestWorkspaceTabViewModel ResolveWorkspaceTabOrFallback()
    {
        return ActiveWorkspaceTab ?? _workspaceContext.GetFallbackWorkspaceTab();
    }

    private void EnsureActiveWorkspaceSubscriptions()
    {
        var activeWorkspaceTab = ActiveWorkspaceTab;
        if (ReferenceEquals(_subscribedWorkspaceTab, activeWorkspaceTab))
        {
            return;
        }

        DetachWorkspaceSubscriptions(_subscribedWorkspaceTab);
        _subscribedWorkspaceTab = activeWorkspaceTab;
        AttachWorkspaceSubscriptions(_subscribedWorkspaceTab);
    }

    private void AttachWorkspaceSubscriptions(RequestWorkspaceTabViewModel? workspaceTab)
    {
        if (workspaceTab is null)
        {
            return;
        }

        workspaceTab.ConfigTab.PropertyChanged += OnConfigTabPropertyChanged;
        workspaceTab.ConfigTab.QueryParameters.CollectionChanged += OnConfigCollectionChanged;
        workspaceTab.ConfigTab.PathParameters.CollectionChanged += OnConfigCollectionChanged;
        workspaceTab.ConfigTab.Headers.CollectionChanged += OnConfigCollectionChanged;
        workspaceTab.ConfigTab.FormFields.CollectionChanged += OnConfigCollectionChanged;
        workspaceTab.ResponseSection.PropertyChanged += OnResponseSectionPropertyChanged;
    }

    private void DetachWorkspaceSubscriptions(RequestWorkspaceTabViewModel? workspaceTab)
    {
        if (workspaceTab is null)
        {
            return;
        }

        workspaceTab.ConfigTab.PropertyChanged -= OnConfigTabPropertyChanged;
        workspaceTab.ConfigTab.QueryParameters.CollectionChanged -= OnConfigCollectionChanged;
        workspaceTab.ConfigTab.PathParameters.CollectionChanged -= OnConfigCollectionChanged;
        workspaceTab.ConfigTab.Headers.CollectionChanged -= OnConfigCollectionChanged;
        workspaceTab.ConfigTab.FormFields.CollectionChanged -= OnConfigCollectionChanged;
        workspaceTab.ResponseSection.PropertyChanged -= OnResponseSectionPropertyChanged;
    }

    private void OnConfigTabPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (IsDisposed || DeferSnapshotRefresh())
        {
            return;
        }

        if (e.PropertyName is nameof(RequestConfigTabViewModel.RequestName)
            or nameof(RequestConfigTabViewModel.RequestDescription)
            or nameof(RequestConfigTabViewModel.RequestBody)
            or nameof(RequestConfigTabViewModel.SelectedBodyMode)
            or nameof(RequestConfigTabViewModel.SelectedBodyModeOption)
            or nameof(RequestConfigTabViewModel.IgnoreSslErrors))
        {
            OnPropertyChanged(nameof(CurrentHttpInterfaceName));
            OnPropertyChanged(nameof(CurrentQuickRequestName));
            // 请求体/名称等每键触发的高频属性：合并 200ms 内的连续刷新，避免每键全量重算预览与 curl 片段
            ScheduleComputedStateRefresh();
        }
        else if (e.PropertyName is not null)
        {
            RefreshComputedState();
        }
    }

    private System.Timers.Timer? _computedStateDebounceTimer;

    /// <summary>合并 200ms 内的连续属性变化，停顿后再执行重计算（URL 变量替换、curl 片段等）。</summary>
    private void ScheduleComputedStateRefresh()
    {
        if (IsDisposed)
        {
            return;
        }

        // 重试按钮执行当前请求，不能等到预览防抖结束后才移除旧入口。
        RefreshResponseMatch(ActiveWorkspaceTab);

        if (_computedStateDebounceTimer is null)
        {
            // 用 System.Timers 而非 DispatcherTimer：不依赖/不隐式初始化 UI Dispatcher；
            // 到期回调由 OnComputedStateDebounceElapsed 统一 marshal 回 UI 线程
            var timer = new System.Timers.Timer(200) { AutoReset = false };
            timer.Elapsed += (_, _) => OnComputedStateDebounceElapsed();
            _computedStateDebounceTimer = timer;
        }

        _computedStateDebounceTimer.Stop();
        _computedStateDebounceTimer.Start();
    }

    private void OnComputedStateDebounceElapsed()
    {
        // System.Timers 到期回调在线程池线程：视图绑定按约定应收到 UI 线程通知，统一 marshal 后再重算；
        // 单元测试无 Avalonia 运行时（Application.Current 为 null）时保持原线程，与 FormatBodyInBackgroundAsync 的守卫一致
        if (Avalonia.Application.Current is null)
        {
            RunComputedStateRefresh();
            return;
        }

        Dispatcher.UIThread.Post(RunComputedStateRefresh);
    }

    private void RunComputedStateRefresh()
    {
        if (IsDisposed)
        {
            return;
        }

        RefreshComputedState();
        RefreshRequestCodeDialogTail();
    }

    private void OnConfigCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (IsDisposed || DeferSnapshotRefresh())
        {
            return;
        }

        RefreshComputedState();
    }

    private void OnResponseSectionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (IsDisposed || DeferSnapshotRefresh())
        {
            return;
        }

        if (e.PropertyName is nameof(ResponseSectionViewModel.PlaceholderTitle) or nameof(ResponseSectionViewModel.HasResponse))
            OnPropertyChanged(nameof(ResponsePlaceholderHint));

        if (e.PropertyName is nameof(ResponseSectionViewModel.HasResponse)
            or nameof(ResponseSectionViewModel.StatusText)
            or nameof(ResponseSectionViewModel.CompletedRequest)
            or nameof(ResponseSectionViewModel.IsLoading)
            or nameof(ResponseSectionViewModel.IsReadingBody)
            or nameof(ResponseSectionViewModel.BodyText))
        {
            RefreshComputedState();
        }
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CopyRequestCodeCommand))]
    private bool canCopyRequestCode = true;

    private IReadOnlyDictionary<string, string> GetExampleVariables() =>
        new Dictionary<string, string>(_workspaceContext.GetActiveVariables(), StringComparer.OrdinalIgnoreCase);

    private void RefreshRequestCodeDialogContent()
    {
        RequestCodeTitle = "生成代码";
        RequestCodeCopiedHint = string.Empty;
        try
        {
            (RequestCodeCurlCommand, RequestCodeWgetCommand, RequestCodePowerShellCommand, RequestCodeCSharpCommand) =
                ProjectHttpDocumentFormatter.BuildSnippets(SelectedMethod, RequestUrl, CurrentHttpInterfaceBaseUrl, ConfigTab, GetExampleVariables());
            CanCopyRequestCode = true;
        }
        catch (Exception exception)
        {
            // 所有示例共用请求配置。清除上次生成的内容，避免切换语言后仍能复制旧命令。
            CanCopyRequestCode = false;
            RequestCodeCurlCommand = RequestCodeWgetCommand = RequestCodePowerShellCommand = RequestCodeCSharpCommand =
                $"生成请求代码失败：{exception.Message}";
        }
        OnPropertyChanged(nameof(CurrentRequestCodeTitle));
        OnPropertyChanged(nameof(CurrentRequestCodeLanguageTitle));
        OnPropertyChanged(nameof(CurrentRequestCodeCurlCommand));
        OnPropertyChanged(nameof(CurrentRequestCodeWgetCommand));
        OnPropertyChanged(nameof(CurrentRequestCodePowerShellCommand));
        OnPropertyChanged(nameof(CurrentRequestCodeCSharpCommand));
    }

    private void ClearRequestCodeDialogContent()
    {
        RequestCodeTitle = string.Empty;
        RequestCodeCurlCommand = string.Empty;
        RequestCodeWgetCommand = string.Empty;
        RequestCodePowerShellCommand = string.Empty;
        RequestCodeCSharpCommand = string.Empty;
        SelectedRequestCodeLanguage = 0;
        SelectedRequestCodeTab = 0;
        OnPropertyChanged(nameof(CurrentRequestCodeTitle));
        OnPropertyChanged(nameof(CurrentRequestCodeLanguageTitle));
        OnPropertyChanged(nameof(CurrentRequestCodeCurlCommand));
        OnPropertyChanged(nameof(CurrentRequestCodeWgetCommand));
        OnPropertyChanged(nameof(CurrentRequestCodePowerShellCommand));
        OnPropertyChanged(nameof(CurrentRequestCodeCSharpCommand));
    }

    partial void OnSelectedRequestCodeLanguageChanged(int value)
    {
        OnPropertyChanged(nameof(CurrentRequestCodeLanguageTitle));
        OnPropertyChanged(nameof(IsShellRequestCodeLanguageSelected));
        OnPropertyChanged(nameof(IsCSharpRequestCodeLanguageSelected));
        RequestCodeCopiedHint = string.Empty;
    }

    partial void OnSelectedRequestCodeTabChanged(int value)
    {
        RequestCodeCopiedHint = string.Empty;
    }

    private string BuildResolvedRequestPreviewText(out int? queryCount)
    {
        queryCount = null;
        var workspace = ActiveWorkspaceTab;
        if (workspace is null || workspace.IsLandingTab || string.IsNullOrWhiteSpace(workspace.RequestUrl))
        {
            return string.Empty;
        }

        if (workspace.RequestUrl.Length > ResolvedPreviewUrlLengthLimit)
        {
            return "发送预览不可用：请求地址过长，请确认粘贴内容是否只包含 URL。";
        }

        if (workspace.RequestUrl.Contains('\r') || workspace.RequestUrl.Contains('\n'))
        {
            return "发送预览不可用：请求地址包含换行，请确认粘贴内容是否只包含 URL。";
        }

        var variables = new Dictionary<string, string>(_workspaceContext.GetActiveVariables(), StringComparer.OrdinalIgnoreCase);
        var baseUrl = RequestExecutionService.ReplaceVariables(_workspaceContext.GetCurrentBaseUrl(), variables);
        if (!string.IsNullOrWhiteSpace(baseUrl))
        {
            variables["baseUrl"] = baseUrl;
        }

        try
        {
            // URL 预览只需要路径与查询参数，不能为它序列化整份表单或复制请求正文。
            var snapshot = new RequestSnapshotDto
            {
                Method = workspace.SelectedMethod,
                Url = workspace.RequestUrl,
                Auth = workspace.ConfigTab.HasQueryApiKey ? workspace.ConfigTab.AuthPanel?.BuildSnapshot() : null,
                QueryParameters = workspace.ConfigTab.QueryParameters.Select(item => new RequestKeyValueDto
                {
                    Name = item.Name, Value = item.Value, IsEnabled = item.IsEnabled, ReplaceExisting = item.ReplaceExisting
                }).ToList(),
                PathParameters = workspace.ConfigTab.PathParameters.Select(item => new RequestKeyValueDto
                {
                    Name = item.Name, Value = item.Value, IsEnabled = item.IsEnabled
                }).ToList()
            };
            var finalUrl = RequestExecutionService.BuildUrl(snapshot, baseUrl, variables);
            var source = string.Empty;
            if (snapshot.Auth is not null && workspace.ConfigTab.AuthPanel is { } auth)
            {
                // 与发送共用键名校验、冲突判断和编码规则，预览只追加掩码。
                var resolved = RequestAuthResolver.Resolve(snapshot, new RequestAuthExecutionContext
                {
                    TemporaryCredential = auth.HasTemporaryCredential ? auth.Credential : string.Empty
                }, variables, finalUrl);
                if (resolved is { Details.Location: "query" })
                {
                    finalUrl = RequestAuthResolver.AppendQuery(finalUrl, resolved.Details.Name, resolved.MaskedValue);
                    source = "（来自 Auth · API Key）";
                }
            }
            // 复用合并后的地址，计入 URL 自带项、同名替换以及认证追加的参数。
            var start = finalUrl.IndexOf('?');
            queryCount = start < 0 ? 0 : finalUrl[(start + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries).Length;
            return $"发送预览：{snapshot.Method.ToUpperInvariant()} {finalUrl}{source}";
        }
        catch (Exception exception)
        {
            return $"发送预览不可用：{exception.Message}";
        }
    }

    private bool RefreshResponseMatch(RequestWorkspaceTabViewModel? workspace)
    {
        if (workspace?.ResponseSection is not { HasResponse: true, IsLoading: false, IsReadingBody: false } response)
            return false;

        var environment = _workspaceContext.GetEnvironment();
        var displayed = response.DisplayRequest;
        if (displayed is not null && !displayed.Matches(workspace, environment))
        {
            response.Reset(needsResend: true);
            return false;
        }

        // 历史载入时的编辑配置只能用来判断是否修改，文档仍以实发记录为准。
        return response.CompletedRequest is { } sent
            && (ReferenceEquals(displayed, sent) || sent.Matches(workspace, environment));
    }

    private void RefreshComputedState()
    {
        var workspace = ActiveWorkspaceTab;
        var configTab = ResolveWorkspaceTabOrFallback().ConfigTab;
        var responseSection = ResolveWorkspaceTabOrFallback().ResponseSection;
        var currentHttpInterfaceName = workspace?.InterfaceDisplayName ?? string.Empty;

        SetComputedProperty(ref _currentEditorTitle, workspace?.EditorTitle ?? "新建...", nameof(CurrentEditorTitle));
        SetComputedProperty(ref _currentEditorDescription, workspace?.EditorDescription ?? "从下方卡片中选择要创建的工作内容。", nameof(CurrentEditorDescription));
        SetComputedProperty(ref _currentEditorPrimaryActionText, workspace?.PrimaryActionText ?? "保存", nameof(CurrentEditorPrimaryActionText));
        SetComputedProperty(ref _currentEditorUrlWatermark, workspace?.UrlWatermark ?? "输入请求地址", nameof(CurrentEditorUrlWatermark));
        SetComputedProperty(ref _currentHttpInterfaceBaseUrl, workspace?.IsHttpInterfaceTab == true ? _workspaceContext.GetCurrentBaseUrl() : string.Empty, nameof(CurrentHttpInterfaceBaseUrl));
        SetComputedProperty(ref _currentHttpInterfaceDisplayName, string.IsNullOrWhiteSpace(currentHttpInterfaceName) ? "未命名接口" : currentHttpInterfaceName.Trim(), nameof(CurrentHttpInterfaceDisplayName));
        SetComputedProperty(ref _isQuickRequestEditor, workspace?.IsQuickRequestTab ?? false, nameof(IsQuickRequestEditor));
        SetComputedProperty(ref _isHttpInterfaceEditor, workspace?.IsHttpInterfaceTab ?? false, nameof(IsHttpInterfaceEditor));
        SetComputedProperty(ref _isHttpDebugEditorMode, workspace?.IsHttpDebugView ?? false, nameof(IsHttpDebugEditorMode));
        SetComputedProperty(ref _isHttpDocumentPreviewMode, workspace?.IsHttpDocumentPreviewView ?? false, nameof(IsHttpDocumentPreviewMode));
        SetComputedProperty(ref _currentContentMode, ResolveCurrentContentMode(), nameof(CurrentContentMode));
        SetComputedProperty(ref _showHttpWorkbenchContent, _isHttpInterfaceEditor && !_isHttpDocumentPreviewMode, nameof(ShowHttpWorkbenchContent));
        SetComputedProperty(ref _showHttpDocumentPreviewContent, _isHttpInterfaceEditor && _isHttpDocumentPreviewMode, nameof(ShowHttpDocumentPreviewContent));
        SetComputedProperty(ref _showSaveHttpCaseAction, _isHttpInterfaceEditor, nameof(ShowSaveHttpCaseAction));
        var isEditingHttpCase = _isHttpInterfaceEditor && !string.IsNullOrWhiteSpace(workspace?.EditingCaseId);
        SetComputedProperty(ref _isEditingHttpCase, isEditingHttpCase, nameof(IsEditingHttpCase));
        SetComputedProperty(ref _currentHttpCaseContextText,
            isEditingHttpCase ? $"用例模式 · {workspace!.HttpCaseName}" : "接口模式",
            nameof(CurrentHttpCaseContextText));
        RefreshHttpSaveState(workspace);
        SetComputedProperty(ref _currentEditorBaseUrlCaption, ResolveCurrentEditorBaseUrlCaption(), nameof(CurrentEditorBaseUrlCaption));

        var resolvedRequestPreviewText = BuildResolvedRequestPreviewText(out var queryCount);
        var queryHint = queryCount.HasValue ? $"已配置 {configTab.QueryParameterCountText}，生效 {queryCount}"
            : $"已配置 {configTab.QueryParameterCountText}，请先补全请求配置以确认生效数量";
        SetComputedProperty(ref _queryCountHint, queryHint, nameof(QueryCountHint));
        var headerCount = configTab.Headers.Count(item => item.IsEnabled && !string.IsNullOrWhiteSpace(item.Name));
        SetComputedProperty(ref _headerCountHint, $"已配置 {configTab.HeaderCountText}，生效 {headerCount}（不含自动请求头）",
            nameof(HeaderCountHint));
        SetComputedProperty(ref _resolvedRequestPreviewText, resolvedRequestPreviewText, nameof(ResolvedRequestPreviewText));
        SetComputedProperty(ref _hasResolvedRequestPreview, !string.IsNullOrWhiteSpace(resolvedRequestPreviewText), nameof(HasResolvedRequestPreview));

        // 只在文档可见时合并请求示例，表格、地址、空状态及 cURL 共用同一个结果。
        var document = _isHttpDocumentPreviewMode ? ResolveDocumentRequest() : null;
        SetComputedProperty(ref _documentQuery, document?.Query ?? [], nameof(DocumentQuery));
        SetComputedProperty(ref _documentHeaders, document?.Headers ?? [], nameof(DocumentHeaders));
        var hasHttpDocumentParameters = _documentQuery.Count > 0;
        var hasHttpDocumentHeaders = _documentHeaders.Count > 0;
        var hasBody = document?.HasBody ?? false;
        var hasHttpDocumentRequestDetails = hasHttpDocumentParameters || hasHttpDocumentHeaders || hasBody;
        SetComputedProperty(ref _hasHttpDocumentParameters, hasHttpDocumentParameters, nameof(HasHttpDocumentParameters));
        SetComputedProperty(ref _hasHttpDocumentHeaders, hasHttpDocumentHeaders, nameof(HasHttpDocumentHeaders));
        SetComputedProperty(ref _hasHttpDocumentRequestDetails, hasHttpDocumentRequestDetails, nameof(HasHttpDocumentRequestDetails));
        SetComputedProperty(ref _hasDocumentExampleError, document?.Error.Length > 0, nameof(HasDocumentExampleError));
        SetComputedProperty(ref _showHttpDocumentRequestEmpty, !hasHttpDocumentRequestDetails && !_hasDocumentExampleError, nameof(ShowHttpDocumentRequestEmpty));
        SetComputedProperty(ref _currentHttpDocumentBodyModeText, hasBody
            ? (configTab.SelectedBodyModeOption?.DisplayName ?? configTab.SelectedBodyMode)
            : "无", nameof(CurrentHttpDocumentBodyModeText));
        SetComputedProperty(ref _currentHttpDocumentUrl, document?.Url ?? string.Empty, nameof(CurrentHttpDocumentUrl));

        // 发送期间调试区仍保留上次结果，文档等本次完成或取消后再判断是否匹配。
        var pending = responseSection.IsLoading || responseSection.IsReadingBody;
        var matches = RefreshResponseMatch(workspace);
        var needsResend = responseSection.HasResponse || responseSection.NeedsResend;
        SetComputedProperty(ref _hasMatchingDocumentResponse, matches, nameof(HasMatchingDocumentResponse));
        var status = pending ? "等待响应"
            : matches ? ResolveCurrentResponseValidationResultText(responseSection)
            : needsResend ? "需重新发送" : "尚未发送";
        SetComputedProperty(ref _currentResponseValidationResultText, status, nameof(CurrentResponseValidationResultText));
        SetComputedProperty(ref _currentHttpDocumentResponseSummary, pending || matches
            ? status
            : needsResend ? "当前请求尚无匹配响应" : "等待调试后生成响应示例", nameof(CurrentHttpDocumentResponseSummary));
        var hasHttpDocumentBodyPreview = matches && !string.IsNullOrWhiteSpace(responseSection.BodyText);
        SetComputedProperty(ref _hasHttpDocumentBodyPreview, hasHttpDocumentBodyPreview, nameof(HasHttpDocumentBodyPreview));
        SetComputedProperty(ref _currentHttpDocumentBodyPreview, hasHttpDocumentBodyPreview
            ? responseSection.BodyText
            : "{ }", nameof(CurrentHttpDocumentBodyPreview));
        SetComputedProperty(ref _currentHttpDocumentCurlSnippet, document?.Curl ?? string.Empty, nameof(CurrentHttpDocumentCurlSnippet));
        SetComputedProperty(ref _canGenerateRequestCode, workspace is not null && !workspace.IsLandingTab, nameof(CanGenerateRequestCode));
    }

    /// <summary>保存状态属于低成本状态，编辑字段后立即刷新，避免等待预览防抖造成 chip 滞后。</summary>
    private void RefreshHttpSaveState(RequestWorkspaceTabViewModel? workspace = null)
    {
        workspace ??= ActiveWorkspaceTab;
        var hasCurrentHttpUnsavedChanges = _isHttpInterfaceEditor && workspace?.HasUnsavedChanges == true;
        var isNew = string.IsNullOrEmpty(workspace?.EditingInterfaceId) && string.IsNullOrEmpty(workspace?.EditingCaseId);
        SetComputedProperty(ref _isNewHttpInterface, isNew && !hasCurrentHttpUnsavedChanges, nameof(IsNewHttpInterface));
        var state = isNew
            ? (hasCurrentHttpUnsavedChanges ? "未保存" : "新建")
            : (hasCurrentHttpUnsavedChanges ? "有未保存修改" : "已保存");
        SetComputedProperty(ref _currentHttpSaveStateText, state,
            nameof(CurrentHttpSaveStateText));
        SetComputedProperty(ref _hasCurrentHttpUnsavedChanges,
            hasCurrentHttpUnsavedChanges,
            nameof(HasCurrentHttpUnsavedChanges));
    }

    private string ResolveCurrentEditorBaseUrlCaption()
    {
        var url = RequestUrl;
        if (url.Contains("{{"))
        {
            var variables = new Dictionary<string, string>(_workspaceContext.GetActiveVariables(), StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(CurrentHttpInterfaceBaseUrl))
                variables["baseUrl"] = RequestExecutionService.ReplaceVariables(CurrentHttpInterfaceBaseUrl, variables);
            url = RequestExecutionService.ReplaceVariables(url, variables);
        }
        if (ProjectRequestWorkflowViewModel.HasAbsoluteHttpUrl(url))
            return "完整地址";
        if (RequestExecutionService.HasHttpScheme(url))
            return "地址无效";

        if (_isHttpInterfaceEditor)
        {
            return string.IsNullOrWhiteSpace(_workspaceContext.GetCurrentBaseUrl())
                ? "当前环境未配置 BaseUrl"
                : _workspaceContext.GetCurrentBaseUrl();
        }

        return _isQuickRequestEditor ? "完整地址" : string.Empty;
    }

    private HttpDocumentRequest ResolveDocumentRequest() =>
        ProjectHttpDocumentFormatter.BuildDocumentRequest(SelectedMethod, RequestUrl, CurrentHttpInterfaceBaseUrl, ConfigTab, GetExampleVariables());

    private static string ResolveCurrentResponseValidationResultText(ResponseSectionViewModel responseSection)
    {
        if (string.IsNullOrWhiteSpace(responseSection.StatusText))
        {
            return "已收到响应";
        }

        if (string.Equals(responseSection.StatusText, "请求失败", StringComparison.OrdinalIgnoreCase))
        {
            return "请求失败";
        }

        if (responseSection.StatusText.StartsWith("HTTP ", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(responseSection.StatusText["HTTP ".Length..], out var code))
        {
            return code is >= 200 and < 300 ? $"成功 ({code})" : $"HTTP {code}";
        }

        return responseSection.StatusText;
    }

    private void SetEditorRequestName(string? value)
    {
        if (ActiveWorkspaceTab is null)
        {
            return;
        }

        var normalizedValue = value?.Trim() ?? string.Empty;
        if (ActiveWorkspaceTab.ConfigTab.RequestName == normalizedValue)
        {
            return;
        }

        ActiveWorkspaceTab.ConfigTab.RequestName = normalizedValue;
        // 接口/请求名输入框每键路径：立即只广播廉价绑定，全量重算并入 200ms 防抖（与 RequestUrl 一致）
        NotifyWorkspaceEditorChanged();
    }

    private RequestEditorContentMode ResolveCurrentContentMode()
    {
        if (ActiveWorkspaceTab is null || ActiveWorkspaceTab.IsLandingTab)
        {
            return RequestEditorContentMode.None;
        }

        if (ActiveWorkspaceTab.IsQuickRequestTab)
        {
            return RequestEditorContentMode.QuickRequest;
        }

        if (ActiveWorkspaceTab.IsHttpDocumentPreviewView)
        {
            return RequestEditorContentMode.HttpDocumentPreview;
        }

        return ActiveWorkspaceTab.IsHttpInterfaceTab
            ? RequestEditorContentMode.HttpWorkbench
            : RequestEditorContentMode.None;
    }

    private void SetComputedProperty<T>(ref T field, T value, string propertyName)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return;
        }

        field = value;
        OnPropertyChanged(propertyName);
    }

    internal static string NormalizeRequestUrlInput(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var trimmed = value.Trim();
        // 单行完整地址的路径和查询串允许空格。只在其他文本里按空白提取网址。
        if (RequestExecutionService.HasHttpScheme(trimmed) && !trimmed.AsSpan().ContainsAny('\r', '\n'))
            return CleanUrlCandidate(trimmed);

        // 相对地址的片段即使含完整网址，也不能把它提取成新的请求目标。
        if (trimmed.StartsWith('/') && trimmed.Contains('#') && !trimmed.AsSpan().ContainsAny('\r', '\n'))
            return trimmed;

        var urlMatch = HttpUrlRegex().Match(trimmed);
        if (urlMatch.Success)
        {
            return CleanUrlCandidate(urlMatch.Value);
        }

        return trimmed
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault() ?? string.Empty;
    }

    private static string CleanUrlCandidate(string value)
    {
        return value
            .Trim()
            .Trim('\'', '"', '`', '<', '>')
            .TrimEnd('\\', ',', ';');
    }

    [GeneratedRegex("https?://[^\\s'\\\"<>]+", RegexOptions.IgnoreCase)]
    private static partial Regex HttpUrlRegex();

    protected override void DisposeManaged()
    {
        _computedStateDebounceTimer?.Stop();
        _computedStateDebounceTimer?.Dispose();
        _computedStateDebounceTimer = null;
        DetachWorkspaceSubscriptions(_subscribedWorkspaceTab);
        _subscribedWorkspaceTab = null;
    }
}
