using ApixPress.App.ViewModels;
using ApixPress.App.Views.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.VisualTree;
using Xunit;

namespace ApixPress.App.Tests.ViewModels;

public sealed partial class ProjectTabViewModelTests
{
    private static void AssertInterfaceSelectionFollowsEditor()
    {
        using var project = CreateViewModel(new FakeApiWorkspaceService());
        project.Workspace.OpenHttpInterfaceWorkspaceCommand.Execute(null);
        var sidebar = new ProjectWorkspaceSidebarView { DataContext = project };
        // 虚拟列表要获得真实视口才创建行容器，测试窗口不抢焦点。
        var window = new Window
        {
            Content = sidebar, Width = 280, Height = 700,
            ShowInTaskbar = false, ShowActivated = false, Opacity = 0,
            WindowStartupLocation = WindowStartupLocation.Manual, Position = new PixelPoint(-10000, -10000)
        };
        var list = sidebar.InterfaceRows;
        var rows = project.Catalog.InterfaceFlatRows;
        var first = new ExplorerItemViewModel
        {
            NodeType = "http-interface", SourceCase = new() { Id = "one", EntryType = "http-interface" }
        };
        var second = new ExplorerItemViewModel
        {
            NodeType = "http-case", SourceCase = new() { Id = "two", EntryType = "http-case", ParentId = "one" }
        };
        try
        {
            rows.ReplaceWith([first, second]);
            window.Show();
            var tab = Assert.IsType<RequestWorkspaceTabViewModel>(project.ActiveWorkspaceTab);
            tab.ApplySavedRequest(first.SourceCase);
            CheckSelection(first);
            rows.ReplaceWith([]);
            CheckSelection(null);
            rows.ReplaceWith([first, second]);
            CheckSelection(first);
            tab.ApplySavedRequest(second.SourceCase);
            CheckSelection(second);
            project.Workspace.OpenQuickRequestWorkspaceCommand.Execute(null);
            CheckSelection(null);

            var nested = new ExplorerItemViewModel
            {
                NodeType = "http-interface", Title = "归档详情", DisplayDepth = 1,
                SourceCase = new() { Id = "detail", RequestSnapshot = new() { Method = "DELETE" } }
            };
            var folder = new ExplorerItemViewModel { NodeType = "folder", FolderName = "归档", FolderInterfaceCount = 1 };
            folder.Children.Add(nested);
            rows.ReplaceWith([folder, nested, first]);
            window.UpdateLayout();
            var labels = list.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("InterfaceTreeTitle")).ToArray();
            var rootTitle = Assert.Single(labels, t => t.DataContext == first);
            var nestedTitle = Assert.Single(labels, t => t.DataContext == nested);
            Assert.Equal(rootTitle.TranslatePoint(default, list)!.Value.X, nestedTitle.TranslatePoint(default, list)!.Value.X);
            Assert.Equal(FontWeight.Normal, nestedTitle.FontWeight);
            Assert.Equal(FontWeight.SemiBold, Assert.Single(labels, t => t.DataContext == folder).FontWeight);
            var count = Assert.Single(list.GetVisualDescendants().OfType<TextBlock>(),
                t => t.Classes.Contains("InterfaceTreeFolderCount") && t.IsVisible);
            Assert.Equal("1", count.Text);
            Assert.All(list.GetVisualDescendants().OfType<ListBoxItem>(), row => Assert.Equal(32, row.Bounds.Height));
        }
        finally
        {
            window.Close();
        }

        void CheckSelection(ExplorerItemViewModel? expected)
        {
            window.UpdateLayout();
            Assert.Same(expected, list.SelectedItem);
            var containers = list.GetVisualDescendants().OfType<ListBoxItem>().ToArray();
            Assert.Equal(rows.Count, containers.Length);
            foreach (var row in containers)
            {
                var selected = ReferenceEquals(row.DataContext, expected);
                var mark = Assert.Single(row.GetVisualDescendants().OfType<Border>(), b => b.Classes.Contains("InterfaceSelectionMark"));
                Assert.Equal(selected, row.IsSelected);
                Assert.Equal(selected, mark.IsVisible);
                Assert.Equal(selected, Assert.IsAssignableFrom<ISolidColorBrush>(row.Background).Color.A > 0);
            }
        }
    }

    private static void AssertHistoryPanelsFitAvailableHeight()
    {
        using var project = CreateViewModel(new FakeApiWorkspaceService());
        var item = new RequestHistoryItemViewModel
        {
            Id = "history", Method = "POST", Url = "https://example.test/orders", Timestamp = DateTime.UtcNow
        };
        item.ApplyDetail(new()
        {
            RequestSnapshot = new() { BodyContent = "{\"id\":1}" },
            ResponseSnapshot = new() { StatusCode = 200, Content = "ok" }
        });
        project.HistoryPanel.SelectedHistoryItem = item;
        var history = new RequestHistoryDetailView { DataContext = project };
        var window = new Window { Content = history };
        try
        {
            var request = Assert.Single(history.GetLogicalDescendants().OfType<Border>(), b => b.Classes.Contains("HistoryRequestDetailCard"));
            var response = Assert.Single(history.GetLogicalDescendants().OfType<Border>(), b => b.Classes.Contains("ResponsePanelCard"));
            var tabs = Assert.Single(history.GetLogicalDescendants().OfType<TabControl>(), t => t.Classes.Contains("HistoryRequestDetailTabs"));
            tabs.SelectedIndex = 3;
            foreach (var height in new[] { 670, 940 })
            {
                var size = new Size(900, height);
                history.Measure(size);
                history.Arrange(new Rect(size));
                Assert.True(request.Bounds.Height > 0 && response.Bounds.Height > 0);
                Assert.True(request.Bounds.Bottom <= response.Bounds.Top);
                Assert.True(response.Bounds.Bottom <= height);
            }
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertAdditionalPageBackgroundFollowsSharedSettings()
    {
        using var settings = new BackgroundSettingsViewModel(() => Task.FromResult<string?>(null));
        var scope = new Grid();
        WorkspaceBackgroundLayer.SetSettings(scope, settings);
        UserControl[] pages = [new MainWindowHomeView(), new WorkspaceLandingView(), new RequestHistoryDetailView()];
        var rootView = new ProjectInterfaceRootWorkspaceView();
        scope.Children.Add(rootView);
        var surfaces = pages.Select(page => Assert.IsType<Grid>(page.Content)).ToArray();
        var project = CreateViewModel(new FakeApiWorkspaceService());
        var host = new ProjectWorkspaceContentHostView { DataContext = project };
        scope.Children.Add(host);
        WorkspaceBackgroundLayer[] layers = [Assert.Single(surfaces[0].Children.OfType<WorkspaceBackgroundLayer>()), host.ProjectBackground];
        Assert.All(surfaces.Skip(1), surface => Assert.Empty(surface.Children.OfType<WorkspaceBackgroundLayer>()));
        foreach (var layer in layers)
            layer.ApplyStyling();
        foreach (var page in pages)
            scope.Children.Add(page);

        settings.LoadAsync("preset:doubao", 75).GetAwaiter().GetResult();
        Assert.All(surfaces, surface => Assert.DoesNotContain("WorkspaceBackgroundEnabled", surface.Classes));
        Assert.Contains("BackgroundImageEnabled", rootView.Classes);
        Assert.All(layers, layer => Assert.False(layer.IsVisible));

        // 扩展范围关闭时，打开请求仍应显示背景，切到历史则恢复默认底色。
        project.Workspace.OpenQuickRequestWorkspaceCommand.Execute(null);
        Assert.True(host.ProjectBackground.IsVisible);
        Assert.Contains("WorkspaceBackgroundEnabled", host.HostGrid.Classes);
        project.Shell.SelectRequestHistorySection();
        Assert.False(host.ProjectBackground.IsVisible);
        Assert.DoesNotContain("WorkspaceBackgroundEnabled", host.HostGrid.Classes);

        settings.ShowOnAdditionalPages = true;
        Assert.All(surfaces, surface => Assert.Contains("WorkspaceBackgroundEnabled", surface.Classes));
        Assert.Contains("BackgroundImageEnabled", rootView.Classes);
        Assert.All(layers, layer =>
        {
            Assert.Same(settings, layer.DataContext);
            Assert.True(layer.IsVisible);
            Assert.False(layer.IsHitTestVisible);
        });

        project.Shell.SelectInterfaceManagementSection();
        Assert.Same(layers[1], host.ProjectBackground);
        Assert.True(host.ProjectBackground.IsVisible);
        settings.HasImage = false;
        Assert.DoesNotContain("BackgroundImageEnabled", rootView.Classes);
        Assert.DoesNotContain("WorkspaceBackgroundEnabled", host.HostGrid.Classes);
        settings.HasImage = true;
        Assert.Contains("BackgroundImageEnabled", rootView.Classes);
        settings.ResetCommand.Execute(null);
        Assert.DoesNotContain("WorkspaceBackgroundEnabled", host.HostGrid.Classes);
        Assert.DoesNotContain("BackgroundImageEnabled", rootView.Classes);
        Assert.All(surfaces, surface => Assert.DoesNotContain("WorkspaceBackgroundEnabled", surface.Classes));
        Assert.All(layers, layer => Assert.False(layer.IsVisible));

        AssertWorkspaceBackgroundBrushes(scope, rootView, host, settings);
    }

    private static void AssertWorkspaceBackgroundBrushes(Grid scope, ProjectInterfaceRootWorkspaceView rootView,
        ProjectWorkspaceContentHostView host, BackgroundSettingsViewModel settings)
    {
        settings.HasImage = true;
        var surfacesToCheck = rootView.GetLogicalDescendants().OfType<Border>()
            .Where(border => border.Classes.Contains("InterfaceRootWorkbenchSurface")).ToArray();
        Assert.Equal(2, surfacesToCheck.Length);
        var editor = Assert.Single(host.GetLogicalDescendants().OfType<RequestEditorWorkspaceView>());
        var search = Assert.Single(editor.GetLogicalDescendants().OfType<TextBox>(),
            input => input.Classes.Contains("HttpResponseSearchInput"));
        var window = new Window { Content = scope };
        try
        {
            // 文件标签由数据模板按需创建，在工作台挂树后再加入，验证延迟创建的样式。
            var chip = new Border { Classes = { "HttpFileChip" } };
            Assert.IsType<Grid>(editor.Content).Children.Add(chip);
            Assert.All(surfacesToCheck, surface => Assert.Equal(Brushes.Transparent, surface.Background));
            Assert.Equal(Brushes.Transparent, search.Background);
            Assert.Equal(Brushes.Transparent, chip.Background);
            settings.HasImage = false;
            Assert.All(surfacesToCheck, surface => Assert.NotEqual(Brushes.Transparent, surface.Background));
            Assert.NotEqual(Brushes.Transparent, search.Background);
            Assert.NotEqual(Brushes.Transparent, chip.Background);
            AssertBackgroundDetails(scope, host, editor, settings);
        }
        finally
        {
            window.Content = null;
            window.Close();
        }
    }

    private static void AssertBackgroundDetails(Grid scope, ProjectWorkspaceContentHostView host,
        RequestEditorWorkspaceView editor, BackgroundSettingsViewModel settings)
    {
        var home = Assert.Single(scope.Children.OfType<MainWindowHomeView>());
        var history = Assert.Single(host.GetLogicalDescendants().OfType<RequestHistoryDetailView>());
        var project = Assert.IsType<ProjectTabViewModel>(host.DataContext);
        var sidebar = Assert.Single(host.GetLogicalDescendants().OfType<Border>(), b => b.Classes.Contains("ProjectWorkspaceSidebarCard"));
        settings.HasImage = true;
        project.Workspace.OpenHttpInterfaceWorkspaceCommand.Execute(null);
        Assert.Equal(0.35, Assert.IsAssignableFrom<ISolidColorBrush>(sidebar.Background).Opacity);
        project.Editor.ShowHttpDocumentPreviewModeCommand.Execute(null);
        Assert.Equal(0.35, Assert.IsAssignableFrom<ISolidColorBrush>(sidebar.Background).Opacity);

        var emptyCards = home.GetLogicalDescendants().OfType<Border>()
            .Where(b => b.Classes.Contains("HomeBodyEmptySurface")).ToArray();
        Assert.Equal(2, emptyCards.Length);
        settings.ShowOnAdditionalPages = true;
        project.Shell.SelectRequestHistorySection();
        Assert.Equal(0.65, Assert.IsAssignableFrom<ISolidColorBrush>(sidebar.Background).Opacity);
        var body = Assert.Single(history.GetLogicalDescendants().OfType<Border>(), b => b.Classes.Contains("HttpResponseBodyCard"));
        var rows = FindBorders(history, "ActualRequestUrlCard", "HttpResponseKvGrid", "HttpResponseKvHeaderRow", "HistoryRequestKeyValueRow");
        Assert.All(emptyCards, b => Assert.Equal(Brushes.Transparent, b.Background));
        Assert.Equal(Brushes.Transparent, home.ProjectSearchBox.Background);
        Assert.Equal(0.55, Assert.IsAssignableFrom<ISolidColorBrush>(body.Background).Opacity);
        Assert.All(rows, b => Assert.Equal(Brushes.Transparent, b.Background));

        settings.ShowOnAdditionalPages = false;
        Assert.All(emptyCards, b => Assert.NotEqual(Brushes.Transparent, b.Background));
        Assert.NotEqual(Brushes.Transparent, home.ProjectSearchBox.Background);
        Assert.Equal(1, Assert.IsAssignableFrom<ISolidColorBrush>(body.Background).Opacity);
        Assert.All(rows, b => Assert.NotEqual(Brushes.Transparent, b.Background));

        // 关闭扩展范围后返回调试页，文档和请求仍应透出壁纸。
        project.Shell.SelectInterfaceManagementSection();
        Assert.Equal(0.35, Assert.IsAssignableFrom<ISolidColorBrush>(sidebar.Background).Opacity);
        var description = Assert.Single(editor.GetLogicalDescendants().OfType<TextBox>(),
            t => t.Classes.Contains("HttpDocumentDescriptionInput"));
        var surfaces = FindBorders(editor, "HttpBaseUrlPrefixCard", "HttpResponsePlaceholderCard",
            "HttpResponseShortcutKey", "HttpResponsePlaceholderIcon", "HttpDocumentUrlCard",
            "HttpDocumentCaseActionCard", "HttpDocumentPreviewCodeCard", "HttpConfigEmptyState");
        Assert.All(surfaces, b => Assert.Equal(Brushes.Transparent, b.Background));
        Assert.Equal(Brushes.Transparent, description.Background);
        settings.HasImage = false;
        Assert.Equal(1, Assert.IsAssignableFrom<ISolidColorBrush>(sidebar.Background).Opacity);
        Assert.All(surfaces, b => Assert.NotEqual(Brushes.Transparent, b.Background));
        Assert.NotEqual(Brushes.Transparent, description.Background);

        static Border[] FindBorders(UserControl page, params string[] names)
        {
            var borders = page.GetLogicalDescendants().OfType<Border>().ToArray();
            foreach (var name in names)
                Assert.Contains(borders, b => b.Classes.Contains(name));
            return borders.Where(b => names.Any(b.Classes.Contains)).ToArray();
        }
    }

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
        Assert.False(host.BackgroundHost.IsVisible);
        Assert.False(historyView.IsVisible);

        viewModel.Shell.SelectInterfaceManagementSection();

        Assert.Equal(3, host.HostGrid.Children.Count);
        Assert.True(sidebar.IsVisible);
        Assert.True(contentColumn.IsVisible);
        Assert.False(settingsView.IsVisible);
        Assert.Single(contentColumn.Children.OfType<ProjectInnerTabBarView>());
        Assert.Single(contentColumn.Children.OfType<WorkspaceLandingView>());
        // 历史视图实例跨切换复用，未被销毁重建
        Assert.Contains(historyView, contentColumn.Children);
        Assert.False(historyView.IsVisible);
    }
}
