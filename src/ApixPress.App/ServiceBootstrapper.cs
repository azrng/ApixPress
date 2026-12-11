using System.Reflection;
using ApixPress.App.Data.Context;
using ApixPress.App.Helpers;
using ApixPress.App.Repositories.Implementations;
using ApixPress.App.Repositories.Interfaces;
using ApixPress.App.Services.Implementations;
using ApixPress.App.Services.Interfaces;
using ApixPress.App.ViewModels;
using Azrng.Core.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ApixPress.App;

public static class ServiceBootstrapper
{
    internal static void RegisterBusinessServices(IServiceCollection services)
    {
        services.AddSingleton<DatabaseInitializer>();
        services.AddSingleton<IDbConnectionFactory, SqliteConnectionFactory>();
        services.AddTransient<IApiDocumentRepository, ApiDocumentRepository>();
        services.AddTransient<IEnvironmentVariableRepository, EnvironmentVariableRepository>();
        services.AddTransient<IProjectEnvironmentRepository, ProjectEnvironmentRepository>();
        services.AddTransient<IProjectExportSettingsRepository, ProjectExportSettingsRepository>();
        services.AddTransient<IProjectHttpSettingsRepository, ProjectHttpSettingsRepository>();
        services.AddTransient<IProjectWorkspaceRepository, ProjectWorkspaceRepository>();
        services.AddTransient<IRequestCaseDeliveryRepository, RequestCaseDeliveryRepository>();
        services.AddTransient<IRequestCaseRepository, RequestCaseRepository>();
        services.AddTransient<IRequestHistoryRepository, RequestHistoryRepository>();
        services.AddTransient<ISystemDataRepository, SystemDataRepository>();
        services.AddSingleton<IAccentPaletteService, AccentPaletteService>();
        services.AddTransient<IApiWorkspaceService, ApiWorkspaceService>();
        services.AddSingleton<IApplicationRestartService, ApplicationRestartService>();
        services.AddSingleton<IApplicationUpdateService, ApplicationUpdateService>();
        services.AddSingleton<IAppNotificationService, AppNotificationService>();
        services.AddSingleton<IAppShellSettingsService, AppShellSettingsService>();
        services.AddSingleton<IAutoSyncService, AutoSyncService>();
        services.AddSingleton<IClipboardService, ClipboardService>();
        services.AddTransient<IEnvironmentVariableService, EnvironmentVariableService>();
        services.AddSingleton<IFeedbackReportService, FeedbackReportService>();
        services.AddTransient<IFilePickerService, FilePickerService>();
        services.AddTransient<IProjectDataExportService, ProjectDataExportService>();
        services.AddTransient<IProjectDataHtmlRenderer, ProjectDataHtmlRenderer>();
        services.AddTransient<IProjectDataMarkdownRenderer, ProjectDataMarkdownRenderer>();
        services.AddTransient<IProjectHttpSettingsService, ProjectHttpSettingsService>();
        services.AddTransient<IProjectWorkspaceService, ProjectWorkspaceService>();
        services.AddTransient<IRequestCaseService, RequestCaseService>();
        services.AddTransient<IRequestExecutionService, RequestExecutionService>();
        services.AddSingleton<IRequestHistoryRetentionService, RequestHistoryRetentionService>();
        services.AddTransient<IRequestHistoryService, RequestHistoryService>();
        services.AddSingleton<ISyncService, SyncService>();
        services.AddTransient<ISystemDataService, SystemDataService>();
        services.AddSingleton<IWindowHostService, WindowHostService>();
    }

    public static IServiceProvider Build()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonStream(EmbeddedResourceReader.OpenRequiredStream(assembly, "appsettings.json"))
            .AddJsonFile("appsettings.json", optional: true, reloadOnChange: true)
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.ConfigureDefaultJson(options => options.PrependJsonSerializerContext(AppPersistedJsonSerializerContext.Default));
        RegisterBusinessServices(services);
        services.AddSingleton<MainWindowViewModel>();
        services.AddSingleton<DatabaseInitializer>();
        services.AddTransient<MainWindow>();
        services.AddSingleton<IWindowHostService, Services.Implementations.WindowHostService>();
        services.AddSingleton<IDialogService, Services.Implementations.DialogService>();

        var serviceProvider = services.BuildServiceProvider();
        return serviceProvider;
    }
}
