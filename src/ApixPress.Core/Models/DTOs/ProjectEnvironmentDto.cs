using System.Text.Json.Serialization;

namespace ApixPress.App.Models.DTOs;

public sealed class ProjectEnvironmentDto
{
    public string Id { get; init; } = string.Empty;
    public string ProjectId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string BaseUrl { get; init; } = string.Empty;
    public bool IsActive { get; init; }
    /// <summary>发送时使用的已保存变量快照；不参与持久化或导出。</summary>
    [JsonIgnore]
    public IReadOnlyList<EnvironmentVariableDto>? ExecutionVariables { get; init; }
    public int SortOrder { get; init; }
    public string SourceProjectId { get; init; } = string.Empty;
    public string SourceId { get; init; } = string.Empty;
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
}
