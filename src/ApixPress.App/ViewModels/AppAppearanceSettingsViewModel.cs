using ApixPress.App.Models.DTOs;
using ApixPress.App.Theming;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ApixPress.App.ViewModels;

public sealed partial class AppAppearanceSettingsViewModel : ObservableObject
{
    private readonly Action<AppSkin, string> _apply;
    private readonly Func<AppShellSettingsDto, Task<bool>> _saveAsync;
    private int _saveRevision;
    private bool _updatingSkin;

    internal AppAppearanceSettingsViewModel(
        AppShellSettingsDto settings,
        Action<AppSkin, string> apply,
        Func<AppShellSettingsDto, Task<bool>> saveAsync)
    {
        _apply = apply;
        _saveAsync = saveAsync;
        selectedSkin = AppSkins.Resolve(settings.SkinId);
        selectedAccent = AccentOptions.FirstOrDefault(option =>
            string.Equals(option.Id, settings.AccentTheme, StringComparison.OrdinalIgnoreCase)) ?? AccentOptions[0];
        // 初始化应用外观由启动入口完成。
    }

    internal void Load(AppShellSettingsDto settings)
    {
        _updatingSkin = true;
        SelectedSkin = AppSkins.Resolve(settings.SkinId);
        SelectedAccent = AccentOptions.FirstOrDefault(option =>
            string.Equals(option.Id, settings.AccentTheme, StringComparison.OrdinalIgnoreCase)) ?? AccentOptions[0];
        _updatingSkin = false;
        if (SelectedSkin is { } skin && SelectedAccent is { } accent)
            _apply(skin, accent.Id);
    }

    public IReadOnlyList<AppSkin> Skins => AppSkins.All;

    public BackgroundSettingsViewModel? BackgroundSettings { get; internal set; }

    public IReadOnlyList<AppAccentOption> AccentOptions { get; } =
    [
        new(AppSkins.SkinAccentId, "使用皮肤配色"),
        new("teal", "青色"),
        new("blue", "蓝色"),
        new("purple", "紫色")
    ];

    [ObservableProperty]
    private AppSkin? selectedSkin;

    [ObservableProperty]
    private AppAccentOption? selectedAccent;

    [ObservableProperty]
    private string appearanceSaveStatus = string.Empty;

    [ObservableProperty]
    private bool hasSaveError;

    partial void OnSelectedSkinChanged(AppSkin? value)
    {
        if (value is null || _updatingSkin)
            return;

        _updatingSkin = true;
        SelectedAccent = AccentOptions[0];
        _updatingSkin = false;
        ApplyAndSave();
    }

    partial void OnSelectedAccentChanged(AppAccentOption? value)
    {
        if (!_updatingSkin && value is not null)
            ApplyAndSave();
    }

    private void ApplyAndSave()
    {
        if (SelectedSkin is not { } skin || SelectedAccent is not { } accent)
            return;

        _apply(skin, accent.Id);
        _ = SaveAsync();
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (SelectedSkin is not { } skin || SelectedAccent is not { } accent)
            return;

        var revision = ++_saveRevision;
        HasSaveError = false;
        AppearanceSaveStatus = "正在保存…";
        var saved = await _saveAsync(new AppShellSettingsDto { SkinId = skin.Id, AccentTheme = accent.Id });
        if (revision == _saveRevision)
        {
            HasSaveError = !saved;
            AppearanceSaveStatus = saved ? "已自动保存" : "外观设置未保存";
        }
    }
}
