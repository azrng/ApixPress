using ApixPress.App.Services.Implementations;
using ApixPress.App.Theming;
using ApixPress.App.Views.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace ApixPress.App.Views.Preview;

public partial class AppearancePreviewWindow : Window
{
    internal const string StartupArgument = "--appearance-preview";

    public AppearancePreviewWindow()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
    }

    private static void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.Control)
        {
            e.Handled = true;
        }
    }

    internal AppearancePreviewWindow(Application application, string? initialSkin) : this()
    {
        var viewModel = new AppearancePreviewViewModel(new FakeAppearancePreviewData(initialSkin), new AppSkinPalette(application));
        DataContext = viewModel;
        Opened += async (_, _) => await viewModel.SendCommand.ExecuteAsync(null);
    }

    private async void OnPreviewImportConflictClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is AppearancePreviewViewModel viewModel)
        {
            var dialogs = new DialogService(new WindowHostService { MainWindow = this });
            await dialogs.ShowDialogAsync<ImportOverwriteConfirmDialogView>(viewModel.CreateImportConflictDialog());
        }
    }
}
