using ApixPress.App.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace ApixPress.App.Views.Controls;

public partial class RequestAuthTabView : UserControl
{
    public RequestAuthTabView()
    {
        InitializeComponent();
    }

    private void OnValidationTextChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != TextBlock.TextProperty || sender is not TextBlock { DataContext: RequestAuthPanelViewModel auth } validation
            || auth.ValidationMessage.Length == 0)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (!validation.IsVisible || auth.ValidationMessage.Length == 0)
            {
                return;
            }

            var target = auth.FocusApiKeyName ? "ApiKeyNameInput" : "CredentialInput";
            this.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(input => input.Name == target)?.Focus();
        });
    }
}
