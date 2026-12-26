using System.ComponentModel;
using ApixPress.App.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace ApixPress.App.Views.Controls;

public partial class HttpDocumentWorkspaceView : UserControl
{
    private ProjectTabViewModel? _project;
    private RequestWorkspaceTabViewModel? _owner;
    private bool _restoring;

    public HttpDocumentWorkspaceView()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) => Observe(DataContext as ProjectTabViewModel);
        DetachedFromVisualTree += (_, _) => Observe(null);
        DataContextChanged += (_, _) =>
        {
            if (this.IsAttachedToVisualTree()) Observe(DataContext as ProjectTabViewModel);
        };
        DocumentScroll.PropertyChanged += (_, args) =>
        {
            if (args.Property == IsVisibleProperty) RestorePosition();
            if (args.Property == ScrollViewer.OffsetProperty && !_restoring && _owner is not null)
                _owner.DocumentScrollY = DocumentScroll.Offset.Y;
        };
    }

    private void Observe(ProjectTabViewModel? project)
    {
        if (_project is not null) _project.PropertyChanged -= OnProjectChanged;
        _project = project;
        if (project is not null) project.PropertyChanged += OnProjectChanged;
        RestorePosition();
    }

    private void OnProjectChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ProjectTabViewModel.ActiveWorkspaceTab)) RestorePosition();
    }

    // 树导航会在原标签加载另一个接口，此时活动标签本身不会发生变化。
    private void ResetPosition() => DocumentScroll.Offset = default;

    private void RestorePosition()
    {
        var tab = DocumentScroll.IsVisible ? _project?.ActiveWorkspaceTab : null;
        if (ReferenceEquals(tab, _owner)) return;
        if (_owner is not null) _owner.DocumentPositionReset -= ResetPosition;
        _owner = tab;
        if (tab is null) return;
        tab.DocumentPositionReset += ResetPosition;
        // 等待新文档完成布局，避免较短的上一页把目标偏移裁掉。快速切换时忽略过期回调。
        _restoring = true;
        Dispatcher.UIThread.Post(() =>
        {
            if (!ReferenceEquals(_owner, tab)) return;
            DocumentScroll.Offset = new Vector(0, tab.DocumentScrollY);
            _restoring = false;
        }, DispatcherPriority.Loaded);
    }
}
