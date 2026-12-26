using System.Text;
using ApixPress.App.Helpers;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Implementations;

namespace ApixPress.App.ViewModels;

internal sealed record HttpDocumentRequest(string Url, IReadOnlyList<RequestKeyValueDto> Query,
    IReadOnlyList<RequestKeyValueDto> Headers, string Curl, bool HasBody);

public static class ProjectHttpDocumentFormatter
{
    public static string BuildUrl(
        string requestUrl,
        string currentBaseUrl,
        IEnumerable<RequestParameterItemViewModel> queryParameters)
    {
        return BuildUrl(requestUrl, currentBaseUrl, [], queryParameters);
    }

    public static string BuildUrl(
        string requestUrl,
        string currentBaseUrl,
        IEnumerable<RequestParameterItemViewModel> pathParameters,
        IEnumerable<RequestParameterItemViewModel> queryParameters)
    {
        return BuildUrlCore(requestUrl, currentBaseUrl, pathParameters, queryParameters, showBaseUrlHint: true);
    }

    private static string BuildUrlCore(
        string requestUrl,
        string currentBaseUrl,
        IEnumerable<RequestParameterItemViewModel> pathParameters,
        IEnumerable<RequestParameterItemViewModel> queryParameters,
        bool showBaseUrlHint,
        IReadOnlyDictionary<string, string>? variables = null, string? credentialVariable = null)
    {
        // 先展开再判断地址类型，避免给环境变量中的完整 URL 再拼一个主机。
        string Expand(string input, bool allowBaseUrl = true)
        {
            return RequestExecutionService.VariableRegex().Replace(input, match =>
            {
                var key = match.Groups[1].Value;
                if (allowBaseUrl && key.Equals("baseUrl", StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(currentBaseUrl))
                    return ResolvePrefix();
                if (variables is null || !variables.TryGetValue(key, out var value))
                    throw new InvalidOperationException($"当前环境缺少变量 {key}，请补充后再生成示例。");
                if (RequestExecutionService.IsCredentialName(key) || key.Equals(credentialVariable, StringComparison.OrdinalIgnoreCase))
                    return "CREDENTIAL";
                return value;
            });
        }

        string ResolvePrefix()
        {
            var prefix = Expand(currentBaseUrl, allowBaseUrl: false);
            if (EnvironmentBaseUrl.GetAddressError(prefix) is { Length: > 0 } error)
                throw new InvalidOperationException(error);
            return prefix;
        }

        var path = RequestExecutionService.WithoutFragment(Expand(RequestExecutionService.WithoutFragment(requestUrl.Trim())));
        var url = RequestPathParameterTemplate.ReplaceValues(path,
            pathParameters.Select(item => (item.Name, (string?)(RequestExecutionService.IsCredentialName(item.Name)
                ? "CREDENTIAL" : item.Value))), value => Expand(value));
        if (!Uri.TryCreate(url, UriKind.Absolute, out _))
        {
            if (!string.IsNullOrWhiteSpace(currentBaseUrl))
                url = $"{ResolvePrefix().TrimEnd('/')}/{url.TrimStart('/')}";
            else if (showBaseUrlHint)
                url = $"未配置 BaseUrl {(url.Length == 0 ? "/ 未填写路径" : url)}";
        }

        // Query 表格只在合并时编码一次，URL 自带项保留原始编码。
        url = RequestExecutionService.MergeQuery(url, queryParameters
            .Where(item => item.IsEnabled && !string.IsNullOrWhiteSpace(item.Name))
            .Select(item => (item.Name, Expand(item.Value), item.ReplaceExisting)));
        return MaskUrlCredentials(url);
    }

    private static string MaskUrlCredentials(string url)
    {
        // 完整地址变量也可能自带用户信息、令牌和重复参数，不能直接将展开值写入示例。
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.UserInfo.Length > 0)
        {
            var start = url.IndexOf("://", StringComparison.Ordinal) + 3;
            url = url[..start] + "CREDENTIAL" + url[url.IndexOf('@', start)..];
        }
        var queryStart = url.IndexOf('?');
        if (queryStart < 0) return url;
        var pairs = url[(queryStart + 1)..].Split('&');
        for (var i = 0; i < pairs.Length; i++)
        {
            var separator = pairs[i].IndexOf('=');
            if (separator > 0 && RequestExecutionService.IsCredentialName(System.Net.WebUtility.UrlDecode(pairs[i][..separator])))
                pairs[i] = pairs[i][..(separator + 1)] + "CREDENTIAL";
        }
        return url[..(queryStart + 1)] + string.Join('&', pairs);
    }

    public static string BuildCurlSnippet(
        string method,
        string requestUrl,
        string currentBaseUrl,
        RequestConfigTabViewModel configTab,
        IReadOnlyDictionary<string, string>? variables = null)
    {
        var resolvedUrl = ResolveSnippetUrl(requestUrl, currentBaseUrl, configTab, variables);

        return BuildCurl(method, resolvedUrl, configTab, ResolveSnippetHeaders(configTab));
    }

    private static string BuildCurl(string method, string resolvedUrl, RequestConfigTabViewModel configTab,
        IEnumerable<RequestKeyValueDto> headers)
    {
        var builder = StartCurlSnippet(method, resolvedUrl, headers
            .Select(header => (header.Name.Trim(), (header.Value ?? string.Empty).Trim())));

        // multipart 用 -F 表达（文件字段带 @ 路径）；Binary 用 --data-binary 携带文件
        if (configTab.SelectedBodyMode == BodyModes.FormData)
        {
            foreach (var field in configTab.FormFields.Where(item => item.IsEnabled && !string.IsNullOrWhiteSpace(item.Name)))
            {
                if (field.FieldType == FormFieldTypes.File)
                {
                    foreach (var file in field.Files)
                    {
                        builder.Append(" \\\n  --form \"")
                            .Append(EscapeShellDoubleQuotedValue(field.Name.Trim()))
                            .Append("=@")
                            .Append(EscapeShellDoubleQuotedValue(file.Path))
                            .Append('"');
                    }
                }
                else
                {
                    // --form 会解析 @、< 和分号选项，文本字段使用原样发送模式。
                    builder.Append(" \\\n  --form-string \"")
                        .Append(EscapeShellDoubleQuotedValue(field.Name.Trim()))
                        .Append('=')
                        .Append(EscapeShellDoubleQuotedValue(field.Value ?? string.Empty))
                        .Append('"');
                }
            }

            return builder.ToString();
        }

        if (configTab.SelectedBodyMode == BodyModes.Binary && !string.IsNullOrWhiteSpace(configTab.RequestBody))
        {
            builder.Append(" \\\n  --data-binary \"@")
                .Append(EscapeShellDoubleQuotedValue(configTab.RequestBody.Trim()))
                .Append('"');
            return builder.ToString();
        }

        var bodyContent = ResolveBodyContent(configTab);
        if (!string.IsNullOrWhiteSpace(bodyContent))
        {
            builder.Append(" \\\n  --data-raw \"")
                .Append(EscapeShellDoubleQuotedValue(bodyContent))
                .Append('"');
        }

        return builder.ToString();
    }

    /// <summary>根据发送时采集的地址、请求头和正文生成命令；缺失的原始字节用文件占位。</summary>
    public static string BuildActualCurlSnippet(ActualRequestSnapshotDto actual, string bodyMode, out bool needsBodyFile)
    {
        var headers = actual.Headers.Where(header =>
            !string.Equals(header.Name, "Content-Length", StringComparison.OrdinalIgnoreCase));
        var builder = StartCurlSnippet(actual.Method, RequestExecutionService.WithoutFragment(actual.Url), headers.Select(header => (header.Name, header.Value)));
        var truncated = actual.IsBodyTruncated ?? actual.BodyText.Length >= RequestExecutionService.ActualRequestBodyPreviewCharacterLimit;
        needsBodyFile = actual.HasBody && (truncated || bodyMode is BodyModes.Binary or BodyModes.FormData
            || string.Equals(actual.BodyContentType, "multipart/form-data", StringComparison.OrdinalIgnoreCase));
        if (needsBodyFile)
            builder.Append(" \\\n  --data-binary \"@<完整请求体文件>\"");
        else if (actual.HasBody)
            builder.Append(" \\\n  --data-raw \"").Append(EscapeShellDoubleQuotedValue(actual.BodyText)).Append('"');
        return builder.ToString();
    }

    private static StringBuilder StartCurlSnippet(string method, string url, IEnumerable<(string Name, string Value)> headers)
    {
        var builder = new StringBuilder("curl --request ");
        if (method.All(char.IsAsciiLetter)) builder.Append(method);
        else builder.Append('"').Append(EscapeShellDoubleQuotedValue(method)).Append('"');
        builder.Append(" \"").Append(EscapeShellDoubleQuotedValue(url)).Append('"');
        foreach (var (name, value) in headers)
        {
            builder.Append(" \\\n  --header \"").Append(EscapeShellDoubleQuotedValue(name))
                .Append(": ").Append(EscapeShellDoubleQuotedValue(value)).Append('"');
        }
        return builder;
    }

    public static string BuildWgetSnippet(
        string method,
        string requestUrl,
        string currentBaseUrl,
        RequestConfigTabViewModel configTab,
        IReadOnlyDictionary<string, string>? variables = null)
    {
        var resolvedUrl = ResolveSnippetUrl(requestUrl, currentBaseUrl, configTab, variables);
        var builder = new StringBuilder();
        builder.Append("wget --method=")
            .Append(method)
            .Append(" \\\n  -O -");

        foreach (var header in ResolveSnippetHeaders(configTab))
        {
            builder.Append(" \\\n  --header=\"")
                .Append(EscapeShellDoubleQuotedValue(header.Name.Trim()))
                .Append(": ")
                .Append(EscapeShellDoubleQuotedValue((header.Value ?? string.Empty).Trim()))
                .Append('"');
        }

        // wget 无内建 multipart 表达：含文件字段时给出可读提示而非误导性代码；Binary 走 --body-file
        if (configTab.SelectedBodyMode == BodyModes.FormData
            && configTab.FormFields.Any(item => item.IsEnabled
                && item.FieldType == FormFieldTypes.File
                && item.Files.Count > 0))
        {
            builder.Append(" \\\n  # wget 不支持 multipart 文件上传，请改用 curl 生成的命令");
            builder.Append(" \\\n  \"")
                .Append(EscapeShellDoubleQuotedValue(resolvedUrl))
                .Append('"');
            return builder.ToString();
        }

        if (configTab.SelectedBodyMode == BodyModes.Binary && !string.IsNullOrWhiteSpace(configTab.RequestBody))
        {
            builder.Append(" \\\n  --body-file=\"")
                .Append(EscapeShellDoubleQuotedValue(configTab.RequestBody.Trim()))
                .Append('"');
        }
        else
        {
            var bodyContent = ResolveBodyContent(configTab);
            if (!string.IsNullOrWhiteSpace(bodyContent))
            {
                builder.Append(" \\\n  --body-data=\"")
                    .Append(EscapeShellDoubleQuotedValue(bodyContent))
                    .Append('"');
            }
        }

        builder.Append(" \\\n  \"")
            .Append(EscapeShellDoubleQuotedValue(resolvedUrl))
            .Append('"');

        return builder.ToString();
    }

    public static string BuildPowerShellSnippet(
        string method,
        string requestUrl,
        string currentBaseUrl,
        RequestConfigTabViewModel configTab,
        IReadOnlyDictionary<string, string>? variables = null)
    {
        var resolvedUrl = ResolveSnippetUrl(requestUrl, currentBaseUrl, configTab, variables);
        var headers = ResolveSnippetHeaders(configTab);
        var builder = new StringBuilder();

        if (headers.Count > 0)
        {
            builder.AppendLine("$headers = @{");
            // PowerShell 哈希表键忽略大小写，按 HTTP 头的分隔规则合并同名行。
            foreach (var group in headers.GroupBy(header => header.Name.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                var separator = group.Key.Equals("Cookie", StringComparison.OrdinalIgnoreCase) ? "; "
                    : group.Key.Equals("User-Agent", StringComparison.OrdinalIgnoreCase) ? " " : ", ";
                var value = string.Join(separator, group.Select(header => header.Value.Trim()));
                builder.Append("    \"")
                    .Append(EscapePowerShellDoubleQuotedValue(group.Key))
                    .Append("\" = \"")
                    .Append(EscapePowerShellDoubleQuotedValue(value))
                    .AppendLine("\"");
            }

            builder.AppendLine("}");
        }

        var hasForm = configTab.SelectedBodyMode == BodyModes.FormData && AppendPowerShellForm(builder, configTab);
        builder.Append("Invoke-WebRequest `\n")
            .Append("  -Method ")
            .Append(method)
            .Append(" `\n")
            .Append("  -Uri \"")
            .Append(EscapePowerShellDoubleQuotedValue(resolvedUrl))
            .Append('"');

        if (headers.Count > 0)
        {
            builder.Append(" `\n  -Headers $headers");
        }

        if (hasForm)
        {
            builder.Append(" `\n  -Form $form");
            return builder.ToString();
        }

        if (configTab.SelectedBodyMode == BodyModes.Binary && !string.IsNullOrWhiteSpace(configTab.RequestBody))
        {
            builder.Append(" `\n  -InFile \"")
                .Append(EscapePowerShellDoubleQuotedValue(configTab.RequestBody.Trim()))
                .Append('"');
            return builder.ToString();
        }

        var bodyContent = ResolveBodyContent(configTab);
        if (!string.IsNullOrWhiteSpace(bodyContent))
        {
            builder.Append(" `\n  -Body \"")
                .Append(EscapePowerShellDoubleQuotedValue(bodyContent))
                .Append('"');
        }

        return builder.ToString();
    }

    private static bool AppendPowerShellForm(StringBuilder builder, RequestConfigTabViewModel configTab)
    {
        // -Form 对集合逐项发送。按原键名分组，保留同名文本和多文件的顺序，避免哈希表重复声明键。
        var entries = new List<(string Name, string Value)>();
        foreach (var field in configTab.FormFields.Where(item => item.IsEnabled && !string.IsNullOrWhiteSpace(item.Name)))
        {
            var name = field.Name.Trim();
            if (field.FieldType == FormFieldTypes.File)
            {
                foreach (var file in field.Files)
                    entries.Add((name, $"(Get-Item -LiteralPath \"{EscapePowerShellDoubleQuotedValue(file.Path)}\")"));
            }
            else
            {
                entries.Add((name, $"\"{EscapePowerShellDoubleQuotedValue(field.Value ?? string.Empty)}\""));
            }
        }
        if (entries.Count == 0) return false;

        builder.AppendLine("$form = [System.Collections.Specialized.OrderedDictionary]::new([StringComparer]::Ordinal)");
        foreach (var group in entries.GroupBy(entry => entry.Name, StringComparer.Ordinal))
        {
            var values = group.Select(entry => entry.Value).ToArray();
            var expression = values.Length == 1 ? values[0] : $"@({string.Join(", ", values)})";
            builder.AppendLine($"$form[\"{EscapePowerShellDoubleQuotedValue(group.Key)}\"] = {expression}");
        }
        return true;
    }

    public static string BuildCSharpHttpClientSnippet(
        string method,
        string requestUrl,
        string currentBaseUrl,
        RequestConfigTabViewModel configTab,
        IReadOnlyDictionary<string, string>? variables = null)
    {
        var resolvedUrl = ResolveSnippetUrl(requestUrl, currentBaseUrl, configTab, variables);
        var builder = new StringBuilder();
        builder.AppendLine("using System.Collections.Generic;");
        builder.AppendLine("using System.IO;");
        builder.AppendLine("using System.Net.Http;");
        builder.AppendLine("using System.Text;");
        builder.AppendLine();
        builder.AppendLine("using var httpClient = new HttpClient();");
        builder.Append("using var request = new HttpRequestMessage(HttpMethod.")
            .Append(ToHttpMethodProperty(method))
            .Append(", \"")
            .Append(EscapeCSharpString(resolvedUrl))
            .AppendLine("\");");

        AppendCSharpContent(builder, configTab);

        foreach (var header in ResolveSnippetHeaders(configTab))
        {
            if (string.Equals(header.Name.Trim(), "Content-Type", StringComparison.OrdinalIgnoreCase))
            {
                if (configTab.SelectedBodyMode != BodyModes.FormData && !string.IsNullOrWhiteSpace(header.Value))
                {
                    builder.AppendLine("if (request.Content != null)");
                    builder.AppendLine("{");
                    builder.AppendLine("    request.Content.Headers.Remove(\"Content-Type\");");
                    builder.Append("    request.Content.Headers.TryAddWithoutValidation(\"Content-Type\", \"")
                        .Append(EscapeCSharpString(header.Value.Trim()))
                        .AppendLine("\");");
                    builder.AppendLine("}");
                }
                continue;
            }

            var name = EscapeCSharpString(header.Name.Trim());
            var value = $"\"{EscapeCSharpString((header.Value ?? string.Empty).Trim())}\"";
            // 自动附加的认证头只有一项。两个写入分支共用同一占位符，复制后只需填一次。
            if (header.Description.Length > 0)
            {
                builder.AppendLine($"const string authHeaderValue = {value};");
                value = "authHeaderValue";
            }
            builder.AppendLine($"if (!request.Headers.TryAddWithoutValidation(\"{name}\", {value}))");
            builder.AppendLine($"    request.Content?.Headers.TryAddWithoutValidation(\"{name}\", {value});");
        }

        builder.AppendLine();
        builder.AppendLine("using var response = await httpClient.SendAsync(request);");
        builder.AppendLine("var responseBody = await response.Content.ReadAsStringAsync();");

        return builder.ToString().TrimEnd();
    }

    public static string ResolveBodyContent(RequestConfigTabViewModel configTab)
    {
        // Binary 的请求体是文件路径，正文口径由各生成器以文件参数单独表达，不作为文本正文返回
        if (configTab.SelectedBodyMode is BodyModes.Binary)
        {
            return string.Empty;
        }

        if (configTab.SelectedBodyMode is BodyModes.FormData or BodyModes.FormUrlEncoded)
        {
            return string.Join("&", configTab.FormFields
                .Where(item => item.IsEnabled && !string.IsNullOrWhiteSpace(item.Name) && item.FieldType != FormFieldTypes.File)
                .Select(item =>
                    $"{Uri.EscapeDataString(item.Name.Trim())}={Uri.EscapeDataString(item.Value ?? string.Empty)}"));
        }

        return configTab.HasBodyContent ? configTab.RequestBody : string.Empty;
    }

    internal static HttpDocumentRequest BuildDocumentRequest(string method, string requestUrl,
        string currentBaseUrl, RequestConfigTabViewModel config, IReadOnlyDictionary<string, string>? variables = null)
    {
        // 先按实发顺序合并，表格从合并结果读取，保留 URL 重复项及被替换项的实际顺序。
        var url = BuildUrlCore(requestUrl, currentBaseUrl, config.PathParameters, config.QueryParameters, showBaseUrlHint: false,
            variables, config.AuthPanel?.BuildSnapshot()?.CredentialVariable);
        var query = new List<RequestKeyValueDto>();
        var address = url.Split('#', 2)[0];
        var start = address.IndexOf('?');
        if (start >= 0)
        {
            foreach (var pair in address[(start + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = pair.Split('=', 2);
                query.Add(new RequestKeyValueDto
                {
                    Name = System.Net.WebUtility.UrlDecode(parts[0]),
                    Value = parts.Length == 2 ? System.Net.WebUtility.UrlDecode(parts[1]) : string.Empty
                });
            }
        }

        if (config.AuthPanel?.BuildSnapshot() is { Mode: RequestAuthDto.ApiKey, ApiKeyLocation: "query", ApiKeyName.Length: > 0 } auth)
        {
            RequestAuthResolver.EnsureQueryKeyAvailable(url, auth.ApiKeyName);
            url = RequestAuthResolver.AppendQuery(url, auth.ApiKeyName, "***");
            query.Add(new RequestKeyValueDto { Name = auth.ApiKeyName, Value = "***", Description = "Auth · API Key" });
        }

        var headers = ResolveSnippetHeaders(config, document: true);
        var hasBody = config.SelectedBodyMode is BodyModes.FormData or BodyModes.FormUrlEncoded
            ? config.FormFields.Any(field => field.IsEnabled && !string.IsNullOrWhiteSpace(field.Name)
                && (!field.IsFileField || config.SelectedBodyMode == BodyModes.FormData && field.Files.Count > 0))
            : config.HasBodyContent && !string.IsNullOrWhiteSpace(config.RequestBody);
        var displayUrl = string.IsNullOrWhiteSpace(currentBaseUrl) && !Uri.TryCreate(url, UriKind.Absolute, out _)
            ? $"未配置 BaseUrl {(url.Length == 0 ? "/ 未填写路径" : url)}" : url;
        return new HttpDocumentRequest(displayUrl, query, headers, BuildCurl(method, url, config, headers), hasBody);
    }

    private static string ResolveSnippetUrl(
        string requestUrl,
        string currentBaseUrl,
        RequestConfigTabViewModel configTab,
        IReadOnlyDictionary<string, string>? variables)
    {
        var auth = configTab.AuthPanel?.BuildSnapshot();
        var url = BuildUrlCore(requestUrl, currentBaseUrl, configTab.PathParameters, configTab.QueryParameters, showBaseUrlHint: false,
            variables, auth?.CredentialVariable);
        if (auth is not { Mode: RequestAuthDto.ApiKey, ApiKeyLocation: "query", ApiKeyName.Length: > 0 })
            return url;

        RequestAuthResolver.EnsureQueryKeyAvailable(url, auth.ApiKeyName);
        return RequestAuthResolver.AppendQuery(url, auth.ApiKeyName, "API_KEY");
    }

    private static List<RequestKeyValueDto> ResolveSnippetHeaders(RequestConfigTabViewModel configTab, bool document = false)
    {
        var headers = configTab.Headers.Where(item => item.IsEnabled && !string.IsNullOrWhiteSpace(item.Name))
            .Select(item => new RequestKeyValueDto { Name = item.Name, Value = item.Value }).ToList();
        var panel = configTab.AuthPanel;
        var auth = panel?.BuildSnapshot();
        RequestAuthResolver.EnsureHeaderKeysAvailable(auth, headers);

        // 文本正文由工作台按 UTF-8 发送。只保留最后一个有效的显式类型，避免 curl 把 JSON 当表单解析。
        var contentType = headers.LastOrDefault(header => IsContentType(header) && !string.IsNullOrWhiteSpace(header.Value));
        headers.RemoveAll(IsContentType);
        if (configTab.SelectedBodyMode is BodyModes.RawJson or BodyModes.RawXml or BodyModes.RawText
            && !string.IsNullOrWhiteSpace(configTab.RequestBody))
        {
            headers.Add(contentType ?? new RequestKeyValueDto
            {
                Name = "Content-Type",
                Value = $"{TextMediaType(configTab.SelectedBodyMode)}; charset=utf-8"
            });
        }
        else if (contentType is not null && configTab.SelectedBodyMode is BodyModes.Binary or BodyModes.FormUrlEncoded)
        {
            headers.Add(contentType);
        }

        var mode = auth?.Mode == RequestAuthDto.Inherit ? panel?.InheritedMode : auth?.Mode;
        string? name = null;
        string? value = null;
        switch (mode)
        {
            case RequestAuthDto.Bearer:
                name = "Authorization";
                value = document ? "Bearer ***" : "Bearer <TOKEN>";
                break;
            case RequestAuthDto.Basic:
                name = "Authorization";
                value = document ? "Basic ***" : "Basic <BASE64_CREDENTIALS>";
                break;
            case RequestAuthDto.ApiKey when auth is { ApiKeyLocation: "header", ApiKeyName.Length: > 0 }:
                name = auth.ApiKeyName;
                value = document ? "***" : "<API_KEY>";
                break;
            case RequestAuthDto.ApiKey when auth is { ApiKeyLocation: "cookie", ApiKeyName.Length: > 0 }:
                name = "Cookie";
                var cookies = headers.Where(header => string.Equals(header.Name.Trim(), "Cookie", StringComparison.OrdinalIgnoreCase)).ToList();
                value = string.Join("; ", cookies.Select(header => header.Value).Append($"{auth.ApiKeyName}={(document ? "***" : "API_KEY")}"));
                foreach (var cookie in cookies)
                    headers.Remove(cookie);
                break;
        }

        if (name is not null && value is not null && !headers.Any(header => string.Equals(header.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)))
        {
            var origin = auth?.Mode == RequestAuthDto.Inherit ? "接口根" : "Auth";
            var type = mode switch { RequestAuthDto.Bearer => "Bearer", RequestAuthDto.Basic => "Basic", _ => "API Key" };
            headers.Add(new RequestKeyValueDto { Name = name, Value = value, Description = $"{origin} · {type}" });
        }
        return headers;
    }

    private static bool IsContentType(RequestKeyValueDto header) =>
        string.Equals(header.Name.Trim(), "Content-Type", StringComparison.OrdinalIgnoreCase);

    private static string TextMediaType(string mode) => mode switch
    {
        BodyModes.RawJson => "application/json",
        BodyModes.RawXml => "application/xml",
        _ => "text/plain"
    };

    private static string EscapeShellDoubleQuotedValue(string value)
    {
        return value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("$", "\\$", StringComparison.Ordinal)
            .Replace("`", "\\`", StringComparison.Ordinal);
    }

    private static string EscapePowerShellDoubleQuotedValue(string value)
    {
        return value.Replace("`", "``", StringComparison.Ordinal)
            .Replace("\"", "`\"", StringComparison.Ordinal)
            .Replace("$", "`$", StringComparison.Ordinal);
    }

    private static void AppendCSharpContent(StringBuilder builder, RequestConfigTabViewModel configTab)
    {
        // Binary 模式：请求体是文件流而非文本（路径经 EscapeCSharpString 翻倍反斜杠，须放普通字符串而非 verbatim）
        if (configTab.SelectedBodyMode == BodyModes.Binary && !string.IsNullOrWhiteSpace(configTab.RequestBody))
        {
            builder.Append("request.Content = new StreamContent(File.OpenRead(\"")
                .Append(EscapeCSharpString(configTab.RequestBody.Trim()))
                .AppendLine("\"));");
            builder.AppendLine("request.Content.Headers.TryAddWithoutValidation(\"Content-Type\", \"application/octet-stream\");");
            return;
        }

        if (configTab.SelectedBodyMode is BodyModes.FormUrlEncoded)
        {
            if (!configTab.FormFields.Any(item => item.IsEnabled && item.FieldType != FormFieldTypes.File && !string.IsNullOrWhiteSpace(item.Name)))
            {
                return;
            }
            builder.AppendLine("request.Content = new FormUrlEncodedContent(new List<KeyValuePair<string, string>>");
            builder.AppendLine("{");
            foreach (var field in configTab.FormFields.Where(item => item.IsEnabled && item.FieldType != FormFieldTypes.File && !string.IsNullOrWhiteSpace(item.Name)))
            {
                builder.Append("    new(\"")
                    .Append(EscapeCSharpString(field.Name.Trim()))
                    .Append("\", \"")
                    .Append(EscapeCSharpString(field.Value ?? string.Empty))
                    .AppendLine("\"),");
            }

            builder.AppendLine("});");
            return;
        }

        if (configTab.SelectedBodyMode is BodyModes.FormData)
        {
            if (!configTab.FormFields.Any(item => item.IsEnabled && !string.IsNullOrWhiteSpace(item.Name)))
            {
                return;
            }
            builder.AppendLine("var formData = new MultipartFormDataContent();");
            foreach (var field in configTab.FormFields.Where(item => item.IsEnabled && !string.IsNullOrWhiteSpace(item.Name)))
            {
                if (field.FieldType == FormFieldTypes.File)
                {
                    foreach (var file in field.Files)
                    {
                        // 三参 Add 写入 filename 到 Content-Disposition，与服务端上传识别口径一致
                        builder.Append("formData.Add(new StreamContent(File.OpenRead(\"")
                            .Append(EscapeCSharpString(file.Path))
                            .Append("\")), \"")
                            .Append(EscapeCSharpString(field.Name.Trim()))
                            .Append("\", \"")
                            .Append(EscapeCSharpString(file.Name))
                            .AppendLine("\");");
                    }
                }
                else
                {
                    builder.Append("formData.Add(new StringContent(\"")
                        .Append(EscapeCSharpString(field.Value ?? string.Empty))
                        .Append("\"), \"")
                        .Append(EscapeCSharpString(field.Name.Trim()))
                        .AppendLine("\");");
                }
            }

            builder.AppendLine("request.Content = formData;");
            return;
        }

        var bodyContent = ResolveBodyContent(configTab);
        if (string.IsNullOrWhiteSpace(bodyContent))
        {
            return;
        }

        var mediaType = TextMediaType(configTab.SelectedBodyMode);

        builder.Append("request.Content = new StringContent(\"")
            .Append(EscapeCSharpString(bodyContent))
            .Append("\", Encoding.UTF8, \"")
            .Append(EscapeCSharpString(mediaType))
            .AppendLine("\");");
    }

    private static string ToHttpMethodProperty(string method)
    {
        return method.Trim().ToUpperInvariant() switch
        {
            "GET" => "Get",
            "POST" => "Post",
            "PUT" => "Put",
            "DELETE" => "Delete",
            "PATCH" => "Patch",
            "HEAD" => "Head",
            "OPTIONS" => "Options",
            _ => "Get"
        };
    }

    private static string EscapeCSharpString(string value)
    {
        return value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);
    }
}
