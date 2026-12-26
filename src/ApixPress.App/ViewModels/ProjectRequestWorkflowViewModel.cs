using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using ApixPress.App.Helpers;
using ApixPress.App.Messages;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;
using ApixPress.App.Services.Implementations;
using ApixPress.App.ViewModels.Base;
using System.Collections.Concurrent;
using System.Collections.Specialized;
using Avalonia.Threading;

namespace ApixPress.App.ViewModels;

public partial class ProjectRequestWorkflowViewModel : ViewModelBase
{
    private readonly string _projectId;
    private readonly IRequestExecutionService _requestExecutionService;
    private readonly IRequestCaseService _requestCaseService;
    private readonly IRequestHistoryService _requestHistoryService;
    private readonly ProjectWorkspaceTabsViewModel _workspace;
    private readonly RequestHistoryPanelViewModel _historyPanel;
    private readonly EnvironmentPanelViewModel _environmentPanel;
    private readonly ProjectWorkspaceCatalogViewModel _catalog;
    private readonly ProjectInterfaceRootWorkspaceViewModel _interfaceRoot;
    private readonly ProjectTabWorkspaceContext _workspaceContext;
    private readonly Action<RequestWorkspaceTabViewModel> _openQuickRequestSaveDialog;
    private readonly ProjectTabHostContext _hostContext;
    private readonly ConcurrentDictionary<RequestWorkspaceTabViewModel, CancellationTokenSource> _requestCancellationByTab = new();
    private CancellationTokenSource? _lifetimeCancellationTokenSource = new();

    internal ProjectRequestWorkflowViewModel(
        string projectId,
        IRequestExecutionService requestExecutionService,
        IRequestCaseService requestCaseService,
        IRequestHistoryService requestHistoryService,
        ProjectWorkspaceTabsViewModel workspace,
        RequestHistoryPanelViewModel historyPanel,
        EnvironmentPanelViewModel environmentPanel,
        ProjectWorkspaceCatalogViewModel catalog,
        ProjectInterfaceRootWorkspaceViewModel interfaceRoot,
        ProjectTabWorkspaceContext workspaceContext,
        Action<RequestWorkspaceTabViewModel> openQuickRequestSaveDialog,
        ProjectTabHostContext hostContext)
    {
        _projectId = projectId;
        _requestExecutionService = requestExecutionService;
        _requestCaseService = requestCaseService;
        _requestHistoryService = requestHistoryService;
        _workspace = workspace;
        _historyPanel = historyPanel;
        _environmentPanel = environmentPanel;
        _catalog = catalog;
        _interfaceRoot = interfaceRoot;
        _workspaceContext = workspaceContext;
        _openQuickRequestSaveDialog = openQuickRequestSaveDialog;
        _hostContext = hostContext;
        _workspace.WorkspaceTabs.CollectionChanged += OnWorkspaceTabsChanged;
        _environmentPanel.SelectedEnvironmentChanged += OnEnvironmentChanged;
        _environmentPanel.SelectedBaseUrlChanged += RevalidateAuth;
    }

    protected override void DisposeManaged()
    {
        _workspace.WorkspaceTabs.CollectionChanged -= OnWorkspaceTabsChanged;
        _environmentPanel.SelectedEnvironmentChanged -= OnEnvironmentChanged;
        _environmentPanel.SelectedBaseUrlChanged -= RevalidateAuth;
        CancellationTokenSourceHelper.CancelAndDispose(ref _lifetimeCancellationTokenSource);
    }

    private void OnEnvironmentChanged(ProjectEnvironmentItemViewModel? _) => RevalidateAuth();

    // 保存或切换环境后只复核已有错误，不重发请求，也不改变当前标签。
    private async void RevalidateAuth()
    {
        var pending = _workspace.WorkspaceTabs
            .Where(tab => tab.ConfigTab.AuthPanel is { ValidationMessage.Length: > 0 }).ToList();
        if (pending.Count == 0 || _lifetimeCancellationTokenSource is null) return;

        var token = _lifetimeCancellationTokenSource.Token;
        foreach (var tab in pending)
        {
            var auth = tab.ConfigTab.AuthPanel!;
            try
            {
                var root = auth.IsInherited ? await _interfaceRoot.ReadSavedAuthAsync(token) : null;
                if (token.IsCancellationRequested || !_workspace.WorkspaceTabs.Contains(tab)
                    || auth.ValidationMessage.Length == 0 || auth.IsInherited != (root is not null)) continue;
                var variables = new Dictionary<string, string>(_workspaceContext.GetActiveVariables(), StringComparer.OrdinalIgnoreCase);
                var baseUrl = RequestExecutionService.ReplaceVariables(_workspaceContext.GetCurrentBaseUrl(), variables);
                if (baseUrl.Length > 0) variables["baseUrl"] = baseUrl;
                var snapshot = tab.BuildSnapshot();
                var url = RequestExecutionService.BuildUrl(snapshot, baseUrl, variables);
                RequestAuthResolver.Resolve(snapshot, new RequestAuthExecutionContext
                {
                    InterfaceRoot = root,
                    TemporaryCredential = auth.HasTemporaryCredential ? auth.Credential : string.Empty
                }, variables, url);
                auth.ValidationMessage = string.Empty;
            }
            catch (RequestAuthValidationException error)
            {
                auth.FocusApiKeyName = error.FocusApiKeyName;
                auth.ValidationMessage = error.Message;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception)
            {
                // 地址未填或配置暂时不可用时，保留原提示，待下次发送完整校验。
            }
        }
    }

    private void OnWorkspaceTabsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var (tab, cancellation) in _requestCancellationByTab)
        {
            if (!_workspace.WorkspaceTabs.Contains(tab)) cancellation.Cancel();
        }
    }

    public Task SendRequestAsync() => SendRequestAsync(_workspaceContext.GetActiveWorkspaceTab());

    /// <summary>仅发送指定标签中的请求，标签关闭后结束此次操作。</summary>
    internal async Task SendRequestAsync(RequestWorkspaceTabViewModel? workspaceTab)
    {
        if (IsDisposed || (workspaceTab is not null && !_workspace.WorkspaceTabs.Contains(workspaceTab)))
        {
            return;
        }

        _hostContext.Messenger.Send(new NavigationRequestMessage(NavigationTarget.InterfaceManagementSection));
        if (workspaceTab is null || workspaceTab.IsLandingTab)
        {
            _hostContext.Messenger.Send(new StatusMessageRequest("请先打开一个 HTTP 接口或快捷请求标签。"));
            _hostContext.Messenger.Send(new WorkspaceStateChangedMessage(WorkspaceStateChangeFlags.ShellState));
            return;
        }

        if (!workspaceTab.IsDetailReady)
        {
            _hostContext.Messenger.Send(new StatusMessageRequest("请求详情尚未就绪，请稍后重试或重新打开请求。"));
            return;
        }

        // 命令允许跨标签并发，同一标签仍只允许一个在途请求。
        if (workspaceTab.ResponseSection.IsLoading) return;

        if (string.IsNullOrWhiteSpace(workspaceTab.RequestUrl))
        {
            workspaceTab.ResponseSection.MarkNotSent();
            workspaceTab.UrlValidationMessage = "请输入请求地址。";
            _hostContext.Messenger.Send(new StatusMessageRequest("请输入请求地址。"));
            _hostContext.Messenger.Send(new WorkspaceStateChangedMessage(WorkspaceStateChangeFlags.ShellState));
            return;
        }

        if (workspaceTab.IsQuickRequestTab && !HasAbsoluteHttpUrl(workspaceTab.RequestUrl))
        {
            workspaceTab.ResponseSection.MarkNotSent();
            workspaceTab.UrlValidationMessage = RequestExecutionService.HasHttpScheme(workspaceTab.RequestUrl)
                ? RequestExecutionService.InvalidHttpUrlMessage : "请输入 http:// 或 https:// 开头的完整地址。";
            _hostContext.Messenger.Send(new StatusMessageRequest(workspaceTab.UrlValidationMessage));
            _hostContext.Messenger.Send(new WorkspaceStateChangedMessage(WorkspaceStateChangeFlags.ShellState));
            return;
        }

        var missingPathParameter = workspaceTab.ConfigTab.ValidateRequiredPathParameters();
        if (missingPathParameter is not null)
        {
            var message = $"请填写路径参数“{missingPathParameter}”。";
            workspaceTab.ResponseSection.MarkNotSent();
            workspaceTab.UrlValidationMessage = message;
            _hostContext.Messenger.Send(new StatusMessageRequest(message));
            _hostContext.Messenger.Send(new WorkspaceStateChangedMessage(WorkspaceStateChangeFlags.ShellState));
            return;
        }

        var cancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(
            _lifetimeCancellationTokenSource?.Token ?? CancellationToken.None);
        if (!_requestCancellationByTab.TryAdd(workspaceTab, cancellationTokenSource))
        {
            cancellationTokenSource.Dispose();
            return;
        }
        var cancellationToken = cancellationTokenSource.Token;
        _hostContext.Messenger.Send(new BusyStateChangedMessage(true));
        workspaceTab.UrlValidationMessage = string.Empty;
        workspaceTab.ResponseSection.BeginLoading();
        try
        {
            var snapshot = workspaceTab.BuildSnapshot();
            var environment = BuildExecutionEnvironment();
            // 历史快照保留名称来源和发送时环境，供继续请求和重发时恢复。
            snapshot.IsNameGenerated = string.IsNullOrWhiteSpace(workspaceTab.ConfigTab.RequestName);
            snapshot.EnvironmentId = environment.Id;
            snapshot.EnvironmentName = environment.Name;
            var authPanel = workspaceTab.ConfigTab.AuthPanel;
            long? credentialVersion = authPanel is { HasTemporaryCredential: true } ? authPanel.CredentialVersion : null;
            var temporaryCredential = authPanel is { HasTemporaryCredential: true } ? authPanel.Credential : string.Empty;
            if (authPanel is not null)
                authPanel.ValidationMessage = string.Empty;
            ProjectHttpAuthSettingsDto? root = null;
            if ((snapshot.Auth?.Mode == RequestAuthDto.Inherit || (snapshot.Auth is null && workspaceTab.IsHttpInterfaceTab))
                && !snapshot.Headers.Any(header => header.IsEnabled && string.Equals(header.Name?.Trim(), "Authorization", StringComparison.OrdinalIgnoreCase)))
            {
                // 首次发送也同步继承信息，匹配响应无需预先打开 Auth 页。
                try
                {
                    root = authPanel is null
                        ? await _interfaceRoot.ReadSavedAuthAsync(cancellationToken)
                        : await authPanel.ReadRootAsync(cancellationToken);
                }
                catch (Exception) when (!cancellationToken.IsCancellationRequested)
                {
                    ShowAuthError(workspaceTab, "无法读取接口根认证，请检查接口根配置后重试。", false);
                    return;
                }
            }

            var result = await _requestExecutionService.SendAsync(snapshot, environment, new RequestAuthExecutionContext
            {
                InterfaceRoot = root,
                ConfirmCredentialTargetAsync = async (origin, target, source) =>
                {
                    var prompt = new CredentialTargetViewModel(environment.Name, origin, target, source);
                    var result = await _hostContext.DialogService.ShowDialogAsync<Views.Controls.CredentialTargetView>(
                        prompt, "跨环境发送确认");
                    return result == Ursa.Controls.DialogResult.OK;
                },
                TemporaryCredential = temporaryCredential
            }, ReportHeadersAsync, cancellationToken);
            // 取消或标签关闭时，尚未交给响应区的临时文件也要立即释放。
            using var pendingResponse = result.Data;
            cancellationToken.ThrowIfCancellationRequested();
            if (result.Code == "request_target_cancelled")
            {
                cancellationTokenSource.Cancel();
                return;
            }
            if (result.Code is "environment_base_url_invalid" or "request_url_invalid")
            {
                workspaceTab.UrlValidationMessage = result.Message;
                _hostContext.Messenger.Send(new StatusMessageRequest(result.Message));
                return;
            }
            if (result.Code is "request_auth_invalid" or "request_auth_key_invalid")
            {
                ShowAuthError(workspaceTab, result.Message, result.Code == "request_auth_key_invalid");
                return;
            }
            var sent = new DocumentRequestSnapshot(snapshot, environment, credentialVersion, root?.UpdatedAt);
            workspaceTab.ResponseSection.ApplyCompletedResult(result, sent);

            // 无 HTTP 响应的网络失败同样保留请求和错误，方便追溯与重发。
            var historyResponse = result.Data ?? new ResponseSnapshotDto { ErrorMessage = result.Message };
            var historyResult = await _requestHistoryService.AddAsync(_projectId, snapshot, historyResponse, cancellationToken);
            if (historyResult.IsSuccess && historyResult.Data is not null)
            {
                _historyPanel.PrependHistoryItem(historyResult.Data, sent);
            }

            _hostContext.Messenger.Send(new StatusMessageRequest(result.IsSuccess
                ? (result.Data is { StatusCode: >= 300 and < 400, ActualRequest.AppliedAuth.Mode: RequestAuthDto.ApiKey }
                    ? "请求携带 API Key，已显示首个重定向响应。"
                    : workspaceTab.IsHttpInterfaceTab ? "HTTP 接口请求发送完成。" : "快捷请求发送完成。")
                : result.Message));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // 取消文案统一在 finally 中发送一次，避免与 CancelRequest / finally 重复。
        }
        finally
        {
            var wasCancelled = cancellationToken.IsCancellationRequested;
            workspaceTab.ResponseSection.EndLoading(wasCancelled);

            _requestCancellationByTab.TryRemove(workspaceTab, out _);
            cancellationTokenSource.Dispose();
            _hostContext.Messenger.Send(new BusyStateChangedMessage(!_requestCancellationByTab.IsEmpty));
            if (wasCancelled)
            {
                _hostContext.Messenger.Send(new StatusMessageRequest("已取消当前请求。"));
            }

            _hostContext.Messenger.Send(new WorkspaceStateChangedMessage(WorkspaceStateChangeFlags.ShellState));
        }

        async Task ReportHeadersAsync(ResponseSnapshotDto response)
        {
            void ApplyHeaders()
            {
                if (!cancellationToken.IsCancellationRequested && _workspace.WorkspaceTabs.Contains(workspaceTab))
                {
                    workspaceTab.ResponseSection.BeginReadingBody(response);
                }
            }

            if (Avalonia.Application.Current is not null && !Dispatcher.UIThread.CheckAccess())
            {
                await Dispatcher.UIThread.InvokeAsync(ApplyHeaders);
            }
            else
            {
                ApplyHeaders();
            }
        }
    }

    public void CancelRequest()
    {
        if (IsDisposed || _workspaceContext.GetActiveWorkspaceTab() is not { } tab
            || !_requestCancellationByTab.TryGetValue(tab, out var cancellationTokenSource))
        {
            return;
        }

        // 仅触发取消；状态文案由 SendRequestAsync 的 finally 统一发出。
        cancellationTokenSource.Cancel();
    }

    public async Task SaveCurrentEditorAsync()
    {
        if (IsDisposed)
        {
            return;
        }

        _hostContext.Messenger.Send(new NavigationRequestMessage(NavigationTarget.InterfaceManagementSection));
        var workspaceTab = _workspaceContext.GetActiveWorkspaceTab();
        if (workspaceTab is null || workspaceTab.IsLandingTab)
        {
            _hostContext.Messenger.Send(new StatusMessageRequest("请先打开一个请求标签。"));
            _hostContext.Messenger.Send(new WorkspaceStateChangedMessage(WorkspaceStateChangeFlags.ShellState));
            return;
        }

        if (!workspaceTab.IsDetailReady) return;

        if (workspaceTab.IsHttpInterfaceTab)
        {
            if (!string.IsNullOrWhiteSpace(workspaceTab.EditingCaseId))
            {
                await SaveHttpCaseCoreAsync(workspaceTab, caseNameOverride: null);
            }
            else
            {
                await SaveHttpInterfaceAsync(workspaceTab);
            }

            return;
        }

        if (!HasAbsoluteHttpUrl(workspaceTab.RequestUrl))
        {
            workspaceTab.UrlValidationMessage = "请输入 http:// 或 https:// 开头的完整地址。";
            _hostContext.Messenger.Send(new StatusMessageRequest("快捷请求仅支持完整地址，请输入 http:// 或 https:// 开头的 URL。"));
            _hostContext.Messenger.Send(new WorkspaceStateChangedMessage(WorkspaceStateChangeFlags.ShellState));
            return;
        }

        if (!string.IsNullOrWhiteSpace(workspaceTab.EditingQuickRequestId))
        {
            await SaveQuickRequestAsync(workspaceTab);
            return;
        }

        _openQuickRequestSaveDialog(workspaceTab);
        _hostContext.Messenger.Send(new WorkspaceStateChangedMessage(WorkspaceStateChangeFlags.ShellState));
    }

    /// <summary>将当前快捷请求另存为独立记录，保留原请求。</summary>
    [RelayCommand]
    private void SaveQuickRequestAs()
    {
        var tab = _workspaceContext.GetActiveWorkspaceTab();
        if (tab is not { IsQuickRequestTab: true, IsDetailReady: true }) return;
        if (!HasAbsoluteHttpUrl(tab.RequestUrl))
        {
            tab.UrlValidationMessage = "请输入 http:// 或 https:// 开头的完整地址。";
            return;
        }
        _openQuickRequestSaveDialog(tab);
    }

    [RelayCommand]
    private void SaveQuickRequestAsInterface()
    {
        if (IsDisposed)
        {
            return;
        }

        var quickRequest = _workspaceContext.GetActiveWorkspaceTab();
        if (quickRequest is not { IsQuickRequestTab: true, IsDetailReady: true })
        {
            return;
        }

        if (!HasAbsoluteHttpUrl(quickRequest.RequestUrl))
        {
            _hostContext.Messenger.Send(new StatusMessageRequest("快捷请求仅支持完整地址，请输入 http:// 或 https:// 开头的 URL。"));
            return;
        }

        var interfaceTab = _workspace.ReuseActiveLandingOrCreateWorkspace();
        interfaceTab.ConfigureAsHttpInterface();
        // 自动名称跟随新标签的方法与地址，只有显式名称才作为固定名称带入。
        interfaceTab.ApplySnapshot(quickRequest.BuildSnapshot(),
            useGeneratedName: string.IsNullOrWhiteSpace(quickRequest.ConfigTab.RequestName));
        interfaceTab.ConfigTab.RequestDescription = quickRequest.ConfigTab.RequestDescription;
        _workspace.ActivateWorkspaceTab(interfaceTab);
        _hostContext.Messenger.Send(new StatusMessageRequest("已将快捷请求转为 HTTP 接口，请保存后写入接口目录。"));
        _hostContext.Messenger.Send(new WorkspaceStateChangedMessage(WorkspaceStateChangeFlags.ShellState));
    }

    public async Task<bool> SaveQuickRequestAsync(RequestWorkspaceTabViewModel workspaceTab, string? requestNameOverride = null, bool saveAsNew = false)
    {
        if (!workspaceTab.IsDetailReady) return false;
        if (!HasAbsoluteHttpUrl(workspaceTab.RequestUrl))
        {
            _hostContext.Messenger.Send(new StatusMessageRequest("快捷请求仅支持完整地址，请输入 http:// 或 https:// 开头的 URL。"));
            _hostContext.Messenger.Send(new WorkspaceStateChangedMessage(WorkspaceStateChangeFlags.ShellState));
            return false;
        }

        var requestName = string.IsNullOrWhiteSpace(requestNameOverride)
            ? workspaceTab.ResolveRequestName()
            : requestNameOverride.Trim();
        // 更新与另存由明确操作区分，名称变化不再隐式决定新建还是覆盖。
        var snapshot = workspaceTab.BuildSnapshot(requestName);
        var result = await _requestCaseService.SaveAsync(new RequestCaseDto
        {
            Id = saveAsNew ? string.Empty : workspaceTab.EditingQuickRequestId,
            ProjectId = _projectId,
            EntryType = ProjectTabRequestEntryTypes.QuickRequest,
            Name = requestName,
            GroupName = "快捷请求",
            Description = workspaceTab.ConfigTab.RequestDescription,
            RequestSnapshot = snapshot,
            UpdatedAt = DateTime.UtcNow
        }, CancellationToken.None);

        if (result.IsSuccess && result.Data is not null)
        {
            workspaceTab.EditingQuickRequestId = result.Data.Id;
            workspaceTab.SavedQuickRequestName = requestName;
            _catalog.UpsertCaseItem(result.Data);
            workspaceTab.MarkCleanState();
            _hostContext.Messenger.Send(new StatusMessageRequest("快捷请求已保存到左侧目录。"));
        }
        else
        {
            _hostContext.Messenger.Send(new StatusMessageRequest(result.Message));
        }

        _hostContext.Messenger.Send(new WorkspaceStateChangedMessage(WorkspaceStateChangeFlags.ShellState));
        return result.IsSuccess && result.Data is not null;
    }

    [RelayCommand]
    public async Task SaveHttpCaseAsync()
    {
        var workspaceTab = _workspaceContext.GetActiveWorkspaceTab();
        if (workspaceTab is null || !workspaceTab.IsHttpInterfaceTab)
        {
            return;
        }

        await SaveHttpCaseCoreAsync(workspaceTab, caseNameOverride: null);
    }

    public async Task<bool> SaveHttpCaseNamedAsync(RequestWorkspaceTabViewModel workspaceTab, string caseName)
    {
        if (!ReferenceEquals(_workspaceContext.GetActiveWorkspaceTab(), workspaceTab)
            || !workspaceTab.IsHttpInterfaceTab)
        {
            return false;
        }

        return await SaveHttpCaseCoreAsync(workspaceTab, caseName);
    }

    private async Task<bool> SaveHttpCaseCoreAsync(
        RequestWorkspaceTabViewModel workspaceTab,
        string? caseNameOverride)
    {
        if (IsDisposed || !workspaceTab.IsHttpInterfaceTab || !workspaceTab.IsDetailReady)
        {
            return false;
        }

        _hostContext.Messenger.Send(new NavigationRequestMessage(NavigationTarget.InterfaceManagementSection));

        // 已加载用例时只更新用例快照。接口本体是用例的父资源，不能因为编辑某个用例而被覆盖。
        var isUpdatingExistingCase = !string.IsNullOrWhiteSpace(workspaceTab.EditingCaseId);
        var savedParentInterface = false;
        RequestCaseDto? savedInterface = null;
        // 只有首次建用例才需要同时创建父接口。已有接口的修改须通过「保存」单独提交。
        if (!isUpdatingExistingCase && string.IsNullOrWhiteSpace(workspaceTab.EditingInterfaceId))
        {
            savedInterface = await EnsureHttpInterfaceSavedAsync(workspaceTab, reloadAfterSave: false);
            if (savedInterface is null)
            {
                return false;
            }

            _catalog.UpsertCaseItem(savedInterface);
            savedParentInterface = true;
        }

        var parentId = savedInterface?.Id ?? workspaceTab.EditingInterfaceId;
        if (string.IsNullOrWhiteSpace(parentId))
        {
            _hostContext.Messenger.Send(new StatusMessageRequest("当前用例缺少所属接口，无法保存。"));
            _hostContext.Messenger.Send(new WorkspaceStateChangedMessage(WorkspaceStateChangeFlags.ShellState));
            return false;
        }

        var snapshot = workspaceTab.BuildSnapshot();
        var requestName = BuildHttpCaseName(workspaceTab, caseNameOverride);
        var result = await _requestCaseService.SaveAsync(new RequestCaseDto
        {
            Id = workspaceTab.EditingCaseId,
            ProjectId = _projectId,
            EntryType = ProjectTabRequestEntryTypes.HttpCase,
            Name = requestName,
            GroupName = "用例",
            FolderPath = ProjectWorkspaceTreeBuilder.NormalizeFolderPath(workspaceTab.InterfaceFolderPath),
            ParentId = parentId,
            Description = $"{workspaceTab.ResolveRequestName()} 的请求用例",
            RequestSnapshot = snapshot,
            UpdatedAt = DateTime.UtcNow
        }, CancellationToken.None);

        if (result.IsSuccess && result.Data is not null)
        {
            workspaceTab.EditingCaseId = result.Data.Id;
            workspaceTab.SourceEndpointId = result.Data.RequestSnapshot.EndpointId;
            workspaceTab.HttpCaseName = requestName;
            _catalog.UpsertCaseItem(result.Data);
            workspaceTab.MarkCleanState();
            _hostContext.Messenger.Send(new StatusMessageRequest(
                savedParentInterface
                    ? $"接口和请求用例「{requestName}」已保存。"
                    : $"请求用例「{requestName}」已保存。"));
        }
        else
        {
            _hostContext.Messenger.Send(new StatusMessageRequest(result.Message));
        }

        _hostContext.Messenger.Send(new WorkspaceStateChangedMessage(WorkspaceStateChangeFlags.ShellState));
        return result.IsSuccess && result.Data is not null;
    }

    private ProjectEnvironmentDto BuildExecutionEnvironment()
    {
        var environment = _environmentPanel.GetSelectedEnvironmentDto();
        if (environment is not null)
        {
            return environment;
        }

        return new ProjectEnvironmentDto
        {
            Id = string.Empty,
            ProjectId = _projectId,
            Name = "未配置环境",
            BaseUrl = string.Empty,
            IsActive = false,
            SortOrder = 0
        };
    }

    private void ShowAuthError(RequestWorkspaceTabViewModel workspaceTab, string message, bool focusApiKeyName)
    {
        if (workspaceTab.ConfigTab.AuthPanel is { } auth)
        {
            workspaceTab.ConfigTab.SelectedTabIndex = RequestConfigTabViewModel.AuthTabIndex;
            auth.FocusApiKeyName = focusApiKeyName;
            auth.ValidationMessage = message;
        }
        _hostContext.Messenger.Send(new StatusMessageRequest(message));
    }

    private async Task SaveHttpInterfaceAsync(RequestWorkspaceTabViewModel workspaceTab)
    {
        var savedInterface = await EnsureHttpInterfaceSavedAsync(workspaceTab, reloadAfterSave: true);
        if (savedInterface is not null)
        {
            _hostContext.Messenger.Send(new StatusMessageRequest("HTTP 接口已保存。"));
            _hostContext.Messenger.Send(new WorkspaceStateChangedMessage(WorkspaceStateChangeFlags.ShellState));
        }
    }

    private async Task<RequestCaseDto?> EnsureHttpInterfaceSavedAsync(RequestWorkspaceTabViewModel workspaceTab, bool reloadAfterSave)
    {
        var snapshot = workspaceTab.BuildSnapshot();
        var result = await _requestCaseService.SaveAsync(new RequestCaseDto
        {
            Id = workspaceTab.EditingInterfaceId,
            ProjectId = _projectId,
            EntryType = ProjectTabRequestEntryTypes.HttpInterface,
            Name = workspaceTab.ResolveRequestName(),
            GroupName = "接口",
            FolderPath = ProjectWorkspaceTreeBuilder.NormalizeFolderPath(workspaceTab.InterfaceFolderPath),
            Description = workspaceTab.ConfigTab.RequestDescription,
            RequestSnapshot = snapshot,
            UpdatedAt = DateTime.UtcNow
        }, CancellationToken.None);

        if (!result.IsSuccess || result.Data is null)
        {
            _hostContext.Messenger.Send(new StatusMessageRequest(result.Message));
            _hostContext.Messenger.Send(new WorkspaceStateChangedMessage(WorkspaceStateChangeFlags.ShellState));
            return null;
        }

        workspaceTab.EditingInterfaceId = result.Data.Id;
        if (string.IsNullOrWhiteSpace(workspaceTab.ConfigTab.RequestName))
            workspaceTab.ConfigTab.RequestName = result.Data.Name;
        workspaceTab.SourceEndpointId = result.Data.RequestSnapshot.EndpointId;
        if (reloadAfterSave)
        {
            _catalog.UpsertCaseItem(result.Data);
        }

        workspaceTab.MarkCleanState();
        return result.Data;
    }

    private static string BuildHttpCaseName(RequestWorkspaceTabViewModel workspaceTab, string? caseNameOverride)
    {
        if (!string.IsNullOrWhiteSpace(caseNameOverride))
        {
            return caseNameOverride.Trim();
        }

        return workspaceTab.SuggestedCaseName;
    }

    internal static bool HasAbsoluteHttpUrl(string? value)
    {
        if (!Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        return string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            || string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
    }
}
