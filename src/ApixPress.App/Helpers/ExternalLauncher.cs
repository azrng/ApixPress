using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ApixPress.App.Helpers;

/// <summary>
/// 外部程序启动助手：浏览器打开 URL、资源管理器打开目录。
/// 启动失败（无默认程序、路径不存在）时返回 false，绝不抛异常。
/// </summary>
internal static partial class ExternalLauncher
{
    public static bool TryOpenUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        return TryStart(new System.Diagnostics.ProcessStartInfo(url)
        {
            UseShellExecute = true
        });
    }

    public static bool TryOpenDirectory(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return false;
        }

        return TryStart(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{directory}\""));
    }

    private static bool TryStart(System.Diagnostics.ProcessStartInfo startInfo)
    {
        try
        {
            System.Diagnostics.Process.Start(startInfo)?.Dispose();
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Windows 盘符路径与 UNC 路径（日志脱敏用，保守匹配非空白段）。</summary>
    [GeneratedRegex(@"(?:[A-Za-z]:[\\/]|\\\\)[^\r\n""'<>|]*")]
    public static partial Regex AbsolutePathPattern();
}
