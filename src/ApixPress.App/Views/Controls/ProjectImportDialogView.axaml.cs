using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using ApixPress.App.ViewModels;

namespace ApixPress.App.Views.Controls;

public partial class ProjectImportDialogView : UserControl
{
    public ProjectImportDialogView()
    {
        InitializeComponent();
    }

    private void OnImportFileDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnImportFileDrop(object? sender, DragEventArgs e)
    {
        if (DataContext is ProjectImportViewModel viewModel && e.DataTransfer.Contains(DataFormat.File))
        {
            var files = e.DataTransfer.TryGetFiles();
            viewModel.SelectImportFile(files is [IStorageFile file] ? file.TryGetLocalPath() : null);
        }

        e.Handled = true;
    }
}
