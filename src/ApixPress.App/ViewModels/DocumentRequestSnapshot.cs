using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Implementations;

namespace ApixPress.App.ViewModels;

/// <summary>仅随完成的响应驻留内存，使用发送前捕获的请求和配置版本，不在历史里额外保存凭据。</summary>
internal sealed record DocumentRequestSnapshot(
    RequestSnapshotDto Request,
    ProjectEnvironmentDto? Environment = null,
    long? TemporaryCredentialVersion = null,
    DateTime? InheritedAuthUpdatedAt = null)
{
    // 恢复的历史只能使用原实发记录作为证据，不能把当前环境当作发送时的环境。
    internal ActualRequestSnapshotDto? RecordedRequest { get; init; }

    public bool Matches(RequestWorkspaceTabViewModel tab, ProjectEnvironmentDto? currentEnvironment)
    {
        var config = tab.ConfigTab;
        if (Request.Method != tab.SelectedMethod
            || Request.BodyMode != config.SelectedBodyMode
            || Request.EnvironmentId != (currentEnvironment?.Id ?? string.Empty))
            return false;

        // 环境重载可能替换列表实例，按启用变量的实际内容判断。
        if (Environment is not null && (Environment.BaseUrl != (currentEnvironment?.BaseUrl ?? string.Empty)
            || !Variables(Environment).SequenceEqual(Variables(currentEnvironment))))
            return false;

        if (RecordedRequest is not null && !MatchesHistory(tab, currentEnvironment))
            return false;

        var auth = config.AuthPanel;
        if (TemporaryCredentialVersion is not null && TemporaryCredentialVersion != auth?.CredentialVersion)
            return false;
        if (InheritedAuthUpdatedAt is not null && InheritedAuthUpdatedAt != auth?.InheritedAuthUpdatedAt)
            return false;

        // 只比较影响发送的内容。接口改名、参数说明等元数据不应使响应失效。
        var current = tab.BuildSnapshot();
        return (Request.BodyMode == BodyModes.None || Request.BodyContent == current.BodyContent)
            && Request.Auth?.Mode == current.Auth?.Mode
            && Request.Auth?.CredentialVariable == current.Auth?.CredentialVariable
            && Request.Auth?.BasicUsername == current.Auth?.BasicUsername
            && Request.Auth?.ApiKeyName == current.Auth?.ApiKeyName
            && Request.Auth?.ApiKeyLocation == current.Auth?.ApiKeyLocation
            && MatchesEffectiveRequest(current, currentEnvironment);
    }

    private bool MatchesEffectiveRequest(RequestSnapshotDto current, ProjectEnvironmentDto? environment)
    {
        // 常见的只读刷新无需重复展开。编辑时必须比较最终合并的 URL，不能只比较地址栏原文。
        var sameAddress = RequestExecutionService.WithoutFragment(Request.Url) == RequestExecutionService.WithoutFragment(current.Url)
            && Fields(Request.PathParameters).SequenceEqual(Fields(current.PathParameters))
            && Fields(Request.QueryParameters).SequenceEqual(Fields(current.QueryParameters));
        var sameHeaders = Fields(Request.Headers).SequenceEqual(Fields(current.Headers));
        if (sameAddress && sameHeaders) return true;

        var variables = RequestExecutionService.ResolveVariables(environment, out var baseUrl);
        if (!sameAddress)
        {
            try
            {
                if (RequestExecutionService.BuildUrl(Request, baseUrl, variables)
                    != RequestExecutionService.BuildUrl(current, baseUrl, variables))
                    return false;
            }
            catch (InvalidOperationException)
            {
                // 地址或路径参数暂时无效，不能沿用旧结果或保留重试入口。
                return false;
            }
        }
        if (sameHeaders) return true;

        var hasContent = RequestExecutionService.HasRequestContent(Request.BodyMode, Request.BodyContent, Request.FormFields);
        IEnumerable<(string, string)> Headers(RequestSnapshotDto snapshot) =>
            RequestExecutionService.ResolveHeaders(snapshot.Headers, snapshot.BodyMode, hasContent,
                (_, value) => RequestExecutionService.ReplaceVariables(value, variables));
        return Headers(Request).SequenceEqual(Headers(current));
    }

    private bool MatchesHistory(RequestWorkspaceTabViewModel tab, ProjectEnvironmentDto? environment)
    {
        var actual = RecordedRequest!;
        if (TemporaryCredentialVersion is not null || string.IsNullOrWhiteSpace(actual.Url)
            || !string.Equals(actual.Method, Request.Method, StringComparison.OrdinalIgnoreCase))
            return false;

        // 当次会话的历史行共享发送时快照，沿用上面的环境和下方的根认证版本校验。
        if (Environment is not null) return true;

        // 重载后的历史没有原变量表。掩码认证、动态正文与动态头不能仅凭 URL 断言一致。
        if (actual.AppliedAuth is not null || Request.Auth?.Mode is RequestAuthDto.Basic or RequestAuthDto.Bearer or RequestAuthDto.ApiKey
            || Request.BodyContent.Contains("{{", StringComparison.Ordinal)
            || Request.FormFields.Any(f => f.IsEnabled && (f.Value.Contains("{{") || f.Name.Contains("{{")))
            || Request.Headers.Any(h => h.IsEnabled && h.Value.Contains("{{")))
            return false;

        if (tab.ConfigTab.AuthPanel is { IsInherited: true } auth
            && !Request.Headers.Any(h => h.IsEnabled && h.Name.Trim().Equals("Authorization", StringComparison.OrdinalIgnoreCase))
            && (auth.InheritedAuthUpdatedAt is null || auth.InheritedMode is not null))
            return false;

        var variables = RequestExecutionService.ResolveVariables(environment, out var baseUrl);
        try
        {
            return RequestExecutionService.BuildUrl(Request, baseUrl, variables)
                == RequestExecutionService.WithoutFragment(actual.Url);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static IEnumerable<(string, string)> Variables(ProjectEnvironmentDto? environment) =>
        (environment?.ExecutionVariables ?? []).Where(variable => variable.IsEnabled)
            .Select(variable => (variable.Key, variable.Value));

    private static IEnumerable<(string, string, bool)> Fields(IEnumerable<RequestKeyValueDto> fields) =>
        fields.Where(field => field.IsEnabled && !string.IsNullOrWhiteSpace(field.Name))
            .Select(field => (field.Name, field.Value, field.ReplaceExisting));
}
