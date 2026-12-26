using ApixPress.App.ViewModels;
using Avalonia;
using Avalonia.Input;
using Avalonia.Controls;

namespace ApixPress.App.Views.Controls;

public partial class QuickRequestWorkbenchView : UserControl
{
    public QuickRequestWorkbenchView()
    {
        InitializeComponent();
        Helpers.WorkbenchSplitterReset.Attach(WorkbenchSplitter, 0);
        ResponseSearchInteraction.Attach(this, ResponseSearchInput);
        RequestCountToolTip.Attach(QueryTab, HeadersTab);

        RequestTabs.SelectionChanged += OnRequestTabSelectionChanged;
        ResponseTabs.SelectionChanged += OnResponseTabSelectionChanged;
        ResponseContent.PropertyChanged += OnResponseVisibilityChanged;
        ResponseBodyHost.PropertyChanged += OnResponseVisibilityChanged;
        ActualRequestHost.PropertyChanged += OnResponseVisibilityChanged;
        AttachedToVisualTree += (_, _) =>
        {
            LoadSelectedRequestTab();
            LoadSelectedResponseTab();
        };
        DataContextChanged += (_, _) =>
        {
            ResponseBodyHost.Content = null;
            ActualRequestHost.Content = null;
            LoadSelectedResponseTab();
        };
    }

    private void OnRequestTabSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ReferenceEquals(e.Source, RequestTabs))
        {
            LoadSelectedRequestTab();
        }
    }

    private void LoadSelectedRequestTab()
    {
        if (RequestTabs.SelectedItem is not TabItem { Content: null } tab)
        {
            return;
        }

        // 保留已打开的页签控件，避免来回切换时丢失编辑器的光标与滚动位置。
        tab.Content = RequestTabs.SelectedIndex switch
        {
            0 => new HttpInterfaceParamsTabView(),
            1 => new HttpInterfaceQueryTabView(),
            2 => new HttpInterfaceBodyTabView(),
            3 => new HttpInterfaceHeadersTabView(),
            RequestConfigTabViewModel.OptionsTabIndex => new RequestOptionsView(),
            _ => null
        };
    }

    private void OnResponseTabSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ReferenceEquals(e.Source, ResponseTabs))
        {
            LoadSelectedResponseTab();
        }
    }

    private void OnResponseVisibilityChanged(object? sender, AvaloniaPropertyChangedEventArgs change)
    {
        if (change.Property == IsVisibleProperty)
        {
            LoadSelectedResponseTab();
        }
    }

    private void LoadSelectedResponseTab()
    {
        if (DataContext is not ProjectTabViewModel { ResponseSection: { HasResponse: true, IsReadingBody: false } } viewModel)
        {
            return;
        }

        if (ResponseTabs.SelectedIndex == 0)
        {
            ResponseBodyHost.Content ??= (object?)viewModel.Tools?.Response ?? viewModel;
        }
        else if (ResponseTabs.SelectedIndex == 2)
        {
            ActualRequestHost.Content ??= viewModel;
        }
    }

    private void OnWorkbenchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter
            || e.KeyModifiers != KeyModifiers.Control
            || DataContext is not ProjectTabViewModel viewModel
            || !viewModel.SendRequestCommand.CanExecute(null))
        {
            return;
        }

        viewModel.SendRequestCommand.Execute(null);
        e.Handled = true;
    }
}
