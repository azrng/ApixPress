using System.ComponentModel;
using Avalonia.Controls;
using ApixPress.App.Helpers;
using ApixPress.App.ViewModels;

namespace ApixPress.App.Views.Controls;

public partial class ProjectWorkspaceContentHostView : UserControl
{
    private ProjectTabViewModel? _viewModel;
    private ProjectWorkspaceSidebarView? _sidebarView;
    private ProjectInnerTabBarView? _innerTabBarView;
    private WorkspaceLandingView? _landingView;
    private ProjectInterfaceRootWorkspaceView? _interfaceRootView;
    private RequestEditorWorkspaceView? _requestEditorView;
    private RequestHistoryDetailView? _requestHistoryView;
    private ProjectSettingsWorkspaceView? _projectSettingsView;
    private ProjectWorkspaceContentMode? _currentMode;
    private Grid? _contentColumn;
    private bool _layoutBuilt;
    private bool _isShellSubscribed;

    public ProjectWorkspaceContentHostView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        AttachedToVisualTree += (_, _) =>
        {
            SubscribeShell();
            UpdateHostedContent();
        };
        DetachedFromVisualTree += (_, _) => UnsubscribeShell();
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        UnsubscribeShell();

        _viewModel = DataContext as ProjectTabViewModel;
        if (_viewModel is null)
        {
            ClearCachedViews();
            return;
        }

        UpdateCachedViewDataContexts();
        SubscribeShell();
        UpdateHostedContent();
    }

    private void OnShellPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.Equals(e.PropertyName, nameof(ProjectWorkspaceShellViewModel.CurrentContentMode), StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(e.PropertyName))
        {
            UpdateHostedContent();
        }
    }

    private void SubscribeShell()
    {
        if (_viewModel is null || _isShellSubscribed)
        {
            return;
        }

        _viewModel.Shell.PropertyChanged += OnShellPropertyChanged;
        _isShellSubscribed = true;
    }

    private void UnsubscribeShell()
    {
        if (_viewModel is null || !_isShellSubscribed)
        {
            return;
        }

        _viewModel.Shell.PropertyChanged -= OnShellPropertyChanged;
        _isShellSubscribed = false;
    }

    private void UpdateHostedContent()
    {
        if (_viewModel is null)
        {
            _currentMode = null;
            HostGrid.Children.Clear();
            HostGrid.ColumnDefinitions.Clear();
            return;
        }

        var mode = _viewModel.Shell.CurrentContentMode;
        if (_currentMode == mode && HostGrid.Children.Count > 0)
        {
            return;
        }

        PerfLog.Measure($"工作区·页签切换({mode})", () => UpdateHostedContentCore(mode));
    }

    private void UpdateHostedContentCore(ProjectWorkspaceContentMode mode)
    {
        _currentMode = mode;
        EnsureLayout();

        var isSettings = mode == ProjectWorkspaceContentMode.ProjectSettings;
        BackgroundHost.IsVisible = !isSettings;
        ProjectBackground.Classes.Set("Workbench", mode is ProjectWorkspaceContentMode.RequestEditor or ProjectWorkspaceContentMode.InterfaceRoot);
        _sidebarView!.IsVisible = !isSettings;
        _contentColumn!.IsVisible = !isSettings;

        if (isSettings)
        {
            EnsureProjectSettingsView().IsVisible = true;
            return;
        }

        if (_projectSettingsView is not null)
        {
            _projectSettingsView.IsVisible = false;
        }

        Control activeView = mode switch
        {
            ProjectWorkspaceContentMode.InterfaceRoot => EnsureInterfaceRootView(),
            ProjectWorkspaceContentMode.RequestEditor => EnsureRequestEditorView(),
            ProjectWorkspaceContentMode.RequestHistory => EnsureRequestHistoryView(),
            _ => EnsureLandingView()
        };

        foreach (var contentView in new Control?[] { _landingView, _interfaceRootView, _requestEditorView, _requestHistoryView })
        {
            if (contentView is not null)
            {
                contentView.IsVisible = ReferenceEquals(contentView, activeView);
            }
        }
    }

    // 布局只搭一次：侧栏与内容列常驻，内容视图懒创建后同格叠放，切换只翻 IsVisible。
    // 旧实现每次切换 Children.Clear + detach/re-attach，整棵子树被逐出再挂回，
    // Avalonia 对整棵子树重新 measure/arrange，切页签明显卡顿。
    private void EnsureLayout()
    {
        if (_layoutBuilt)
        {
            return;
        }

        _layoutBuilt = true;
        HostGrid.ColumnDefinitions = new ColumnDefinitions("0,280,*");

        var sidebarView = EnsureSidebarView();
        Grid.SetColumn(sidebarView, 1);
        HostGrid.Children.Add(sidebarView);

        // 项目内请求标签栏只在内容列顶部（对齐 Apifox：侧栏不被标签条压住）
        _contentColumn = new Grid();
        _contentColumn.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        _contentColumn.RowDefinitions.Add(new RowDefinition(GridLength.Star));
        var tabBar = EnsureInnerTabBarView();
        Grid.SetRow(tabBar, 0);
        _contentColumn.Children.Add(tabBar);
        Grid.SetColumn(_contentColumn, 2);
        HostGrid.Children.Add(_contentColumn);

    }

    private void ClearCachedViews()
    {
        HostGrid.Children.Clear();
        HostGrid.ColumnDefinitions.Clear();
        _currentMode = null;
        _layoutBuilt = false;
        _contentColumn = null;
        _sidebarView = null;
        _innerTabBarView = null;
        _landingView = null;
        _interfaceRootView = null;
        _requestEditorView = null;
        _requestHistoryView = null;
        _projectSettingsView = null;
        BackgroundHost.IsVisible = false;
    }

    private void UpdateCachedViewDataContexts()
    {
        if (_sidebarView is not null)
        {
            _sidebarView.DataContext = _viewModel;
        }

        if (_innerTabBarView is not null)
        {
            _innerTabBarView.DataContext = _viewModel;
        }

        if (_landingView is not null)
        {
            _landingView.DataContext = _viewModel;
        }

        if (_interfaceRootView is not null)
        {
            _interfaceRootView.DataContext = _viewModel;
        }

        if (_requestEditorView is not null)
        {
            _requestEditorView.DataContext = _viewModel;
        }

        if (_requestHistoryView is not null)
        {
            _requestHistoryView.DataContext = _viewModel;
        }

        if (_projectSettingsView is not null)
        {
            _projectSettingsView.DataContext = _viewModel;
        }
    }

    private T AttachContentView<T>(T view)
        where T : Control
    {
        view.DataContext = _viewModel;
        view.IsVisible = false;
        Grid.SetRow(view, 1);
        _contentColumn!.Children.Add(view);
        return view;
    }

    private ProjectWorkspaceSidebarView EnsureSidebarView()
    {
        _sidebarView ??= new ProjectWorkspaceSidebarView
        {
            DataContext = _viewModel
        };
        return _sidebarView;
    }

    private ProjectInnerTabBarView EnsureInnerTabBarView()
    {
        _innerTabBarView ??= new ProjectInnerTabBarView
        {
            DataContext = _viewModel
        };
        return _innerTabBarView;
    }

    private WorkspaceLandingView EnsureLandingView()
    {
        _landingView ??= AttachContentView(new WorkspaceLandingView());
        return _landingView;
    }

    private ProjectInterfaceRootWorkspaceView EnsureInterfaceRootView()
    {
        _interfaceRootView ??= AttachContentView(new ProjectInterfaceRootWorkspaceView());
        return _interfaceRootView;
    }

    private RequestEditorWorkspaceView EnsureRequestEditorView()
    {
        _requestEditorView ??= AttachContentView(new RequestEditorWorkspaceView());
        return _requestEditorView;
    }

    private RequestHistoryDetailView EnsureRequestHistoryView()
    {
        _requestHistoryView ??= AttachContentView(new RequestHistoryDetailView());
        return _requestHistoryView;
    }

    private ProjectSettingsWorkspaceView EnsureProjectSettingsView()
    {
        if (_projectSettingsView is null)
        {
            var settingsView = new ProjectSettingsWorkspaceView
            {
                DataContext = _viewModel
            };
            Grid.SetColumn(settingsView, 0);
            Grid.SetColumnSpan(settingsView, 3);
            HostGrid.Children.Add(settingsView);
            _projectSettingsView = settingsView;
        }

        return _projectSettingsView;
    }

}
