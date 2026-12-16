namespace ApixPress.App.Models.Entities;

public sealed class RequestCaseEntity
{
    public string Id { get; set; } = string.Empty;
    public string ProjectId { get; set; } = string.Empty;
    public string EntryType { get; set; } = "quick-request";
    public string Name { get; set; } = string.Empty;
    public string GroupName { get; set; } = string.Empty;
    public string FolderPath { get; set; } = string.Empty;
    public string ParentId { get; set; } = string.Empty;
    public string TagsJson { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string RequestSnapshotJson { get; set; } = string.Empty;
    public string SourceProjectId { get; set; } = string.Empty;
    public string SourceId { get; set; } = string.Empty;
    public string EndpointId { get; set; } = string.Empty;
    public string Method { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    /// <summary>接口树同级手工排序序号；0 表示未参与手动排序，回退名称序。</summary>
    public int SortOrder { get; set; }
    public DateTime UpdatedAt { get; set; }
}
