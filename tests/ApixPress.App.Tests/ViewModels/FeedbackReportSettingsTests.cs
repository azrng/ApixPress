using FakeClipboardService = ApixPress.App.Tests.ViewModels.ViewModelSharedTestDoubles.FakeClipboardService;
using FakeFeedbackReportService = ApixPress.App.Tests.ViewModels.ViewModelSharedTestDoubles.FakeFeedbackReportService;
using FakeFilePickerService = ApixPress.App.Tests.ViewModels.ViewModelSharedTestDoubles.FakeFilePickerService;
using ApixPress.App.Models.DTOs;
using ApixPress.App.ViewModels;

namespace ApixPress.App.Tests.ViewModels;

/// <summary>设置中心「反馈」小节行为（T142）：进入即生成、复制、保存、脱敏偏好持久化。</summary>
public sealed partial class MainWindowViewModelTests
{
    [Fact]
    public async Task ShowFeedbackSettingsCommand_ShouldSwitchSectionAndBuildReport()
    {
        var feedbackService = new FakeFeedbackReportService();
        var viewModel = CreateViewModel(feedbackReportService: feedbackService);
        await viewModel.InitializeAsync();

        viewModel.SettingsCenter.ShowFeedbackSettingsCommand.Execute(null);

        Assert.True(SpinWait.SpinUntil(() => feedbackService.BuildCallCount == 1, TimeSpan.FromSeconds(1)));
        Assert.True(viewModel.SettingsCenter.ShowFeedbackSettingsSection);
        Assert.Equal("反馈", viewModel.SettingsCenter.CurrentSettingsTitle);
        Assert.Equal("## 环境\n- 固定报告", viewModel.SettingsCenter.FeedbackReportText);
        Assert.Equal(viewModel.SettingsCenter.CurrentAppVersion, feedbackService.LastVersion);
    }

    [Fact]
    public async Task RefreshFeedbackReportCommand_ShouldPassCurrentPrivacyOptions()
    {
        var feedbackService = new FakeFeedbackReportService();
        var viewModel = CreateViewModel(feedbackReportService: feedbackService);
        await viewModel.InitializeAsync();

        viewModel.SettingsCenter.FeedbackMaskNames = false;
        viewModel.SettingsCenter.FeedbackIncludeLogs = false;
        await viewModel.SettingsCenter.RefreshFeedbackReportCommand.ExecuteAsync(null);

        Assert.NotNull(feedbackService.LastOptions);
        Assert.False(feedbackService.LastOptions!.MaskNames);
        Assert.False(feedbackService.LastOptions.IncludeLogs);
        Assert.Equal("## 环境\n- 固定报告", viewModel.SettingsCenter.FeedbackReportText);
    }

    [Fact]
    public async Task CopyFeedbackReportCommand_ShouldCopyGeneratedTextToClipboard()
    {
        var clipboardService = new FakeClipboardService();
        var feedbackService = new FakeFeedbackReportService { Markdown = "报告全文" };
        var viewModel = CreateViewModel(
            feedbackReportService: feedbackService,
            clipboardService: clipboardService);
        await viewModel.InitializeAsync();

        await viewModel.SettingsCenter.RefreshFeedbackReportCommand.ExecuteAsync(null);
        await viewModel.SettingsCenter.CopyFeedbackReportCommand.ExecuteAsync(null);

        Assert.Equal("报告全文", Assert.Single(clipboardService.CopiedTexts));
        Assert.Contains("已复制反馈内容", viewModel.SettingsCenter.FeedbackStatusText);
    }

    [Fact]
    public async Task SaveFeedbackReportFileCommand_ShouldWriteTextToPickedPath()
    {
        var feedbackService = new FakeFeedbackReportService { Markdown = "报告全文" };
        var filePickerService = new FakeFilePickerService
        {
            SaveFeedbackReportFileResult = @"C:\tmp\report.md"
        };
        var viewModel = CreateViewModel(
            feedbackReportService: feedbackService,
            filePickerService: filePickerService);
        await viewModel.InitializeAsync();

        await viewModel.SettingsCenter.RefreshFeedbackReportCommand.ExecuteAsync(null);
        await viewModel.SettingsCenter.SaveFeedbackReportFileCommand.ExecuteAsync(null);

        Assert.Equal("apixpress-feedback-test.md", filePickerService.LastFeedbackReportSuggestedFileName);
        Assert.Equal(@"C:\tmp\report.md", feedbackService.SavedFilePath);
        Assert.Equal("报告全文", feedbackService.SavedMarkdown);
        Assert.Contains("已保存到", viewModel.SettingsCenter.FeedbackStatusText);
    }

    [Fact]
    public async Task FeedbackPrivacyToggles_ShouldPersistWithShellSettings()
    {
        var shellSettingsService = new FakeAppShellSettingsService();
        var viewModel = CreateViewModel(shellSettingsService: shellSettingsService);
        await viewModel.InitializeAsync();

        viewModel.SettingsCenter.FeedbackMaskNames = false;

        // 自动保存有 250ms 防抖：等待落盘后核对
        Assert.True(SpinWait.SpinUntil(
            () => shellSettingsService.CurrentSettings.FeedbackMaskNames == false,
            TimeSpan.FromSeconds(2)));
    }
}
