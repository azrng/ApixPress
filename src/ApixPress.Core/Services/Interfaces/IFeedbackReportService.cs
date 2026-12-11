using ApixPress.App.Models.DTOs;
using Azrng.Core.Results;

namespace ApixPress.App.Services.Interfaces;

/// <summary>
/// 反馈报告服务（T142）：聚合环境、壳层设置与最近日志尾部，
/// 生成可直接粘贴到 GitHub Issue 的 Markdown 诊断报告。
/// </summary>
public interface IFeedbackReportService
{
    /// <summary>GitHub 反馈地址（appsettings.json Feedback:IssuesUrl）。</summary>
    string IssuesUrl { get; }

    /// <summary>日志目录；目录不可用时为空字符串。</summary>
    string LogDirectory { get; }

    /// <summary>按选项生成 Markdown 诊断报告。</summary>
    Task<IResultModel<FeedbackReportDto>> BuildReportAsync(
        string currentAppVersion,
        FeedbackReportOptionsDto options,
        CancellationToken cancellationToken);

    /// <summary>把报告写到用户选择的文件路径。</summary>
    Task<IResultModel<bool>> SaveReportAsync(string filePath, string markdown, CancellationToken cancellationToken);

    /// <summary>用系统默认浏览器打开反馈地址。</summary>
    IResultModel<bool> OpenIssuesPage();

    /// <summary>用资源管理器打开日志目录。</summary>
    IResultModel<bool> OpenLogDirectory();
}
