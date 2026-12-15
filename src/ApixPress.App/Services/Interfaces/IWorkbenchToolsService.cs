namespace ApixPress.App.Services.Interfaces;

public record ResponseField(string Path, string Name, string Value, bool CanSave);
public record CaseSummary(string Name, string Category, string Note, string LastRun);
public record InterfaceSummary(string Name, string Method, string Path, IReadOnlyList<CaseSummary> Cases);

public record RunSummary(string Time, string Environment, string Status, string Duration, string Body, ResponseAttachment? Attachment = null);

public interface IWorkbenchToolsService
{
    ResponseField? FieldAt(string text, int offset);
    Task CopyAsync(string text);
    Task<string> SaveAttachmentAsync(ResponseAttachment attachment);
    bool ContainsVariable(string name);
    Task<string?> SaveVariableAsync(string name, string value, bool overwrite);
    string EnvironmentLabel { get; }
    string DescribeVariable(string name);
    Task<IReadOnlyList<InterfaceSummary>> GetInterfacesAsync();
    /// <summary>仅取该接口及其用例最近的记录，按执行时间倒序，项目历史不受影响。</summary>
    Task<IReadOnlyList<RunSummary>> GetRunsAsync(InterfaceSummary item, int limit);
    Task<string?> SaveCaseAsync(InterfaceSummary item, CaseSummary draft);
}
