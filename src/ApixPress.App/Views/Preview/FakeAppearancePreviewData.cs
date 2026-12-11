using ApixPress.App.Models.DTOs;
using Azrng.Core.Results;

namespace ApixPress.App.Views.Preview;

internal sealed class FakeAppearancePreviewData : IAppearancePreviewData
{
    private AppShellSettingsDto _settings;

    internal FakeAppearancePreviewData(string? skinId)
    {
        _settings = new AppShellSettingsDto { SkinId = skinId ?? "classic-dark", AccentTheme = "skin-default" };
    }

    public string RequestUrl => "https://api.example.test/users";
    public string RequestBody => """
        {
          "name": "Lin",
          "active": true
        }
        """;
    public string ProjectName => "示例项目";
    public bool FailSaving { get; set; }
    public bool FailBackground { get; set; }

    public async Task<string?> ChooseBackgroundAsync()
    {
        await Task.Delay(700);
        if (FailBackground) throw new InvalidDataException("模拟图片读取失败。");
        return "deepseek-workbench.png";
    }

    public Task<IResultModel<AppShellSettingsDto>> LoadAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IResultModel<AppShellSettingsDto>>(ResultModel<AppShellSettingsDto>.Success(_settings));

    public async Task<IResultModel<AppShellSettingsDto>> SaveAsync(
        AppShellSettingsDto settings, CancellationToken cancellationToken)
    {
        var failure = FailSaving;
        await Task.Delay(350, cancellationToken);
        if (failure)
            return ResultModel<AppShellSettingsDto>.Failure("模拟设置写入失败。", "preview_save_failed");

        _settings = settings;
        return ResultModel<AppShellSettingsDto>.Success(_settings);
    }

    public Task<IResultModel<AppShellSettingsDto>> UpdateAsync(
        Func<AppShellSettingsDto, AppShellSettingsDto> update, CancellationToken cancellationToken) =>
        SaveAsync(update(_settings), cancellationToken);

    public async Task<string> SendAsync()
    {
        await Task.Delay(700);
        return """
            {
              "users": [
                {
                  "id": 42,
                  "name": "Lin",
                  "email": "lin@example.test",
                  "active": true
                }
              ],
              "total": 1,
              "durationMs": 128
            }
            """;
    }

    public ApiImportPreviewDto CreateImportConflictPreview()
    {
        const string document = "示例项目 API";
        const int conflictCount = 206;
        const int newCount = 12;
        string[] methods = ["GET", "POST", "PUT", "DELETE", "PATCH"];
        string[] resources = ["orders", "payments", "products", "customers", "addresses"];
        return new ApiImportPreviewDto
        {
            DocumentName = document,
            ConflictCount = conflictCount,
            NewEndpointCount = newCount,
            TotalEndpointCount = conflictCount + newCount,
            ConflictItems = Enumerable.Range(1, conflictCount)
                .Select(number => new ApiImportConflictDto
                {
                    Method = methods[(number - 1) % methods.Length],
                    Path = $"/api/v1/{resources[(number - 1) % resources.Length]}/{number}/{{id}}",
                    ExistingDocumentName = document
                })
                .ToList()
        };
    }
}
