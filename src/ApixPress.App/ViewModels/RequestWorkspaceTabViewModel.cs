using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;
using ApixPress.App.ViewModels.Base;

namespace ApixPress.App.ViewModels;

public partial class RequestWorkspaceTabViewModel : ViewModelBase
{
    private const string DefaultInterfaceFolderPath = "";
    private bool _dirtySinceClean;
    private int _bulkStateMutationDepth;
    private bool _hasUnsavedChanges;
    private bool _dirtyStateUpdatePending;
    private bool _tabHeaderUpdatePending;
    private string? _caseParentName;

    private static class WorkspaceEntryTypes
    {
        public const string Landing = "landing";
        public const string InterfaceRoot = "interface-root";
        public const string QuickRequest = "quick-request";
        public const string HttpInterface = "http-interface";
    }

    public RequestWorkspaceTabViewModel(IFilePickerService? filePickerService = null)
    {
        ConfigTab = new RequestConfigTabViewModel(filePickerService);
        ResponseSection = new ResponseSectionViewModel(filePickerService);

        ConfigTab.PropertyChanged += OnConfigTabPropertyChanged;
        ConfigTab.PathParametersEdited += OnPathParametersEdited;
        ConfigTab.ParameterDescriptionEdited += MarkDirtyFromUserEdit;
        UpdateTabHeader();
    }

    public RequestConfigTabViewModel ConfigTab { get; }
    public ResponseSectionViewModel ResponseSection { get; }

    internal void AttachAuthPanel(RequestAuthPanelViewModel authPanel)
    {
        if (ConfigTab.AuthPanel is { } previous)
            previous.SavedConfigurationChanged -= MarkDirtyFromUserEdit;
        ConfigTab.AuthPanel = authPanel;
        authPanel.SavedConfigurationChanged += MarkDirtyFromUserEdit;
    }

    /// <summary>请求地址的就地校验提示，编辑地址后清除。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUrlValidationError))]
    private string urlValidationMessage = string.Empty;

    public bool HasUrlValidationError => !string.IsNullOrEmpty(UrlValidationMessage);

    /// <summary>快照回填期间不计算中间态预览，由最终工作区通知统一刷新。</summary>
    internal bool IsApplyingState => _bulkStateMutationDepth > 0;

    [ObservableProperty]
    private string id = Guid.NewGuid().ToString("N");

    [ObservableProperty]
    private string entryType = WorkspaceEntryTypes.Landing;

    [ObservableProperty]
    private string selectedMethod = "GET";

    [ObservableProperty]
    private string requestUrl = string.Empty;

    [ObservableProperty]
    private string interfaceFolderPath = DefaultInterfaceFolderPath;

    [ObservableProperty]
    private string httpCaseName = string.Empty;

    [ObservableProperty]
    private string sourceEndpointId = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSavedQuickRequest))]
    private string editingQuickRequestId = string.Empty;

    public bool HasSavedQuickRequest => !string.IsNullOrWhiteSpace(EditingQuickRequestId);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveInterfaceTreeItemId))]
    private string editingInterfaceId = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveInterfaceTreeItemId))]
    private string editingCaseId = string.Empty;

    public string ActiveInterfaceTreeItemId => string.IsNullOrEmpty(EditingCaseId) ? EditingInterfaceId : EditingCaseId;

    /// <summary>当前绑定的快捷请求上次保存时的名称。</summary>
    [ObservableProperty]
    private string? savedQuickRequestName;

    [ObservableProperty]
    private int httpEditorViewIndex;

    // 只随当前标签驻留内存，不属于要保存或发送的请求配置。
    internal double DocumentScrollY { get; set; }
    internal event Action? DocumentPositionReset;

    private void ResetDocumentPosition()
    {
        DocumentScrollY = 0;
        DocumentPositionReset?.Invoke();
    }

    [ObservableProperty]
    private bool isActive;

    [ObservableProperty]
    private bool showInTabStrip = true;

    [ObservableProperty]
    private bool isPinned;

    [ObservableProperty]
    private bool isCloseDiscardPending;

    [ObservableProperty]
    private string headerText = "新建...";

    internal Action<RequestWorkspaceTabViewModel>? CloseRequested { get; set; }
    internal Action<RequestWorkspaceTabViewModel>? CloseOtherRequested { get; set; }
    internal Action? CloseAllRequested { get; set; }

    public bool IsLandingTab => EntryType == WorkspaceEntryTypes.Landing;
    public bool IsInterfaceRootTab => EntryType == WorkspaceEntryTypes.InterfaceRoot;
    public bool IsQuickRequestTab => EntryType == WorkspaceEntryTypes.QuickRequest;
    public bool IsHttpInterfaceTab => EntryType == WorkspaceEntryTypes.HttpInterface;
    public bool IsHttpDebugView => IsHttpInterfaceTab && HttpEditorViewIndex == 0;
    public bool IsHttpDocumentPreviewView => IsHttpInterfaceTab && HttpEditorViewIndex == 1;
    public bool ShowMethodBadge => IsHttpInterfaceTab;
    public string MethodBadgeText => SelectedMethod;
    public bool CanCloseFromTab => !IsPinned;
    [ObservableProperty]
    private bool isDetailReady = true;

    public bool HasUnsavedChanges => _hasUnsavedChanges;
    public bool ShowUnsavedChanges => HasUnsavedChanges;
    public bool CanReuseForWorkspaceNavigation => !IsPinned && !IsLandingTab && !IsInterfaceRootTab && !HasUnsavedChanges;
    public string PinMenuHeader => IsPinned ? "取消固定标签页" : "固定标签页";
    public string EditorTitle => IsHttpInterfaceTab ? "HTTP 接口" : IsQuickRequestTab ? "快捷请求" : IsInterfaceRootTab ? "根目录" : "新建...";
    public string EditorDescription => IsHttpInterfaceTab
        ? "HTTP 接口会自动使用当前环境的 BaseUrl，请在右侧输入相对路径。"
        : IsQuickRequestTab
            ? "快捷请求不固定 BaseUrl，请输入完整的 http:// 或 https:// 地址。"
            : IsInterfaceRootTab
                ? "根目录承载当前模块下的 Auth 与全部接口。"
            : "从下方卡片中选择要创建的工作内容。";
    public string PrimaryActionText => IsHttpInterfaceTab ? "保存接口" : "保存";
    public string UrlWatermark => IsHttpInterfaceTab ? "接口路径，如 /起始" : "输入完整地址，如 https://api.example.com/users";

    public void ConfigureAsLanding()
    {
        RunWithBulkStateMutation(() =>
        {
            EntryType = WorkspaceEntryTypes.Landing;
            IsDetailReady = true;
            ConfigTab.AuthPanel?.ApplySnapshot(null, isHttpInterface: false);
            SelectedMethod = "GET";
            RequestUrl = string.Empty;
            InterfaceFolderPath = DefaultInterfaceFolderPath;
            HttpCaseName = string.Empty;
            SourceEndpointId = string.Empty;
            EditingQuickRequestId = string.Empty;
            EditingInterfaceId = string.Empty;
            EditingCaseId = string.Empty;
            HttpEditorViewIndex = 0;
            ResetDocumentPosition();
            ConfigTab.Reset();
            ResponseSection.Reset();
        });

        MarkCleanState();
    }

    public void ConfigureAsQuickRequest()
    {
        RunWithBulkStateMutation(() =>
        {
            EntryType = WorkspaceEntryTypes.QuickRequest;
            IsDetailReady = true;
            ConfigTab.AuthPanel?.ApplySnapshot(null, isHttpInterface: false);
            SelectedMethod = "GET";
            RequestUrl = string.Empty;
            InterfaceFolderPath = DefaultInterfaceFolderPath;
            HttpCaseName = string.Empty;
            SourceEndpointId = string.Empty;
            EditingQuickRequestId = string.Empty;
            EditingInterfaceId = string.Empty;
            EditingCaseId = string.Empty;
            HttpEditorViewIndex = 0;
            ResetDocumentPosition();
            ConfigTab.Reset();
            ResponseSection.Reset();
        });

        MarkCleanState();
    }

    public void ConfigureAsInterfaceRoot()
    {
        RunWithBulkStateMutation(() =>
        {
            EntryType = WorkspaceEntryTypes.InterfaceRoot;
            IsDetailReady = true;
            ConfigTab.AuthPanel?.ApplySnapshot(null, isHttpInterface: false);
            SelectedMethod = "GET";
            RequestUrl = string.Empty;
            InterfaceFolderPath = DefaultInterfaceFolderPath;
            HttpCaseName = string.Empty;
            SourceEndpointId = string.Empty;
            EditingQuickRequestId = string.Empty;
            EditingInterfaceId = string.Empty;
            EditingCaseId = string.Empty;
            HttpEditorViewIndex = 0;
            ResetDocumentPosition();
            ConfigTab.Reset();
            ResponseSection.Reset();
        });

        MarkCleanState();
    }

    /// <summary>打开新建 HTTP 接口编辑；传入目录路径时接口归属该目录，空值落在根目录。</summary>
    public void ConfigureAsHttpInterface(string? folderPath = null)
    {
        RunWithBulkStateMutation(() =>
        {
            EntryType = WorkspaceEntryTypes.HttpInterface;
            IsDetailReady = true;
            ConfigTab.AuthPanel?.ApplySnapshot(null, isHttpInterface: true);
            SelectedMethod = "GET";
            RequestUrl = string.Empty;
            InterfaceFolderPath = ProjectWorkspaceTreeBuilder.NormalizeFolderPath(folderPath ?? string.Empty);
            HttpCaseName = string.Empty;
            SourceEndpointId = string.Empty;
            EditingQuickRequestId = string.Empty;
            EditingInterfaceId = string.Empty;
            EditingCaseId = string.Empty;
            HttpEditorViewIndex = 0;
            ResetDocumentPosition();
            ConfigTab.Reset();
            ResponseSection.Reset();
        });

        MarkCleanState();
    }

    public void ApplySavedRequest(RequestCaseDto source, RequestCaseDto? parentInterface = null, string? latestCaseName = null)
    {
        var isSameRequest = IsSameSavedRequest(source);
        // 从摘要切到详情时，快照及干净状态全部回填完成后才能放开发送。
        if (!source.HasLoadedDetail) IsDetailReady = false;
        RunWithBulkStateMutation(() =>
        {
            if (!isSameRequest)
            {
                ResetDocumentPosition();
                ResponseSection.Reset();
            }

            switch (source.EntryType)
            {
                case WorkspaceEntryTypes.HttpInterface:
                    EntryType = WorkspaceEntryTypes.HttpInterface;
                    EditingInterfaceId = source.Id;
                    EditingCaseId = string.Empty;
                    EditingQuickRequestId = string.Empty;
                    SavedQuickRequestName = null;
                    InterfaceFolderPath = string.IsNullOrWhiteSpace(source.FolderPath) ? DefaultInterfaceFolderPath : source.FolderPath;
                    HttpCaseName = latestCaseName ?? string.Empty;
                    SourceEndpointId = source.RequestSnapshot.EndpointId;
                    break;
                case "http-case":
                    EntryType = WorkspaceEntryTypes.HttpInterface;
                    EditingCaseId = source.Id;
                    EditingQuickRequestId = string.Empty;
                    SavedQuickRequestName = null;
                    EditingInterfaceId = parentInterface?.Id ?? source.ParentId;
                    InterfaceFolderPath = !string.IsNullOrWhiteSpace(parentInterface?.FolderPath)
                        ? parentInterface.FolderPath
                        : string.IsNullOrWhiteSpace(source.FolderPath)
                            ? DefaultInterfaceFolderPath
                            : source.FolderPath;
                    HttpCaseName = source.Name;
                    SourceEndpointId = !string.IsNullOrWhiteSpace(source.RequestSnapshot.EndpointId)
                        ? source.RequestSnapshot.EndpointId
                        : parentInterface?.RequestSnapshot.EndpointId ?? string.Empty;
                    break;
                default:
                    EntryType = WorkspaceEntryTypes.QuickRequest;
                    EditingQuickRequestId = source.Id;
                    SavedQuickRequestName = source.Name;
                    EditingInterfaceId = string.Empty;
                    EditingCaseId = string.Empty;
                    InterfaceFolderPath = DefaultInterfaceFolderPath;
                    HttpCaseName = string.Empty;
                    SourceEndpointId = source.RequestSnapshot.EndpointId;
                    break;
            }

            _caseParentName = parentInterface?.Name;
            ApplySnapshotCore(source.RequestSnapshot, keepTemporaryCredential: isSameRequest);
            if (source.EntryType == "http-case" && parentInterface is not null && string.IsNullOrWhiteSpace(ConfigTab.RequestName))
            {
                ConfigTab.RequestName = parentInterface.Name;
            }
        });

        MarkCleanState();
        IsDetailReady = source.HasLoadedDetail;
    }

    // 子用例和父接口共享接口 ID，查找标签与回填详情都要匹配实际编辑对象。
    internal bool IsSameSavedRequest(RequestCaseDto source)
    {
        return source.EntryType switch
        {
            ProjectTabRequestEntryTypes.HttpInterface => IsHttpInterfaceTab
                && string.IsNullOrWhiteSpace(EditingCaseId)
                && string.Equals(EditingInterfaceId, source.Id, StringComparison.OrdinalIgnoreCase),
            ProjectTabRequestEntryTypes.HttpCase => IsHttpInterfaceTab
                && string.Equals(EditingCaseId, source.Id, StringComparison.OrdinalIgnoreCase),
            ProjectTabRequestEntryTypes.QuickRequest => IsQuickRequestTab
                && string.Equals(EditingQuickRequestId, source.Id, StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }

    public void ApplySnapshot(RequestSnapshotDto snapshot, bool useGeneratedName = false)
    {
        IsDetailReady = true;
        RunWithBulkStateMutation(() =>
        {
            ResetDocumentPosition();
            ApplySnapshotCore(snapshot);
            if (useGeneratedName) ConfigTab.RequestName = string.Empty;
        });
        MarkCleanState();
    }

    public RequestSnapshotDto BuildSnapshot(string? requestNameOverride = null)
    {
        var resolvedRequestName = string.IsNullOrWhiteSpace(requestNameOverride)
            ? ResolveRequestName()
            : requestNameOverride.Trim();
        return ConfigTab.BuildRequestSnapshot(SourceEndpointId, SelectedMethod, RequestUrl, resolvedRequestName);
    }

    public string ResolveGeneratedRequestName()
    {
        var target = RequestUrl.Trim();
        if (IsHttpInterfaceTab)
        {
            return string.IsNullOrWhiteSpace(target)
                ? "新建 HTTP 接口"
                : $"{SelectedMethod} {target}";
        }

        return string.IsNullOrWhiteSpace(target)
            ? "快捷请求"
            : $"{SelectedMethod} {target}";
    }

    internal string InterfaceDisplayName => string.IsNullOrEmpty(EditingCaseId)
        ? ResolveRequestName() : _caseParentName ?? ResolveRequestName();

    public string ResolveRequestName()
    {
        if (!string.IsNullOrWhiteSpace(ConfigTab.RequestName))
        {
            return ConfigTab.RequestName.Trim();
        }

        return ResolveGeneratedRequestName();
    }

    public void MarkCleanState()
    {
        _dirtySinceClean = false;
        IsCloseDiscardPending = false;
        UpdateDirtyState(forceNotify: true);
    }

    /// <summary>用户编辑了签名覆盖的字段（方法/URL/名称/请求体/参数集合等）时置脏，O(1) 不再拼接全文签名。</summary>
    public void MarkDirtyFromUserEdit()
    {
        _dirtySinceClean = true;
        NotifyDirtyStateChanged();
    }

    /// <summary>仅刷新未保存状态展示，不置脏（非编辑性写回、联动赋值等场景）。</summary>
    public void NotifyDirtyStateChanged()
    {
        if (_bulkStateMutationDepth > 0)
        {
            _dirtyStateUpdatePending = true;
            return;
        }

        UpdateDirtyState(forceNotify: false);
    }

    private void UpdateDirtyState(bool forceNotify)
    {
        // 脏标志方案：相关属性一旦变化即置脏，避免每次按键在 UI 线程拼接全文签名做对比。
        // 代价是把内容改回原样仍视为未保存（与主流工具行为一致）。
        if (!forceNotify && _dirtySinceClean == _hasUnsavedChanges)
        {
            return;
        }

        var hasUnsavedChanges = _dirtySinceClean;
        if (!forceNotify && _hasUnsavedChanges == hasUnsavedChanges)
        {
            return;
        }

        _hasUnsavedChanges = hasUnsavedChanges;
        OnPropertyChanged(nameof(HasUnsavedChanges));
        OnPropertyChanged(nameof(ShowUnsavedChanges));
        OnPropertyChanged(nameof(CanReuseForWorkspaceNavigation));
    }

    [RelayCommand]
    private void TogglePin()
    {
        IsPinned = !IsPinned;
    }

    [RelayCommand]
    private void CloseCurrentFromTabMenu()
    {
        CloseRequested?.Invoke(this);
    }

    [RelayCommand]
    private void CloseOtherFromTabMenu()
    {
        CloseOtherRequested?.Invoke(this);
    }

    [RelayCommand]
    private void CloseAllFromTabMenu()
    {
        CloseAllRequested?.Invoke();
    }

    protected override void DisposeManaged()
    {
        if (ConfigTab.AuthPanel is { } auth)
        {
            auth.SavedConfigurationChanged -= MarkDirtyFromUserEdit;
            auth.ApplySnapshot(null, isHttpInterface: false);
        }
        ConfigTab.PropertyChanged -= OnConfigTabPropertyChanged;
        ConfigTab.PathParametersEdited -= OnPathParametersEdited;
        ConfigTab.ParameterDescriptionEdited -= MarkDirtyFromUserEdit;
        // 标签独占的子 VM 同步释放：ConfigTab/ResponseSection 各自的 CTS 与防抖资源不再悬挂
        ConfigTab.Dispose();
        ResponseSection.Dispose();
    }

    private void OnConfigTabPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (IsDisposed)
        {
            return;
        }

        if (e.PropertyName is nameof(RequestConfigTabViewModel.RequestName)
            or nameof(RequestConfigTabViewModel.RequestDescription))
        {
            RequestTabHeaderUpdate();
        }
    }

    private void OnPathParametersEdited(object? sender, EventArgs e)
    {
        if (IsDisposed || _bulkStateMutationDepth > 0)
        {
            return;
        }

        UrlValidationMessage = string.Empty;
        IsCloseDiscardPending = false;
        MarkDirtyFromUserEdit();
    }

    partial void OnEntryTypeChanged(string value)
    {
        IsCloseDiscardPending = false;
        OnPropertyChanged(nameof(IsLandingTab));
        OnPropertyChanged(nameof(IsInterfaceRootTab));
        OnPropertyChanged(nameof(IsQuickRequestTab));
        OnPropertyChanged(nameof(IsHttpInterfaceTab));
        OnPropertyChanged(nameof(IsHttpDebugView));
        OnPropertyChanged(nameof(IsHttpDocumentPreviewView));
        OnPropertyChanged(nameof(ShowMethodBadge));
        OnPropertyChanged(nameof(MethodBadgeText));
        OnPropertyChanged(nameof(EditorTitle));
        OnPropertyChanged(nameof(EditorDescription));
        OnPropertyChanged(nameof(PrimaryActionText));
        OnPropertyChanged(nameof(UrlWatermark));
        RequestTabHeaderUpdate();
        MarkDirtyFromUserEdit();
    }

    partial void OnSelectedMethodChanged(string value)
    {
        IsCloseDiscardPending = false;
        OnPropertyChanged(nameof(MethodBadgeText));
        RequestTabHeaderUpdate();
        MarkDirtyFromUserEdit();
    }

    partial void OnIsPinnedChanged(bool value)
    {
        OnPropertyChanged(nameof(CanCloseFromTab));
        OnPropertyChanged(nameof(CanReuseForWorkspaceNavigation));
        OnPropertyChanged(nameof(PinMenuHeader));
    }

    partial void OnRequestUrlChanged(string value)
    {
        ConfigTab.UpdateUrlQuery(value);
        ConfigTab.SynchronizePathParametersFromUrl(value);
        UrlValidationMessage = string.Empty;
        IsCloseDiscardPending = false;
        RequestTabHeaderUpdate();
        MarkDirtyFromUserEdit();
    }

    partial void OnInterfaceFolderPathChanged(string value)
    {
        IsCloseDiscardPending = false;
        MarkDirtyFromUserEdit();
    }

    partial void OnEditingCaseIdChanged(string value)
    {
        _caseParentName = null;
        RequestTabHeaderUpdate();
    }

    internal void UpdateCaseParentName(string? name)
    {
        // 用例快照里的接口名称可能是旧名，不能用标题刷新覆盖编辑器草稿。
        _caseParentName = name;
        RequestTabHeaderUpdate();
    }

    partial void OnHttpCaseNameChanged(string value)
    {
        RequestTabHeaderUpdate();
        IsCloseDiscardPending = false;
        MarkDirtyFromUserEdit();
    }

    partial void OnHttpEditorViewIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsHttpDebugView));
        OnPropertyChanged(nameof(IsHttpDocumentPreviewView));
        NotifyDirtyStateChanged();
    }

    internal string SuggestedCaseName
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(EditingCaseId) && !string.IsNullOrWhiteSpace(HttpCaseName))
                return HttpCaseName.Trim();

            var path = RequestUrl.Split('?', '#')[0].Trim();
            if (Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
                path = uri.AbsolutePath;
            return $"{SelectedMethod} {path}".Trim();
        }
    }

    public bool HasTabDescription => IsHttpInterfaceTab || IsQuickRequestTab;

    public string TabDescription => string.IsNullOrWhiteSpace(EditingCaseId)
        ? $"{SelectedMethod} {RequestUrl}"
        : $"{SelectedMethod} · {HttpCaseName} · {RequestUrl}";

    private void UpdateTabHeader()
    {
        OnPropertyChanged(nameof(HasTabDescription));
        OnPropertyChanged(nameof(TabDescription));
        HeaderText = EntryType switch
        {
            WorkspaceEntryTypes.Landing => "新建...",
            WorkspaceEntryTypes.InterfaceRoot => "根目录",
            WorkspaceEntryTypes.HttpInterface => ResolveHttpInterfaceTabHeader(),
            WorkspaceEntryTypes.QuickRequest => ResolveQuickRequestTabHeader(),
            _ => ResolveRequestName()
        };
    }

    private void ApplySnapshotCore(RequestSnapshotDto snapshot, bool keepTemporaryCredential = false)
    {
        SelectedMethod = string.IsNullOrWhiteSpace(snapshot.Method) ? "GET" : snapshot.Method;
        RequestUrl = snapshot.Url;
        // 默认页签依赖 Query 参数数量，先恢复认证，避免沿用前一个请求的 API Key。
        ConfigTab.AuthPanel?.ApplySnapshot(snapshot.Auth, IsHttpInterfaceTab, keepTemporaryCredential);
        ConfigTab.ApplySnapshot(snapshot);
        ConfigTab.SynchronizePathParametersFromUrl(snapshot.Url);
    }

    private void RunWithBulkStateMutation(Action action)
    {
        _bulkStateMutationDepth++;
        try
        {
            action();
        }
        finally
        {
            _bulkStateMutationDepth--;
            if (_bulkStateMutationDepth == 0)
            {
                FlushDeferredStateUpdates();
            }
        }
    }

    private void RequestTabHeaderUpdate()
    {
        if (_bulkStateMutationDepth > 0)
        {
            _tabHeaderUpdatePending = true;
            return;
        }

        UpdateTabHeader();
    }

    private void FlushDeferredStateUpdates()
    {
        if (_tabHeaderUpdatePending)
        {
            _tabHeaderUpdatePending = false;
            UpdateTabHeader();
        }

        if (_dirtyStateUpdatePending)
        {
            _dirtyStateUpdatePending = false;
            UpdateDirtyState(forceNotify: false);
        }
    }


    private string ResolveHttpInterfaceTabHeader()
    {
        if (!string.IsNullOrWhiteSpace(EditingCaseId) && !string.IsNullOrWhiteSpace(HttpCaseName))
            return $"{HttpCaseName.Trim()} · {InterfaceDisplayName}";

        if (!string.IsNullOrWhiteSpace(ConfigTab.RequestName))
        {
            return ConfigTab.RequestName.Trim();
        }

        return string.IsNullOrWhiteSpace(EditingInterfaceId) && string.IsNullOrWhiteSpace(EditingCaseId)
            ? "新建 HTTP 接口"
            : ResolveGeneratedRequestName();
    }

    private string ResolveQuickRequestTabHeader()
    {
        if (!string.IsNullOrWhiteSpace(ConfigTab.RequestName))
        {
            return ConfigTab.RequestName.Trim();
        }

        return string.IsNullOrWhiteSpace(EditingQuickRequestId)
            ? "快捷请求"
            : ResolveGeneratedRequestName();
    }
}
