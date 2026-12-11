using System.Net;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Implementations;
using ApixPress.App.Services.Interfaces;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ApixPress.App.ViewModels;

public sealed record RequestProxyModeOption(string Id, string DisplayName);

public sealed partial class RequestProxySettingsViewModel : ObservableObject
{
    private static readonly IReadOnlyList<RequestProxyModeOption> ModeOptions = Array.AsReadOnly<RequestProxyModeOption>(
    [
        new(AppShellSettingsDto.ProxySystem, "跟随系统"),
        new(AppShellSettingsDto.ProxyDirect, "直连"),
        new(AppShellSettingsDto.ProxyManual, "手动代理")
    ]);

    private readonly IAppShellSettingsService _settingsService;

    internal RequestProxySettingsViewModel(IAppShellSettingsService settingsService)
    {
        _settingsService = settingsService;
    }

    public IReadOnlyList<RequestProxyModeOption> Modes => ModeOptions;

    public bool IsManual => SelectedMode?.Id == AppShellSettingsDto.ProxyManual;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsManual))]
    private RequestProxyModeOption? selectedMode = ModeOptions[0];

    [ObservableProperty]
    private string? address = string.Empty;

    [ObservableProperty]
    private bool bypassLocal = true;

    [ObservableProperty]
    private string? testUrl = string.Empty;

    [ObservableProperty]
    private bool isBusy;

    [ObservableProperty]
    private string saveStatus = string.Empty;

    [ObservableProperty]
    private string connectionStatus = string.Empty;

    internal void Load(AppShellSettingsDto settings)
    {
        SelectedMode = Modes.FirstOrDefault(mode => mode.Id == settings.RequestProxyMode) ?? Modes[0];
        Address = settings.RequestProxyAddress;
        BypassLocal = settings.RequestProxyBypassLocal;
    }

    partial void OnSelectedModeChanged(RequestProxyModeOption? value) => ClearStatuses();

    partial void OnAddressChanged(string? value) => ClearStatuses();

    partial void OnBypassLocalChanged(bool value) => ClearStatuses();

    partial void OnTestUrlChanged(string? value) => ConnectionStatus = string.Empty;

    private void ClearStatuses()
    {
        SaveStatus = string.Empty;
        ConnectionStatus = string.Empty;
    }

    /// <summary>保存代理配置，供后续调试请求与远程导入使用。</summary>
    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsBusy || SelectedMode is not { } mode)
            return;

        if (!RequestProxyOptions.TryCreate(mode.Id, Address, BypassLocal, out var options))
        {
            SaveStatus = "请输入有效的 HTTP 或 SOCKS5 代理地址。";
            return;
        }

        IsBusy = true;
        try
        {
            var bypassLocal = BypassLocal;
            var saved = await _settingsService.UpdateAsync(current => current with
            {
                RequestProxyMode = mode.Id,
                RequestProxyAddress = options.Address?.AbsoluteUri ?? current.RequestProxyAddress,
                RequestProxyBypassLocal = bypassLocal
            }, CancellationToken.None);
            if (saved.IsSuccess && options.Address is not null)
                Address = options.Address.AbsoluteUri.TrimEnd('/');
            SaveStatus = saved.IsSuccess ? "代理设置已保存。" : "代理设置保存失败，请重试。";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>用当前表单里的代理方式向指定地址发送一次 GET 请求。</summary>
    [RelayCommand]
    private async Task TestConnectionAsync()
    {
        if (IsBusy || SelectedMode is not { } mode)
            return;

        if (!RequestProxyOptions.TryCreate(mode.Id, Address, BypassLocal, out var options))
        {
            ConnectionStatus = "请输入有效的 HTTP 或 SOCKS5 代理地址。";
            return;
        }

        if (!Uri.TryCreate(TestUrl?.Trim(), UriKind.Absolute, out var destination)
            || destination.Scheme is not ("http" or "https") || destination.Host.Length == 0
            || destination.UserInfo.Length > 0)
        {
            ConnectionStatus = "请输入以 http:// 或 https:// 开头的测试地址。";
            return;
        }

        IsBusy = true;
        ConnectionStatus = "正在测试连接…";
        try
        {
            var settings = await _settingsService.LoadAsync(CancellationToken.None);
            var status = await options.TestConnectionAsync(destination, settings.Data?.ValidateSslCertificate ?? true);
            ConnectionStatus = status == HttpStatusCode.ProxyAuthenticationRequired
                ? "代理要求身份验证（HTTP 407）。"
                : $"已收到 HTTP {(int)status} 响应。";
        }
        catch (OperationCanceledException)
        {
            ConnectionStatus = "连接测试超时。";
        }
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.ProxyAuthenticationRequired)
        {
            ConnectionStatus = "代理要求身份验证（HTTP 407）。";
        }
        catch (HttpRequestException)
        {
            ConnectionStatus = "连接失败，请检查代理和测试地址。";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
