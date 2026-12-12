using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using ApixPress.App.ViewModels;

namespace ApixPress.App.Views.Controls;

public partial class HttpRequestUrlRowView : UserControl
{
    private int _pasteGeneration;

    public HttpRequestUrlRowView()
    {
        InitializeComponent();
        RequestUrlInput.AddHandler(KeyDownEvent, OnRequestUrlKeyDown, RoutingStrategies.Tunnel);
        RequestUrlInput.PastingFromClipboard += OnRequestUrlPaste;
    }

    private async void OnRequestUrlPaste(object? sender, RoutedEventArgs e)
    {
        if (e is not PastingFromClipboardEventArgs { Clipboard: { } clipboard }
            || DataContext is not ProjectTabViewModel project || project.ActiveWorkspaceTab is not { } source) return;

        // 先读取整段文本，避免单行输入框删掉续行和正文换行。
        e.Handled = true;
        var generation = ++_pasteGeneration;
        var originalText = RequestUrlInput.Text;
        var selectionStart = RequestUrlInput.SelectionStart;
        var selectionEnd = RequestUrlInput.SelectionEnd;
        string? text;
        try
        {
            text = await clipboard.TryGetTextAsync();
        }
        catch (Exception)
        {
            return;
        }

        if (string.IsNullOrEmpty(text) || generation != _pasteGeneration
            || !ReferenceEquals(DataContext, project) || !ReferenceEquals(project.ActiveWorkspaceTab, source)
            || TopLevel.GetTopLevel(this) is null || RequestUrlInput.IsReadOnly
            || RequestUrlInput.Text != originalText || RequestUrlInput.SelectionStart != selectionStart
            || RequestUrlInput.SelectionEnd != selectionEnd) return;

        if (!project.TryImportPastedCurl(text, source))
            RequestUrlInput.RaiseEvent(new TextInputEventArgs { RoutedEvent = TextInputEvent, Text = text });
    }

    private void OnRequestUrlKeyDown(object? sender, KeyEventArgs e)
    {
        // URL 栏回车直接发送（单行输入框，Enter 不承担换行职责）；发送中不重发
        if (e.Key is not (Key.Enter or Key.Return) || e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        if (DataContext is not ProjectTabViewModel viewModel
            || viewModel.ResponseSection.IsLoading
            || !viewModel.SendRequestCommand.CanExecute(null))
        {
            return;
        }

        e.Handled = true;
        viewModel.SendRequestCommand.Execute(null);
    }
}
