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
    internal const string BackgroundSurfacesArgument = "--background-surfaces";
    private bool _environmentManagerOpen;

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

    internal AppearancePreviewWindow(Application application, string? initialSkin, bool showBackgroundSurfaces) : this()
    {
        var clipboard = new ClipboardService(new WindowHostService { MainWindow = this });
        var viewModel = new AppearancePreviewViewModel(new FakeAppearancePreviewData(initialSkin), new AppSkinPalette(application), clipboard);
        DataContext = viewModel;
        if (showBackgroundSurfaces)
            PreviewPageTabs.SelectedItem = PreviewHomeTab;

        Opened += async (_, _) => await Task.WhenAll(
            viewModel.SendCommand.ExecuteAsync(null),
            viewModel.EnvironmentPreview.LoadAsync(),
            viewModel.HistoryProject.HistoryPanel.EnsureHistoryLoadedAsync(),
            showBackgroundSurfaces
                ? viewModel.Appearance.BackgroundSettings!.LoadAsync("preset:doubao", 65, showOnAdditionalPages: true)
                : Task.CompletedTask);
    }

    private void OnPreviewProjectClick(object? sender, RoutedEventArgs e) =>
        PreviewPageTabs.SelectedItem = PreviewLandingTab;

    private async void OnPreviewImportConflictClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is AppearancePreviewViewModel viewModel)
        {
            var dialogs = new DialogService(new WindowHostService { MainWindow = this });
            await dialogs.ShowDialogAsync<ImportOverwriteConfirmDialogView>(viewModel.CreateImportConflictDialog());
        }
    }

    private async void OnEnvironmentManagerClick(object? sender, RoutedEventArgs e)
    {
        if (_environmentManagerOpen || DataContext is not AppearancePreviewViewModel viewModel)
            return;

        _environmentManagerOpen = true;
        try
        {
            var manager = viewModel.EnvironmentPreview.Manager;
            manager.PrepareToOpen();
            var dialogs = new DialogService(new WindowHostService { MainWindow = this });
            await dialogs.ShowDialogAsync<EnvironmentManagerView>(manager, "环境管理");
        }
        finally
        {
            _environmentManagerOpen = false;
        }
    }
}
