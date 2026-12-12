using ApixPress.App.Tests.ViewModels;
using ApixPress.App.Models.DTOs;
using ApixPress.App.ViewModels;
#if DEBUG
using ApixPress.App.Views.Preview;
#endif
using Azrng.Core.Results;

namespace ApixPress.App.Tests.ViewModels;

public sealed class EnvironmentPanelViewModelTests
{
#if DEBUG
    [Fact]
    public async Task ManagerPreviewKeepsEditingSeparateFromSavedRequestEnvironment()
    {
        var failSaving = false;
        var clipboard = new ViewModelSharedTestDoubles.FakeClipboardService();
        var preview = new EnvironmentPreviewViewModel(clipboard, () => failSaving);
        var manager = preview.Manager;
        using var panel = manager.Panel;
        await preview.LoadAsync();
        var development = panel.SelectedEnvironment!;
        var testing = panel.Environments.Single(environment => environment.Id == "qa");
        manager.EditingEnvironment = testing;
        testing.BaseUrl = "https://new-qa.example.test";

        var requestedClose = false;
        manager.RequestClose += (_, _) => requestedClose = true;
        manager.CloseCommand.Execute(null);
        Assert.True(requestedClose);
        Assert.True(testing.HasUnsavedChanges);

        manager.EditingEnvironment = development;
        manager.EditingEnvironment = testing;
        Assert.True(testing.HasUnsavedChanges);
        preview.SimulateRequestCommand.Execute(null);
        Assert.Contains("https://dev.api.example.test/users", preview.RequestResult);

        panel.AddVariableCommand.Execute(testing);
        var newVariable = testing.Variables.Last();
        newVariable.Key = "baseUrl";
        await manager.SaveCommand.ExecuteAsync(null);
        Assert.Contains("前置 URL", newVariable.KeyError);
        Assert.True(testing.HasUnsavedChanges);
        newVariable.Key = "sample";
        await manager.CopyReferenceCommand.ExecuteAsync(newVariable);
        Assert.Equal("{{sample}}", Assert.Single(clipboard.CopiedTexts));

        failSaving = true;
        await manager.SaveCommand.ExecuteAsync(null);
        Assert.True(testing.HasUnsavedChanges);
        failSaving = false;
        await manager.SaveCommand.ExecuteAsync(null);
        Assert.False(testing.HasUnsavedChanges);
        Assert.Same(development, panel.SelectedEnvironment);

        await manager.ActivateCommand.ExecuteAsync(null);
        preview.SimulateRequestCommand.Execute(null);
        Assert.Contains("https://new-qa.example.test/users", preview.RequestResult);
        Assert.Contains("Bearer 从「测试」读取", preview.RequestResult);
    }

#endif

    [Fact]
    public async Task EnvironmentSwitchUsesPreviousSavedConfigurationUntilActivationSucceeds()
    {
        var completion = new TaskCompletionSource<IResultModel<ProjectEnvironmentDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new ViewModelSharedTestDoubles.FakeEnvironmentVariableService { PendingActivationResult = completion.Task };
        service.SeededEnvironments.Add(new ProjectEnvironmentDto { Id = "qa", Name = "测试", BaseUrl = "https://qa.example.test" });
        using var panel = new EnvironmentPanelViewModel(service);
        await panel.LoadProjectAsync("project");
        var testing = panel.Environments.Single(item => item.Id == "qa");
        var switching = panel.ActivateEnvironmentAsync(testing);

        Assert.False(switching.IsCompleted);
        Assert.Equal("env-1", panel.GetSelectedEnvironmentDto()?.Id);
        Assert.False(testing.IsActive);
        completion.SetResult(ResultModel<ProjectEnvironmentDto>.Failure("模拟写入失败。"));
        Assert.False(await switching);
        Assert.Equal("env-1", panel.GetSelectedEnvironmentDto()?.Id);

        service.PendingActivationResult = null;
        Assert.True(await panel.ActivateEnvironmentAsync(testing));
        Assert.Equal("https://qa.example.test", panel.GetSelectedEnvironmentDto()?.BaseUrl);
        Assert.True(testing.IsActive);
    }

    [Fact]
    public async Task ReloadProject_ShouldPreserveUnsavedEnvironmentDrafts()
    {
        var viewModel = new EnvironmentPanelViewModel(new ViewModelSharedTestDoubles.FakeEnvironmentVariableService());
        await viewModel.LoadProjectAsync("proj-1");
        var active = viewModel.SelectedEnvironment!;
        active.BaseUrl = "https://draft.example";
        viewModel.AddVariableCommand.Execute(active);
        active.Variables[0].Key = "token";
        active.Variables[0].Value = "draft";
        await viewModel.AddEnvironmentCommand.ExecuteAsync(null);
        var created = viewModel.Environments.Last();
        created.BaseUrl = "https://new.example";

        await viewModel.LoadProjectAsync("proj-1");

        Assert.Same(active, viewModel.SelectedEnvironment);
        Assert.Equal("https://draft.example", active.BaseUrl);
        Assert.Equal("https://api.demo.local", active.SavedBaseUrl);
        Assert.Equal("draft", Assert.Single(active.Variables).Value);
        Assert.Contains(created, viewModel.Environments);
        Assert.False(created.IsPersisted);
    }

    [Fact]
    public void EnvironmentItemVariables_ShouldUpdateDerivedState()
    {
        var viewModel = new EnvironmentPanelViewModel(new ViewModelSharedTestDoubles.FakeEnvironmentVariableService());
        var environment = new ProjectEnvironmentItemViewModel { Id = "env-1", Name = "开发" };
        viewModel.Environments.Add(environment);

        Assert.False(environment.HasVariables);
        Assert.Contains("变量 0", environment.VariableCountText);

        environment.Variables.Add(new EnvironmentVariableItemViewModel
        {
            EnvironmentId = "env-1",
            Key = "token",
            Value = "abc"
        });

        Assert.True(environment.HasVariables);
        Assert.Contains("变量 1", environment.VariableCountText);

        environment.Variables.Clear();

        Assert.False(environment.HasVariables);
        Assert.Contains("变量 0", environment.VariableCountText);
    }

    [Fact]
    public async Task ApplyImportedBaseUrlAsync_ShouldUpdateSelectedEnvironmentBaseUrl()
    {
        var service = new ViewModelSharedTestDoubles.FakeEnvironmentVariableService
        {
            ApplyImportedBaseUrlEnabled = true
        };
        var viewModel = new EnvironmentPanelViewModel(service);
        await viewModel.LoadProjectAsync("proj-1");
        Assert.NotNull(viewModel.SelectedEnvironment);

        var applied = await viewModel.ApplyImportedBaseUrlAsync("http://localhost:5000");

        Assert.True(applied);
        Assert.Equal("http://localhost:5000", viewModel.SelectedEnvironment!.BaseUrl);
        Assert.Equal("http://localhost:5000", service.AppliedImportedBaseUrls.Single().BaseUrl);
    }

    [Fact]
    public async Task ApplyImportedBaseUrlAsync_ShouldKeepBaseUrlWhenServiceSkipsFill()
    {
        var service = new ViewModelSharedTestDoubles.FakeEnvironmentVariableService();
        var viewModel = new EnvironmentPanelViewModel(service);
        await viewModel.LoadProjectAsync("proj-1");
        var originalBaseUrl = viewModel.SelectedEnvironment!.BaseUrl;

        var applied = await viewModel.ApplyImportedBaseUrlAsync("http://localhost:5000");

        Assert.False(applied);
        Assert.Equal(originalBaseUrl, viewModel.SelectedEnvironment.BaseUrl);
    }

    [Fact]
    public async Task ApplyImportedBaseUrlAsync_ShouldSkipEmptyBaseUrl()
    {
        var service = new ViewModelSharedTestDoubles.FakeEnvironmentVariableService();
        var viewModel = new EnvironmentPanelViewModel(service);
        await viewModel.LoadProjectAsync("proj-1");

        var applied = await viewModel.ApplyImportedBaseUrlAsync(string.Empty);

        Assert.False(applied);
        Assert.Empty(service.AppliedImportedBaseUrls);
    }
}
