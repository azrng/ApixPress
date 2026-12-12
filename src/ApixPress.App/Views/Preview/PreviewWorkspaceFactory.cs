using System.Reflection;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;
using ApixPress.App.ViewModels;

namespace ApixPress.App.Views.Preview;

internal static class PreviewWorkspaceFactory
{
    internal static ProjectTabViewModel Create(
        IAppearancePreviewData data, bool isHttpInterface = false, IRequestHistoryService? historyService = null)
    {
        var workspace = new ProjectTabViewModel(
            new ProjectWorkspaceItemViewModel { Id = "preview", Name = data.ProjectName },
            Fake<IRequestExecutionService>(), Fake<IRequestCaseService>(), historyService ?? Fake<IRequestHistoryService>(),
            Fake<ISystemDataService>(), Fake<IProjectWorkspaceService>(), Fake<IEnvironmentVariableService>(),
            Fake<IApiWorkspaceService>(), Fake<IFilePickerService>(), Fake<IAppNotificationService>(),
            Fake<IProjectDataExportService>(), data, Fake<IClipboardService>(),
            Fake<IDialogService>(), _ => Task.CompletedTask);

        if (isHttpInterface)
        {
            workspace.Workspace.OpenHttpInterfaceWorkspaceCommand.Execute(null);
        }
        else
        {
            workspace.Workspace.OpenQuickRequestWorkspaceCommand.Execute(null);
        }

        if (workspace.ActiveWorkspaceTab is { } tab)
        {
            tab.RequestUrl = isHttpInterface ? new Uri(data.RequestUrl).AbsolutePath : data.RequestUrl;
            tab.ConfigTab.SelectedBodyMode = BodyModes.RawJson;
            tab.ConfigTab.SelectedTabIndex = isHttpInterface ? RequestConfigTabViewModel.AuthTabIndex : 2;
            tab.ConfigTab.RequestBody = data.RequestBody;
            tab.ResponseSection.HasResponse = true;
            tab.ResponseSection.ShowPlaceholder = false;
            tab.ResponseSection.StatusText = "200 OK";
            tab.ResponseSection.DurationText = "128 ms";
        }
        return workspace;
    }

    private static T Fake<T>() where T : class => DispatchProxy.Create<T, PreviewServiceProxy>();
}

public class PreviewServiceProxy : DispatchProxy
{
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
        throw new NotSupportedException("预览不调用真实服务。");
}
