using ApixPress.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ApixPress.App.Views.Controls;

public partial class EnvironmentManagerView : UserControl
{
    public EnvironmentManagerView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            _manager = DataContext as EnvironmentManagerViewModel;
            if (_manager is not null) _manager.FocusBaseUrlRequested += FocusBaseUrl;
        };
        Unloaded += (_, _) =>
        {
            if (_manager is not null) _manager.FocusBaseUrlRequested -= FocusBaseUrl;
            _manager = null;
        };
    }

    private EnvironmentManagerViewModel? _manager;

    // 保存全部结束后编辑区才恢复可用，等绑定切换到首个失败环境再聚焦。
    private void FocusBaseUrl() => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        BaseUrlInput.Focus();
        BaseUrlInput.SelectAll();
    });

    private void OnSizeChanged(object? sender, SizeChangedEventArgs args) =>
        Classes.Set("Compact", args.NewSize.Width < 550);

    private async void OnAddEnvironmentClick(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not EnvironmentManagerViewModel viewModel)
            return;

        await viewModel.AddEnvironmentCommand.ExecuteAsync(null);
        EnvironmentNameInput.Focus();
        EnvironmentNameInput.SelectAll();
    }
}
