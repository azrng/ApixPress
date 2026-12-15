using ApixPress.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace ApixPress.App.Views.Controls;

public partial class ResponseToolsView : UserControl
{
    public ResponseToolsView()
    {
        InitializeComponent();
        Body.AddHandler(PointerPressedEvent, OnBodyPressed, RoutingStrategies.Tunnel);
        Body.AddHandler(KeyDownEvent, OnBodyKey, RoutingStrategies.Tunnel);
    }

    private void OnBodyPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(Body).Properties.IsRightButtonPressed) return;
        var pos = Body.GetPositionFromPoint(e.GetPosition(Body));
        (DataContext as ResponseToolsViewModel)?.SelectField(pos is { } p ? Body.Document.GetOffset(p.Location) : -1);
    }

    private void OnBodyKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.F10 || e.KeyModifiers != KeyModifiers.Shift) return;
        (DataContext as ResponseToolsViewModel)?.SelectField(Body.CaretOffset);
        Body.ContextMenu?.Open(Body);
        e.Handled = true;
    }
}
