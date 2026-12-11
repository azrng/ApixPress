using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;

namespace ApixPress.App.Views.Preview;

internal interface IAppearancePreviewData : IAppShellSettingsService
{
    string RequestUrl { get; }
    string RequestBody { get; }
    string ProjectName { get; }
    bool FailSaving { get; set; }
    bool FailBackground { get; set; }
    Task<string?> ChooseBackgroundAsync();
    Task<string> SendAsync();
    ApiImportPreviewDto CreateImportConflictPreview();
}
