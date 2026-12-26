namespace ApixPress.App.Models.DTOs;

public sealed class RequestKeyValueDto
{
    public string Name { get; init; } = string.Empty;
    public string Value { get; init; } = string.Empty;
    public bool ReplaceExisting { get; init; }
    public bool IsEnabled { get; init; } = true;
    public string Description { get; init; } = string.Empty;

    /// <summary>上次采用的文档说明。与当前说明不同表示已手工编辑，含主动清空。</summary>
    public string? ImportedDescription { get; init; }
}
