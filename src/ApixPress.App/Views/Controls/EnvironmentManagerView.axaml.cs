using ApixPress.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ApixPress.App.Views.Controls;

public partial class EnvironmentManagerView : UserControl
{
    public EnvironmentManagerView()
    {
        InitializeComponent();
    }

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
