using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using ApixPress.App.Helpers;
using ApixPress.App.Messages;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;
using ApixPress.App.ViewModels.Base;

namespace ApixPress.App.ViewModels;

public partial class ProjectWorkspaceTabsViewModel : ViewModelBase
{
    private readonly Action _selectInterfaceManagementSection;
    private readonly IMessenger _messenger;
    private readonly IFilePickerService? _filePickerService;
    private readonly LinkedList<(RequestWorkspaceTabViewModel Tab, int Index)> _closedWorkspaceTabs = [];
    private readonly BatchObservableCollection<RequestWorkspaceTabViewModel> _visibleWorkspaceTabs = [];
    private readonly Dictionary<RequestConfigTabViewModel, RequestWorkspaceTabViewModel> _tabByConfig = [];
    private readonly Dictionary<INotifyCollectionChanged, RequestWorkspaceTabViewModel> _tabByConfigCollection = [];
    private int _notificationSuspendCount;
    private bool _stateChangedPending;
    private bool _editorStateChangedPending;
    private bool _visibleWorkspaceSyncPending;

    public ProjectWorkspaceTabsViewModel(
        Action selectInterfaceManagementSection,
        IMessenger messenger,
        IFilePickerService? filePickerService = null)
    {
        _selectInterfaceManagementSection = selectInterfaceManagementSection;
        _messenger = messenger;
        _filePickerService = filePickerService;

        VisibleWorkspaceTabs = new ReadOnlyObservableCollection<RequestWorkspaceTabViewModel>(_visibleWorkspaceTabs);
        WorkspaceTabs.CollectionChanged += OnWorkspaceTabsCollectionChanged;
    }

    public event Action? StateChanged;
    public event Action? EditorStateChanged;
    public event Action<RequestWorkspaceTabViewModel?, RequestWorkspaceTabViewModel?>? ActiveWorkspaceTabChanged;

    public ObservableCollection<RequestWorkspaceTabViewModel> WorkspaceTabs { get; } = [];
    public ReadOnlyObservableCollection<RequestWorkspaceTabViewModel> VisibleWorkspaceTabs { get; }

    /// <summary>「所有标签」弹层的空状态判定：可见标签为零时展示引导文案。</summary>
    public bool HasVisibleWorkspaceTabs => _visibleWorkspaceTabs.Count > 0;

    [ObservableProperty]
    private RequestWorkspaceTabViewModel? activeWorkspaceTab;

    [ObservableProperty]
    private bool isWorkspaceTabMenuOpen;

    public void DeactivateWorkspaceTab()
    {
        ActiveWorkspaceTab = null;
        RequestNotifications(stateChanged: true, editorStateChanged: true);
    }

    public RequestWorkspaceTabViewModel ReuseActiveLandingOrCreateWorkspace()
    {
        if (ActiveWorkspaceTab?.IsLandingTab == true)
        {
            return ActiveWorkspaceTab;
        }

        return CreateWorkspaceTab(activate: false);
    }

    public RequestWorkspaceTabViewModel ResolveTabForWorkspaceNavigation(RequestCaseDto source)
    {
        var existingTab = FindWorkspaceTabForSource(source);
        if (existingTab is not null)
        {
            return existingTab;
        }

        if (ActiveWorkspaceTab?.IsLandingTab == true || ActiveWorkspaceTab?.CanReuseForWorkspaceNavigation == true)
        {
            return ActiveWorkspaceTab;
        }

        return CreateWorkspaceTab(activate: false);
    }

    internal Func<RequestAuthPanelViewModel>? CreateAuthPanel { get; set; }

    public RequestWorkspaceTabViewModel CreateWorkspaceTab(bool activate, bool showInTabStrip = true)
    {
        var tab = new RequestWorkspaceTabViewModel(_filePickerService);
        if (CreateAuthPanel is not null)
            tab.AttachAuthPanel(CreateAuthPanel());
        tab.ConfigureAsLanding();
        tab.ShowInTabStrip = showInTabStrip;
        AttachWorkspaceTab(tab);
        WorkspaceTabs.Add(tab);
        if (activate)
        {
            ActivateWorkspaceTab(tab);
        }

        return tab;
    }

    public void EnsureLandingWorkspaceTab()
    {
        if (WorkspaceTabs.Count == 0)
        {
            var tab = CreateWorkspaceTab(activate: false, showInTabStrip: false);
            tab.ConfigureAsLanding();
            tab.ShowInTabStrip = false;
            ActivateWorkspaceTab(tab);
            return;
        }

        if (ActiveWorkspaceTab is null)
        {
            ActivateWorkspaceTab(WorkspaceTabs[0]);
        }
    }

    public RequestWorkspaceTabViewModel EnsureInterfaceRootWorkspaceTab()
    {
        _selectInterfaceManagementSection();

        var tab = FindInterfaceRootWorkspaceTab();
        if (tab is null)
        {
            tab = ActiveWorkspaceTab?.IsLandingTab == true && !ActiveWorkspaceTab.ShowInTabStrip
                ? ActiveWorkspaceTab
                : CreateWorkspaceTab(activate: false);
        }

        tab.ConfigureAsInterfaceRoot();
        tab.ShowInTabStrip = true;
        IsWorkspaceTabMenuOpen = false;
        ActivateWorkspaceTab(tab);
        RequestNotifications(syncVisibleWorkspaceTabs: true, stateChanged: true, editorStateChanged: true);
        return tab;
    }

    public void ResetToLanding()
    {
        ClearClosedWorkspaceTabs();
        IsWorkspaceTabMenuOpen = false;
        foreach (var tab in WorkspaceTabs.ToList())
        {
            DetachWorkspaceTab(tab);
            WorkspaceTabs.Remove(tab);
        }

        ActiveWorkspaceTab = null;
        EnsureLandingWorkspaceTab();
        StateChanged?.Invoke();
    }

    public RequestWorkspaceTabViewModel? FindFirstQuickRequestTab()
    {
        return WorkspaceTabs.FirstOrDefault(item => item.IsQuickRequestTab);
    }

    public RequestWorkspaceTabViewModel? FindWorkspaceTabForSource(RequestCaseDto source)
    {
        return WorkspaceTabs.FirstOrDefault(item =>
            string.Equals(source.EntryType, ProjectTabRequestEntryTypes.QuickRequest, StringComparison.OrdinalIgnoreCase)
                ? string.Equals(item.EditingQuickRequestId, source.Id, StringComparison.OrdinalIgnoreCase)
                : string.Equals(source.EntryType, ProjectTabRequestEntryTypes.HttpInterface, StringComparison.OrdinalIgnoreCase)
                    ? string.Equals(item.EditingInterfaceId, source.Id, StringComparison.OrdinalIgnoreCase)
                    : string.Equals(item.EditingCaseId, source.Id, StringComparison.OrdinalIgnoreCase));
    }

    public void ActivateWorkspaceTab(RequestWorkspaceTabViewModel tab)
    {
        // 属性赋值会同步触发 ActiveWorkspaceTabChanged 级联（编辑器状态应用、视图切换），是切换卡顿的主要测量点
        PerfLog.Measure("工作标签·激活切换", () => ActiveWorkspaceTab = tab);
    }

    public void RunWithNotificationsSuspended(Action action)
    {
        _notificationSuspendCount++;
        try
        {
            action();
        }
        finally
        {
            _notificationSuspendCount--;
            FlushDeferredNotifications();
        }
    }

    protected override void DisposeManaged()
    {
        ClearClosedWorkspaceTabs();
        WorkspaceTabs.CollectionChanged -= OnWorkspaceTabsCollectionChanged;

        foreach (var tab in WorkspaceTabs.ToList())
        {
            DetachWorkspaceTab(tab);
        }

        WorkspaceTabs.Clear();
        _visibleWorkspaceTabs.Clear();
        ActiveWorkspaceTab = null;
        StateChanged = null;
        EditorStateChanged = null;
        ActiveWorkspaceTabChanged = null;
    }

    public void CloseTabsForDeletedCases(IReadOnlyCollection<RequestCaseDto> deletedCases)
    {
        var deletedIds = deletedCases
            .Select(item => item.Id)
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (deletedIds.Count == 0)
        {
            return;
        }

        // 已删除资源不可通过撤销关闭复活，连同之前关闭的同源标签一起释放。
        for (var node = _closedWorkspaceTabs.First; node is not null;)
        {
            var next = node.Next;
            var closed = node.Value.Tab;
            if (deletedIds.Contains(closed.EditingQuickRequestId)
                || deletedIds.Contains(closed.EditingInterfaceId)
                || deletedIds.Contains(closed.EditingCaseId))
            {
                closed.Dispose();
                _closedWorkspaceTabs.Remove(node);
            }
            node = next;
        }
        RestoreClosedWorkspaceTabCommand.NotifyCanExecuteChanged();

        var tabsToClose = WorkspaceTabs
            .Where(tab => deletedIds.Contains(tab.EditingQuickRequestId)
                || deletedIds.Contains(tab.EditingInterfaceId)
                || deletedIds.Contains(tab.EditingCaseId))
            .ToList();
        foreach (var tab in tabsToClose)
        {
            CloseWorkspaceTab(tab, respectPin: false);
        }
    }

    [RelayCommand]
    private void OpenQuickRequestWorkspace()
    {
        _selectInterfaceManagementSection();
        var tab = ReuseActiveLandingOrCreateWorkspace();
        tab.ConfigureAsQuickRequest();
        IsWorkspaceTabMenuOpen = false;
        ActivateWorkspaceTab(tab);
        _messenger.Send(new StatusMessageRequest("快捷请求标签已打开。"));
        StateChanged?.Invoke();
    }

    /// <summary>打开新建 HTTP 接口标签；传入目录路径时新接口归属该目录，空值落在根目录。</summary>
    [RelayCommand]
    private void OpenHttpInterfaceWorkspace(string? folderPath)
    {
        _selectInterfaceManagementSection();
        var tab = ReuseActiveLandingOrCreateWorkspace();
        tab.ConfigureAsHttpInterface(folderPath);
        IsWorkspaceTabMenuOpen = false;
        ActivateWorkspaceTab(tab);
        _messenger.Send(new StatusMessageRequest("HTTP 接口标签已打开。"));
        StateChanged?.Invoke();
    }

    [RelayCommand]
    private void ReturnToInterfaceHome()
    {
        _selectInterfaceManagementSection();
        var landingTab = FindLandingWorkspaceTab() ?? CreateWorkspaceTab(activate: false);
        landingTab.ConfigureAsLanding();
        landingTab.ShowInTabStrip = true;
        ActivateWorkspaceTab(landingTab);
        IsWorkspaceTabMenuOpen = false;
        _messenger.Send(new StatusMessageRequest("已返回新建页。"));
        StateChanged?.Invoke();
    }

    [RelayCommand]
    private void CreateWorkspaceTab()
    {
        _selectInterfaceManagementSection();
        var tab = CreateWorkspaceTab(activate: true, showInTabStrip: true);
        tab.ConfigureAsLanding();
        IsWorkspaceTabMenuOpen = false;
        _messenger.Send(new StatusMessageRequest("已新建一个工作标签。"));
        StateChanged?.Invoke();
    }

    [RelayCommand]
    private void ToggleWorkspaceTabMenu()
    {
        IsWorkspaceTabMenuOpen = !IsWorkspaceTabMenuOpen;
    }

    [RelayCommand]
    private void CloseCurrentWorkspaceFromMenu()
    {
        IsWorkspaceTabMenuOpen = false;
        CloseWorkspaceTab(ActiveWorkspaceTab, respectPin: true);
    }

    [RelayCommand]
    private void CloseOtherWorkspaceTabs()
    {
        IsWorkspaceTabMenuOpen = false;
        CloseOtherWorkspaceTabs(ActiveWorkspaceTab);
    }

    [RelayCommand]
    private void CloseAllWorkspaceTabs()
    {
        IsWorkspaceTabMenuOpen = false;
        if (WorkspaceTabs.Count == 0)
        {
            return;
        }

        var tabsToRemove = WorkspaceTabs
            .Where(item => !item.IsPinned)
            .ToList();
        if (tabsToRemove.Count == 0)
        {
            _messenger.Send(new StatusMessageRequest("当前没有可关闭的非固定标签页。"));
            StateChanged?.Invoke();
            return;
        }

        var skippedUnsavedCount = 0;
        foreach (var tab in tabsToRemove)
        {
            if (tab.HasUnsavedChanges && !tab.IsCloseDiscardPending)
            {
                tab.IsCloseDiscardPending = true;
                skippedUnsavedCount++;
                continue;
            }

            RememberClosedWorkspaceTab(tab);
            DetachWorkspaceTab(tab, dispose: false);
            WorkspaceTabs.Remove(tab);
        }

        if (ActiveWorkspaceTab is null || !WorkspaceTabs.Contains(ActiveWorkspaceTab))
        {
            ActiveWorkspaceTab = null;
            EnsureLandingWorkspaceTab();
        }

        _messenger.Send(new StatusMessageRequest(skippedUnsavedCount > 0
            ? $"有 {skippedUnsavedCount} 个标签存在未保存修改，再次关闭全部将放弃修改。"
            : WorkspaceTabs.Any(item => item.IsPinned) ? "已关闭全部非固定标签页。" : "已关闭全部标签页。"));
        StateChanged?.Invoke();
    }

    [RelayCommand]
    private void CloseWorkspaceTab(RequestWorkspaceTabViewModel? tab)
    {
        CloseWorkspaceTab(tab, respectPin: true);
    }

    private bool CloseWorkspaceTab(RequestWorkspaceTabViewModel? tab, bool respectPin)
    {
        if (tab is null || !WorkspaceTabs.Contains(tab))
        {
            return false;
        }

        if (respectPin && tab.IsPinned)
        {
            IsWorkspaceTabMenuOpen = false;
            _messenger.Send(new StatusMessageRequest("固定标签页请先取消固定后再关闭。"));
            StateChanged?.Invoke();
            return false;
        }

        // 保持一键关闭，最近十个标签留在当前项目会话内，允许恢复未保存内容。
        var hadUnsavedChanges = tab.HasUnsavedChanges;
        var closedTabHeader = tab.HeaderText;
        tab.IsCloseDiscardPending = false;

        IsWorkspaceTabMenuOpen = false;
        var removedIndex = WorkspaceTabs.IndexOf(tab);
        // 挂起通知把 Remove 级联（同步可见列表 + StateChanged）合并为收尾的一次，
        // 中间的每一步不再触发 TabStrip 全量重建与工作台级联刷新
        PerfLog.Measure("工作标签·关闭全路径", () =>
        {
            RunWithNotificationsSuspended(() =>
            {
                if (respectPin)
                {
                    RememberClosedWorkspaceTab(tab);
                }
                DetachWorkspaceTab(tab, dispose: !respectPin);
                WorkspaceTabs.Remove(tab);

                if (WorkspaceTabs.Count == 0)
                {
                    EnsureLandingWorkspaceTab();
                    SyncVisibleWorkspaceTabs();
                }
                else
                {
                    if (ReferenceEquals(ActiveWorkspaceTab, tab))
                    {
                        var nextIndex = Math.Clamp(removedIndex - 1, 0, WorkspaceTabs.Count - 1);
                        ActivateWorkspaceTab(WorkspaceTabs[nextIndex]);
                    }

                    SyncVisibleWorkspaceTabs();
                }
            });

            _messenger.Send(new StatusMessageRequest(hadUnsavedChanges
                ? $"已关闭标签“{closedTabHeader}”，可按 Ctrl+Shift+T 恢复未保存内容。"
                : "工作标签已关闭，可按 Ctrl+Shift+T 恢复。"));
            StateChanged?.Invoke();
        });
        return true;
    }

    partial void OnActiveWorkspaceTabChanged(RequestWorkspaceTabViewModel? oldValue, RequestWorkspaceTabViewModel? newValue)
    {
        // 激活级联分段计时：定位切到落地/接口标签的 250ms 级卡顿具体在哪一段
        if (oldValue is not null)
        {
            oldValue.IsActive = false;
        }

        if (newValue is not null)
        {
            newValue.IsActive = true;
            if (newValue.ConfigTab.IsAuthTabSelected && newValue.ConfigTab.AuthPanel is { IsInherited: true } auth)
                _ = auth.RefreshInheritanceAsync();
            PerfLog.Measure("标签激活·段1-选择接口分区", _selectInterfaceManagementSection);
            PerfLog.Measure("标签激活·段2-状态消息", () =>
                _messenger.Send(new StatusMessageRequest(newValue.IsLandingTab
                    ? "已切换到新建页。"
                    : $"已切换到标签：{newValue.HeaderText}")));
        }

        PerfLog.Measure("标签激活·段3-变更事件", () => ActiveWorkspaceTabChanged?.Invoke(oldValue, newValue));
        PerfLog.Measure("标签激活·段4-通知广播", () => RequestNotifications(stateChanged: true, editorStateChanged: true));
    }

    partial void OnIsWorkspaceTabMenuOpenChanged(bool value)
    {
        RequestNotifications(stateChanged: true);
    }

    private void OnWorkspaceTabsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is not null)
        {
            foreach (var item in e.NewItems.OfType<RequestWorkspaceTabViewModel>())
            {
                item.IsActive = ReferenceEquals(item, ActiveWorkspaceTab);
            }
        }

        RequestNotifications(syncVisibleWorkspaceTabs: true, stateChanged: true);
    }

    private void OnWorkspaceTabPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not RequestWorkspaceTabViewModel tab)
        {
            return;
        }

        if (!ReferenceEquals(tab, ActiveWorkspaceTab))
        {
            if (e.PropertyName is nameof(RequestWorkspaceTabViewModel.EntryType)
                or nameof(RequestWorkspaceTabViewModel.ShowInTabStrip))
            {
                RequestNotifications(syncVisibleWorkspaceTabs: true, stateChanged: true);
                return;
            }

            RequestNotifications(stateChanged: true);
            return;
        }

        if (e.PropertyName is nameof(RequestWorkspaceTabViewModel.EntryType)
            or nameof(RequestWorkspaceTabViewModel.ShowInTabStrip))
        {
            RequestNotifications(syncVisibleWorkspaceTabs: true, stateChanged: true, editorStateChanged: true);
            return;
        }

        if (e.PropertyName is nameof(RequestWorkspaceTabViewModel.SelectedMethod)
            or nameof(RequestWorkspaceTabViewModel.RequestUrl)
            or nameof(RequestWorkspaceTabViewModel.InterfaceFolderPath)
            or nameof(RequestWorkspaceTabViewModel.HttpCaseName)
            or nameof(RequestWorkspaceTabViewModel.HasUnsavedChanges)
            or nameof(RequestWorkspaceTabViewModel.EntryType)
            or nameof(RequestWorkspaceTabViewModel.ShowInTabStrip)
            or nameof(RequestWorkspaceTabViewModel.HeaderText))
        {
            RequestNotifications(stateChanged: true, editorStateChanged: true);
            return;
        }

        RequestNotifications(stateChanged: true);
    }

    private void OnWorkspaceConfigPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not RequestConfigTabViewModel configTab
            || !_tabByConfig.TryGetValue(configTab, out var tab)
            || !ReferenceEquals(tab, ActiveWorkspaceTab))
        {
            return;
        }

        tab.IsCloseDiscardPending = false;
        if (IsUserEditableConfigProperty(e.PropertyName))
        {
            tab.MarkDirtyFromUserEdit();
        }
        else
        {
            // 非编辑性写回（联动赋值、状态复位等）不置脏
            tab.NotifyDirtyStateChanged();
        }

        RequestNotifications(stateChanged: true, editorStateChanged: true);
    }

    private void OnWorkspaceConfigCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (sender is not INotifyCollectionChanged collection
            || !_tabByConfigCollection.TryGetValue(collection, out var tab)
            || !ReferenceEquals(tab, ActiveWorkspaceTab))
        {
            return;
        }

        tab.IsCloseDiscardPending = false;
        tab.MarkDirtyFromUserEdit();
        RequestNotifications(stateChanged: true, editorStateChanged: true);
    }

    // 与旧签名覆盖的字段清单保持一致：只有这些属性的变化代表用户编辑
    private static bool IsUserEditableConfigProperty(string? propertyName) =>
        propertyName is nameof(RequestConfigTabViewModel.RequestName)
            or nameof(RequestConfigTabViewModel.RequestDescription)
            or nameof(RequestConfigTabViewModel.RequestBody)
            or nameof(RequestConfigTabViewModel.SelectedBodyMode)
            or nameof(RequestConfigTabViewModel.IgnoreSslErrors);

    private void SyncVisibleWorkspaceTabs()
    {
        // 差量同步：Clear+Add 全量重建会触发 TabStrip Reset 级联（选定值回写 → ActiveWorkspaceTab churn
        // → 工作台视图整体重建），单次代价 300ms+，直接表现为关闭标签卡顿；逐项 Remove/Insert 只产生增量变更
        PerfLog.Measure("工作标签·差量同步", () =>
        {
            var nextVisible = WorkspaceTabs.Where(item => !item.IsLandingTab || item.ShowInTabStrip).ToList();
            for (var index = _visibleWorkspaceTabs.Count - 1; index >= 0; index--)
            {
                if (!nextVisible.Contains(_visibleWorkspaceTabs[index]))
                {
                    _visibleWorkspaceTabs.RemoveAt(index);
                }
            }

            foreach (var item in nextVisible)
            {
                var currentIndex = _visibleWorkspaceTabs.IndexOf(item);
                var targetIndex = nextVisible.IndexOf(item);
                if (currentIndex == targetIndex)
                {
                    continue;
                }

                if (currentIndex < 0)
                {
                    _visibleWorkspaceTabs.Insert(Math.Min(targetIndex, _visibleWorkspaceTabs.Count), item);
                }
                else
                {
                    _visibleWorkspaceTabs.Move(currentIndex, targetIndex);
                }
            }
        });

        OnPropertyChanged(nameof(HasVisibleWorkspaceTabs));
    }

    private void CloseOtherWorkspaceTabs(RequestWorkspaceTabViewModel? keepTab)
    {
        if (keepTab is null)
        {
            return;
        }

        var tabsToRemove = WorkspaceTabs
            .Where(item => !ReferenceEquals(item, keepTab) && !item.IsPinned)
            .ToList();
        var skippedUnsavedCount = 0;
        foreach (var tab in tabsToRemove)
        {
            if (tab.HasUnsavedChanges && !tab.IsCloseDiscardPending)
            {
                tab.IsCloseDiscardPending = true;
                skippedUnsavedCount++;
                continue;
            }

            RememberClosedWorkspaceTab(tab);
            DetachWorkspaceTab(tab, dispose: false);
            WorkspaceTabs.Remove(tab);
        }

        if (WorkspaceTabs.Contains(keepTab))
        {
            ActivateWorkspaceTab(keepTab);
        }
        else
        {
            EnsureLandingWorkspaceTab();
        }

        _messenger.Send(new StatusMessageRequest(tabsToRemove.Count == 0
            ? "当前没有其它非固定标签页可关闭。"
            : skippedUnsavedCount > 0
                ? $"有 {skippedUnsavedCount} 个其它标签存在未保存修改，再次关闭其它将放弃修改。"
                : "已关闭其它非固定标签页。"));
        StateChanged?.Invoke();
    }

    private RequestWorkspaceTabViewModel? FindLandingWorkspaceTab()
    {
        return WorkspaceTabs
            .Where(item => item.IsLandingTab)
            .OrderByDescending(item => item.ShowInTabStrip)
            .FirstOrDefault();
    }

    private RequestWorkspaceTabViewModel? FindInterfaceRootWorkspaceTab()
    {
        return WorkspaceTabs.FirstOrDefault(item => item.IsInterfaceRootTab);
    }

    private void AttachWorkspaceTab(RequestWorkspaceTabViewModel tab)
    {
        tab.CloseRequested = item => CloseWorkspaceTab(item, respectPin: true);
        tab.CloseOtherRequested = CloseOtherWorkspaceTabs;
        tab.CloseAllRequested = CloseAllWorkspaceTabs;
        tab.PropertyChanged += OnWorkspaceTabPropertyChanged;
        tab.ConfigTab.PropertyChanged += OnWorkspaceConfigPropertyChanged;
        tab.ConfigTab.QueryParameters.CollectionChanged += OnWorkspaceConfigCollectionChanged;
        tab.ConfigTab.PathParameters.CollectionChanged += OnWorkspaceConfigCollectionChanged;
        tab.ConfigTab.Headers.CollectionChanged += OnWorkspaceConfigCollectionChanged;
        tab.ConfigTab.FormFields.CollectionChanged += OnWorkspaceConfigCollectionChanged;
        _tabByConfig[tab.ConfigTab] = tab;
        _tabByConfigCollection[tab.ConfigTab.QueryParameters] = tab;
        _tabByConfigCollection[tab.ConfigTab.PathParameters] = tab;
        _tabByConfigCollection[tab.ConfigTab.Headers] = tab;
        _tabByConfigCollection[tab.ConfigTab.FormFields] = tab;
    }

    private void DetachWorkspaceTab(RequestWorkspaceTabViewModel tab, bool dispose = true)
    {
        tab.CloseRequested = null;
        tab.CloseOtherRequested = null;
        tab.CloseAllRequested = null;
        tab.PropertyChanged -= OnWorkspaceTabPropertyChanged;
        tab.ConfigTab.PropertyChanged -= OnWorkspaceConfigPropertyChanged;
        tab.ConfigTab.QueryParameters.CollectionChanged -= OnWorkspaceConfigCollectionChanged;
        tab.ConfigTab.PathParameters.CollectionChanged -= OnWorkspaceConfigCollectionChanged;
        tab.ConfigTab.Headers.CollectionChanged -= OnWorkspaceConfigCollectionChanged;
        tab.ConfigTab.FormFields.CollectionChanged -= OnWorkspaceConfigCollectionChanged;
        _tabByConfig.Remove(tab.ConfigTab);
        _tabByConfigCollection.Remove(tab.ConfigTab.QueryParameters);
        _tabByConfigCollection.Remove(tab.ConfigTab.PathParameters);
        _tabByConfigCollection.Remove(tab.ConfigTab.Headers);
        _tabByConfigCollection.Remove(tab.ConfigTab.FormFields);
        if (dispose)
        {
            tab.Dispose();
        }
    }

    private bool CanRestoreClosedWorkspaceTab() => _closedWorkspaceTabs.Count > 0 && !IsDisposed;

    /// <summary>恢复当前项目最近关闭的标签，连同未保存配置和响应一起还原。</summary>
    [RelayCommand(CanExecute = nameof(CanRestoreClosedWorkspaceTab))]
    private void RestoreClosedWorkspaceTab()
    {
        if (!CanRestoreClosedWorkspaceTab()) return;
        if (_closedWorkspaceTabs.Last is not { } last) return;
        var closed = last.Value;
        _closedWorkspaceTabs.RemoveLast();
        closed.Tab.IsCloseDiscardPending = false;
        AttachWorkspaceTab(closed.Tab);
        WorkspaceTabs.Insert(Math.Min(closed.Index, WorkspaceTabs.Count), closed.Tab);
        _selectInterfaceManagementSection();
        ActivateWorkspaceTab(closed.Tab);
        RestoreClosedWorkspaceTabCommand.NotifyCanExecuteChanged();
        _messenger.Send(new StatusMessageRequest($"已恢复标签“{closed.Tab.HeaderText}”。"));
        StateChanged?.Invoke();
    }

    private void RememberClosedWorkspaceTab(RequestWorkspaceTabViewModel tab)
    {
        _closedWorkspaceTabs.AddLast((tab, WorkspaceTabs.IndexOf(tab)));
        if (_closedWorkspaceTabs.Count > 10 && _closedWorkspaceTabs.First is { } oldest)
        {
            oldest.Value.Tab.Dispose();
            _closedWorkspaceTabs.RemoveFirst();
        }
        RestoreClosedWorkspaceTabCommand.NotifyCanExecuteChanged();
    }

    private void ClearClosedWorkspaceTabs()
    {
        foreach (var closed in _closedWorkspaceTabs) closed.Tab.Dispose();
        _closedWorkspaceTabs.Clear();
        RestoreClosedWorkspaceTabCommand.NotifyCanExecuteChanged();
    }

    private void RequestNotifications(
        bool syncVisibleWorkspaceTabs = false,
        bool stateChanged = false,
        bool editorStateChanged = false)
    {
        if (syncVisibleWorkspaceTabs)
        {
            _visibleWorkspaceSyncPending = true;
        }

        if (stateChanged)
        {
            _stateChangedPending = true;
        }

        if (editorStateChanged)
        {
            _editorStateChangedPending = true;
        }

        if (_notificationSuspendCount > 0)
        {
            return;
        }

        FlushDeferredNotifications();
    }

    private void FlushDeferredNotifications()
    {
        if (_notificationSuspendCount > 0)
        {
            return;
        }

        if (_visibleWorkspaceSyncPending)
        {
            _visibleWorkspaceSyncPending = false;
            SyncVisibleWorkspaceTabs();
        }

        if (_editorStateChangedPending)
        {
            _editorStateChangedPending = false;
            EditorStateChanged?.Invoke();
        }

        if (_stateChangedPending)
        {
            _stateChangedPending = false;
            StateChanged?.Invoke();
        }
    }
}
