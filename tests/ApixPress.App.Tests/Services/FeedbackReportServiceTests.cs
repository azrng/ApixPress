using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Implementations;
using ApixPress.App.Services.Interfaces;
using Azrng.Core.Results;
using Microsoft.Extensions.Configuration;

namespace ApixPress.App.Tests.Services;

public sealed class FeedbackReportServiceTests : IDisposable
{
    private readonly string _logDirectory;
    private readonly string? _originalLogDirectory;

    public FeedbackReportServiceTests()
    {
        _originalLogDirectory = Environment.GetEnvironmentVariable("APIXPRESS_LOG_DIR");
        _logDirectory = Path.Combine(Path.GetTempPath(), "ApixPress.Tests", "feedback-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_logDirectory);
        Environment.SetEnvironmentVariable("APIXPRESS_LOG_DIR", _logDirectory);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("APIXPRESS_LOG_DIR", _originalLogDirectory);
        try
        {
            Directory.Delete(_logDirectory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public async Task BuildReportAsync_ShouldIncludeEnvironmentSettingsAndProjects()
    {
        var service = CreateService();

        var result = await service.BuildReportAsync(
            "9.9.9",
            new FeedbackReportOptionsDto { MaskNames = false, IncludeLogs = false },
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        var markdown = result.Data!.Markdown;
        Assert.Contains("## 环境", markdown);
        Assert.Contains("9.9.9", markdown);
        Assert.Contains("## 设置", markdown);
        Assert.Contains("## 项目", markdown);
        Assert.Contains("共 2 个", markdown);
        Assert.DoesNotContain("存储目录", markdown);
        Assert.DoesNotContain("订单项目", markdown);
        Assert.Contains("未附带日志", markdown);
    }

    [Fact]
    public async Task BuildReportAsync_WhenMaskNames_ShouldRedactProjectNamesInLogs()
    {
        var service = CreateService();

        var result = await service.BuildReportAsync(
            "9.9.9",
            new FeedbackReportOptionsDto { MaskNames = true, IncludeLogs = false },
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        var markdown = result.Data!.Markdown;
        Assert.DoesNotContain("订单项目", markdown);
        // 默认配置不含真实用户路径
        Assert.DoesNotContain(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), markdown);
    }

    [Fact]
    public async Task BuildReportAsync_WhenIncludeLogs_ShouldAppendRecentLogTail()
    {
        var crashFile = Path.Combine(_logDirectory, $"crash-{DateTime.Now:yyyyMMdd}.log");
        await File.AppendAllTextAsync(crashFile, "第一行 System.Exception: 订单项目 炸了 C:\\Users\\dev\\work\\订单项目\\a.cs\r\n第二行 结束\r\n");

        var service = CreateService();
        var result = await service.BuildReportAsync(
            "9.9.9",
            new FeedbackReportOptionsDto { MaskNames = true, IncludeLogs = true },
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        var markdown = result.Data!.Markdown;
        Assert.Contains("## 最近日志", markdown);
        Assert.Contains("第二行 结束", markdown);
        // 脱敏：项目名与绝对路径被替换
        Assert.DoesNotContain("C:\\Users\\dev\\work", markdown);
        Assert.Contains("<项目>", markdown);
        Assert.Contains("<路径>", markdown);
    }

    [Fact]
    public async Task BuildReportAsync_LogTail_ShouldKeepOnlyLastLines()
    {
        var perfFile = Path.Combine(_logDirectory, "perf-99999999.log");
        await File.AppendAllTextAsync(perfFile, string.Join('\n', Enumerable.Range(1, 300).Select(i => $"行{i}")) + "\n");

        var service = CreateService();
        var result = await service.BuildReportAsync(
            "9.9.9",
            new FeedbackReportOptionsDto { MaskNames = false, IncludeLogs = true },
            CancellationToken.None);

        var markdown = result.Data!.Markdown;
        Assert.Contains("行300", markdown);
        Assert.DoesNotContain("行1\n", markdown);
    }

    [Fact]
    public void IssuesUrl_ShouldFallbackToDefaultWhenConfigMissing()
    {
        var service = CreateService(configuration: new ConfigurationBuilder().Build());
        Assert.Equal("https://github.com/azrng/ApixPress/issues/new", service.IssuesUrl);
    }

    [Fact]
    public void IssuesUrl_ShouldUseConfiguredValue()
    {
        var service = CreateService(configuration: new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Feedback:IssuesUrl"] = "https://example.com/issues"
            })
            .Build());
        Assert.Equal("https://example.com/issues", service.IssuesUrl);
    }

    [Fact]
    public async Task SaveReportAsync_ShouldWriteMarkdownToPath()
    {
        var service = CreateService();
        var target = Path.Combine(_logDirectory, "sub", "report.md");

        var result = await service.SaveReportAsync(target, "## 报告", CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("## 报告", await File.ReadAllTextAsync(target));
    }

    [Fact]
    public async Task SaveReportAsync_ShouldFailForEmptyPath()
    {
        var service = CreateService();
        var result = await service.SaveReportAsync("  ", "内容", CancellationToken.None);
        Assert.False(result.IsSuccess);
    }

    private static FeedbackReportService CreateService(IConfiguration? configuration = null)
    {
        return new FeedbackReportService(
            configuration ?? new ConfigurationBuilder().Build(),
            new StubShellSettingsService(),
            new StubProjectWorkspaceService());
    }

    private sealed class StubShellSettingsService : IAppShellSettingsService
    {
        public Task<IResultModel<AppShellSettingsDto>> LoadAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IResultModel<AppShellSettingsDto>>(ResultModel<AppShellSettingsDto>.Success(new AppShellSettingsDto()));

        public Task<IResultModel<AppShellSettingsDto>> SaveAsync(AppShellSettingsDto settings, CancellationToken cancellationToken) =>
            Task.FromResult<IResultModel<AppShellSettingsDto>>(ResultModel<AppShellSettingsDto>.Success(settings));

        public Task<IResultModel<AppShellSettingsDto>> UpdateAsync(
            Func<AppShellSettingsDto, AppShellSettingsDto> update, CancellationToken cancellationToken) =>
            SaveAsync(update(new AppShellSettingsDto()), cancellationToken);
    }

    private sealed class StubProjectWorkspaceService : IProjectWorkspaceService
    {
        public Task<IReadOnlyList<ProjectWorkspaceDto>> GetProjectsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ProjectWorkspaceDto>>(
            [
                new ProjectWorkspaceDto { Id = "p1", Name = "订单项目" },
                new ProjectWorkspaceDto { Id = "p2", Name = "用户中心" }
            ]);

        public Task<ProjectWorkspaceDto?> GetStartupProjectAsync(CancellationToken cancellationToken) =>
            Task.FromResult<ProjectWorkspaceDto?>(null);

        public Task<IResultModel<ProjectWorkspaceDto>> SaveAsync(ProjectWorkspaceDto project, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IResultModel<bool>> SetProjectOrderAsync(IReadOnlyList<string> projectIds, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IResultModel<ProjectWorkspaceDto>> SetDefaultAsync(string projectId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IResultModel<bool>> DeleteAsync(string projectId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
