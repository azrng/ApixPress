using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using ApixPress.App.ViewModels;

namespace ApixPress.App.Views.Controls;

public partial class ProjectWorkspaceSidebarView : UserControl
{
    private static readonly DataFormat<string> InterfaceDragFormat =
        DataFormat.CreateInProcessFormat<string>("apixpress/interface-id");
    private static readonly DataFormat<string> FolderDragFormat =
        DataFormat.CreateInProcessFormat<string>("apixpress/folder-id");
    private static readonly DataFormat<string> FolderPathDragFormat =
        DataFormat.CreateInProcessFormat<string>("apixpress/folder-path");

    private RequestHistoryPanelViewModel? _history;
    private Vector? _browseOffset;
    // 当前投放高亮的视觉元素与类名，跨越行/根容器切换时清旧加新
    private Classes? _interfaceDropHighlight;
    private string? _interfaceDropHighlightClass;

    public ProjectWorkspaceSidebarView()
    {
        InitializeComponent();
        AddHandler(PointerPressedEvent, OnInterfaceTreePointerPressed, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, OnInterfaceTreeKeyDown, RoutingStrategies.Tunnel);
        AttachedToVisualTree += (_, _) => ObserveHistory((DataContext as ProjectTabViewModel)?.HistoryPanel);
        DetachedFromVisualTree += (_, _) => ObserveHistory(null);
        DataContextChanged += (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is not null) ObserveHistory((DataContext as ProjectTabViewModel)?.HistoryPanel);
        };
    }

    private void OnInterfaceTreePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsRightButtonPressed
            || FindInterfaceTreeRow(e.Source as Control) is not { ContextMenu: { } contextMenu } row)
        {
            return;
        }

        e.Handled = true;
        contextMenu.Open(row);
    }

    private void OnInterfaceTreeKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Apps && (e.Key != Key.F10 || !e.KeyModifiers.HasFlag(KeyModifiers.Shift)))
        {
            return;
        }

        if (FindInterfaceTreeRow(e.Source as Control) is not { ContextMenu: { } contextMenu } row)
        {
            return;
        }

        e.Handled = true;
        contextMenu.Open(row);
    }

    private static Control? FindInterfaceTreeRow(Control? control)
    {
        while (control is not null)
        {
            if (control.Classes.Contains("WorkspaceTreeRow")) return control;
            control = control.Parent as Control;
        }

        return null;
    }

    private void OnInterfaceRowClick(object? sender, RoutedEventArgs e)
    {
        if (e.Source != sender || sender is not Control { DataContext: ExplorerItemViewModel node }) return;
        if (node.CanLoad) InterfaceRows.SelectedItem = node;
        (DataContext as ProjectTabViewModel)?.Tools?.Select(node);
    }

    private void OnInterfaceContainerPrepared(object? sender, ContainerPreparedEventArgs e)
    {
        // 搜索或折叠目录会移除选中行，行重新出现时当前接口 ID 可能并未变化。
        if (InterfaceRows.SelectedIndex >= 0 || e.Container is not ListBoxItem row
            || row.DataContext is not ExplorerItemViewModel { SourceCase: { } source })
            return;

        var id = (DataContext as ProjectTabViewModel)?.ActiveWorkspaceTab?.ActiveInterfaceTreeItemId;
        if (string.IsNullOrEmpty(id) || !string.Equals(source.Id, id, StringComparison.OrdinalIgnoreCase)) return;

        // 虚拟化容器此时尚未加入已实现行集合，列表与当前行需同步选中。
        InterfaceRows.SelectedIndex = e.Index;
        row.IsSelected = true;
    }

    private void ObserveHistory(RequestHistoryPanelViewModel? panel)
    {
        if (ReferenceEquals(_history, panel)) return;
        if (_history is not null) _history.PropertyChanged -= OnHistoryPropertyChanged;
        _browseOffset = null;
        _history = panel;
        if (_history is not null) _history.PropertyChanged += OnHistoryPropertyChanged;
    }

    private void OnHistoryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not RequestHistoryPanelViewModel panel) return;
        if (e.PropertyName == nameof(panel.HasSearchText) && panel.HasSearchText)
        {
            // 在搜索结果替换浏览行之前记下位置，后续输入仍沿用第一次的记录。
            _browseOffset ??= HistoryRows.Scroll?.Offset;
            return;
        }
        if (e.PropertyName != nameof(panel.SearchText) || panel.HasSearchText || _browseOffset is not { } offset) return;

        // SearchText 的通知在浏览行和选中项恢复之后发出，先重新测量滚动范围再设置偏移。
        HistoryRows.UpdateLayout();
        if (HistoryRows.Scroll is { } scroll) scroll.Offset = offset;
        _browseOffset = null;
    }

    private void OnClearHistorySearchClick(object? sender, RoutedEventArgs e) => HistorySearchInput.Focus();

    // ===== T168 接口树拖拽：手柄发起，行内重排/移入目录，空白处移动到根 =====

    private async void OnInterfaceDragHandlePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control handle
            || handle.DataContext is not ExplorerItemViewModel { SourceCase: { } sourceCase } node
            || !e.GetCurrentPoint(handle).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var dataTransfer = new DataTransfer();
        var dragFormat = node.IsDraggableFolderNode ? FolderDragFormat : InterfaceDragFormat;
        dataTransfer.Add(DataTransferItem.Create(dragFormat, sourceCase.Id));
        if (node.IsDraggableFolderNode)
        {
            dataTransfer.Add(DataTransferItem.Create(FolderPathDragFormat, node.FolderFullPath));
        }
        // 吞掉按下事件：Button.Command 不再触发，纯点击（无移动）也只会发起一次空拖拽
        e.Handled = true;
        await DragDrop.DoDragDropAsync(e, dataTransfer, DragDropEffects.Move);
    }

    private void OnInterfaceTreeRowDragOver(object? sender, DragEventArgs e)
    {
        if (sender is not Control row || row.DataContext is not ExplorerItemViewModel node)
        {
            return;
        }

        // 不可投放的行也要吃掉事件，避免冒泡到根容器误判为"移动到根"
        var folderSourceId = e.DataTransfer.TryGetValue(FolderDragFormat);
        if (!string.IsNullOrWhiteSpace(folderSourceId))
        {
            var y = e.GetPosition(row).Y;
            var intoFolder = y >= row.Bounds.Height * 0.25 && y <= row.Bounds.Height * 0.75;
            var sourceFolderPath = e.DataTransfer.TryGetValue(FolderPathDragFormat) ?? string.Empty;
            var canAcceptFolder = !string.IsNullOrWhiteSpace(sourceFolderPath)
                                  && node.IsFolderNode
                                  && (intoFolder || node.IsDraggableFolderNode)
                                  && folderSourceId != node.SourceCase?.Id
                                  && !node.FolderFullPath.StartsWith(sourceFolderPath + "/", StringComparison.OrdinalIgnoreCase)
                                  && (!intoFolder || node.FolderDepth < ProjectWorkspaceTreeBuilder.MaxFolderDepth);
            if (canAcceptFolder)
            {
                var folderDropClass = y < row.Bounds.Height * 0.25
                    ? "InterfaceTreeDropBefore"
                    : y > row.Bounds.Height * 0.75
                        ? "InterfaceTreeDropAfter"
                        : "InterfaceTreeDropInto";
                ApplyInterfaceDropHighlight(row.Classes, folderDropClass);
                e.DragEffects = DragDropEffects.Move;
                e.Handled = true;
                return;
            }

            e.DragEffects = DragDropEffects.None;
            e.Handled = true;
            ClearInterfaceDropHighlight();
            return;
        }

        var sourceId = e.DataTransfer.TryGetValue(InterfaceDragFormat);
        var canAccept = !string.IsNullOrWhiteSpace(sourceId)
                        && sourceId != node.SourceCase?.Id
                        && node.IsInterfaceDropTarget;
        if (!canAccept)
        {
            e.DragEffects = DragDropEffects.None;
            e.Handled = true;
            ClearInterfaceDropHighlight();
            return;
        }

        // 目录整行接收；接口行按指针在上/下半决定插到其前/其后
        var classToApply = "InterfaceTreeDropInto";
        if (node.IsHttpInterfaceNode)
        {
            var y = e.GetPosition(row).Y;
            classToApply = y > row.Bounds.Height / 2 ? "InterfaceTreeDropAfter" : "InterfaceTreeDropBefore";
        }

        ApplyInterfaceDropHighlight(row.Classes, classToApply);
        e.DragEffects = DragDropEffects.Move;
        e.Handled = true;
    }

    private void OnInterfaceTreeRowDragLeave(object? sender, DragEventArgs e)
    {
        if (sender is Control row)
        {
            RemoveHighlightClass(row.Classes, "InterfaceTreeDropInto");
            RemoveHighlightClass(row.Classes, "InterfaceTreeDropBefore");
            RemoveHighlightClass(row.Classes, "InterfaceTreeDropAfter");
            // 离开的正是当前跟踪的行时重置跟踪，避免 Drop 未落回该行时指针残留
            if (ReferenceEquals(_interfaceDropHighlight, row.Classes))
            {
                ClearInterfaceDropHighlight();
            }
        }
    }

    private async void OnInterfaceTreeRowDrop(object? sender, DragEventArgs e)
    {
        if (sender is not Control row || row.DataContext is not ExplorerItemViewModel node)
        {
            return;
        }

        e.Handled = true;
        ClearInterfaceDropHighlight();
        var folderSourceId = e.DataTransfer.TryGetValue(FolderDragFormat);
        if (!string.IsNullOrWhiteSpace(folderSourceId))
        {
            if (node is not { IsFolderNode: true }) return;
            var y = e.GetPosition(row).Y;
            var intoFolder = y >= row.Bounds.Height * 0.25 && y <= row.Bounds.Height * 0.75;
            if (!intoFolder && node.SourceCase is null) return;
            if (DataContext is ProjectTabViewModel { Catalog: { } folderCatalog })
            {
                var parentPath = intoFolder ? node.FolderFullPath : node.SourceCase!.FolderPath;
                var siblingId = intoFolder ? null : node.SourceCase!.Id;
                var insertAfterFolder = !intoFolder && y > row.Bounds.Height / 2;
                await folderCatalog.MoveFolderFromDragAsync(
                    folderSourceId, parentPath, siblingId, insertAfterFolder);
            }
            return;
        }

        var sourceId = e.DataTransfer.TryGetValue(InterfaceDragFormat);
        if (string.IsNullOrWhiteSpace(sourceId) || sourceId == node.SourceCase?.Id || !node.IsInterfaceDropTarget)
        {
            return;
        }

        var insertAfter = node.IsHttpInterfaceNode && e.GetPosition(row).Y > row.Bounds.Height / 2;
        if (DataContext is not ProjectTabViewModel { Catalog: { } catalog })
        {
            return;
        }

        await catalog.MoveInterfaceFromDragAsync(sourceId, node, insertAfter);
    }

    private void OnInterfaceRootDragOver(object? sender, DragEventArgs e)
    {
        if (e.DragEffects != DragDropEffects.Move)
        {
            return;
        }

        if (sender is Control host
            && (!string.IsNullOrWhiteSpace(e.DataTransfer.TryGetValue(InterfaceDragFormat))
                || !string.IsNullOrWhiteSpace(e.DataTransfer.TryGetValue(FolderDragFormat))))
        {
            ApplyInterfaceDropHighlight(host.Classes, "InterfaceTreeDropInto");
        }
    }

    private void OnInterfaceRootDragLeave(object? sender, DragEventArgs e)
    {
        if (sender is Control host)
        {
            RemoveHighlightClass(host.Classes, "InterfaceTreeDropInto");
            if (ReferenceEquals(_interfaceDropHighlight, host.Classes))
            {
                ClearInterfaceDropHighlight();
            }
        }
    }

    private async void OnInterfaceRootDrop(object? sender, DragEventArgs e)
    {
        if (e.DragEffects != DragDropEffects.Move)
        {
            return;
        }

        ClearInterfaceDropHighlight();
        var folderSourceId = e.DataTransfer.TryGetValue(FolderDragFormat);
        if (!string.IsNullOrWhiteSpace(folderSourceId)
            && DataContext is ProjectTabViewModel { Catalog: { } folderCatalog })
        {
            await folderCatalog.MoveFolderFromDragAsync(folderSourceId, string.Empty, null, false);
            return;
        }

        var sourceId = e.DataTransfer.TryGetValue(InterfaceDragFormat);
        if (string.IsNullOrWhiteSpace(sourceId) || DataContext is not ProjectTabViewModel { Catalog: { } catalog })
        {
            return;
        }

        // 行处理器已 Handled，这里只会收到行外空白投放 = 移动到根目录末尾
        await catalog.MoveInterfaceFromDragAsync(sourceId, null, false);
    }

    private void ApplyInterfaceDropHighlight(Classes classes, string className)
    {
        if (ReferenceEquals(_interfaceDropHighlight, classes) && _interfaceDropHighlightClass == className)
        {
            return;
        }

        ClearInterfaceDropHighlight();
        classes.Add(className);
        _interfaceDropHighlight = classes;
        _interfaceDropHighlightClass = className;
    }

    private void ClearInterfaceDropHighlight()
    {
        if (_interfaceDropHighlight is not null && _interfaceDropHighlightClass is not null)
        {
            _interfaceDropHighlight.Remove(_interfaceDropHighlightClass);
        }

        _interfaceDropHighlight = null;
        _interfaceDropHighlightClass = null;
    }

    private static void RemoveHighlightClass(Classes classes, string className)
    {
        if (classes.Contains(className))
        {
            classes.Remove(className);
        }
    }

    // 用例计数芯片：打开该接口的用例抽屉（对齐原型 08 树节点计数开抽屉）
    private void OnOpenUseCasesClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ProjectTabViewModel { Tools: { } tools } && sender is Control { DataContext: ExplorerItemViewModel node })
        {
            e.Handled = true;
            tools.Select(node, drawer: true);
            return;
        }
        if (this.FindAncestorOfType<MainWindow>() is { } mainWindow)
        {
            e.Handled = true;
            mainWindow.OpenUseCasesDrawer((sender as Control)?.DataContext as ExplorerItemViewModel);
        }
    }
}
