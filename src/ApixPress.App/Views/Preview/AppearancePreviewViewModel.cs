using ApixPress.App.Models.DTOs;
using ApixPress.App.Theming;
using ApixPress.App.ViewModels;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ApixPress.App.Views.Preview;

internal sealed partial class AppearancePreviewViewModel : ObservableObject
{
    private readonly IAppearancePreviewData _data;

    internal AppearancePreviewViewModel(IAppearancePreviewData data, AppSkinPalette palette)
    {
        _data = data;
        requestUrl = data.RequestUrl;
        requestBody = data.RequestBody;
        var settings = data.LoadAsync(CancellationToken.None).GetAwaiter().GetResult().Data ?? new AppShellSettingsDto();
        Appearance = new AppAppearanceSettingsViewModel(settings, palette.Apply, async preference =>
            (await data.SaveAsync(preference, CancellationToken.None)).IsSuccess);
        Appearance.BackgroundSettings = new BackgroundSettingsViewModel(data.ChooseBackgroundAsync);
        Appearance.Load(settings);
        Project = PreviewWorkspaceFactory.Create(data);
    }

    public AppAppearanceSettingsViewModel Appearance { get; }
    public ProjectTabViewModel Project { get; }
    public string ProjectName => _data.ProjectName;
    public string ResponseStatus => IsSending ? "请求发送中…" : HasResponse ? "200 OK   ·   128 ms" : "暂无响应";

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

    internal ImportOverwriteConfirmDialogViewModel CreateImportConflictDialog()
    {
        Project.Import.PendingImportPreview = _data.CreateImportConflictPreview();
        Project.Import.ChooseOverwriteImportCommand.Execute(null);
        return new ImportOverwriteConfirmDialogViewModel(Project.Import);
    }
}
