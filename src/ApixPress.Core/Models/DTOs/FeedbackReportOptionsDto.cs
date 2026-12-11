namespace ApixPress.App.Models.DTOs;

/// <summary>反馈报告生成选项（T142）。</summary>
public sealed class FeedbackReportOptionsDto
{
    /// <summary>隐藏项目与文件名称、存储目录全路径等可识别信息。</summary>
    public bool MaskNames { get; init; } = true;

    /// <summary>附带最近崩溃 / 耗时日志文件的尾部内容。</summary>
    public bool IncludeLogs { get; init; } = true;
}
