using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using ApixPress.App.Helpers;
using ApixPress.App.Messages;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;
using ApixPress.App.ViewModels.Base;
using ApixPress.App.Views.Controls;

namespace ApixPress.App.ViewModels;

public partial class ProjectTabViewModel : ViewModelBase,
    IRecipient<StatusMessageRequest>,
    IRecipient<BusyStateChangedMessage>,
    IRecipient<NavigationRequestMessage>,
    IRecipient<WorkspaceStateChangedMessage>
{
    private readonly RequestWorkspaceTabViewModel _fallbackWorkspaceTab;
    private readonly ProjectTabComposition _composition;
    private readonly ProjectTabLifecycleCoordinator _lifecycle;
    private readonly IMessenger _messenger;
    private readonly IDialogService _dialogService;
    private WorkspaceStateChangeFlags _pendingWorkspaceChanges;
    private bool _isApplyingWorkspaceChanges;

    public event Action<ProjectTabViewModel>? ShellStateChanged;

    public WorkbenchToolsViewModel? Tools { get; internal set; }
    public bool HasTools => Tools is not null;
    public IEnumerable<ExplorerItemViewModel> VisibleInterfaces => Tools?.Rows ?? (IEnumerable<ExplorerItemViewModel>)Catalog.InterfaceFlatRows;

    public ProjectTabViewModel(
        ProjectWorkspaceItemViewModel project,
        IRequestExecutionService requestExecutionService,
        IRequestCaseService requestCaseService,
        IRequestHistoryService requestHistoryService,
        ISystemDataService systemDataService,
        IProjectWorkspaceService projectWorkspaceService,
        IEnvironmentVariableService environmentVariableService,
        IApiWorkspaceService apiWorkspaceService,
        IFilePickerService filePickerService,
        IAppNotificationService appNotificationService,
        IProjectDataExportService projectDataExportService,
        IProjectHttpSettingsService projectHttpSettingsService,
        IClipboardService clipboardService,
        IDialogService dialogService,
        Func<string, Task> handleProjectDeletedAsync)
    {
        Project = new ProjectWorkspaceItemViewModel
        {
            Id = project.Id,
            Name = project.Name,
            Description = project.Description,
            IsDefault = project.IsDefault
        };

        _fallbackWorkspaceTab = new RequestWorkspaceTabViewModel(filePickerService);
        _fallbackWorkspaceTab.ConfigureAsLanding();
        _messenger = new WeakReferenceMessenger();
        _dialogService = dialogService;
        _messenger.Register<StatusMessageRequest>(this);
        _messenger.Register<BusyStateChangedMessage>(this);
        _messenger.Register<NavigationRequestMessage>(this);
        _messenger.Register<WorkspaceStateChangedMessage>(this);

        var hostContext = new ProjectTabHostContext
        {
            GetActiveWorkspaceTab = () => ActiveWorkspaceTab,
            IsInterfaceRootWorkspaceActive = () => IsInterfaceRootWorkspaceActive,
            Messenger = _messenger,
            DialogService = dialogService
        };
        _composition = ProjectTabComposition.Create(
            Project,
            _fallbackWorkspaceTab,
            requestExecutionService,
            requestCaseService,
            requestHistoryService,
            systemDataService,
            projectWorkspaceService,
            environmentVariableService,
            apiWorkspaceService,
            filePickerService,
            appNotificationService,
            projectDataExportService,
            projectHttpSettingsService,
            clipboardService,
            handleProjectDeletedAsync,
            hostContext);
        EnvironmentPanel = _composition.EnvironmentPanel;
        EnvironmentManager = new EnvironmentManagerViewModel(EnvironmentPanel, clipboardService);
        UseCasesPanel = _composition.UseCasesPanel;
        HistoryPanel = _composition.HistoryPanel;
        Workspace = _composition.Workspace;
        Shell = _composition.Shell;
        Editor = _composition.Editor;
        Settings = _composition.Settings;
        Catalog = _composition.Catalog;
        InterfaceRoot = _composition.InterfaceRoot;
        Import = _composition.Import;
        Workflow = _composition.Workflow;
        QuickRequestSave = _composition.QuickRequestSave;
        HttpCaseSave = _composition.HttpCaseSave;
        Summary = _composition.Summary;
        _lifecycle = _composition.Lifecycle;
        _composition.Attach();
        // 历史行右键「重新发送」命令注入（本 VM 的重发命令带行项参数）；删除用历史面板自身命令
        HistoryPanel.SetRowCommands(ResendHistoryRequestCommand);
    }

    public ProjectWorkspaceItemViewModel Project { get; }
    public EnvironmentPanelViewModel EnvironmentPanel { get; }
    internal EnvironmentManagerViewModel EnvironmentManager { get; }
    public UseCasesPanelViewModel UseCasesPanel { get; }
    public RequestHistoryPanelViewModel HistoryPanel { get; }
    public ProjectWorkspaceTabsViewModel Workspace { get; }
    public ProjectWorkspaceShellViewModel Shell { get; }
    public ProjectRequestEditorViewModel Editor { get; }
    public ProjectSettingsShellViewModel Settings { get; }
    public ProjectWorkspaceCatalogViewModel Catalog { get; }
    public ProjectInterfaceRootWorkspaceViewModel InterfaceRoot { get; }
    public ProjectRequestWorkflowViewModel Workflow { get; }
    public ProjectImportViewModel Import { get; }
    public ProjectQuickRequestSaveViewModel QuickRequestSave { get; }
    public ProjectHttpCaseSaveViewModel HttpCaseSave { get; }
    public ProjectTabSummaryViewModel Summary { get; }

    [RelayCommand]
    private async Task OpenEnvironmentManagerAsync()
    {
        if (IsDisposed || IsWorkspaceLoading)
            return;

        try
        {
            EnvironmentManager.PrepareToOpen();
            await _dialogService.ShowDialogAsync<EnvironmentManagerView>(EnvironmentManager, "环境管理");
        }
        catch (Exception)
        {
            _messenger.Send(new StatusMessageRequest("环境管理打开失败，请重试。"));
        }
    }

    public ObservableCollection<RequestWorkspaceTabViewModel> WorkspaceTabs => Workspace.WorkspaceTabs;
    public ReadOnlyObservableCollection<RequestWorkspaceTabViewModel> VisibleWorkspaceTabs => Workspace.VisibleWorkspaceTabs;
    public ObservableCollection<RequestCaseItemViewModel> SavedRequests => UseCasesPanel.RequestCases;
    public ObservableCollection<RequestHistoryItemViewModel> RequestHistory => HistoryPanel.VisibleHistoryItems;
    public RequestWorkspaceTabViewModel? ActiveWorkspaceTab
    {
        get => Workspace.ActiveWorkspaceTab;
        set => Workspace.ActiveWorkspaceTab = value;
    }

    public bool IsWorkspaceTabMenuOpen
    {
        get => Workspace.IsWorkspaceTabMenuOpen;
        set => Workspace.IsWorkspaceTabMenuOpen = value;
    }

    public RequestConfigTabViewModel ConfigTab => ActiveWorkspaceTab?.ConfigTab ?? _fallbackWorkspaceTab.ConfigTab;
    public ResponseSectionViewModel ResponseSection => ActiveWorkspaceTab?.ResponseSection ?? _fallbackWorkspaceTab.ResponseSection;

    public string ProjectId => Project.Id;

    /// <summary>标题栏项目标签右键菜单「关闭项目标签」命令（由 MainWindowViewModel 注入），跨 ContextMenu PopupRoot 保持绑定可用。</summary>
    public System.Windows.Input.ICommand? ContextCloseTabCommand { get; set; }

    /// <summary>标题栏项目标签右键菜单「关闭其它项目标签」命令（由 MainWindowViewModel 注入）。</summary>
    public System.Windows.Input.ICommand? ContextCloseOtherTabsCommand { get; set; }

    /// <summary>标题栏项目标签右键菜单「关闭全部项目标签」命令（由 MainWindowViewModel 注入）。</summary>
    public System.Windows.Input.ICommand? ContextCloseAllTabsCommand { get; set; }

    [ObservableProperty]
    private bool isActive;

    [ObservableProperty]
    private bool isBusy;

    [ObservableProperty]
    private bool isWorkspaceLoading;

    [ObservableProperty]
    private string workspaceLoadingText = "正在打开项目工作区...";

    [ObservableProperty]
    private string statusMessage = "项目工作区已就绪。";

    [ObservableProperty]
    private bool isInterfaceRootWorkspaceActive;

    [ObservableProperty]
    private bool responseValidationEnabled = true;

    public async Task InitializeAsync()
    {
        WorkspaceLoadingText = $"正在打开项目：{Project.Name}";
        IsWorkspaceLoading = true;
        try
        {
            await _lifecycle.InitializeAsync();
        }
        finally
        {
            IsWorkspaceLoading = false;
        }
    }

    public async Task RefreshAsync()
    {
        WorkspaceLoadingText = $"正在刷新项目：{Project.Name}";
        IsWorkspaceLoading = true;
        try
        {
            await _lifecycle.RefreshAsync();
        }
        finally
        {
            IsWorkspaceLoading = false;
        }
    }

    public Task SaveCurrentEnvironmentAsync()
    {
        return _lifecycle.SaveCurrentEnvironmentAsync(Summary.CurrentEnvironmentLabel);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task SendRequestAsync()
    {
        await Workflow.SendRequestAsync();
        NotifyShellState();
    }

    [RelayCommand]
    private void CancelRequest()
    {
        Workflow.CancelRequest();
        NotifyShellState();
    }

    [RelayCommand]
    private async Task SaveCaseAsync()
    {
        await Workflow.SaveCurrentEditorAsync();
        NotifyShellState();
    }

    [RelayCommand]
    private Task SaveHttpCaseAsync()
    {
        OpenHttpCaseSaveDialog();
        return Task.CompletedTask;
    }

    public void OpenHttpCaseSaveDialog()
    {
        if (ActiveWorkspaceTab is not null && ActiveWorkspaceTab.IsHttpInterfaceTab)
        {
            HttpCaseSave.OpenDialogFor(ActiveWorkspaceTab);
            NotifyShellState();
        }
    }

    public Task LoadHistoryRequestAsync(RequestHistoryItemViewModel? item)
    {
        return _lifecycle.LoadHistoryRequestAsync(item);
    }

    [RelayCommand]
    private async Task ResendHistoryRequestAsync(RequestHistoryItemViewModel? item)
    {
        var targetTab = await _lifecycle.LoadHistoryRequestAsync(item, forResend: true);
        if (targetTab is null)
        {
            return;
        }

        await Workflow.SendRequestAsync(targetTab);
        NotifyShellState();
    }

    /// <summary>识别地址栏的 cURL 粘贴，只在解析成功后更新请求标签。</summary>
    internal bool TryImportPastedCurl(string text, RequestWorkspaceTabViewModel source)
    {
        if (!CurlPasteParser.IsCurlCommand(text)) return false;
        if (IsDisposed || !ReferenceEquals(source, ActiveWorkspaceTab)) return true;

        RequestSnapshotDto snapshot;
        bool followRedirects;
        try
        {
            (snapshot, followRedirects) = CurlPasteParser.Parse(text);
            if (!Editor.HttpMethods.Contains(snapshot.Method))
                throw new FormatException($"工作台暂不支持请求方法 {snapshot.Method}。");
        }
        catch (FormatException exception)
        {
            _messenger.Send(new StatusMessageRequest($"无法导入 cURL。{exception.Message}"));
            return true;
        }

        var reuse = source.IsQuickRequestTab && !source.ResponseSection.IsLoading && source.CanReuseForWorkspaceNavigation
            && string.IsNullOrEmpty(source.EditingQuickRequestId) && string.IsNullOrWhiteSpace(source.RequestUrl)
            && source.ConfigTab.AuthPanel?.HasTemporaryCredential != true && !source.ResponseSection.HasResponse;
        var target = reuse ? source : Workspace.ReuseActiveLandingOrCreateWorkspace();
        if (!reuse) target.ConfigureAsQuickRequest();
        target.ApplySnapshot(snapshot);
        target.MarkDirtyFromUserEdit();
        Workspace.ActivateWorkspaceTab(target);
        NotifyShellState();

        var status = reuse ? "已导入 cURL，请检查后发送。" : "已在新快捷请求中导入 cURL，请检查后发送。";
        if (followRedirects) status += "重定向沿用应用设置。";
        _messenger.Send(new StatusMessageRequest(status));
        return true;
    }

    public void Receive(StatusMessageRequest message)
    {
        StatusMessage = message.Message;
    }

    public void Receive(BusyStateChangedMessage message)
    {
        IsBusy = message.IsBusy;
    }

    public void Receive(NavigationRequestMessage message)
    {
        switch (message.Target)
        {
            case NavigationTarget.InterfaceRootWorkspace:
                IsInterfaceRootWorkspaceActive = true;
                break;
            case NavigationTarget.LandingWorkspaceTab:
                Workspace.EnsureLandingWorkspaceTab();
                break;
            case NavigationTarget.InterfaceManagementSection:
                Shell.SelectInterfaceManagementSection();
                break;
            case NavigationTarget.ProjectSettingsWorkspace:
                Shell.ShowProjectSettingsSection();
                break;
        }
    }

    public void Receive(WorkspaceStateChangedMessage message)
    {
        if (IsDisposed || message.Changes == WorkspaceStateChangeFlags.None)
        {
            return;
        }

        QueueWorkspaceChanges(message.Changes);
    }

    protected override void DisposeManaged()
    {
        _messenger.UnregisterAll(this);
        _pendingWorkspaceChanges = WorkspaceStateChangeFlags.None;
        _composition.Dispose();
        _fallbackWorkspaceTab.Dispose();
        ShellStateChanged = null;
    }

    private void NotifyShellState()
    {
        QueueWorkspaceChanges(WorkspaceStateChangeFlags.ShellState);
    }

    private void QueueWorkspaceChanges(WorkspaceStateChangeFlags changes)
    {
        if (IsDisposed || changes == WorkspaceStateChangeFlags.None)
        {
            return;
        }

        _pendingWorkspaceChanges |= changes;
        if (_isApplyingWorkspaceChanges)
        {
            return;
        }

        _isApplyingWorkspaceChanges = true;
        try
        {
            while (_pendingWorkspaceChanges != WorkspaceStateChangeFlags.None && !IsDisposed)
            {
                var batch = _pendingWorkspaceChanges;
                _pendingWorkspaceChanges = WorkspaceStateChangeFlags.None;
                ApplyWorkspaceChanges(batch);
            }
        }
        finally
        {
            _isApplyingWorkspaceChanges = false;
        }
    }

    private void ApplyWorkspaceChanges(WorkspaceStateChangeFlags changes)
    {
        if (changes.HasFlag(WorkspaceStateChangeFlags.ShellState))
        {
            Summary.NotifyStateChanged();
            ShellStateChanged?.Invoke(this);
        }

        if (changes.HasFlag(WorkspaceStateChangeFlags.EditorState))
        {
            SyncInterfaceRootWorkspaceStateWithActiveTab();
            OnPropertyChanged(nameof(ConfigTab));
            OnPropertyChanged(nameof(ResponseSection));
            Shell.NotifyWorkspaceStateChanged();
            if (!changes.HasFlag(WorkspaceStateChangeFlags.ActiveTabChanged))
            {
                // 每键编辑路径：setter 已即时刷新过，这里只做轻量通知+防抖重算，避免重复全量重算
                Editor.NotifyWorkspaceEditorChanged();
            }
            // 与 ActiveTabChanged 同时到达（切标签批次）时，编辑器刷新由下方 ActiveTabChanged 分支立即执行
        }

        if (changes.HasFlag(WorkspaceStateChangeFlags.BindingsChanged))
        {
            OnPropertyChanged(nameof(ConfigTab));
            OnPropertyChanged(nameof(ResponseSection));
        }

        if (changes.HasFlag(WorkspaceStateChangeFlags.ActiveTabChanged))
        {
            SyncInterfaceRootWorkspaceStateWithActiveTab();
            OnPropertyChanged(nameof(ActiveWorkspaceTab));
            // 切换标签属于结构变化：编辑器必须立即换内容，不依赖后续 EditorState 的防抖刷新
            Editor.NotifyStateChanged();
        }

        if (changes.HasFlag(WorkspaceStateChangeFlags.TabMenuChanged))
        {
            OnPropertyChanged(nameof(IsWorkspaceTabMenuOpen));
        }
    }

    partial void OnIsInterfaceRootWorkspaceActiveChanged(bool value)
    {
        Shell.NotifyWorkspaceStateChanged();
    }

    private void SyncInterfaceRootWorkspaceStateWithActiveTab()
    {
        IsInterfaceRootWorkspaceActive = ActiveWorkspaceTab?.IsInterfaceRootTab == true;
    }

    public async Task ShowInterfaceRootWorkspaceAsync()
    {
        if (IsDisposed)
        {
            return;
        }

        await _composition.OpenInterfaceRootWorkspaceAsync();
    }
}
