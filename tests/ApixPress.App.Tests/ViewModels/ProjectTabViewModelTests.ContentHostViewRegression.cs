using ApixPress.App.ViewModels;
using ApixPress.App.Views.Controls;
using Avalonia.Controls;
using Xunit;

namespace ApixPress.App.Tests.ViewModels;

public sealed partial class ProjectTabViewModelTests
{
    [Fact]
    public void ContentHost_ShouldSurviveRepeatedContentModeSwitches()
    {
        // 回归：内容模式切换不得抛异常（旧实现 detach/re-attach 漏解除旧父级会抛
        // InvalidOperationException（already has a visual parent）导致闪退）；
        // 新实现布局常驻（侧栏 + 内容列 + 设置视图），切换只翻 IsVisible，
        // 子树不被逐出，避免整棵子树重新 measure/arrange 造成切页签卡顿
        var viewModel = CreateViewModel(new FakeApiWorkspaceService());
        var host = new ProjectWorkspaceContentHostView { DataContext = viewModel };

        // 设置页视图懒创建：未进过设置页时宿主只有侧栏 + 内容列
        Assert.Equal(2, host.HostGrid.Children.Count);
        var sidebar = host.HostGrid.Children.OfType<ProjectWorkspaceSidebarView>().Single();
        var contentColumn = host.HostGrid.Children.OfType<Grid>().Single();

        viewModel.Shell.SelectRequestHistorySection();
        Assert.Equal(ProjectWorkspaceContentMode.RequestHistory, viewModel.Shell.CurrentContentMode);
        Assert.Equal(2, host.HostGrid.Children.Count);
        Assert.True(sidebar.IsVisible);
        Assert.True(contentColumn.IsVisible);
        var historyView = contentColumn.Children.OfType<RequestHistoryDetailView>().Single();
        Assert.True(historyView.IsVisible);

        viewModel.Shell.SelectInterfaceManagementSection();
        viewModel.Shell.SelectRequestHistorySection();
        viewModel.Shell.SelectInterfaceManagementSection();
        viewModel.Shell.ShowProjectSettingsSection();
        Assert.Equal(3, host.HostGrid.Children.Count);
        var settingsView = host.HostGrid.Children.OfType<ProjectSettingsWorkspaceView>().Single();
        Assert.False(sidebar.IsVisible);
        Assert.False(contentColumn.IsVisible);
        Assert.True(settingsView.IsVisible);
        Assert.False(historyView.IsVisible);

        viewModel.Shell.SelectInterfaceManagementSection();

        Assert.Equal(3, host.HostGrid.Children.Count);
        Assert.True(sidebar.IsVisible);
        Assert.True(contentColumn.IsVisible);
        Assert.False(settingsView.IsVisible);
        Assert.Single(contentColumn.Children.OfType<ProjectInnerTabBarView>());
        Assert.Single(contentColumn.Children.OfType<WorkspaceLandingView>());
        // 历史视图实例跨切换复用，未被销毁重建
        Assert.True(contentColumn.Children.Contains(historyView));
        Assert.False(historyView.IsVisible);
    }
}
