using Avalonia;
using Avalonia.Controls;

namespace ApixPress.App.Views.Controls;

public sealed class BackgroundTransparencyScope : AvaloniaObject
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<BackgroundTransparencyScope, Control, bool>("IsEnabled", inherits: true);

    static BackgroundTransparencyScope()
    {
        // 延迟创建的页签可能先于工作台挂树；继承属性在挂入父树时同步状态。
        IsEnabledProperty.Changed.AddClassHandler<Control>((control, change) =>
        {
            if (control is HttpInterfaceParamsTabView or HttpInterfaceQueryTabView
                or HttpInterfaceHeadersTabView or HttpInterfaceBodyTabView or RequestAuthTabView
                or ProjectInterfaceRootWorkspaceView)
                control.Classes.Set("BackgroundImageEnabled", change.NewValue is true);
        });
    }

    public static bool GetIsEnabled(Control control) => control.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(Control control, bool value) => control.SetValue(IsEnabledProperty, value);
}
