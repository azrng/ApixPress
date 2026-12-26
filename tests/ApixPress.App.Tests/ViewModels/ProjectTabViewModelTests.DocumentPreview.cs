using ApixPress.App.Models.DTOs;
using ApixPress.App.ViewModels;
using Azrng.Core.Results;

namespace ApixPress.App.Tests.ViewModels;

public sealed partial class ProjectTabViewModelTests
{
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
        Assert.DoesNotContain("200", editor.CurrentResponseValidationResultText);
        Assert.False(editor.HasHttpDocumentBodyPreview);
        Assert.DoesNotContain("previous", editor.CurrentHttpDocumentBodyPreview);
        Assert.Equal("previous", tab.ResponseSection.BodyText);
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
        Assert.EndsWith("?tag=a&tag=b&q=new&api_key=%2A%2A%2A#end", editor.CurrentHttpDocumentUrl);
        Assert.Contains(editor.CurrentHttpDocumentUrl, editor.CurrentHttpDocumentCurlSnippet);
        auth.Location = 0;
        Assert.Equal("***", Assert.Single(editor.DocumentHeaders).Value);
        Assert.DoesNotContain("api_key", editor.CurrentHttpDocumentUrl);
        auth.Location = 2;
        Assert.Equal("api_key=***", Assert.Single(editor.DocumentHeaders).Value);
    }
}
