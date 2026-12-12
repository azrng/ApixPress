using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using ApixPress.App.Helpers;
using Microsoft.Extensions.DependencyInjection;

namespace ApixPress.App;

public partial class App : Application
{
    public static IServiceProvider Services { get; set; } = null!;

    internal static Theming.AppSkinPalette? AppearancePalette { get; private set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        AppearancePalette = new Theming.AppSkinPalette(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
#if DEBUG
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime preview
            && preview.Args is { } args
            && Array.IndexOf(args, Views.Preview.AppearancePreviewWindow.StartupArgument) is var previewIndex
            && previewIndex >= 0)
        {
            var initialSkin = args.ElementAtOrDefault(previewIndex + 1);
            var showBackgroundSurfaces = args.Contains(Views.Preview.AppearancePreviewWindow.BackgroundSurfacesArgument);
            preview.MainWindow = args.Contains("--workbench-tools")
                ? new Views.Preview.WorkbenchPreviewWindow(this, initialSkin)
                : new Views.Preview.AppearancePreviewWindow(this, initialSkin, showBackgroundSurfaces);
            base.OnFrameworkInitializationCompleted();
            return;
        }
#endif
        // UI 线程异常挂点：绑定回调、输入事件、渲染回调里的异常落盘；
        // 不设 e.Handled=true——状态已损坏时静默继续比带日志退出更危险
        Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            CrashLog.Write(e.Exception, "UIThread");
        };

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var settings = ApixPress.App.Services.Implementations.AppShellSettingsService.LoadFromFileOrDefault(
                ApixPress.App.Services.Implementations.AppShellSettingsService.ResolveDefaultSettingsFilePath());
            AppearancePalette?.Apply(Theming.AppSkins.Resolve(settings.SkinId), settings.AccentTheme);
            desktop.MainWindow = PerfLog.Measure("启动·主窗口构造", () => Services.GetRequiredService<MainWindow>());
            PerfLog.Log("启动·进程到主窗口就绪", Program.StartupStopwatch.ElapsedMilliseconds);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
