using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Implementations;
using ApixPress.App.ViewModels;
using Avalonia.Media.Imaging;
using Azrng.Core.Results;

namespace ApixPress.App.Views.Preview;

internal sealed class FakeAppearancePreviewData : IAppearancePreviewData
{
    private AppShellSettingsDto _settings;
    private readonly BackgroundImageStore _backgroundStore = new();
    private ProjectHttpAuthSettingsDto _rootAuth = new()
    {
        ProjectId = "preview",
        AuthMode = ProjectHttpAuthSettingsDto.ModeBearer,
        BearerToken = "{{access_token}}"
    };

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
    public IReadOnlyList<BackgroundPresetOption> BackgroundPresets => BackgroundImageStore.Presets;

    public async Task<Bitmap?> LoadBackgroundAsync(string id) => await _backgroundStore.LoadAsync(id);

    public IReadOnlyList<string> AuthScenarios { get; } =
        ["接口根已配置", "接口根未配置", "缺少环境变量", "Header 冲突", "发送中"];

    public AuthPreviewScenario SelectAuthScenario(int index)
    {
        if (index is 0 or 1)
        {
            _rootAuth = new ProjectHttpAuthSettingsDto
            {
                ProjectId = "preview",
                AuthMode = index == 0 ? ProjectHttpAuthSettingsDto.ModeBearer : ProjectHttpAuthSettingsDto.ModeNone,
                BearerToken = index == 0 ? "{{access_token}}" : string.Empty
            };
        }

        return index switch
        {
            0 or 1 => new AuthPreviewScenario(RequestAuthPanelViewModel.Inherit),
            2 => new AuthPreviewScenario(RequestAuthPanelViewModel.Bearer, "{{access_token}}",
                ValidationMessage: "当前环境缺少变量 access_token。"),
            3 => new AuthPreviewScenario(RequestAuthPanelViewModel.ApiKey, "{{api_key}}", "X-API-Key",
                "Headers 已启用 X-API-Key。请停用或改名。"),
            4 => new AuthPreviewScenario(IsSending: true),
            _ => new AuthPreviewScenario()
        };
    }

    public async Task<ProjectHttpAuthSettingsDto> GetAuthSettingsAsync(string projectId, CancellationToken cancellationToken)
    {
        var settings = _rootAuth;
        await Task.Delay(450, cancellationToken);
        return settings;
    }

    public Task<IResultModel<ProjectHttpAuthSettingsDto>> SaveAuthSettingsAsync(
        ProjectHttpAuthSettingsDto settings, CancellationToken cancellationToken)
    {
        _rootAuth = settings;
        return Task.FromResult<IResultModel<ProjectHttpAuthSettingsDto>>(ResultModel<ProjectHttpAuthSettingsDto>.Success(settings));
    }

    public async Task<string?> ChooseBackgroundAsync()
    {
        await Task.Delay(700);
        if (FailBackground) throw new InvalidDataException("模拟图片读取失败。");
        return BackgroundImageStore.PresetId;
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
