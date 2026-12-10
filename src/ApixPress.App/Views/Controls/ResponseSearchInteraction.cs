using ApixPress.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace ApixPress.App.Views.Controls;

internal static class ResponseSearchInteraction
{
    public static void Attach(UserControl workbench, TextBox input)
    {
        workbench.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.F || e.KeyModifiers != KeyModifiers.Control || !input.IsEffectivelyVisible
                || workbench.DataContext is not ProjectTabViewModel { ResponseSection: { HasResponse: true, IsReadingBody: false } response })
            {
                return;
            }

            response.SelectedResponseTab = 0;
            if (input.Focus())
            {
                input.SelectAll();
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);

        input.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Enter || e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift)
                || workbench.DataContext is not ProjectTabViewModel viewModel)
            {
                return;
            }

            var search = viewModel.ResponseSection;
            var command = e.KeyModifiers == KeyModifiers.Shift ? search.PreviousBodySearchMatchCommand : search.NextBodySearchMatchCommand;
            if (command.CanExecute(null)) command.Execute(null);
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
    }
}
