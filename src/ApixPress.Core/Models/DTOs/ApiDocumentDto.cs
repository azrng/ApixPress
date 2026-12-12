namespace ApixPress.App.Models.DTOs;

public sealed class ApiDocumentDto
{
    public string Id { get; init; } = string.Empty;
    public string ProjectId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string SourceType { get; init; } = string.Empty;
    public string SourceValue { get; init; } = string.Empty;
    public string BaseUrl { get; init; } = string.Empty;
    public DateTime ImportedAt { get; init; }

    /// <summary>本次导入的接口全部跳过，未创建文档，也无需应用环境地址。</summary>
    public bool ImportSkipped { get; init; }
}
