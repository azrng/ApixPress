using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using ApixPress.App.ViewModels;

namespace ApixPress.App.Views.Controls;

public partial class ProjectWorkspaceSidebarView : UserControl
{
    private RequestHistoryPanelViewModel? _history;
    private Vector? _browseOffset;

    public ProjectWorkspaceSidebarView()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) => ObserveHistory((DataContext as ProjectTabViewModel)?.HistoryPanel);
        DetachedFromVisualTree += (_, _) => ObserveHistory(null);
        DataContextChanged += (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is not null) ObserveHistory((DataContext as ProjectTabViewModel)?.HistoryPanel);
        };
    }

    private void OnInterfaceRowClick(object? sender, RoutedEventArgs e)
    {
        if (e.Source == sender && DataContext is ProjectTabViewModel { Tools: { } tools }
            && sender is Control { DataContext: ExplorerItemViewModel node })
            tools.Select(node);
    }

    private void ObserveHistory(RequestHistoryPanelViewModel? panel)
    {
        if (ReferenceEquals(_history, panel)) return;
        if (_history is not null) _history.PropertyChanged -= OnHistoryPropertyChanged;
        _browseOffset = null;
        _history = panel;
        if (_history is not null) _history.PropertyChanged += OnHistoryPropertyChanged;
    }

    private void OnHistoryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not RequestHistoryPanelViewModel panel) return;
        if (e.PropertyName == nameof(panel.HasSearchText) && panel.HasSearchText)
        {
            // 在搜索结果替换浏览行之前记下位置，后续输入仍沿用第一次的记录。
            _browseOffset ??= HistoryRows.Scroll?.Offset;
            return;
        }
        if (e.PropertyName != nameof(panel.SearchText) || panel.HasSearchText || _browseOffset is not { } offset) return;

        // SearchText 的通知在浏览行和选中项恢复之后发出，先重新测量滚动范围再设置偏移。
        HistoryRows.UpdateLayout();
        if (HistoryRows.Scroll is { } scroll) scroll.Offset = offset;
        _browseOffset = null;
    }

    private void OnClearHistorySearchClick(object? sender, RoutedEventArgs e) => HistorySearchInput.Focus();

    // 用例计数芯片：打开该接口的用例抽屉（对齐原型 08 树节点计数开抽屉）
    private void OnOpenUseCasesClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ProjectTabViewModel { Tools: { } tools } && sender is Control { DataContext: ExplorerItemViewModel node })
        {
            e.Handled = true;
            tools.Select(node, drawer: true);
            return;
        }
        if (this.FindAncestorOfType<MainWindow>() is { } mainWindow)
        {
            e.Handled = true;
            mainWindow.OpenUseCasesDrawer((sender as Control)?.DataContext as ExplorerItemViewModel);
        }
    }
}
