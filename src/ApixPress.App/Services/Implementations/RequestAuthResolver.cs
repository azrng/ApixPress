using System.Text;
using System.Text.RegularExpressions;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;

namespace ApixPress.App.Services.Implementations;

internal static partial class RequestAuthResolver
{
    internal static string? GetVariableReference(string input)
    {
        var match = Variable().Match(input);
        return match.Success && match.Length == input.Length ? match.Groups[1].Value : null;
    }

    internal static OutgoingRequestAuth? Resolve(RequestSnapshotDto request, RequestAuthExecutionContext? authentication,
        IReadOnlyDictionary<string, string> variables, string url)
    {
        var config = request.Auth;
        EnsureHeaderKeysAvailable(config, request.Headers, variables);
        switch (config?.Mode ?? (authentication?.InterfaceRoot is null ? RequestAuthDto.None : RequestAuthDto.Inherit))
        {
            case RequestAuthDto.None:
                return null;
            case RequestAuthDto.Inherit:
                if (HasManualHeader(request.Headers, "Authorization"))
                    return null;
                var root = authentication?.InterfaceRoot;
                if (root is { IsBearerEnabled: true })
                    return Bearer(ResolveTemplate(root.BearerToken, variables, "接口根 Token"), "interfaceRoot");
                if (root is { IsBasicEnabled: true })
                    return Basic(ResolveTemplate(root.BasicUsername, variables, "接口根用户名"),
                        ResolveTemplate(root.BasicPassword, variables, "接口根密码"), "interfaceRoot");
                return null;
            case RequestAuthDto.Bearer:
                return Bearer(ResolveCredential(config!, authentication, variables, "Token"), "request");
            case RequestAuthDto.Basic:
                return Basic(ResolveTemplate(config!.BasicUsername ?? string.Empty, variables, "用户名"),
                    ResolveCredential(config, authentication, variables, "密码"), "request");
            case RequestAuthDto.ApiKey:
                return ApiKey(config!, authentication, variables, url);
            default:
                throw new RequestAuthValidationException("当前版本不支持此认证方式，请在 Auth 中重新选择。");
        }
    }

    private static OutgoingRequestAuth Bearer(string credential, string source)
    {
        if (!BearerToken().IsMatch(credential))
            throw new RequestAuthValidationException("请输入有效的 Bearer Token，字段只填写 Token 值。");
        return Create(RequestAuthDto.Bearer, source, "header", "Authorization", $"Bearer {credential}", "Bearer ***");
    }

    private static OutgoingRequestAuth Basic(string username, string password, string source)
    {
        if (string.IsNullOrWhiteSpace(username) || username.Contains(':') || username.Any(char.IsControl)
            || string.IsNullOrEmpty(password) || password.Any(char.IsControl))
            throw new RequestAuthValidationException("请填写有效的 Basic Auth 用户名和密码，用户名中不能含冒号。");
        var value = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{username}:{password}"));
        return Create(RequestAuthDto.Basic, source, "header", "Authorization", $"Basic {value}", "Basic ***");
    }

    // 示例与实发共用位置、键名和冲突校验。生成示例不需要真实凭据。
    internal static (string Location, string Name) ResolveApiKeyTarget(RequestAuthDto config, string url)
    {
        var location = config.ApiKeyLocation ?? "header";
        var name = config.ApiKeyName?.Trim() ?? string.Empty;
        if (name.Length == 0 || name.Any(char.IsControl) || (location != "query" && !HttpToken().IsMatch(name)))
            throw new RequestAuthValidationException("请填写有效的 API Key 键名。", focusApiKeyName: true);

        if (location == "query")
            EnsureQueryKeyAvailable(url, name);
        else if (location is not ("header" or "cookie"))
            throw new RequestAuthValidationException("请选择有效的 API Key 位置。", focusApiKeyName: true);

        return (location, name);
    }

    private static OutgoingRequestAuth ApiKey(RequestAuthDto config,
        RequestAuthExecutionContext? authentication, IReadOnlyDictionary<string, string> variables, string url)
    {
        var (location, name) = ResolveApiKeyTarget(config, url);
        var credential = ResolveCredential(config, authentication, variables, "键值");
        if (credential.Any(char.IsControl) || (location == "cookie" && !CookieValue().IsMatch(credential)))
            throw new RequestAuthValidationException("API Key 键值包含当前位置不支持的字符。");
        return Create(RequestAuthDto.ApiKey, "request", location, name, credential, "***");
    }

    private static string ResolveCredential(RequestAuthDto config, RequestAuthExecutionContext? authentication,
        IReadOnlyDictionary<string, string> variables, string field)
    {
        if (config.CredentialVariable is { Length: > 0 } variable)
            return variables.TryGetValue(variable, out var resolved) && !string.IsNullOrWhiteSpace(resolved)
                ? resolved
                : throw new RequestAuthValidationException($"当前环境缺少变量 {variable}。");
        var temporary = authentication?.TemporaryCredential;
        return !string.IsNullOrWhiteSpace(temporary) ? temporary : throw new RequestAuthValidationException($"请在 Auth 中填写{field}。");
    }

    private static string ResolveTemplate(string input, IReadOnlyDictionary<string, string> variables, string field) =>
        Variable().Replace(input, match =>
        {
            var name = match.Groups[1].Value;
            return variables.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value)
                ? value : throw new RequestAuthValidationException($"{field}需要当前环境变量 {name}。");
        });

    private static bool HasManualHeader(IEnumerable<RequestKeyValueDto> headers, string name) => headers.Any(item =>
        item.IsEnabled && string.Equals(item.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase));

    // 只拦截显式认证。继承接口根认证时，手填 Authorization 始终优先。
    internal static void EnsureHeaderKeysAvailable(RequestAuthDto? config, IEnumerable<RequestKeyValueDto> headers,
        IReadOnlyDictionary<string, string>? variables = null)
    {
        if (config?.Mode is RequestAuthDto.Bearer or RequestAuthDto.Basic)
        {
            if (HasManualHeader(headers, "Authorization"))
                throw new RequestAuthValidationException("Headers 已启用 Authorization，请停用对应请求头或切换认证方式。");
            return;
        }

        if (config is not { Mode: RequestAuthDto.ApiKey } || string.IsNullOrWhiteSpace(config.ApiKeyName)) return;
        var name = config.ApiKeyName.Trim();
        if (config.ApiKeyLocation is null or "header" && HasManualHeader(headers, name))
            throw new RequestAuthValidationException($"Headers 已启用 {name}，请停用对应请求头或切换认证方式。", focusApiKeyName: true);

        if (config.ApiKeyLocation != "cookie") return;
        var cookies = headers.Where(item => item.IsEnabled && string.Equals(item.Name?.Trim(), "Cookie", StringComparison.OrdinalIgnoreCase));
        if (cookies.Any(item => HasCookieKey(variables is null ? item.Value : RequestExecutionService.ReplaceVariables(item.Value, variables), name)))
            throw new RequestAuthValidationException($"Cookie 已使用 {name}，请停用或改名。", focusApiKeyName: true);
    }

    // 示例可能只有相对路径。与实发共用解码和大小写规则，忽略片段中的问号。
    internal static void EnsureQueryKeyAvailable(string url, string name)
    {
        var address = url.Split('#', 2)[0];
        var start = address.IndexOf('?');
        if (start >= 0 && address[(start + 1)..].Split('&')
            .Any(pair => System.Net.WebUtility.UrlDecode(pair.Split('=', 2)[0]) == name))
            throw new RequestAuthValidationException($"URL 或 Query 已使用 {name}，请停用或改名。", focusApiKeyName: true);
    }

    private static bool HasCookieKey(string cookies, string key) => cookies.Split(';').Any(part =>
        string.Equals(part.Split('=', 2)[0].Trim(), key, StringComparison.Ordinal));

    internal static string AppendQuery(string url, string name, string value)
    {
        var hash = url.IndexOf('#');
        var address = hash < 0 ? url : url[..hash];
        var fragment = hash < 0 ? string.Empty : url[hash..];
        var separator = !address.Contains('?') ? "?" : address.EndsWith('?') || address.EndsWith('&') ? string.Empty : "&";
        return $"{address}{separator}{Uri.EscapeDataString(name)}={Uri.EscapeDataString(value)}{fragment}";
    }

    private static OutgoingRequestAuth Create(string mode, string source, string location, string name, string value, string masked) =>
        new(new AppliedRequestAuthDto { Mode = mode, Source = source, Location = location, Name = name }, value, masked);

    [GeneratedRegex(@"\{\{\s*([\w.-]+)\s*\}\}")]
    private static partial Regex Variable();

    [GeneratedRegex(@"\A[-A-Za-z0-9._~+/]+=*\z")]
    private static partial Regex BearerToken();

    [GeneratedRegex(@"\A[!#$%&'*+.^_`|~0-9A-Za-z-]+\z")]
    private static partial Regex HttpToken();

    [GeneratedRegex(@"\A[\x21\x23-\x2B\x2D-\x3A\x3C-\x5B\x5D-\x7E]+\z")]
    private static partial Regex CookieValue();
}

internal sealed record OutgoingRequestAuth(AppliedRequestAuthDto Details, string Value, string MaskedValue);

internal sealed class RequestAuthValidationException : InvalidOperationException
{
    internal RequestAuthValidationException(string message, bool focusApiKeyName = false) : base(message)
    {
        FocusApiKeyName = focusApiKeyName;
    }

    internal bool FocusApiKeyName { get; }
}
