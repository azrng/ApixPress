using Avalonia;
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using ApixPress.App.Helpers;
#if DEBUG
using Keincheck.Avalonia;
#endif

namespace ApixPress.App;

class Program
{
    // 进程启动时间戳：供「启动→主窗口就绪」耗时统计（卡顿定位用）。
    // 不能写成 static readonly Stopwatch = Stopwatch.StartNew()：无显式静态构造函数时是
    // beforefieldinit 语义，初始化器会推迟到首次访问该字段时才跑，计时恒为 0
    internal static readonly Stopwatch StartupStopwatch = new();

    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static int Main(string[] args)
    {
        StartupStopwatch.Start();
#if DEBUG
        if (args.Contains(Views.Preview.AppearancePreviewWindow.StartupArgument, StringComparer.Ordinal))
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            return 0;
        }
#endif
        // 崩溃日志挂点必须在一切业务逻辑之前：后台线程未处理异常与未观察任务异常
        // 不落盘的话，直接运行（不挂调试器）的闪退将无任何线索可查
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            CrashLog.Write(e.ExceptionObject as Exception, "AppDomain");
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            CrashLog.Write(e.Exception, "UnobservedTask");
            e.SetObserved();
        };

#if APIXPRESS_BUNDLED_NATIVE_LIBRARIES
        PerfLog.Measure("启动·加载原生库", NativeLibraryBundle.Load);
#endif
        App.Services = PerfLog.Measure("启动·DI容器构建", () => ServiceBootstrapper.Build());
        TryInstallPendingUpdateBeforeLaunch();
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    /// <summary>
    /// 二段式自动更新的安装段：上次运行在后台下载并登记的新版本包在这里落地。
    /// 替换脚本等本进程退出后 robocopy 覆盖安装目录并重启新版本，因此脚本启动成功即退出，
    /// 不拉起主窗口（用户感知：双击 exe → 闪退 → 新版本启动）。
    /// 任何异常都回落正常启动，登记保留到下次机会。
    /// </summary>
    private static void TryInstallPendingUpdateBeforeLaunch()
    {
        try
        {
            if (App.Services.GetService(typeof(Services.Interfaces.IApplicationUpdateService))
                is not Services.Interfaces.IApplicationUpdateService updateService)
            {
                return;
            }

            var pending = updateService.TryReadPendingUpdate(AppVersions.ResolveCurrentAppVersion());
            if (pending is null)
            {
                return;
            }

            if (updateService.TryApplyPendingUpdate(pending))
            {
                // 立即退出释放主程序文件锁，让替换脚本马上开始覆盖
                Environment.Exit(0);
            }
        }
        catch (Exception exception)
        {
            CrashLog.Write(exception, "PendingUpdate");
        }
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    // 不用 Avalonia.Desktop（会把 X11/macOS 后端约 4-5MB 带进产物），等价手工装配：
    // UsePlatformDetect 在 Windows 分支就是 UseWin32 + UseSkia + UseHarfBuzz（HarfBuzz 负责文本整形）。
    // 不再注册 Inter 字体（WithInterFont 会把 1.9MB 的 Avalonia.Fonts.Inter 打进产物）：
    // 全部视图均未引用 Inter 字体家族，中文回退系统字体不受影响
    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>()
            .UseWin32()
            .UseSkia()
            .UseHarfBuzz()
            .LogToTrace();
#if DEBUG
        // UI 走查：接入 Keincheck hub（named pipe 客户端），驱动/截图/查询控件树仅 Debug 生效
        builder = builder.UseMcpClient(options =>
        {
            options.AppId = "apixpress";
            options.Log = message => Debug.WriteLine($"[keincheck] {message}");
        });
#endif
        return builder;
    }
}
