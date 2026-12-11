using Avalonia.Controls;
using Avalonia.Input;

namespace ApixPress.App.Views.Controls;

public partial class ImportOverwriteConfirmDialogView : UserControl
{
    public ImportOverwriteConfirmDialogView()
    {
        InitializeComponent();
        // 弹窗加载完毕后把焦点放到取消，Esc 可立即关闭弹窗。
        Loaded += (_, _) => CancelImportButton.Focus(NavigationMethod.Tab);
    }
}
