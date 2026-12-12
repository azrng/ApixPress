using ApixPress.App.Services.Interfaces;
using ApixPress.App.ViewModels;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ApixPress.App.Views.Preview;

internal sealed partial class EnvironmentPreviewViewModel : ObservableObject
{
    internal EnvironmentPreviewViewModel(IClipboardService clipboardService, Func<bool> failSaving)
    {
        Manager = new EnvironmentManagerViewModel(
            new EnvironmentPanelViewModel(new FakeEnvironmentPreviewService(failSaving)), clipboardService);
    }

    public EnvironmentManagerViewModel Manager { get; }

    [ObservableProperty]
    private string requestResult = string.Empty;

    internal Task LoadAsync() => Manager.LoadAsync(FakeEnvironmentPreviewService.ProjectId);

    [RelayCommand]
    private void SimulateRequest()
    {
        var environment = Manager.Panel.GetSelectedEnvironmentDto();
        if (environment is null)
        {
            RequestResult = "请选择当前请求环境。";
            return;
        }

        if (!Uri.TryCreate(environment.BaseUrl, UriKind.Absolute, out var baseUri) || baseUri.Scheme is not ("http" or "https"))
        {
            RequestResult = $"「{environment.Name}」需要有效的前置 URL。";
            return;
        }

        var hasToken = environment.ExecutionVariables?.Any(variable => variable.IsEnabled
            && variable.Key.Equals("access_token", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(variable.Value)) == true;
        var auth = hasToken ? $"Bearer 从「{environment.Name}」读取" : "缺少已启用的 access_token";
        RequestResult = $"上次模拟 · GET {environment.BaseUrl.TrimEnd('/')}/users\nAuth · {auth}";
    }
}
