namespace ApixPress.App.Models.DTOs;

/// <summary>反馈报告生成结果（T142）。</summary>
public sealed class FeedbackReportDto
{
    /// <summary>可直接粘贴到 GitHub Issue 的 Markdown 全文。</summary>
    public string Markdown { get; init; } = string.Empty;

    /// <summary>建议的保存文件名（不含路径）。</summary>
    public string SuggestedFileName { get; init; } = "apixpress-feedback.md";

    /// <summary>日志目录（「打开日志目录」用），日志目录不可用时为空。</summary>
    public string LogDirectory { get; init; } = string.Empty;
}
