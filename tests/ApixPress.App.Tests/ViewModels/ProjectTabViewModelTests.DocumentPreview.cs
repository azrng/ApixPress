using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;
using ApixPress.App.ViewModels;
using Azrng.Core.Results;

namespace ApixPress.App.Tests.ViewModels;

public sealed partial class ProjectTabViewModelTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Examples_ShouldProtectCustomCredentialReferences(bool inherited)
    {
        var settings = new ViewModelSharedTestDoubles.FakeProjectHttpSettingsService
        {
            CurrentSettings = new ProjectHttpAuthSettingsDto
            {
                ProjectId = "project-1", AuthMode = ProjectHttpAuthSettingsDto.ModeBearer, BearerToken = "{{custom}}"
            }
        };
        using var project = CreateViewModel(new FakeApiWorkspaceService(), projectHttpSettingsService: settings);
        project.Workspace.OpenHttpInterfaceWorkspaceCommand.Execute(null);
        var config = project.ConfigTab;
        var auth = config.AuthPanel!;
        if (inherited)
            await auth.RefreshInheritanceAsync();
        else
        {
            auth.SelectedMode = RequestAuthPanelViewModel.Bearer;
            auth.Credential = "{{custom}}";
        }
        config.SelectedBodyMode = BodyModes.RawJson;
        config.RequestBody = """{"note":"{{custom}}","password":"{{alias}}"}""";
        config.Headers.Add(new() { Name = "X-Note", Value = "{{custom}}" });
        var values = new Dictionary<string, string> { ["custom"] = "private", ["alias"] = "a\"private" };
        var document = ProjectHttpDocumentFormatter.BuildDocumentRequest("POST", "/?tag={{custom}}", "", config, values);
        Assert.Empty(document.Error);
        Assert.DoesNotContain("private", document.Curl);
        Assert.Contains("CREDENTIAL", document.Url);
        Assert.Equal("CREDENTIAL", document.Headers.Single(row => row.Name == "X-Note").Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Multipart_ShouldDisableOnlyWgetCopyEvenAfterLanguageSwitch(bool withFile)
    {
        var clipboard = new ViewModelSharedTestDoubles.FakeClipboardService();
        using var project = CreateViewModel(new FakeApiWorkspaceService(), clipboardService: clipboard,
            dialogService: new ViewModelSharedTestDoubles.FakeDialogService());
        project.Workspace.OpenHttpInterfaceWorkspaceCommand.Execute(null);
        var editor = project.Editor;
        editor.RequestUrl = "/upload";
        var config = editor.ConfigTab;
        config.SelectedBodyMode = BodyModes.FormData;
        config.FormFields.Add(new() { Name = "note", Value = "description" });
        if (withFile)
        {
            var row = new RequestParameterItemViewModel { Name = "file", FieldType = FormFieldTypes.File };
            row.Files.Add(new() { Name = "sample.bin", Path = "sample.bin" });
            config.FormFields.Add(row);
        }

        await editor.OpenRequestCodeDialogCommand.ExecuteAsync(null);
        Assert.True(editor.CopyRequestCodeCommand.CanExecute(null));
        editor.SelectedRequestCodeTab = 1;
        Assert.Contains("multipart/form-data", editor.ResolveCurrentRequestCodeText());
        Assert.DoesNotContain("--body", editor.ResolveCurrentRequestCodeText());
        Assert.False(editor.CopyRequestCodeCommand.CanExecute(null));
        await editor.CopyRequestCodeCommand.ExecuteAsync(null);
        Assert.Empty(clipboard.CopiedTexts);
        editor.ShowCSharpRequestCodeLanguageCommand.Execute(null);
        Assert.True(editor.CopyRequestCodeCommand.CanExecute(null));
        editor.ShowShellRequestCodeLanguageCommand.Execute(null);
        Assert.False(editor.CopyRequestCodeCommand.CanExecute(null));
        editor.SelectedRequestCodeTab = 2;
        Assert.True(editor.CopyRequestCodeCommand.CanExecute(null));
        editor.CloseRequestCodeDialogCommand.Execute(null);

        config.SelectedBodyMode = BodyModes.FormUrlEncoded;
        await editor.OpenRequestCodeDialogCommand.ExecuteAsync(null);
        editor.SelectedRequestCodeTab = 1;
        Assert.True(editor.CopyRequestCodeCommand.CanExecute(null));
        Assert.Contains("wget --method", editor.ResolveCurrentRequestCodeText());
    }

    [Fact]
    public async Task DocumentError_ShouldKeepConfiguredSectionsAndIdentifyUnresolvedFields()
    {
        using var project = CreateViewModel(new FakeApiWorkspaceService(),
            dialogService: new ViewModelSharedTestDoubles.FakeDialogService());
        project.Workspace.OpenHttpInterfaceWorkspaceCommand.Execute(null);
        var editor = project.Editor;
        editor.RequestUrl = "/regions?mode={{legacyMode}}";
        var config = project.ConfigTab;
        config.SelectedBodyMode = BodyModes.RawJson;
        config.RequestBody = """{"area":"{{missingBody}}"}""";
        config.Headers.Add(new() { Name = "X-Region", Value = "east" });
        config.Headers.Add(new() { Name = "X-Other", Value = "{{missingHeader}}" });
        editor.ShowHttpDocumentPreviewModeCommand.Execute(null);

        Assert.Contains("/regions?mode={{legacyMode}}", editor.CurrentHttpDocumentUrl);
        Assert.DoesNotContain("失败", editor.CurrentHttpDocumentUrl);
        Assert.Equal("JSON", editor.CurrentHttpDocumentBodyModeText);
        Assert.True(editor.HasDocumentExampleError);
        Assert.False(editor.ShowHttpDocumentRequestEmpty);
        Assert.Equal("{{legacyMode}}", Assert.Single(editor.DocumentQuery).Value);
        Assert.Contains(editor.DocumentHeaders, item => item.Name == "X-Region" && item.Value == "east");
        Assert.Contains("JSON 正文 缺少变量 missingBody", editor.CurrentHttpDocumentCurlSnippet);
        Assert.Contains("Header X-Other 缺少变量 missingHeader", editor.CurrentHttpDocumentCurlSnippet);
        await editor.OpenRequestCodeDialogCommand.ExecuteAsync(null);
        Assert.False(editor.CopyRequestCodeCommand.CanExecute(null));
        editor.SelectedRequestCodeTab = 2;
        Assert.False(editor.CopyRequestCodeCommand.CanExecute(null));
        editor.ShowCSharpRequestCodeLanguageCommand.Execute(null);
        Assert.False(editor.CopyRequestCodeCommand.CanExecute(null));
        editor.CloseRequestCodeDialogCommand.Execute(null);
        config.Headers.Last().IsEnabled = false;
        config.RequestBody = "{}";
        config.QueryParameters.Add(new() { Name = "mode", Value = "lite", ReplaceExisting = true });
        Assert.False(editor.HasDocumentExampleError);
        Assert.EndsWith("?mode=lite", editor.CurrentHttpDocumentUrl);
        await editor.OpenRequestCodeDialogCommand.ExecuteAsync(null);
        Assert.True(editor.CopyRequestCodeCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(200)]
    [InlineData(401)]
    [InlineData(500)]
    public void Debug_ShouldDiscardPreviousResultWhenRequestChanges(int status)
    {
        using var project = CreateViewModel(new FakeApiWorkspaceService());
        project.Workspace.OpenHttpInterfaceWorkspaceCommand.Execute(null);
        var tab = project.ActiveWorkspaceTab!;
        tab.RequestUrl = "/regions";
        var config = tab.ConfigTab;
        config.AuthPanel!.SelectedMode = RequestAuthPanelViewModel.None;
        config.SelectedBodyMode = BodyModes.RawJson;
        config.RequestBody = """{"order":"B-20"}""";
        var response = tab.ResponseSection;
        response.ApplyResult(ResultModel<ResponseSnapshotDto>.Success(new()
        {
            StatusCode = status, Content = "B-20",
            ActualRequest = new() { Method = "POST", Url = "https://dev.test/regions" }
        }), tab.BuildSnapshot());
        config.RequestName = "改名";
        config.RequestDescription = "补充说明";
        project.Editor.NotifyStateChanged();
        Assert.Equal("B-20", response.BodyText);
        Assert.Equal(status >= 400, response.ShowCompletedResponseNotice);
        Assert.Equal(status == 500, response.CanRetryRequest);

        config.RequestBody = """{"order":"C-30"}""";
        Assert.False(response.CanRetryRequest);
        Assert.True(response.ShowPlaceholder);
        Assert.False(response.HasActualRequest);
        Assert.False(response.HasResponse);
        Assert.Empty(response.BodyText);
        Assert.Empty(response.StatusText);
        Assert.False(response.ShowCompletedResponseNotice);
        Assert.Null(response.CompletedRequest);
        Assert.Null(response.BuildResponseCurl(out _));

        config.RequestBody = """{"order":"B-20"}""";
        project.Editor.NotifyStateChanged();
        Assert.False(response.HasResponse);
        Assert.Equal("需重新发送", project.Editor.CurrentResponseValidationResultText);
        tab.RequestUrl = "/returns/void";
        response.ApplyResult(ResultModel<ResponseSnapshotDto>.Success(new() { StatusCode = 200, Content = "new" }), tab.BuildSnapshot());
        Assert.False(response.ShowCompletedResponseNotice);
        Assert.Equal("new", response.BodyText);
    }

    [Theory]
    [InlineData(0, "API_Key", "old", "Headers")]
    [InlineData(2, "Cookie", "lang=en; api_key=old", "Cookie")]
    public async Task ExplicitAuthConflict_ShouldBlockDocumentAndAllCodeUntilDisabled(
        int location, string header, string value, string conflict)
    {
        using var project = CreateViewModel(new FakeApiWorkspaceService(),
            dialogService: new ViewModelSharedTestDoubles.FakeDialogService());
        project.Workspace.OpenHttpInterfaceWorkspaceCommand.Execute(null);
        var editor = project.Editor;
        editor.RequestUrl = "/anything";
        var config = project.ConfigTab;
        var auth = config.AuthPanel!;
        auth.SelectedMode = RequestAuthPanelViewModel.ApiKey;
        auth.ApiKeyName = "api_key";
        auth.Location = location;
        auth.Credential = "{{access_token}}";
        var manual = new RequestParameterItemViewModel { Name = header, Value = value };
        config.Headers.Add(manual);
        config.Headers.Add(new() { Name = "Cookie", Value = "theme=dark" });
        editor.ShowHttpDocumentPreviewModeCommand.Execute(null);
        Assert.Contains(conflict, editor.CurrentHttpDocumentCurlSnippet);
        Assert.DoesNotContain("old", editor.CurrentHttpDocumentCurlSnippet);
        await editor.OpenRequestCodeDialogCommand.ExecuteAsync(null);
        Assert.False(editor.CopyRequestCodeCommand.CanExecute(null));
        string[] Examples() => [editor.RequestCodeCurlCommand, editor.RequestCodeWgetCommand,
            editor.RequestCodePowerShellCommand, editor.RequestCodeCSharpCommand];
        foreach (var code in Examples())
        {
            Assert.Contains(conflict, code);
            Assert.DoesNotContain("old", code);
        }

        editor.CloseRequestCodeDialogCommand.Execute(null);
        manual.IsEnabled = false;
        Assert.Contains("***", editor.CurrentHttpDocumentCurlSnippet);
        await editor.OpenRequestCodeDialogCommand.ExecuteAsync(null);
        Assert.True(editor.CopyRequestCodeCommand.CanExecute(null));
        foreach (var code in Examples())
        {
            Assert.Equal(2, code.Split("API_KEY").Length);
            Assert.Contains("theme=CREDENTIAL", code);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CodeDialog_ShouldRejectDuplicateQueryKeyAcrossLanguages(bool inUrl)
    {
        var clipboard = new ViewModelSharedTestDoubles.FakeClipboardService();
        using var project = CreateViewModel(new FakeApiWorkspaceService(), clipboardService: clipboard,
            dialogService: new ViewModelSharedTestDoubles.FakeDialogService());
        project.Workspace.OpenHttpInterfaceWorkspaceCommand.Execute(null);
        var editor = project.Editor;
        editor.RequestUrl = inUrl ? "/orders?%61pi_key=old#end" : "/orders";
        var config = project.ConfigTab;
        if (!inUrl) config.QueryParameters.Add(new() { Name = "api_key", Value = "old" });
        var auth = config.AuthPanel!;
        auth.SelectedMode = RequestAuthPanelViewModel.ApiKey;
        auth.ApiKeyName = "api_key";
        auth.Location = 1;
        auth.Credential = "private-marker";
        await editor.OpenRequestCodeDialogCommand.ExecuteAsync(null);
        foreach (var code in new[] { editor.RequestCodeCurlCommand, editor.RequestCodeWgetCommand,
                     editor.RequestCodePowerShellCommand, editor.RequestCodeCSharpCommand })
        {
            Assert.Contains("已使用 api_key", code);
            Assert.DoesNotContain("old", code);
        }
        Assert.False(editor.CopyRequestCodeCommand.CanExecute(null));
        await editor.CopyRequestCodeCommand.ExecuteAsync(null);
        Assert.Empty(clipboard.CopiedTexts);
        editor.CloseRequestCodeDialogCommand.Execute(null);
        editor.RequestUrl = "/orders#?api_key=ignored";
        if (!inUrl) config.QueryParameters.Single().IsEnabled = false;
        await editor.OpenRequestCodeDialogCommand.ExecuteAsync(null);
        Assert.True(editor.CopyRequestCodeCommand.CanExecute(null));
        await editor.CopyRequestCodeCommand.ExecuteAsync(null);
        var curl = Assert.Single(clipboard.CopiedTexts);
        Assert.Contains("?api_key=API_KEY", curl);
        Assert.DoesNotContain("#", curl);
        Assert.DoesNotContain(auth.Credential, curl);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MissingExampleVariable_ShouldClearOldCommandsAndDisableCopy(bool missingHost)
    {
        using var project = CreateViewModel(new FakeApiWorkspaceService(),
            dialogService: new ViewModelSharedTestDoubles.FakeDialogService());
        project.Workspace.OpenHttpInterfaceWorkspaceCommand.Execute(null);
        var editor = project.Editor;
        editor.RequestUrl = "https://example.test/valid";
        await editor.OpenRequestCodeDialogCommand.ExecuteAsync(null);
        Assert.True(editor.CopyRequestCodeCommand.CanExecute(null));
        editor.CloseRequestCodeDialogCommand.Execute(null);
        if (missingHost)
            editor.RequestUrl = "{{absent}}/orders";
        else
            project.ConfigTab.QueryParameters.Add(new() { Name = "region", Value = "{{absent}}" });
        editor.ShowHttpDocumentPreviewModeCommand.Execute(null);
        Assert.Contains("缺少变量 absent", editor.CurrentHttpDocumentCurlSnippet);
        await editor.OpenRequestCodeDialogCommand.ExecuteAsync(null);
        Assert.False(editor.CopyRequestCodeCommand.CanExecute(null));
        foreach (var cmd in new[] { editor.RequestCodeCurlCommand, editor.RequestCodeWgetCommand,
                     editor.RequestCodeCSharpCommand, editor.RequestCodePowerShellCommand })
        {
            Assert.Contains("缺少变量 absent", cmd);
            Assert.DoesNotContain("/valid", cmd);
        }
    }

    [Theory]
    [InlineData("https://qa.test:518200/orders", "端口")]
    [InlineData("https://qa.test/tenants/:tenant/orders/{id}", "路径参数“id”")]
    public async Task InvalidAddressOrIncompletePath_ShouldBlockCopyUntilCorrected(string url, string error)
    {
        using var project = CreateViewModel(new FakeApiWorkspaceService(),
            dialogService: new ViewModelSharedTestDoubles.FakeDialogService());
        project.Workspace.OpenHttpInterfaceWorkspaceCommand.Execute(null);
        var editor = project.Editor;
        editor.RequestUrl = url;
        var paths = project.ConfigTab.PathParameters;
        if (paths.Count > 0)
            paths.Single(p => p.Name == "tenant").Value = "west";
        editor.ShowHttpDocumentPreviewModeCommand.Execute(null);

        Assert.Contains(error, editor.ResolvedRequestPreviewText);
        Assert.Contains(error, editor.CurrentHttpDocumentCurlSnippet);
        await editor.OpenRequestCodeDialogCommand.ExecuteAsync(null);
        Assert.False(editor.CopyRequestCodeCommand.CanExecute(null));
        foreach (var command in new[] { editor.RequestCodeCurlCommand, editor.RequestCodeWgetCommand,
                     editor.RequestCodePowerShellCommand, editor.RequestCodeCSharpCommand })
            Assert.Contains(error, command);
        editor.CloseRequestCodeDialogCommand.Execute(null);

        if (paths.Count > 0)
        {
            Assert.EndsWith("/tenants/west/orders/{id}", editor.CurrentHttpDocumentUrl);
            paths.Single(p => p.Name == "id").Value = "A 42";
        }
        else
        {
            Assert.Equal("地址无效", editor.CurrentEditorBaseUrlCaption);
            editor.RequestUrl = "https://qa.test:5182/orders/A 42";
        }

        editor.NotifyStateChanged();
        Assert.False(editor.HasDocumentExampleError);
        Assert.EndsWith("/orders/A%2042", editor.CurrentHttpDocumentUrl);
        await editor.OpenRequestCodeDialogCommand.ExecuteAsync(null);
        Assert.True(editor.CopyRequestCodeCommand.CanExecute(null));
        Assert.Contains("/orders/A%2042", editor.RequestCodeCurlCommand);
    }

    [Fact]
    public void RestoredHistory_ShouldVerifyActualUrlAndKeepDebugSourceWhenConfigurationChanges()
    {
        using var project = CreateViewModel(new FakeApiWorkspaceService());
        project.Workspace.OpenHttpInterfaceWorkspaceCommand.Execute(null);
        var tab = project.ActiveWorkspaceTab!;
        tab.RequestUrl = "/items?region={{region}}#details";
        tab.ConfigTab.AuthPanel!.SelectedMode = RequestAuthPanelViewModel.None;
        var request = tab.BuildSnapshot();
        request.EnvironmentId = "same";
        static ProjectEnvironmentDto Environment(string host, string region) => new()
        {
            Id = "same", BaseUrl = host, ExecutionVariables = [new() { Key = "region", Value = region }]
        };
        var current = Environment("https://dev.test", "east");
        var history = new RequestHistoryItemDto
        {
            Id = "history", RequestSnapshot = request, Timestamp = DateTime.UtcNow,
            ResponseSnapshot = new()
            {
                StatusCode = 200, Content = "dev",
                ActualRequest = new() { Method = request.Method, Url = "https://dev.test/items?region=east#details" }
            }
        };
        var response = tab.ResponseSection;
        response.RestoreHistory(history, null);
        Assert.Equal("https://dev.test/items?region=east", response.ActualRequestUrl);
        Assert.DoesNotContain("#details", response.ResponseNoticeText);
        Assert.DoesNotContain("#details", response.BuildResponseCurl(out _));
        Assert.EndsWith("#details", history.ResponseSnapshot.ActualRequest.Url);
        Assert.True(response.CompletedRequest!.Matches(tab, current));
        Assert.False(response.CompletedRequest.Matches(tab, Environment("https://qa.test", "east")));
        Assert.False(response.CompletedRequest.Matches(tab, Environment("https://dev.test", "west")));
        Assert.Equal("历史响应", response.ResponseNoticeTitle);
        Assert.Contains("dev.test", response.ResponseNoticeText);
        Assert.Equal("dev", response.BodyText);
        response.RestoreHistory(history, new DocumentRequestSnapshot(request, current, 1));
        Assert.False(response.CompletedRequest!.Matches(tab, current));
        response.RestoreHistory(new RequestHistoryItemDto
        {
            Id = "old", RequestSnapshot = request, ResponseSnapshot = new() { StatusCode = 200 }
        }, null);
        Assert.Null(response.CompletedRequest);
        Assert.Contains("未记录实际请求地址", response.ResponseNoticeText);
    }

    [Fact]
    public void Document_ShouldWaitOnlyWhileSendingAndRestoreStateAfterCancellation()
    {
        using var project = CreateViewModel(new FakeApiWorkspaceService());
        project.Workspace.OpenHttpInterfaceWorkspaceCommand.Execute(null);
        var editor = project.Editor;
        var tab = project.ActiveWorkspaceTab!;
        tab.RequestUrl = "https://example.test/checkout";
        tab.ConfigTab.AuthPanel!.SelectedMode = RequestAuthPanelViewModel.None;
        editor.ShowHttpDocumentPreviewModeCommand.Execute(null);
        var response = tab.ResponseSection;
        Assert.Equal("尚未发送", editor.CurrentResponseValidationResultText);
        response.BeginLoading();
        Assert.Equal("等待响应", editor.CurrentResponseValidationResultText);
        response.EndLoading(wasCancelled: true);
        Assert.Equal("尚未发送", editor.CurrentResponseValidationResultText);

        response.ApplyResult(ResultModel<ResponseSnapshotDto>.Success(
            new() { StatusCode = 200, Content = "previous" }), tab.BuildSnapshot());
        response.BeginLoading();
        Assert.Equal("等待响应", editor.CurrentHttpDocumentResponseSummary);
        Assert.False(editor.HasHttpDocumentBodyPreview);
        response.BeginReadingBody(new() { StatusCode = 401 });
        Assert.Equal("等待响应", editor.CurrentResponseValidationResultText);
        response.EndLoading(wasCancelled: true);
        Assert.Equal("成功 (200)", editor.CurrentResponseValidationResultText);
        Assert.Equal("previous", editor.CurrentHttpDocumentBodyPreview);
    }

    [Theory]
    [InlineData(200)]
    [InlineData(500)]
    public async Task ReopenedInterface_ShouldKeepFirstResponseUntilInheritedAuthActuallyChanges(int status)
    {
        var cases = new ViewModelSharedTestDoubles.FakeRequestCaseService();
        cases.Cases.Add(new RequestCaseDto
        {
            Id = "interface-1", ProjectId = "project-1", EntryType = ProjectTabRequestEntryTypes.HttpInterface,
            Name = "Orders", GroupName = "接口", HasLoadedDetail = true, UpdatedAt = DateTime.UtcNow,
            RequestSnapshot = new()
            {
                EndpointId = "manual:POST /orders", Method = "POST", Url = "/orders",
                BodyMode = BodyModes.RawJson, BodyContent = "{}"
            }
        });
        var settings = new ViewModelSharedTestDoubles.FakeProjectHttpSettingsService();
        var execution = new ViewModelSharedTestDoubles.FakeRequestExecutionService { PendingSendResult = new() };
        execution.PendingSendResult.SetResult(ResultModel<ResponseSnapshotDto>.Success(new()
        {
            StatusCode = status, Content = "reply", ActualRequest = new() { Method = "POST", Url = "https://dev.test/orders" }
        }));
        using var project = CreateViewModel(new FakeApiWorkspaceService(), cases,
            requestExecutionService: execution, projectHttpSettingsService: settings,
            dialogService: new ViewModelSharedTestDoubles.FakeDialogService());
        await project.InitializeAsync();
        await project.Catalog.LoadWorkspaceItem(Assert.Single(project.Catalog.InterfaceTreeItems));
        project.InterfaceRoot.ShowAllInterfacesCommand.Execute(null);
        await Assert.Single(project.InterfaceRoot.HttpInterfaces).OpenCommand.ExecuteAsync(null);
        await WaitUntilAsync(() => project.ActiveWorkspaceTab?.IsDetailReady == true);
        Assert.Equal("/orders", project.Editor.RequestUrl);

        await project.SendRequestCommand.ExecuteAsync(null);
        Assert.Equal(1, execution.SendCallCount);
        var response = project.ResponseSection;
        Assert.True(response.HasResponse);
        Assert.True(response.HasActualRequest);
        Assert.Contains(status.ToString(), response.StatusText);
        Assert.Equal("reply", response.BodyText);

        var auth = project.ConfigTab.AuthPanel!;
        var pending = new TaskCompletionSource<ProjectHttpAuthSettingsDto>();
        settings.PendingAuthRead = pending.Task;
        var refreshing = auth.RefreshInheritanceAsync();
        Assert.True(response.HasResponse);
        settings.PendingAuthRead = null;
        project.ConfigTab.SelectedTabIndex = RequestConfigTabViewModel.AuthTabIndex;
        project.Editor.ShowHttpDocumentPreviewModeCommand.Execute(null);
        Assert.True(project.Editor.HasMatchingDocumentResponse);
        await project.Editor.OpenRequestCodeDialogCommand.ExecuteAsync(null);
        project.Editor.CloseRequestCodeDialogCommand.Execute(null);
        Assert.True(response.HasResponse);
        Assert.Equal(1, execution.SendCallCount);

        settings.CurrentSettings = new ProjectHttpAuthSettingsDto
        {
            AuthMode = ProjectHttpAuthSettingsDto.ModeBearer, BearerToken = "{{token}}", UpdatedAt = DateTime.UtcNow
        };
        await auth.RefreshInheritanceAsync();
        Assert.False(response.HasResponse);
        Assert.False(project.Editor.HasMatchingDocumentResponse);
        pending.SetResult(new());
        await refreshing;
        Assert.Equal(settings.CurrentSettings.UpdatedAt, auth.InheritedAuthUpdatedAt);
        Assert.Equal(RequestAuthDto.Bearer, auth.InheritedMode);
    }

    [Fact]
    public async Task FailedRootRead_ShouldKeepConfirmedVersionButBlockSending()
    {
        var settings = new ViewModelSharedTestDoubles.FakeProjectHttpSettingsService();
        var execution = new ViewModelSharedTestDoubles.FakeRequestExecutionService();
        using var project = CreateViewModel(new FakeApiWorkspaceService(),
            requestExecutionService: execution, projectHttpSettingsService: settings);
        project.Workspace.OpenHttpInterfaceWorkspaceCommand.Execute(null);
        project.Editor.RequestUrl = "https://example.test/orders";
        var auth = project.ConfigTab.AuthPanel!;
        await auth.RefreshInheritanceAsync();
        settings.PendingAuthRead = Task.FromException<ProjectHttpAuthSettingsDto>(new IOException());
        await auth.RefreshInheritanceAsync();
        Assert.Equal(settings.CurrentSettings.UpdatedAt, auth.InheritedAuthUpdatedAt);
        Assert.Contains("无法读取", auth.RootStatus);
        await project.SendRequestCommand.ExecuteAsync(null);
        Assert.Equal(0, execution.SendCallCount);
        Assert.Equal("本次未发送", project.ResponseSection.PlaceholderTitle);
    }

    [Theory]
    [InlineData(false, "full%23old", "full%23new")]
    [InlineData(true, "full", "compact")]
    public void Response_ShouldIgnoreFragmentsAndExplainEffectiveChanges(bool quick, string value, string changed)
    {
        using var project = CreateViewModel(new FakeApiWorkspaceService());
        if (quick)
            project.Workspace.OpenQuickRequestWorkspaceCommand.Execute(null);
        else
            project.Workspace.OpenHttpInterfaceWorkspaceCommand.Execute(null);
        var editor = project.Editor;
        var tab = project.ActiveWorkspaceTab!;
        var response = tab.ResponseSection;
        tab.ConfigTab.AuthPanel!.SelectedMode = RequestAuthPanelViewModel.None;
        Assert.Contains(quick ? "完整地址" : "接口路径", editor.ResponsePlaceholderHint);
        var prefix = (quick ? "https://example.test" : "") + "/reports?mode=";
        editor.RequestUrl = prefix + value + "#details";
        Assert.Equal("点击「发送」查看响应。", editor.ResponsePlaceholderHint);
        response.ApplyResult(ResultModel<ResponseSnapshotDto>.Success(
            new() { StatusCode = 200, Content = "previous" }), tab.BuildSnapshot());

        foreach (var fragment in new[] { "#other", "", "#https://other.test/page" })
        {
            editor.RequestUrl = prefix + value + fragment;
            editor.NotifyStateChanged();
            Assert.Equal(prefix + value + fragment, tab.BuildSnapshot().Url);
            Assert.True(response.HasResponse);
            if (!quick)
                Assert.True(editor.HasMatchingDocumentResponse);
        }
        editor.RequestUrl = prefix + changed;
        editor.NotifyStateChanged();
        Assert.False(response.HasResponse);
        Assert.Equal("请求已修改，需重新发送", response.PlaceholderTitle);
        Assert.Contains("请求历史", editor.ResponsePlaceholderHint);
        response.BeginLoading();
        response.EndLoading(wasCancelled: true);
        Assert.Equal("本次已取消", response.PlaceholderTitle);
        response.MarkNotSent();
        Assert.Equal("本次未发送", response.PlaceholderTitle);
    }

    [Theory]
    [InlineData(0, "invalid key")]
    [InlineData(1, "")]
    [InlineData(2, "invalid;key")]
    public async Task InvalidApiKeyTarget_ShouldBlockExamplesWithoutNeedingTheCredential(int location, string key)
    {
        using var project = CreateViewModel(new FakeApiWorkspaceService(),
            dialogService: new ViewModelSharedTestDoubles.FakeDialogService());
        project.Workspace.OpenHttpInterfaceWorkspaceCommand.Execute(null);
        var editor = project.Editor;
        editor.RequestUrl = "https://dev.test/orders";
        var auth = project.ConfigTab.AuthPanel!;
        auth.SelectedMode = RequestAuthPanelViewModel.ApiKey;
        auth.Location = location;
        auth.ApiKeyName = key;
        editor.ShowHttpDocumentPreviewModeCommand.Execute(null);
        Assert.Contains("API Key 键名", editor.CurrentHttpDocumentCurlSnippet);
        await editor.OpenRequestCodeDialogCommand.ExecuteAsync(null);
        Assert.False(editor.CopyRequestCodeCommand.CanExecute(null));
        editor.CloseRequestCodeDialogCommand.Execute(null);
    }

    [Theory]
    [InlineData("disable")]
    [InlineData("append")]
    [InlineData("value")]
    [InlineData("order")]
    [InlineData("header")]
    public void Response_ShouldCompareMergedQueryAndEffectiveHeaders(string change)
    {
        using var project = CreateViewModel(new FakeApiWorkspaceService());
        project.Workspace.OpenHttpInterfaceWorkspaceCommand.Execute(null);
        var tab = project.ActiveWorkspaceTab!;
        var config = tab.ConfigTab;
        tab.RequestUrl = "https://dev.test/reports?mode=compact&tag=a&tag=b";
        config.AuthPanel!.SelectedMode = RequestAuthPanelViewModel.None;
        config.SelectedBodyMode = BodyModes.RawJson;
        config.RequestBody = "{}";
        config.QueryParameters.Add(new() { Name = "mode", Value = "lite", ReplaceExisting = true });
        config.Headers.Add(new() { Name = "Content-Type", Value = "ignored" });
        config.Headers.Add(new() { Name = "content-type", Value = "application/custom" });
        var response = tab.ResponseSection;
        response.ApplyResult(ResultModel<ResponseSnapshotDto>.Success(
            new() { StatusCode = 200, Content = "ok" }), tab.BuildSnapshot());

        tab.RequestUrl = "https://dev.test/reports?mode=full&tag=a&tag=b";
        config.Headers[0].Value = "still ignored";
        project.Editor.ShowHttpDocumentPreviewModeCommand.Execute(null);
        Assert.True(response.HasResponse);
        Assert.True(project.Editor.HasMatchingDocumentResponse);
        Assert.Contains("mode=lite", project.Editor.CurrentHttpDocumentUrl);
        Assert.Contains("mode=full", tab.BuildSnapshot().Url);

        var row = config.QueryParameters.Single();
        switch (change)
        {
            case "disable": row.IsEnabled = false; break;
            case "append": row.ReplaceExisting = false; break;
            case "value": row.Value = "compact"; break;
            case "order": tab.RequestUrl = "https://dev.test/reports?mode=full&tag=b&tag=a"; break;
            case "header": config.Headers[1].Value = "text/plain"; break;
        }
        project.Editor.NotifyStateChanged();
        Assert.False(response.HasResponse);
        Assert.False(project.Editor.HasMatchingDocumentResponse);
    }

    [Theory]
    [InlineData("method")]
    [InlineData("address")]
    [InlineData("body")]
    [InlineData("query")]
    [InlineData("header")]
    [InlineData("auth")]
    public void Document_ShouldOnlyPresentResponsesForTheSameRequest(string change)
    {
        using var project = CreateViewModel(new FakeApiWorkspaceService());
        project.Workspace.OpenHttpInterfaceWorkspaceCommand.Execute(null);
        var editor = project.Editor;
        var tab = project.ActiveWorkspaceTab!;
        var config = tab.ConfigTab;
        tab.RequestUrl = "https://example.test/anything";
        config.AuthPanel!.SelectedMode = RequestAuthPanelViewModel.None;
        config.SelectedBodyMode = BodyModes.RawJson;
        config.RequestBody = "{}";
        config.Headers.Add(new() { Name = "X-Mode", Value = "a" });
        tab.ResponseSection.ApplyResult(ResultModel<ResponseSnapshotDto>.Success(
            new() { StatusCode = 200, Content = "previous" }), tab.BuildSnapshot());
        config.RequestName = "改名";
        editor.ShowHttpDocumentPreviewModeCommand.Execute(null);
        Assert.True(editor.HasMatchingDocumentResponse);
        Assert.Equal("成功 (200)", editor.CurrentResponseValidationResultText);
        editor.ShowHttpDebugEditorModeCommand.Execute(null);
        switch (change)
        {
            case "method": tab.SelectedMethod = "PATCH"; break;
            case "address": tab.RequestUrl += "/other"; break;
            case "body": config.RequestBody = "[]"; break;
            case "query": config.QueryParameters.Add(new() { Name = "page", Value = "1" }); break;
            case "header": config.Headers.Single().IsEnabled = false; break;
            case "auth": config.AuthPanel.SelectedMode = RequestAuthPanelViewModel.Bearer; break;
        }
        tab.ResponseSection.BeginLoading();
        tab.ResponseSection.EndLoading(wasCancelled: true);
        editor.ShowHttpDocumentPreviewModeCommand.Execute(null);
        Assert.Equal("当前请求尚无匹配响应", editor.CurrentHttpDocumentResponseSummary);
        Assert.Equal("需重新发送", editor.CurrentResponseValidationResultText);
        Assert.False(editor.HasHttpDocumentBodyPreview);
        Assert.DoesNotContain("previous", editor.CurrentHttpDocumentBodyPreview);
        Assert.Empty(tab.ResponseSection.BodyText);
        Assert.False(tab.ResponseSection.HasResponse);
        tab.ResponseSection.ApplyResult(ResultModel<ResponseSnapshotDto>.Success(
            new() { StatusCode = 401, Content = "new" }), tab.BuildSnapshot());
        Assert.Equal("HTTP 401", editor.CurrentHttpDocumentResponseSummary);
        Assert.Equal("new", editor.CurrentHttpDocumentBodyPreview);
    }

    [Fact]
    public void Document_ShouldCheckEnvironmentAndTemporaryCredentialEvenWhenTheUrlStaysTheSame()
    {
        using var project = CreateViewModel(new FakeApiWorkspaceService());
        project.Workspace.OpenHttpInterfaceWorkspaceCommand.Execute(null);
        var tab = project.ActiveWorkspaceTab!;
        tab.RequestUrl = "https://example.test/orders";
        var auth = tab.ConfigTab.AuthPanel!;
        auth.SelectedMode = RequestAuthPanelViewModel.Bearer;
        auth.Credential = "first";
        var request = tab.BuildSnapshot();
        request.EnvironmentId = "qa";
        static ProjectEnvironmentDto Environment(string value) => new()
        {
            Id = "qa", BaseUrl = "https://example.test",
            ExecutionVariables = [new() { Key = "site", Value = value }]
        };
        var environment = Environment("first");
        var sent = new DocumentRequestSnapshot(request, environment, auth.CredentialVersion);
        Assert.True(sent.Matches(tab, Environment("first")));
        Assert.False(sent.Matches(tab, Environment("second")));
        Assert.False(sent.Matches(tab, new ProjectEnvironmentDto
        {
            Id = environment.Id, BaseUrl = "https://other.test", ExecutionVariables = environment.ExecutionVariables
        }));
        Assert.False(sent.Matches(tab, new ProjectEnvironmentDto { Id = "dev", BaseUrl = environment.BaseUrl, ExecutionVariables = environment.ExecutionVariables }));
        auth.Credential = "second";
        Assert.False(sent.Matches(tab, environment));
    }

    [Fact]
    public void Document_ShouldUseEffectiveQueryOrderAndOnlyMaskedAuthentication()
    {
        using var project = CreateViewModel(new FakeApiWorkspaceService());
        project.Workspace.OpenHttpInterfaceWorkspaceCommand.Execute(null);
        var editor = project.Editor;
        var config = project.ConfigTab;
        editor.RequestUrl = "https://example.test/anything";
        var auth = config.AuthPanel!;
        auth.SelectedMode = RequestAuthPanelViewModel.None;
        config.QueryParameters.Add(new() { Name = "debug", Value = "on", IsEnabled = false });
        config.Headers.Add(new() { Name = "Authorization", Value = "123", IsEnabled = false });
        editor.ShowHttpDocumentPreviewModeCommand.Execute(null);
        Assert.True(editor.ShowHttpDocumentRequestEmpty);
        Assert.Empty(editor.DocumentHeaders);
        Assert.Empty(editor.DocumentQuery);
        Assert.DoesNotContain("Authorization", editor.CurrentHttpDocumentCurlSnippet);

        auth.SelectedMode = RequestAuthPanelViewModel.ApiKey;
        auth.Location = 1;
        auth.ApiKeyName = "api_key";
        auth.Credential = "qa-value";
        Assert.False(editor.ShowHttpDocumentRequestEmpty);
        var generated = Assert.Single(editor.DocumentQuery);
        Assert.Equal("***", generated.Value);
        Assert.Contains("Auth", generated.Description);
        Assert.EndsWith("?api_key=%2A%2A%2A", editor.CurrentHttpDocumentUrl);
        Assert.DoesNotContain(auth.Credential, editor.CurrentHttpDocumentCurlSnippet);

        editor.RequestUrl += "?tag=a&q=old&tag=b&%71=duplicate#end";
        config.QueryParameters.Add(new() { Name = "q", Value = "new", ReplaceExisting = true });
        Assert.Equal(["a", "b", "new", "***"], editor.DocumentQuery.Select(row => row.Value));
        Assert.EndsWith("?tag=a&tag=b&q=new&api_key=%2A%2A%2A", editor.CurrentHttpDocumentUrl);
        Assert.Contains(editor.CurrentHttpDocumentUrl, editor.CurrentHttpDocumentCurlSnippet);
        auth.Location = 0;
        Assert.Equal("***", Assert.Single(editor.DocumentHeaders).Value);
        Assert.DoesNotContain("api_key", editor.CurrentHttpDocumentUrl);
        auth.Location = 2;
        Assert.Equal("api_key=***", Assert.Single(editor.DocumentHeaders).Value);
    }
}
