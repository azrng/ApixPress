namespace ApixPress.App.Models.DTOs;

public sealed class RequestCaseDeliveryEnvironmentDto
{
    public string SourceId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string BaseUrl { get; init; } = string.Empty;
    public bool IsActive { get; init; }
    /// <summary>旧包没有标记，沿用原来的整包值更新策略。</summary>
    public bool? IncludesVariableValues { get; init; }
    public int SortOrder { get; init; }
    public List<RequestCaseDeliveryVariableDto> Variables { get; init; } = [];
}
