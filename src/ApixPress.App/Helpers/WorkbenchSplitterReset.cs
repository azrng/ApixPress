using Avalonia.Controls;

namespace ApixPress.App.Helpers;

/// <summary>
/// 双击恢复工作台上下等比分栏，配置区仍受内容上限约束，响应区预留阅读空间。
/// </summary>
public static class WorkbenchSplitterReset
{
    public static void Attach(GridSplitter splitter, int configRowIndex)
    {
        splitter.DoubleTapped += (_, _) =>
        {
            if (splitter.Parent is Grid grid
                && configRowIndex >= 0
                && configRowIndex + 2 < grid.RowDefinitions.Count)
            {
                grid.RowDefinitions[configRowIndex].Height = GridLength.Star;
                grid.RowDefinitions[configRowIndex + 2].Height = GridLength.Star;
            }
        };
    }
}
