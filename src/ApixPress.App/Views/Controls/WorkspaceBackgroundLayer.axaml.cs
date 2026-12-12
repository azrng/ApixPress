using ApixPress.App.ViewModels;
using Avalonia;
using Avalonia.Controls;

namespace ApixPress.App.Views.Controls;

public partial class WorkspaceBackgroundLayer : UserControl
{
    public static readonly AttachedProperty<BackgroundSettingsViewModel?> SettingsProperty =
        AvaloniaProperty.RegisterAttached<WorkspaceBackgroundLayer, Control, BackgroundSettingsViewModel?>(
            "Settings", inherits: true);

    public WorkspaceBackgroundLayer() => InitializeComponent();

    public static BackgroundSettingsViewModel? GetSettings(Control control) => control.GetValue(SettingsProperty);
    public static void SetSettings(Control control, BackgroundSettingsViewModel? value) => control.SetValue(SettingsProperty, value);
}
