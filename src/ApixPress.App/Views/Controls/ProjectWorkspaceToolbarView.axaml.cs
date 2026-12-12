using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using ApixPress.App.ViewModels;

namespace ApixPress.App.Views.Controls;

public partial class ProjectWorkspaceToolbarView : UserControl
{
    public ProjectWorkspaceToolbarView()
    {
        InitializeComponent();
    }

    // 环境菜单项点击：业务由 SelectEnvironmentCommand 承担，这里只负责收起浮层
    private void OnEnvironmentMenuItemClick(object? sender, RoutedEventArgs e)
    {
        // Flyout 内容在 PopupRoot 中编译绑定 $parent 链断裂（命令恒 null），这里手动执行切换命令
        if (sender is Button { DataContext: ProjectEnvironmentItemViewModel item }
            && DataContext is ProjectTabViewModel tab
            && tab.EnvironmentPanel.SelectEnvironmentCommand.CanExecute(item))
        {
            tab.EnvironmentPanel.SelectEnvironmentCommand.Execute(item);
        }
        CloseEnvironmentChipFlyout();
    }

    private void OnEnvironmentManagerFromChipClick(object? sender, RoutedEventArgs e)
    {
        CloseEnvironmentChipFlyout();
        if (DataContext is ProjectTabViewModel tab && tab.OpenEnvironmentManagerCommand.CanExecute(null))
            tab.OpenEnvironmentManagerCommand.Execute(null);
    }

    private void CloseEnvironmentChipFlyout()
    {
        if (this.FindControl<Button>("EnvironmentChipButton")?.Flyout is Flyout flyout && flyout.IsOpen)
        {
            flyout.Hide();
        }
    }
}
