using ApixPress.App.Theming;
using Avalonia;
using Avalonia.Controls;

namespace ApixPress.App.Views.Preview;

public partial class AppearancePreviewWindow : Window
{
    internal const string StartupArgument = "--appearance-preview";

    public AppearancePreviewWindow()
    {
        InitializeComponent();
    }

    internal AppearancePreviewWindow(Application application, string? initialSkin) : this()
    {
        var viewModel = new AppearancePreviewViewModel(new FakeAppearancePreviewData(initialSkin), new AppSkinPalette(application));
        DataContext = viewModel;
        Opened += async (_, _) => await viewModel.SendCommand.ExecuteAsync(null);
    }
}
