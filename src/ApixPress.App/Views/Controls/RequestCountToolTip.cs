using Avalonia.Controls;
using Avalonia.Input;

namespace ApixPress.App.Views.Controls;

internal static class RequestCountToolTip
{
    public static void Attach(params TabItem[] tabs)
    {
        foreach (var tab in tabs)
        {
            // 鼠标移出会设置 IsOpen 的本地值，单靠焦点样式无法再次打开提示。
            tab.GotFocus += (_, e) =>
            {
                if (e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional)
                    ToolTip.SetIsOpen(tab, true);
            };
            tab.LostFocus += (_, _) => ToolTip.SetIsOpen(tab, false);
        }
    }
}
