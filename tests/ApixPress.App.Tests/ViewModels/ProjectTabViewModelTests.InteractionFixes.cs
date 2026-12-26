using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;
using ApixPress.App.ViewModels;
using Azrng.Core.Results;
using FakeRequestExecutionService = ApixPress.App.Tests.ViewModels.ViewModelSharedTestDoubles.FakeRequestExecutionService;
using FakeRequestHistoryService = ApixPress.App.Tests.ViewModels.ViewModelSharedTestDoubles.FakeRequestHistoryService;
using FakeRequestCaseService = ApixPress.App.Tests.ViewModels.ViewModelSharedTestDoubles.FakeRequestCaseService;
using FakeDialogService = ApixPress.App.Tests.ViewModels.ViewModelSharedTestDoubles.FakeDialogService;

namespace ApixPress.App.Tests.ViewModels;

public sealed partial class ProjectTabViewModelTests
{
    [Fact]
    public async Task SwitchingBetweenInterfaceAndCase_ShouldKeepBothDraftsAndSendSelectedParent()
    {
        var execution = new FakeRequestExecutionService();
        var cases = new FakeRequestCaseService();
        using var project = CreateViewModel(new FakeApiWorkspaceService(), requestCaseService: cases, requestExecutionService: execution);
        await project.InitializeAsync();
        project.Workspace.OpenHttpInterfaceWorkspaceCommand.Execute(null);
        var child = project.ActiveWorkspaceTab!;
        child.ConfigTab.RequestName = "Check";
        child.SelectedMethod = "POST";
        child.RequestUrl = "https://example.test/anything";
        await project.Workflow.SaveCurrentEditorAsync();
        var parentId = child.EditingInterfaceId;
        Assert.True(await project.Workflow.SaveHttpCaseNamedAsync(child, "Sample A"));
        var childId = child.EditingCaseId;
        child.RequestUrl += "/sample";

        async Task Open(string id)
        {
            var source = cases.Cases.Single(item => item.Id == id);
            await project.Catalog.LoadWorkspaceItem(new ExplorerItemViewModel { SourceCase = source });
        }

        await Open(parentId);
        var parent = project.ActiveWorkspaceTab!;
        Assert.NotSame(child, parent);
        Assert.Equal("Check", parent.HeaderText);
        Assert.Equal("Sample A · Check", child.HeaderText);
        Assert.Equal(parentId, parent.ActiveInterfaceTreeItemId);
        Assert.Empty(parent.EditingCaseId);
        await project.SendRequestCommand.ExecuteAsync(null);
        Assert.Equal("https://example.test/anything", execution.LastRequest?.Url);
        parent.RequestUrl += "/parent";
        await Open(childId);
        Assert.Same(child, project.ActiveWorkspaceTab);
        Assert.EndsWith("/sample", child.RequestUrl);
        await Open(parentId);
        Assert.Same(parent, project.ActiveWorkspaceTab);
        Assert.EndsWith("/parent", parent.RequestUrl);
        parent.ConfigTab.RequestName = "Renamed";
        await project.Workflow.SaveCurrentEditorAsync();
        Assert.Equal("Sample A · Renamed", child.HeaderText);
        Assert.True(child.HasUnsavedChanges);
        await Open(childId);
        project.Editor.ShowHttpDocumentPreviewModeCommand.Execute(null);
        Assert.Equal("Renamed", project.Editor.CurrentHttpInterfaceName);
        Assert.Equal("Renamed", project.Editor.CurrentHttpInterfaceDisplayName);
        project.Editor.CurrentHttpInterfaceName = "不应写入";
        Assert.Equal("Check", child.ConfigTab.RequestName);
        Assert.EndsWith("/sample", child.RequestUrl);
        Assert.EndsWith("/parent", cases.Cases.Single(c => c.Id == parentId).RequestSnapshot.Url);
        Assert.EndsWith("/anything", cases.Cases.Single(c => c.Id == childId).RequestSnapshot.Url);
    }

    [Fact]
    public async Task CountHints_ShouldTrackReplacementDisabledRowsAndQueryAuth()
    {
        using var project = CreateViewModel(new FakeApiWorkspaceService());
        await project.InitializeAsync();
        project.Workspace.OpenHttpInterfaceWorkspaceCommand.Execute(null);
        var editor = project.Editor;
        editor.RequestUrl = "/orders?%6Dode=full#details";
        var config = project.ConfigTab;
        var mode = new RequestParameterItemViewModel { Name = "mode", Value = "lite", ReplaceExisting = true };
        config.QueryParameters.Add(mode);
        Assert.Equal("已配置 2，生效 1", editor.QueryCountHint);
        mode.ReplaceExisting = false;
        Assert.Equal("已配置 2，生效 2", editor.QueryCountHint);
        mode.IsEnabled = false;
        Assert.Equal("已配置 2，生效 1", editor.QueryCountHint);
        config.Headers.Add(new() { Name = "X-Tag", IsEnabled = false });
        config.Headers.Add(new() { Name = " " });
        Assert.Equal("已配置 2，生效 0（不含自动请求头）", editor.HeaderCountHint);
        config.Headers[0].IsEnabled = true;
        Assert.StartsWith("已配置 2，生效 1", editor.HeaderCountHint);
        var auth = config.AuthPanel!;
        auth.SelectedMode = RequestAuthPanelViewModel.ApiKey;
        auth.ApiKeyName = "key";
        auth.Credential = "temporary";
        auth.Location = 1;
        Assert.Equal("已配置 3，生效 2", editor.QueryCountHint);
    }

    [Fact]
    public async Task QueryPreview_ShouldTrackAuthLocationAndUseOnlyMaskedKey()
    {
        using var project = CreateViewModel(new FakeApiWorkspaceService());
        await project.InitializeAsync();
        project.Workspace.OpenQuickRequestWorkspaceCommand.Execute(null);
        var tab = project.ActiveWorkspaceTab!;
        tab.RequestUrl = "https://example.test/get#end";
        var auth = tab.ConfigTab.AuthPanel!;
        auth.SelectedMode = RequestAuthPanelViewModel.ApiKey;
        auth.ApiKeyName = "api key";
        auth.Credential = "temporary-value";
        auth.Location = 1;
        Assert.Contains("?api%20key=%2A%2A%2A", project.Editor.ResolvedRequestPreviewText);
        Assert.DoesNotContain("#end", project.Editor.ResolvedRequestPreviewText);
        Assert.Contains("Auth", project.Editor.ResolvedRequestPreviewText);
        Assert.DoesNotContain(auth.Credential, project.Editor.ResolvedRequestPreviewText);
        Assert.False(tab.ConfigTab.ShowQueryParametersEmptyState);
        Assert.Equal("1", tab.ConfigTab.QueryParameterCountText);
        Assert.Empty(tab.ConfigTab.QueryParameters);

        foreach (var location in new[] { 0, 2 })
        {
            auth.Location = location;
            Assert.DoesNotContain("api%20key", project.Editor.ResolvedRequestPreviewText);
            Assert.True(tab.ConfigTab.ShowQueryParametersEmptyState);
        }
        auth.Location = 1;
        auth.SelectedMode = RequestAuthPanelViewModel.Inherit;
        Assert.True(tab.ConfigTab.ShowQueryParametersEmptyState);
        tab.ConfigTab.QueryParameters.Add(new() { Name = "api key", Value = "first" });
        auth.SelectedMode = RequestAuthPanelViewModel.ApiKey;
        Assert.Contains("已使用", project.Editor.ResolvedRequestPreviewText);

        tab.ApplySnapshot(new RequestSnapshotDto
        {
            Url = "https://example.test/get",
            Auth = new RequestAuthDto { Mode = RequestAuthDto.ApiKey, ApiKeyLocation = "query", ApiKeyName = "key" }
        });
        Assert.Equal(1, tab.ConfigTab.SelectedTabIndex);
        tab.ApplySnapshot(new RequestSnapshotDto { Url = "https://example.test/get" });
        Assert.Equal(0, tab.ConfigTab.SelectedTabIndex);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SendingHistory_ShouldRecordWhetherTheNameWasGenerated(bool generated)
    {
        var history = new FakeRequestHistoryService();
        using var project = CreateViewModel(new FakeApiWorkspaceService(), requestHistoryService: history);
        await project.InitializeAsync();
        project.Workspace.OpenQuickRequestWorkspaceCommand.Execute(null);
        var tab = project.ActiveWorkspaceTab!;
        tab.RequestUrl = "https://example.test/json";
        if (!generated) tab.ConfigTab.RequestName = tab.ResolveGeneratedRequestName();
        await project.SendRequestCommand.ExecuteAsync(null);

        Assert.Equal(generated, Assert.Single(history.Items).RequestSnapshot.IsNameGenerated);
    }

    [Theory]
    [InlineData(null, "GET https://example.test/json", true)]
    [InlineData(null, "旧名称", false)]
    [InlineData(false, "GET https://example.test/json", false)]
    [InlineData(true, "GET https://example.test/json", true)]
    public async Task ConvertingHistory_ShouldOnlyRegenerateAutomaticNames(bool? generated, string name, bool followsUrl)
    {
        var history = new FakeRequestHistoryService();
        history.Items.Add(new RequestHistoryItemDto
        {
            Id = "h",
            RequestSnapshot = new() { Name = name, Method = "GET", Url = "https://example.test/json", IsNameGenerated = generated }
        });
        var cases = new FakeRequestCaseService();
        using var project = CreateViewModel(new FakeApiWorkspaceService(), requestCaseService: cases, requestHistoryService: history);
        await project.InitializeAsync();
        await project.Shell.ShowRequestHistoryCommand.ExecuteAsync(null);
        await project.LoadHistoryRequestAsync(Assert.Single(project.RequestHistory));
        project.ActiveWorkspaceTab!.RequestUrl = "https://qa.test/json";
        project.Workflow.SaveQuickRequestAsInterfaceCommand.Execute(null);
        var tab = project.ActiveWorkspaceTab!;
        tab.SelectedMethod = "POST";
        tab.RequestUrl = "https://qa.test/anything/v2";
        var expected = followsUrl ? "POST https://qa.test/anything/v2" : name;
        Assert.Equal(expected, tab.ResolveRequestName());
        await project.Workflow.SaveCurrentEditorAsync();
        Assert.Equal(expected, Assert.Single(cases.Cases).Name);
        tab.RequestUrl += "/changed";
        Assert.Equal(expected, tab.ResolveRequestName());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task PastingCurl_ShouldFillDraftWithoutSendingOrOverwriting(bool existingDraft, bool httpInterface)
    {
        var execution = new FakeRequestExecutionService();
        using var project = CreateViewModel(new FakeApiWorkspaceService(), requestExecutionService: execution);
        await project.InitializeAsync();
        if (httpInterface) project.Workspace.OpenHttpInterfaceWorkspaceCommand.Execute(null);
        else project.Workspace.OpenQuickRequestWorkspaceCommand.Execute(null);
        var original = project.ActiveWorkspaceTab!;
        if (existingDraft) original.RequestUrl = "https://example.test/original";

        Assert.False(project.TryImportPastedCurl("https://example.test/plain-url", original));
        Assert.True(project.TryImportPastedCurl("curl -X GET --next", original));
        Assert.Same(original, project.ActiveWorkspaceTab);
        Assert.True(project.TryImportPastedCurl(
            """curl -X POST 'https://example.test/groups?a=1&a=2' -H 'X-Auth-Token: {{token}}' -H 'Content-Type: application/json' --data-raw '{"名称":"测试"}'""",
            original));

        var tab = project.ActiveWorkspaceTab!;
        Assert.Equal(!existingDraft && !httpInterface, ReferenceEquals(original, tab));
        Assert.True(tab.IsQuickRequestTab);
        Assert.Equal("POST", tab.SelectedMethod);
        Assert.Equal("https://example.test/groups?a=1&a=2", tab.RequestUrl);
        Assert.Equal("{{token}}", tab.ConfigTab.Headers.First().Value);
        Assert.Equal(BodyModes.RawJson, tab.ConfigTab.SelectedBodyMode);
        Assert.Equal("""{"名称":"测试"}""", tab.ConfigTab.RequestBody);
        Assert.True(tab.HasUnsavedChanges);
        if (existingDraft) Assert.Equal("https://example.test/original", original.RequestUrl);
        Assert.Equal(0, execution.SendCallCount);
    }

    [Fact]
    public async Task PastingCurlWhileSending_ShouldOpenDraftAndKeepResponseOnOriginalTab()
    {
        var pending = new TaskCompletionSource<IResultModel<ResponseSnapshotDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var execution = new FakeRequestExecutionService { PendingSendResult = pending };
        using var project = CreateViewModel(new FakeApiWorkspaceService(), requestExecutionService: execution);
        await project.InitializeAsync();
        project.Workspace.OpenQuickRequestWorkspaceCommand.Execute(null);
        var original = project.ActiveWorkspaceTab!;
        original.RequestUrl = "https://example.test/first";
        var send = project.SendRequestCommand.ExecuteAsync(null);

        try
        {
            Assert.True(original.ResponseSection.IsLoading);
            Assert.True(project.TryImportPastedCurl("curl 'https://example.test/second'", original));
            Assert.NotSame(original, project.ActiveWorkspaceTab);
            Assert.Equal("https://example.test/second", project.ActiveWorkspaceTab!.RequestUrl);
            Assert.Equal("https://example.test/first", original.RequestUrl);
            Assert.True(original.ResponseSection.IsLoading);
            Assert.Equal(1, execution.SendCallCount);
        }
        finally
        {
            pending.SetResult(ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto { Content = "原请求响应" }));
            await send;
        }

        Assert.Equal("原请求响应", original.ResponseSection.BodyText);
        Assert.False(project.ActiveWorkspaceTab!.ResponseSection.HasResponse);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResendMissingHistory_ShouldKeepDraftAndSendNothing(bool detailWasLoaded)
    {
        var execution = new FakeRequestExecutionService();
        var history = new FakeRequestHistoryService();
        history.Items.Add(new RequestHistoryItemDto { Id = "b", RequestSnapshot = new() { Url = "https://example.test/b" } });
        using var project = CreateViewModel(new FakeApiWorkspaceService(), requestExecutionService: execution, requestHistoryService: history);
        await project.InitializeAsync();
        project.Workspace.OpenQuickRequestWorkspaceCommand.Execute(null);
        var draft = Assert.IsType<RequestWorkspaceTabViewModel>(project.ActiveWorkspaceTab);
        draft.RequestUrl = "https://example.test/a";
        await project.Shell.ShowRequestHistoryCommand.ExecuteAsync(null);
        var row = Assert.Single(project.RequestHistory);
        if (detailWasLoaded) await project.HistoryPanel.EnsureHistoryDetailLoadedAsync(row);
        history.Items.Clear();

        await project.ResendHistoryRequestCommand.ExecuteAsync(row);

        Assert.Equal(0, execution.SendCallCount);
        Assert.Same(draft, project.ActiveWorkspaceTab);
        Assert.Equal("https://example.test/a", draft.RequestUrl);
        Assert.True(draft.HasUnsavedChanges);
        Assert.Equal(ProjectWorkspaceContentMode.RequestHistory, project.Shell.CurrentContentMode);
    }

    [Theory]
    [InlineData(200, "HttpStatusSuccess")]
    [InlineData(302, "HttpStatusInfo")]
    [InlineData(401, "HttpStatusWarning")]
    [InlineData(503, "HttpStatusError")]
    public async Task RestoringHistory_ShouldKeepRecordedTimeAndActualUrlWhenCancelled(int status, string badge)
    {
        var timestamp = new DateTime(2024, 7, 16, 8, 9, 10, DateTimeKind.Utc);
        var history = new FakeRequestHistoryService();
        history.Items.Add(new RequestHistoryItemDto
        {
            Id = "b", Timestamp = timestamp, HasResponse = true, StatusCode = status,
            RequestSnapshot = new() { Method = "GET", Url = "https://example.test/{id}" },
            ResponseSnapshot = new()
            {
                StatusCode = status,
                ActualRequest = new() { Method = "GET", Url = "https://example.test/42" }
            }
        });
        using var project = CreateViewModel(new FakeApiWorkspaceService(), requestHistoryService: history);
        await project.InitializeAsync();
        await project.Shell.ShowRequestHistoryCommand.ExecuteAsync(null);
        var row = Assert.Single(project.RequestHistory);
        Assert.Equal(badge, row.StatusBadgeClass);
        await project.LoadHistoryRequestAsync(row);
        var response = project.ActiveWorkspaceTab!.ResponseSection;
        Assert.Equal(badge, response.StatusBadgeClass);
        response.BeginLoading();
        response.EndLoading(wasCancelled: true);
        Assert.Contains(timestamp.ToLocalTime().ToString("MM-dd HH:mm:ss"), response.ResponseNoticeText);
        Assert.Contains("https://example.test/42", response.ResponseNoticeText);

        project.ActiveWorkspaceTab.RequestUrl = "https://example.test/other";
        Assert.False(response.HasResponse);
        Assert.False(response.CanRetryRequest);
        Assert.Empty(response.ResponseNoticeText);
        Assert.Equal(status, history.Items.Single().ResponseSnapshot!.StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OpeningHistory_ShouldKeepOriginalTabAndSendOnlyWhenRequested(bool resend)
    {
        var execution = new FakeRequestExecutionService();
        var history = new FakeRequestHistoryService();
        history.Items.Add(new RequestHistoryItemDto { Id = "b", RequestSnapshot = new() { Method = "POST", Url = "https://example.test/b" } });
        using var project = CreateViewModel(new FakeApiWorkspaceService(), requestExecutionService: execution, requestHistoryService: history);
        await project.InitializeAsync();
        project.Workspace.OpenQuickRequestWorkspaceCommand.Execute(null);
        var draft = Assert.IsType<RequestWorkspaceTabViewModel>(project.ActiveWorkspaceTab);
        draft.RequestUrl = "https://example.test/a";
        var sent = draft.BuildSnapshot();
        sent.EnvironmentId = project.EnvironmentPanel.GetSelectedEnvironmentDto()?.Id ?? string.Empty;
        draft.ResponseSection.ApplyResult(ResultModel<ResponseSnapshotDto>.Success(new() { Content = "A 的响应" }), sent);
        await project.Shell.ShowRequestHistoryCommand.ExecuteAsync(null);
        var row = Assert.Single(project.RequestHistory);

        if (resend) await project.ResendHistoryRequestCommand.ExecuteAsync(row);
        else await project.LoadHistoryRequestAsync(row);

        Assert.NotSame(draft, project.ActiveWorkspaceTab);
        Assert.Equal("https://example.test/a", draft.RequestUrl);
        Assert.True(draft.HasUnsavedChanges);
        Assert.Equal("A 的响应", draft.ResponseSection.BodyText);
        Assert.Equal("https://example.test/b", project.Editor.RequestUrl);
        Assert.Equal(resend ? 1 : 0, execution.SendCallCount);
        if (resend) Assert.Equal("https://example.test/b", execution.LastRequest?.Url);
    }

    [Fact]
    public async Task ResendRelativeHistory_WhenRecordedEnvironmentIsGone_ShouldAllowOnlyEditing()
    {
        var execution = new FakeRequestExecutionService();
        var history = new FakeRequestHistoryService();
        history.Items.Add(new RequestHistoryItemDto { Id = "relative", RequestSnapshot = new() { Url = "/orders", EnvironmentId = "deleted" } });
        using var project = CreateViewModel(new FakeApiWorkspaceService(), requestExecutionService: execution, requestHistoryService: history);
        await project.InitializeAsync();
        await project.Shell.ShowRequestHistoryCommand.ExecuteAsync(null);
        var original = project.ActiveWorkspaceTab;
        var row = Assert.Single(project.RequestHistory);

        await project.ResendHistoryRequestCommand.ExecuteAsync(row);
        Assert.Same(original, project.ActiveWorkspaceTab);
        Assert.Equal(ProjectWorkspaceContentMode.RequestHistory, project.Shell.CurrentContentMode);
        await project.LoadHistoryRequestAsync(row);
        Assert.True(project.ActiveWorkspaceTab!.IsHttpInterfaceTab);
        Assert.Equal("/orders", project.Editor.RequestUrl);
        Assert.Equal(0, execution.SendCallCount);
    }

    [Fact]
    public async Task SaveExistingQuickRequest_ShouldUpdateWithoutOpeningDialog()
    {
        var cases = new FakeRequestCaseService();
        var dialogs = new FakeDialogService();
        using var project = CreateViewModel(new FakeApiWorkspaceService(), requestCaseService: cases, dialogService: dialogs);
        await project.InitializeAsync();
        var tab = project.Workspace.CreateWorkspaceTab(true);
        tab.ApplySavedRequest(new RequestCaseDto { Id = "quick", EntryType = "quick-request", Name = "探活", RequestSnapshot = new() { Name = "探活", Url = "https://example.test" } });
        tab.RequestUrl = "https://example.test/updated";

        await project.SaveCaseCommand.ExecuteAsync(null);

        var saved = Assert.Single(cases.Cases);
        Assert.Equal("quick", saved.Id);
        Assert.Equal("https://example.test/updated", saved.RequestSnapshot.Url);
        Assert.False(tab.HasUnsavedChanges);
    }

    [Fact]
    public async Task EmptyQuickRequestName_ShouldKeepDialogAndExposeFieldError()
    {
        using var project = CreateViewModel(new FakeApiWorkspaceService());
        await project.InitializeAsync();
        project.Workspace.OpenQuickRequestWorkspaceCommand.Execute(null);
        project.QuickRequestSave.DraftName = " ";
        await project.QuickRequestSave.ConfirmSaveCommand.ExecuteAsync(null);
        Assert.True(project.QuickRequestSave.HasNameError);
        project.QuickRequestSave.DraftName = "探活";
        Assert.False(project.QuickRequestSave.HasNameError);
    }

    [Fact]
    public async Task SaveQuickRequestAs_ShouldCreateNewRecordEvenWithSameName()
    {
        var cases = new FakeRequestCaseService();
        using var project = CreateViewModel(new FakeApiWorkspaceService(), requestCaseService: cases);
        await project.InitializeAsync();
        var original = new RequestCaseDto { Id = "original", ProjectId = "project-1", EntryType = "quick-request", Name = "探活", RequestSnapshot = new() { Name = "探活", Url = "https://example.test" } };
        cases.Cases.Add(original);
        var tab = project.Workspace.CreateWorkspaceTab(true);
        tab.ApplySavedRequest(original);

        project.Workflow.SaveQuickRequestAsCommand.Execute(null);
        await project.QuickRequestSave.ConfirmSaveCommand.ExecuteAsync(null);

        Assert.Equal(2, cases.Cases.Count);
        Assert.NotEqual(original.Id, tab.EditingQuickRequestId);
        Assert.Contains(original, cases.Cases);
    }

    [Fact]
    public async Task InvalidQuickRequestUrl_ShouldExposeAndClearInlineError()
    {
        using var project = CreateViewModel(new FakeApiWorkspaceService());
        await project.InitializeAsync();
        project.Workspace.OpenQuickRequestWorkspaceCommand.Execute(null);
        var tab = project.ActiveWorkspaceTab!;
        tab.RequestUrl = "/relative";
        await project.SendRequestCommand.ExecuteAsync(null);
        Assert.True(tab.HasUrlValidationError);
        tab.RequestUrl = "https://example.test";
        Assert.False(tab.HasUrlValidationError);
    }

    [Fact]
    public async Task SendingDifferentTabs_ShouldKeepFirstRunningAndCancelOnlyActiveTab()
    {
        var pending = new TaskCompletionSource<IResultModel<ResponseSnapshotDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var execution = new FakeRequestExecutionService { PendingSendResult = pending };
        using var project = CreateViewModel(new FakeApiWorkspaceService(), requestExecutionService: execution);
        await project.InitializeAsync();
        project.Workspace.OpenQuickRequestWorkspaceCommand.Execute(null);
        var first = project.ActiveWorkspaceTab!;
        first.RequestUrl = "https://example.test/first";
        var firstSend = project.SendRequestCommand.ExecuteAsync(null);
        var second = project.Workspace.CreateWorkspaceTab(true);
        second.ConfigureAsQuickRequest();
        second.RequestUrl = "https://example.test/second";
        var secondSend = project.SendRequestCommand.ExecuteAsync(null);
        Assert.Equal(2, execution.SendCallCount);
        Assert.True(first.ResponseSection.IsLoading);
        Assert.True(second.ResponseSection.IsLoading);
        project.CancelRequestCommand.Execute(null);
        await secondSend;
        Assert.True(first.ResponseSection.IsLoading);
        Assert.True(project.IsBusy);
        pending.SetResult(ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto { StatusCode = 200 }));
        await firstSend;
        Assert.False(project.IsBusy);
    }

    [Fact]
    public async Task SendingSameTabTwice_ShouldSendOnlyOnce()
    {
        var pending = new TaskCompletionSource<IResultModel<ResponseSnapshotDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var execution = new FakeRequestExecutionService { PendingSendResult = pending };
        using var project = CreateViewModel(new FakeApiWorkspaceService(), requestExecutionService: execution);
        await project.InitializeAsync();
        project.Workspace.OpenQuickRequestWorkspaceCommand.Execute(null);
        project.ActiveWorkspaceTab!.RequestUrl = "https://example.test";
        var sending = project.SendRequestCommand.ExecuteAsync(null);
        await project.SendRequestCommand.ExecuteAsync(null);
        Assert.Equal(1, execution.SendCallCount);
        pending.SetResult(ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto { StatusCode = 200 }));
        await sending;
    }

    [Fact]
    public async Task FailedNetworkRequest_ShouldKeepRequestAndErrorInHistory()
    {
        var pending = new TaskCompletionSource<IResultModel<ResponseSnapshotDto>>();
        pending.SetResult(ResultModel<ResponseSnapshotDto>.Failure("连接失败", "request_http_failed"));
        var history = new FakeRequestHistoryService();
        using var project = CreateViewModel(new FakeApiWorkspaceService(), requestExecutionService: new FakeRequestExecutionService { PendingSendResult = pending }, requestHistoryService: history);
        await project.InitializeAsync();
        project.Workspace.OpenQuickRequestWorkspaceCommand.Execute(null);
        project.ActiveWorkspaceTab!.RequestUrl = "https://example.test/failure";
        await project.SendRequestCommand.ExecuteAsync(null);
        var item = Assert.Single(history.Items);
        Assert.Equal("https://example.test/failure", item.RequestSnapshot.Url);
        Assert.Equal("连接失败", item.ResponseSnapshot!.ErrorMessage);
        var response = new ResponseSectionViewModel();
        response.ApplyResult(ResultModel<ResponseSnapshotDto>.Success(item.ResponseSnapshot), item.RequestSnapshot);
        Assert.Equal("请求失败", response.ResponseNoticeTitle);
        Assert.Contains("连接失败", response.BodyText);
    }
}
