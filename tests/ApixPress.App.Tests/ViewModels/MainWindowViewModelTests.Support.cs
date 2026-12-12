using FakeAppNotificationService = ApixPress.App.Tests.ViewModels.ViewModelSharedTestDoubles.FakeAppNotificationService;
using FakeEnvironmentVariableService = ApixPress.App.Tests.ViewModels.ViewModelSharedTestDoubles.FakeEnvironmentVariableService;
using FakeFilePickerService = ApixPress.App.Tests.ViewModels.ViewModelSharedTestDoubles.FakeFilePickerService;
using FakeRequestCaseService = ApixPress.App.Tests.ViewModels.ViewModelSharedTestDoubles.FakeRequestCaseService;
using FakeRequestExecutionService = ApixPress.App.Tests.ViewModels.ViewModelSharedTestDoubles.FakeRequestExecutionService;
using FakeRequestHistoryService = ApixPress.App.Tests.ViewModels.ViewModelSharedTestDoubles.FakeRequestHistoryService;
using FakeProjectDataExportService = ApixPress.App.Tests.ViewModels.ViewModelSharedTestDoubles.FakeProjectDataExportService;
using FakeProjectHttpSettingsService = ApixPress.App.Tests.ViewModels.ViewModelSharedTestDoubles.FakeProjectHttpSettingsService;
using FakeApplicationRestartService = ApixPress.App.Tests.ViewModels.ViewModelSharedTestDoubles.FakeApplicationRestartService;
using FakeSystemDataService = ApixPress.App.Tests.ViewModels.ViewModelSharedTestDoubles.FakeSystemDataService;
using Avalonia.Controls;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;
using ApixPress.App.ViewModels;
using Azrng.Core.Results;

namespace ApixPress.App.Tests.ViewModels;

public sealed partial class MainWindowViewModelTests
{
    private static MainWindowViewModel CreateViewModel(
        FakeProjectWorkspaceService? projectWorkspaceService = null,
        FakeAppShellSettingsService? shellSettingsService = null,
        FakeApplicationUpdateService? applicationUpdateService = null,
        IRequestCaseService? requestCaseService = null,
        IRequestHistoryService? requestHistoryService = null,
        ISystemDataService? systemDataService = null,
        IApplicationRestartService? applicationRestartService = null,
        IEnvironmentVariableService? environmentVariableService = null,
        IApiWorkspaceService? apiWorkspaceService = null,
        FakeAppNotificationService? appNotificationService = null,
        ViewModelSharedTestDoubles.FakeDialogService? dialogService = null,
        ViewModelSharedTestDoubles.FakeFeedbackReportService? feedbackReportService = null,
        FakeFilePickerService? filePickerService = null,
        ViewModelSharedTestDoubles.FakeClipboardService? clipboardService = null)
    {
        return new MainWindowViewModel(
            new FakeRequestExecutionService(),
            requestCaseService ?? new FakeRequestCaseService(),
            requestHistoryService ?? new FakeRequestHistoryService(),
            systemDataService ?? new FakeSystemDataService(),
            new ViewModelSharedTestDoubles.FakeAccentPaletteService(),
            environmentVariableService ?? new FakeEnvironmentVariableService(),
            projectWorkspaceService ?? new FakeProjectWorkspaceService(),
            shellSettingsService ?? new FakeAppShellSettingsService(),
            applicationUpdateService ?? new FakeApplicationUpdateService(),
            applicationRestartService ?? new FakeApplicationRestartService(),
            apiWorkspaceService ?? new FakeApiWorkspaceService(),
            filePickerService ?? new FakeFilePickerService(),
            appNotificationService ?? new FakeAppNotificationService(),
            new FakeProjectDataExportService(),
            new FakeProjectHttpSettingsService(),
            clipboardService ?? new ViewModelSharedTestDoubles.FakeClipboardService(),
            feedbackReportService ?? new ViewModelSharedTestDoubles.FakeFeedbackReportService(),
            new ViewModelSharedTestDoubles.FakeSyncService(),
            new FakeWindowHostService(),
            dialogService ?? new ViewModelSharedTestDoubles.FakeDialogService());
    }

    private sealed class FakeProjectWorkspaceService : IProjectWorkspaceService
    {
        private readonly List<ProjectWorkspaceDto> _projects = [];

        public void SeedProjects(IEnumerable<(string Id, string Name, string Description, bool IsDefault)> projects)
        {
            _projects.Clear();
            _projects.AddRange(projects.Select(project => new ProjectWorkspaceDto
            {
                Id = project.Id,
                Name = project.Name,
                Description = project.Description,
                IsDefault = project.IsDefault
            }));
        }

        public void RemoveProject(string projectId)
        {
            _projects.RemoveAll(item => string.Equals(item.Id, projectId, StringComparison.OrdinalIgnoreCase));
        }

        public Task<IReadOnlyList<ProjectWorkspaceDto>> GetProjectsAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyList<ProjectWorkspaceDto>>(_projects
                .Select(project => CloneProject(project))
                .ToList());
        }

        public Task<ProjectWorkspaceDto?> GetStartupProjectAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult<ProjectWorkspaceDto?>(_projects.FirstOrDefault(item => item.IsDefault) is { } project
                ? CloneProject(project)
                : null);
        }

        public Task<IResultModel<ProjectWorkspaceDto>> SaveAsync(ProjectWorkspaceDto project, CancellationToken cancellationToken)
        {
            var saved = new ProjectWorkspaceDto
            {
                Id = string.IsNullOrWhiteSpace(project.Id) ? Guid.NewGuid().ToString("N") : project.Id,
                Name = project.Name,
                Description = project.Description,
                IsDefault = project.IsDefault,
                CreatedAt = project.CreatedAt,
                UpdatedAt = project.UpdatedAt
            };

            _projects.RemoveAll(item => string.Equals(item.Id, saved.Id, StringComparison.OrdinalIgnoreCase));
            _projects.Add(saved);
            return Task.FromResult<IResultModel<ProjectWorkspaceDto>>(ResultModel<ProjectWorkspaceDto>.Success(CloneProject(saved)));
        }

        public Task<IResultModel<ProjectWorkspaceDto>> SetDefaultAsync(string projectId, CancellationToken cancellationToken)
        {
            var updatedProjects = _projects
                .Select(project => new ProjectWorkspaceDto
                {
                    Id = project.Id,
                    Name = project.Name,
                    Description = project.Description,
                    IsDefault = string.Equals(project.Id, projectId, StringComparison.OrdinalIgnoreCase),
                    CreatedAt = project.CreatedAt,
                    UpdatedAt = project.UpdatedAt
                })
                .ToList();
            _projects.Clear();
            _projects.AddRange(updatedProjects);
            var selected = _projects.FirstOrDefault(item => item.IsDefault);

            return Task.FromResult<IResultModel<ProjectWorkspaceDto>>(selected is null
                ? ResultModel<ProjectWorkspaceDto>.Failure("项目不存在")
                : ResultModel<ProjectWorkspaceDto>.Success(CloneProject(selected)));
        }

        public Task<IResultModel<bool>> SetProjectOrderAsync(IReadOnlyList<string> projectIds, CancellationToken cancellationToken)
        {
            return Task.FromResult<IResultModel<bool>>(ResultModel<bool>.Success(true));
        }

        public Task<IResultModel<bool>> DeleteAsync(string projectId, CancellationToken cancellationToken)
        {
            RemoveProject(projectId);
            return Task.FromResult<IResultModel<bool>>(ResultModel<bool>.Success(true));
        }

        private static ProjectWorkspaceDto CloneProject(ProjectWorkspaceDto project)
        {
            return new ProjectWorkspaceDto
            {
                Id = project.Id,
                Name = project.Name,
                Description = project.Description,
                IsDefault = project.IsDefault,
                CreatedAt = project.CreatedAt,
                UpdatedAt = project.UpdatedAt
            };
        }
    }

    private sealed class FakeAppShellSettingsService : IAppShellSettingsService
    {
        public AppShellSettingsDto CurrentSettings { get; set; } = new()
        {
            EnableUpdateReminder = false
        };

        public Task<IResultModel<AppShellSettingsDto>> LoadAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult<IResultModel<AppShellSettingsDto>>(ResultModel<AppShellSettingsDto>.Success(CloneSettings(CurrentSettings)));
        }

        public Task<IResultModel<AppShellSettingsDto>> SaveAsync(AppShellSettingsDto settings, CancellationToken cancellationToken)
        {
            CurrentSettings = CloneSettings(settings);
            return Task.FromResult<IResultModel<AppShellSettingsDto>>(ResultModel<AppShellSettingsDto>.Success(CloneSettings(CurrentSettings)));
        }

        public Task<IResultModel<AppShellSettingsDto>> UpdateAsync(
            Func<AppShellSettingsDto, AppShellSettingsDto> update, CancellationToken cancellationToken) =>
            SaveAsync(update(CurrentSettings), cancellationToken);

        private static AppShellSettingsDto CloneSettings(AppShellSettingsDto settings)
        {
            return new AppShellSettingsDto
            {
                StorageDirectoryPath = settings.StorageDirectoryPath,
                RequestTimeoutMilliseconds = settings.RequestTimeoutMilliseconds,
                ValidateSslCertificate = settings.ValidateSslCertificate,
                AutoFollowRedirects = settings.AutoFollowRedirects,
                SendNoCacheHeader = settings.SendNoCacheHeader,
                EnableVerboseLogging = settings.EnableVerboseLogging,
                EnableUpdateReminder = settings.EnableUpdateReminder,
                SkinId = settings.SkinId,
                BackgroundImageFileName = settings.BackgroundImageFileName,
                BackgroundOverlayPercent = settings.BackgroundOverlayPercent,
                BackgroundOnAdditionalPages = settings.BackgroundOnAdditionalPages,
                AccentTheme = settings.AccentTheme,
                FeedbackMaskNames = settings.FeedbackMaskNames,
                FeedbackIncludeLogs = settings.FeedbackIncludeLogs
            };
        }
    }

    private sealed class FakeApiWorkspaceService : IApiWorkspaceService
    {
        public Task<IReadOnlyList<ApiDocumentDto>> GetDocumentsAsync(string projectId, CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyList<ApiDocumentDto>>([]);
        }

        public Task<IReadOnlyList<ApiEndpointDto>> GetEndpointsAsync(string documentId, CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyList<ApiEndpointDto>>([]);
        }

        public Task<IReadOnlyList<ApiEndpointDto>> GetProjectEndpointsAsync(string projectId, CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyList<ApiEndpointDto>>([]);
        }

        public Task<ApiDocumentDto?> GetDocumentAsync(string projectId, string documentId, CancellationToken cancellationToken)
        {
            return Task.FromResult<ApiDocumentDto?>(null);
        }

        public Task<IResultModel<ApiImportPreviewDto>> PreviewImportFromUrlAsync(string projectId, string url, CancellationToken cancellationToken)
        {
            return Task.FromResult<IResultModel<ApiImportPreviewDto>>(ResultModel<ApiImportPreviewDto>.Failure("未实现"));
        }

        public Task<IResultModel<ApiImportPreviewDto>> PreviewImportFromFileAsync(string projectId, string filePath, CancellationToken cancellationToken)
        {
            return Task.FromResult<IResultModel<ApiImportPreviewDto>>(ResultModel<ApiImportPreviewDto>.Failure("未实现"));
        }

        public Task<IResultModel<ApiDocumentDto>> ImportFromUrlAsync(string projectId, string url, CancellationToken cancellationToken)
        {
            return Task.FromResult<IResultModel<ApiDocumentDto>>(ResultModel<ApiDocumentDto>.Failure("未实现"));
        }

        public Task<IResultModel<ApiDocumentDto>> ImportFromFileAsync(string projectId, string filePath, CancellationToken cancellationToken)
        {
            return Task.FromResult<IResultModel<ApiDocumentDto>>(ResultModel<ApiDocumentDto>.Failure("未实现"));
        }

        public Task DeleteImportedHttpInterfacesAsync(string projectId, IReadOnlyList<RequestCaseDto> requestCases, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }

    private sealed class FakeApplicationUpdateService : IApplicationUpdateService
    {
        public string ChannelName { get; set; } = "GitHub Releases";

        public bool IsConfigured { get; set; } = true;

        public AppUpdateCheckResultDto CheckResult { get; set; } = new()
        {
            CurrentVersion = "1.0.0.0",
            LatestVersion = "1.0.0.0",
            HasUpdate = false
        };

        // 默认返回成功就绪的假暂存包；置为 Failure 可模拟准备阶段失败
        public IResultModel<AppUpdateStagedPackageDto>? PrepareResult { get; set; }

        public IResultModel<bool>? ApplyResult { get; set; }

        public int CheckCalls { get; private set; }

        public int PrepareCalls { get; private set; }

        public TaskCompletionSource? CheckGate { get; init; }

        public TaskCompletionSource? DownloadGate { get; init; }

        public int ApplyCalls { get; private set; }

        public async Task<IResultModel<AppUpdateCheckResultDto>> CheckForUpdatesAsync(string currentVersion, CancellationToken cancellationToken)
        {
            CheckCalls++;
            if (CheckGate is not null)
                await CheckGate.Task.WaitAsync(cancellationToken);
            return ResultModel<AppUpdateCheckResultDto>.Success(CheckResult);
        }

        public async Task<IResultModel<AppUpdateStagedPackageDto>> PrepareUpdatePackageAsync(
            AppUpdateCheckResultDto updateInfo,
            IProgress<AppUpdateProgressDto>? progress,
            CancellationToken cancellationToken)
        {
            PrepareCalls++;
            if (PrepareResult is not null)
            {
                return PrepareResult;
            }

            var workspaceDirectory = Path.Combine(Path.GetTempPath(), "ApixPress-update-fake-tests");
            progress?.Report(new AppUpdateProgressDto
            {
                Stage = AppUpdateProgressStage.Downloading,
                ReceivedBytes = 1024,
                TotalBytes = 2048
            });
            if (DownloadGate is not null)
            {
                try
                {
                    await DownloadGate.Task.WaitAsync(cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return ResultModel<AppUpdateStagedPackageDto>.Failure("更新已取消。", "app_update_cancelled");
                }
            }
            return ResultModel<AppUpdateStagedPackageDto>.Success(new AppUpdateStagedPackageDto
            {
                WorkspaceDirectory = workspaceDirectory,
                PackageFilePath = Path.Combine(workspaceDirectory, "package.zip"),
                ExtractDirectory = Path.Combine(workspaceDirectory, "package"),
                TargetDirectory = Path.GetTempPath(),
                RestartExecutablePath = Path.Combine(Path.GetTempPath(), "ApixPress.exe"),
                TargetVersion = updateInfo.LatestVersion
            });
        }

        public Task<IResultModel<bool>> ApplyStagedUpdateAsync(AppUpdateStagedPackageDto stagedPackage, CancellationToken cancellationToken)
        {
            ApplyCalls++;
            return Task.FromResult(ApplyResult ?? ResultModel<bool>.Success(true));
        }

        // 默认无待安装登记；置为 StagedPackage 可模拟"上次下载完还没装"的启动状态
        public AppUpdateStagedPackageDto? PendingUpdate { get; set; }

        public AppUpdateStagedPackageDto? TryReadPendingUpdate(string currentVersion)
        {
            return PendingUpdate;
        }

        public int WritePendingCalls { get; private set; }

        public AppUpdateStagedPackageDto? WrittenPendingUpdate { get; private set; }

        public void WritePendingUpdate(AppUpdateStagedPackageDto stagedPackage)
        {
            WritePendingCalls++;
            WrittenPendingUpdate = stagedPackage;
            PendingUpdate = stagedPackage;
        }

        public void ClearPendingUpdate()
        {
            PendingUpdate = null;
        }

        public bool TryApplyPendingUpdate(AppUpdateStagedPackageDto pendingUpdate)
        {
            ApplyCalls++;
            return ApplyResult?.IsSuccess ?? true;
        }
    }

    private sealed class FakeWindowHostService : IWindowHostService
    {
        public Window? MainWindow { get; set; }
    }

}
