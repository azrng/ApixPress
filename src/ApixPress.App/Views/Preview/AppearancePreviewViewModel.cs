using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;
using ApixPress.App.Theming;
using ApixPress.App.ViewModels;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ApixPress.App.Views.Preview;

internal sealed partial class AppearancePreviewViewModel : ObservableObject
{
    private readonly IAppearancePreviewData _data;
    private readonly RequestWorkspaceTabViewModel _quickRequestTab;
    private readonly RequestWorkspaceTabViewModel _interfaceRequestTab;

    internal AppearancePreviewViewModel(IAppearancePreviewData data, AppSkinPalette palette, IClipboardService clipboard)
    {
        _data = data;
        requestUrl = data.RequestUrl;
        requestBody = data.RequestBody;
        var settings = data.LoadAsync(CancellationToken.None).GetAwaiter().GetResult().Data ?? new AppShellSettingsDto();
        Appearance = new AppAppearanceSettingsViewModel(settings, palette.Apply, async preference =>
            (await data.SaveAsync(preference, CancellationToken.None)).IsSuccess);
        Appearance.BackgroundSettings = new BackgroundSettingsViewModel(data.ChooseBackgroundAsync,
            data.LoadBackgroundAsync, presets: data.BackgroundPresets);
        Appearance.Load(settings);
        Project = PreviewWorkspaceFactory.Create(data);
        HttpProject = PreviewWorkspaceFactory.Create(data, isHttpInterface: true);
        HistoryProject = PreviewWorkspaceFactory.Create(data, historyService: new FakePreviewRequestHistoryService(data));
        HistoryProject.HistoryPanel.SetProjectContext(HistoryProject.Project.Id);
        HistoryProject.Shell.SelectRequestHistorySection();
        EnvironmentPreview = new EnvironmentPreviewViewModel(clipboard, () => FailSaving);
        _quickRequestTab = Project.ActiveWorkspaceTab!;
        _interfaceRequestTab = HttpProject.ActiveWorkspaceTab!;
    }

    public AppAppearanceSettingsViewModel Appearance { get; }
    public EnvironmentPreviewViewModel EnvironmentPreview { get; }
    public ProjectTabViewModel Project { get; }
    public ProjectTabViewModel HttpProject { get; }
    public ProjectTabViewModel HistoryProject { get; }
    public ProjectTabViewModel AuthProject => AuthWorkbenchIndex == 0 ? Project : HttpProject;
    public IReadOnlyList<string> AuthScenarios => _data.AuthScenarios;
    public string ProjectName => _data.ProjectName;
    public string ResponseStatus => IsSending ? "请求发送中…" : HasResponse ? "200 OK   ·   128 ms" : "暂无响应";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AuthProject))]
    private int authWorkbenchIndex;

    [ObservableProperty]
    private int authScenarioIndex;

    partial void OnAuthWorkbenchIndexChanged(int value) => RefreshAuthInheritance();

    [ObservableProperty]
    private string requestUrl;

    [ObservableProperty]
    private string requestBody;

    [ObservableProperty]
    private string? responseBody;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResponseStatus))]
    private bool hasResponse;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResponseStatus))]
    private bool isSending;

    [ObservableProperty]
    private bool showEmptyHome;

    [ObservableProperty]
    private bool failSaving;

    [ObservableProperty]
    private bool failBackground;

    [ObservableProperty]
    private string? importError;

    partial void OnFailSavingChanged(bool value) => _data.FailSaving = value;
    partial void OnFailBackgroundChanged(bool value) => _data.FailBackground = value;

    [RelayCommand]
    private async Task SendAsync()
    {
        IsSending = true;
        ResponseBody = await _data.SendAsync();
        Project.ResponseSection.BodyText = ResponseBody;
        HasResponse = true;
        IsSending = false;
    }

    [RelayCommand]
    private void PreviewImport() => ImportError = "无法读取所选文件，请选择有效的 OpenAPI 文档。";

    [RelayCommand]
    private async Task ShowAuthScenarioAsync()
    {
        var scenario = _data.SelectAuthScenario(AuthScenarioIndex);
        ReturnFromRootAuth();
        var tab = AuthProject.ActiveWorkspaceTab!;
        var auth = tab.ConfigTab.AuthPanel!;
        tab.ConfigTab.SelectedTabIndex = RequestConfigTabViewModel.AuthTabIndex;
        auth.ValidationMessage = string.Empty;
        if (scenario.Mode is { } mode)
        {
            var refreshCurrentMode = mode == RequestAuthPanelViewModel.Inherit && auth.IsInherited;
            auth.SelectedMode = mode;
            auth.ResetCredentialVisibility();
            auth.Credential = scenario.Credential;
            if (mode == RequestAuthPanelViewModel.ApiKey)
            {
                auth.Location = 0;
                auth.ApiKeyName = scenario.KeyName;
            }
            auth.FocusApiKeyName = mode == RequestAuthPanelViewModel.ApiKey && scenario.ValidationMessage.Length > 0;
            auth.ValidationMessage = scenario.ValidationMessage;
            if (refreshCurrentMode)
            {
                await auth.RefreshInheritanceAsync();
            }
        }

        if (scenario.IsSending)
        {
            tab.ResponseSection.BeginLoading();
            try
            {
                await _data.SendAsync();
            }
            finally
            {
                tab.ResponseSection.EndLoading();
            }
        }
    }

    [RelayCommand]
    private void ReturnFromRootAuth()
    {
        if (AuthProject.IsInterfaceRootWorkspaceActive)
        {
            AuthProject.Workspace.ActivateWorkspaceTab(AuthWorkbenchIndex == 0 ? _quickRequestTab : _interfaceRequestTab);
            RefreshAuthInheritance();
        }
    }

    private void RefreshAuthInheritance()
    {
        if (AuthProject.ConfigTab.AuthPanel is { IsInherited: true } auth)
        {
            _ = auth.RefreshInheritanceAsync();
        }
    }

    internal ImportOverwriteConfirmDialogViewModel CreateImportConflictDialog()
    {
        Project.Import.PendingImportPreview = _data.CreateImportConflictPreview();
        Project.Import.ChooseOverwriteImportCommand.Execute(null);
        return new ImportOverwriteConfirmDialogViewModel(Project.Import);
    }
}
