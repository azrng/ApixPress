using System.ComponentModel;
using ApixPress.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace ApixPress.App.Views.Controls;

public partial class ActualRequestPanelView : UserControl
{
    private ResponseSectionViewModel? _response;

    public ActualRequestPanelView()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) => Observe(DataContext as ResponseSectionViewModel);
        DetachedFromVisualTree += (_, _) => Observe(null);
        DataContextChanged += (_, _) =>
        {
            if (this.IsAttachedToVisualTree()) Observe(DataContext as ResponseSectionViewModel);
        };
    }

    private void Observe(ResponseSectionViewModel? response)
    {
        if (_response is not null) _response.PropertyChanged -= OnResponseChanged;
        _response = response;
        if (_response is null) return;
        _response.PropertyChanged += OnResponseChanged;
        ResetViewport();
    }

    private void OnResponseChanged(object? sender, PropertyChangedEventArgs e)
    {
        // 重发相同请求时地址和正文可能完全不变，仍需按新快照重置滚动位置。
        if (e.PropertyName == nameof(ResponseSectionViewModel.CompletedRequest))
            ResetViewport();
    }

    private void ResetViewport()
    {
        RequestScroll.Offset = default;
        RequestScroll.GetVisualDescendants().OfType<ResponseBodyEditor>().FirstOrDefault()?.ScrollToHome();
    }

    private void OnBodyLoaded(object? sender, RoutedEventArgs args) => OnBodyLayoutChanged(sender, args);

    private void OnBodyLayoutChanged(object? sender, EventArgs args)
    {
        if (sender is not ResponseBodyEditor editor) return;
        // 编辑器不自动换行。短正文只占实际行高并给水平滚动条留出空间，长正文沿用外层限高。
        var lineHeight = editor.TextArea.TextView.DefaultLineHeight;
        editor.MaxHeight = editor.Document.LineCount * lineHeight + 20;
    }
}
