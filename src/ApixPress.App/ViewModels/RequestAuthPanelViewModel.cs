using ApixPress.App.Services.Interfaces;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Implementations;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ApixPress.App.ViewModels;

public sealed partial class RequestAuthPanelViewModel : ObservableObject
{
    internal const int Inherit = 0;
    internal const int None = 1;
    internal const int Bearer = 2;
    internal const int Basic = 3;
    internal const int ApiKey = 4;

    private readonly IProjectHttpSettingsService _projectSettings;
    private readonly string _projectId;
    private readonly Dictionary<int, string> _credentials = [];
    private int _inheritanceRequest;
    private int _appliedInheritanceRequest;
    private bool _loadingSnapshot;
    private RequestAuthDto? _unsupportedAuth;

    internal event Action? SavedConfigurationChanged;

    public RequestAuthPanelViewModel(IProjectHttpSettingsService projectSettings, string projectId, Func<Task> openRootAsync, bool isHttpInterface)
    {
        _projectSettings = projectSettings;
        _projectId = projectId;
        OpenRootCommand = new AsyncRelayCommand(openRootAsync);
        selectedMode = isHttpInterface ? Inherit : None;
        RootStatus = "正在读取接口根认证…";
    }

    public IReadOnlyList<string> Modes { get; } = ["继承接口根认证", "无自动认证", "Bearer Token", "Basic Auth", "API Key"];
    public IReadOnlyList<string> Locations { get; } = ["Header", "Query", "Cookie"];
    public IAsyncRelayCommand OpenRootCommand { get; }
    internal long CredentialVersion { get; private set; }
    internal DateTime? InheritedAuthUpdatedAt { get; private set; }
    internal IReadOnlyList<string> InheritedCredentialVariables { get; private set; } = [];
    internal string? InheritedMode { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInherited), nameof(IsBasic), nameof(IsApiKey), nameof(HasCredential),
        nameof(CredentialLabel), nameof(CredentialPlaceholder), nameof(Credential), nameof(HasTemporaryCredential),
        nameof(CanToggleCredentialVisibility))]
    private int selectedMode;

    [ObservableProperty]
    private string basicUsername = string.Empty;

    [ObservableProperty]
    private string apiKeyName = string.Empty;

    [ObservableProperty]
    private int location;

    [ObservableProperty]
    private bool showCredential;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InheritedStatus))]
    private string rootStatus = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InheritedStatus))]
    private int manualAuthorizationRow;

    public string InheritedStatus => ManualAuthorizationRow > 0
        ? $"Headers 第 {ManualAuthorizationRow} 行 Authorization 优先，已覆盖 {RootStatus}"
        : RootStatus;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasApiKeyNameError), nameof(HasCredentialError), nameof(HasModeError))]
    private string validationMessage = string.Empty;

    public bool IsInherited => SelectedMode == Inherit;
    public bool IsBasic => SelectedMode == Basic;
    public bool IsApiKey => SelectedMode == ApiKey;
    public bool HasCredential => SelectedMode is Bearer or Basic or ApiKey;
    public bool CanToggleCredentialVisibility => IsBasic || IsApiKey;
    public bool HasApiKeyNameError => FocusApiKeyName && ValidationMessage.Length > 0;
    public bool HasCredentialError => !FocusApiKeyName && ValidationMessage.Length > 0;
    public bool HasModeError => !HasCredential && ValidationMessage.Length > 0;
    internal bool FocusApiKeyName { get; set; }
    public bool HasTemporaryCredential => HasCredential && Credential.Length > 0
        && RequestAuthResolver.GetVariableReference(Credential) is null;

    public string CredentialLabel => SelectedMode switch { Basic => "密码", ApiKey => "键值", _ => "Token" };
    public string CredentialPlaceholder => SelectedMode switch
    {
        Basic => "输入密码或 {{password}}",
        ApiKey => "输入键值或 {{api_key}}",
        _ => "输入 Token 或 {{access_token}}"
    };

    public string Credential
    {
        get => _credentials.GetValueOrDefault(SelectedMode, string.Empty);
        set
        {
            value ??= string.Empty;
            if (HasCredential && Credential != value)
            {
                var oldReference = RequestAuthResolver.GetVariableReference(Credential);
                CredentialVersion++;
                _credentials[SelectedMode] = value;
                ValidationMessage = string.Empty;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasTemporaryCredential));
                if (oldReference != RequestAuthResolver.GetVariableReference(value))
                    NotifySavedConfigurationChanged();
            }
        }
    }

    partial void OnSelectedModeChanged(int value)
    {
        ShowCredential = false;
        ValidationMessage = string.Empty;
        if (_loadingSnapshot)
            return;
        _unsupportedAuth = null;
        NotifySavedConfigurationChanged();
        if (value == Inherit)
            _ = RefreshInheritanceAsync();
    }

    partial void OnBasicUsernameChanged(string value) => OnFieldChanged();
    partial void OnApiKeyNameChanged(string value) => OnFieldChanged();
    partial void OnLocationChanged(int value) => OnFieldChanged();

    internal void ApplySnapshot(RequestAuthDto? auth, bool isHttpInterface, bool keepTemporaryCredential = false)
    {
        _loadingSnapshot = true;
        try
        {
            var temporary = keepTemporaryCredential && HasTemporaryCredential ? Credential : string.Empty;
            var previousMode = SelectedMode;
            _credentials.Clear();
            _unsupportedAuth = null;
            SelectedMode = auth?.Mode switch
            {
                RequestAuthDto.Inherit => Inherit,
                RequestAuthDto.None => None,
                RequestAuthDto.Bearer => Bearer,
                RequestAuthDto.Basic => Basic,
                RequestAuthDto.ApiKey => ApiKey,
                null => isHttpInterface ? Inherit : None,
                _ => -1
            };
            BasicUsername = auth?.BasicUsername ?? string.Empty;
            ApiKeyName = auth?.ApiKeyName ?? string.Empty;
            Location = auth?.ApiKeyLocation switch { "query" => 1, "cookie" => 2, _ => 0 };
            Credential = auth?.CredentialVariable is { Length: > 0 } name ? $"{{{{{name}}}}}"
                : SelectedMode == previousMode ? temporary : string.Empty;
            ShowCredential = false;
            _unsupportedAuth = SelectedMode < 0 ? auth : null;
            ValidationMessage = _unsupportedAuth is null ? string.Empty : "此请求使用了当前版本不支持的认证方式，请重新选择。";
            OnPropertyChanged(nameof(Credential));
            OnPropertyChanged(nameof(HasTemporaryCredential));
        }
        finally
        {
            _loadingSnapshot = false;
        }
    }

    internal RequestAuthDto BuildSnapshot() => _unsupportedAuth ?? new RequestAuthDto
    {
        Mode = SelectedMode switch
        {
            Inherit => RequestAuthDto.Inherit,
            Bearer => RequestAuthDto.Bearer,
            Basic => RequestAuthDto.Basic,
            ApiKey => RequestAuthDto.ApiKey,
            _ => RequestAuthDto.None
        },
        CredentialVariable = RequestAuthResolver.GetVariableReference(Credential),
        BasicUsername = IsBasic ? BasicUsername : null,
        ApiKeyName = IsApiKey ? ApiKeyName?.Trim() : null,
        ApiKeyLocation = IsApiKey ? Location switch { 1 => "query", 2 => "cookie", _ => "header" } : null
    };

    private void OnFieldChanged()
    {
        ValidationMessage = string.Empty;
        NotifySavedConfigurationChanged();
    }

    private void NotifySavedConfigurationChanged()
    {
        if (!_loadingSnapshot)
            SavedConfigurationChanged?.Invoke();
    }

    internal async Task RefreshInheritanceAsync()
    {
        var request = ++_inheritanceRequest;
        // 读取中保留上一次已确认的版本。清空版本会让编辑器误判请求发生了变化。
        RootStatus = "正在读取接口根认证…";
        try
        {
            await ReadRootAsync(request, CancellationToken.None);
        }
        catch (Exception)
        {
            if (request == _inheritanceRequest)
                RootStatus = "无法读取接口根认证，请查看根配置。";
        }
    }

    // 发送时沿用请求的取消令牌，由发送流程负责错误和取消提示。
    internal Task<ProjectHttpAuthSettingsDto> ReadRootAsync(CancellationToken cancellationToken) =>
        ReadRootAsync(++_inheritanceRequest, cancellationToken);

    private async Task<ProjectHttpAuthSettingsDto> ReadRootAsync(int request, CancellationToken cancellationToken)
    {
        var settings = await _projectSettings.GetAuthSettingsAsync(_projectId, cancellationToken);
        // 发送与切换视图可以同时读取，迟到的旧结果不能覆盖已生效的新配置。
        if (request > _appliedInheritanceRequest)
        {
            _appliedInheritanceRequest = request;
            InheritedAuthUpdatedAt = settings.UpdatedAt;
            InheritedMode = settings.IsBearerEnabled ? RequestAuthDto.Bearer : settings.IsBasicEnabled ? RequestAuthDto.Basic : null;
            // 示例只需要根凭据引用的变量名。
            var secret = settings.IsBearerEnabled ? settings.BearerToken : settings.IsBasicEnabled ? settings.BasicPassword : "";
            InheritedCredentialVariables = RequestExecutionService.VariableRegex().Matches(secret ?? "")
                .Select(match => match.Groups[1].Value).ToArray();
            RootStatus = InheritedMode switch
            {
                RequestAuthDto.Bearer => "接口根 · Bearer Token",
                RequestAuthDto.Basic => "接口根 · Basic Auth",
                _ => "接口根未配置认证"
            };
            OnPropertyChanged(nameof(InheritedMode));
        }
        return settings;
    }
}
