using ApixPress.App.Tests.ViewModels;
using ApixPress.App.ViewModels;

namespace ApixPress.App.Tests.ViewModels;

public sealed class EnvironmentPanelViewModelTests
{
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
