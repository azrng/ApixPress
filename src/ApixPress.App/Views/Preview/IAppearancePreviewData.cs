using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;
using ApixPress.App.ViewModels;
using Avalonia.Media.Imaging;

namespace ApixPress.App.Views.Preview;

internal interface IAppearancePreviewData : IAppShellSettingsService, IProjectHttpSettingsService
{
    string RequestUrl { get; }
    string RequestBody { get; }
    string ProjectName { get; }
    bool FailSaving { get; set; }
    bool FailBackground { get; set; }
    Task<string?> ChooseBackgroundAsync();
    IReadOnlyList<BackgroundPresetOption> BackgroundPresets { get; }
    Task<Bitmap?> LoadBackgroundAsync(string id);
    Task<string> SendAsync();
    ApiImportPreviewDto CreateImportConflictPreview();
    IReadOnlyList<string> AuthScenarios { get; }
    AuthPreviewScenario SelectAuthScenario(int index);
}

internal sealed record AuthPreviewScenario(int? Mode = null, string Credential = "", string KeyName = "",
    string ValidationMessage = "", bool IsSending = false);
