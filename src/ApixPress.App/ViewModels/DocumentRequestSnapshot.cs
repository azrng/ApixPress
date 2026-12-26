using ApixPress.App.Models.DTOs;

namespace ApixPress.App.ViewModels;

/// <summary>仅随完成的响应驻留内存，使用发送前捕获的请求和配置版本，不在历史里额外保存凭据。</summary>
internal sealed record DocumentRequestSnapshot(
    RequestSnapshotDto Request,
    ProjectEnvironmentDto? Environment = null,
    long? TemporaryCredentialVersion = null,
    DateTime? InheritedAuthUpdatedAt = null)
{
    public bool Matches(RequestWorkspaceTabViewModel tab, ProjectEnvironmentDto? currentEnvironment)
    {
        var config = tab.ConfigTab;
        if (Request.Method != tab.SelectedMethod || Request.Url != tab.RequestUrl
            || Request.BodyMode != config.SelectedBodyMode
            || Request.EnvironmentId != (currentEnvironment?.Id ?? string.Empty))
            return false;

        // 环境重载可能替换列表实例，按启用变量的实际内容判断。
        if (Environment is not null && (Environment.BaseUrl != (currentEnvironment?.BaseUrl ?? string.Empty)
            || !Variables(Environment).SequenceEqual(Variables(currentEnvironment))))
            return false;

        var auth = config.AuthPanel;
        if (TemporaryCredentialVersion is not null && TemporaryCredentialVersion != auth?.CredentialVersion)
            return false;
        if (InheritedAuthUpdatedAt is not null && InheritedAuthUpdatedAt != auth?.InheritedAuthUpdatedAt)
            return false;

        // 只比较影响发送的内容。接口改名、参数说明等元数据不应使响应失效。
        var current = tab.BuildSnapshot();
        return Request.BodyContent == current.BodyContent
            && Request.Auth?.Mode == current.Auth?.Mode
            && Request.Auth?.CredentialVariable == current.Auth?.CredentialVariable
            && Request.Auth?.BasicUsername == current.Auth?.BasicUsername
            && Request.Auth?.ApiKeyName == current.Auth?.ApiKeyName
            && Request.Auth?.ApiKeyLocation == current.Auth?.ApiKeyLocation
            && Fields(Request.PathParameters).SequenceEqual(Fields(current.PathParameters))
            && Fields(Request.QueryParameters).SequenceEqual(Fields(current.QueryParameters))
            && Fields(Request.Headers).SequenceEqual(Fields(current.Headers));
    }

    private static IEnumerable<(string, string)> Variables(ProjectEnvironmentDto? environment) =>
        (environment?.ExecutionVariables ?? []).Where(variable => variable.IsEnabled)
            .Select(variable => (variable.Key, variable.Value));

    private static IEnumerable<(string, string, bool)> Fields(IEnumerable<RequestKeyValueDto> fields) =>
        fields.Where(field => field.IsEnabled && !string.IsNullOrWhiteSpace(field.Name))
            .Select(field => (field.Name, field.Value, field.ReplaceExisting));
}
