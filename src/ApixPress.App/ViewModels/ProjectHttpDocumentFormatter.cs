using System.Text;
using ApixPress.App.Helpers;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Implementations;

namespace ApixPress.App.ViewModels;

internal sealed record HttpDocumentRequest(string Url, IReadOnlyList<RequestKeyValueDto> Query,
    IReadOnlyList<RequestKeyValueDto> Headers, string Curl, bool HasBody, string Error);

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
        var variables = new RequestExampleVariables(null, currentBaseUrl);
        var url = BuildUrlCore(requestUrl, currentBaseUrl, pathParameters, queryParameters, variables);
        variables.ThrowIfInvalid();
        return FormatDisplayUrl(url, currentBaseUrl);
    }

    private static string FormatDisplayUrl(string url, string currentBaseUrl)
    {
        if (!string.IsNullOrWhiteSpace(currentBaseUrl) || RequestExecutionService.HasHttpScheme(url)
            || Uri.TryCreate(url, UriKind.Absolute, out _))
            return url;

        return $"未配置 BaseUrl {(url.Length == 0 ? "/ 未填写路径" : url)}";
    }

    private static string BuildUrlCore(
        string requestUrl,
        string currentBaseUrl,
        IEnumerable<RequestParameterItemViewModel> pathParameters,
        IEnumerable<RequestParameterItemViewModel> queryParameters,
        RequestExampleVariables variables)
    {
        var url = RequestExecutionService.ResolveUrl(requestUrl, variables.Prefix,
            value => variables.Expand(value, "请求地址", deferMissing: true),
            pathParameters.Select(item => (item.Name, (string?)(!string.IsNullOrWhiteSpace(item.Value)
                && RequestExecutionService.IsCredentialName(item.Name) ? "CREDENTIAL" : item.Value))),
            value => variables.Expand(value, "路径参数"),
            queryParameters.Where(item => item.IsEnabled && !string.IsNullOrWhiteSpace(item.Name))
                .Select(item => (item.Name, variables.Expand(item.Value, $"Query {item.Name}"), item.ReplaceExisting)),
            variables.Report);
        variables.CheckMergedUrl(url);
        return EncodeUrlSpaces(MaskUrlCredentials(url));
    }

    // 只编码地址中的普通空格，保留已有转义、加号、重复键和无值项。
    private static string EncodeUrlSpaces(string url) => url.Replace(" ", "%20", StringComparison.Ordinal);

    private static string MaskUrlCredentials(string url)
    {
        // 完整地址变量也可能自带用户信息、令牌和重复参数，不能直接将展开值写入示例。
        // 端口无效时 Uri 解析会失败，文档里的原地址仍需遮住用户信息。
        var schemeEnd = url.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd > 0 && Uri.CheckSchemeName(url[..schemeEnd].TrimStart()))
        {
            var start = schemeEnd + 3;
            var authority = url.AsSpan(start);
            var end = authority.IndexOfAny('/', '?', '#');
            var separator = (end < 0 ? authority : authority[..end]).LastIndexOf('@');
            if (separator >= 0)
                url = url[..start] + "CREDENTIAL" + url[(start + separator)..];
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

    // 各种语言只负责转义和输出，共用一份已解析请求，避免各自处理变量、认证与表单。
    internal static (string Curl, string Wget, string PowerShell, string CSharp) BuildSnippets(
        string method, string url, string baseUrl, RequestConfigTabViewModel config, IReadOnlyDictionary<string, string> variables)
    {
        var example = ResolveExample(url, baseUrl, config, variables);
        return (BuildCurl(method, example), BuildWget(method, example),
            BuildPowerShell(method, example), BuildCSharp(method, example));
    }

    public static string BuildCurlSnippet(
        string method,
        string requestUrl,
        string currentBaseUrl,
        RequestConfigTabViewModel configTab,
        IReadOnlyDictionary<string, string>? variables = null)
    {
        return BuildCurl(method, ResolveExample(requestUrl, currentBaseUrl, configTab, variables));
    }

    private static string BuildCurl(string method, Example example)
    {
        var builder = StartCurlSnippet(method, example.Url, example.Headers
            .Select(header => (header.Name.Trim(), (header.Value ?? string.Empty).Trim())));

        // multipart 用 -F 表达（文件字段带 @ 路径）；Binary 用 --data-binary 携带文件
        if (example.BodyMode == BodyModes.FormData)
        {
            foreach (var field in example.FormFields)
            {
                if (field.FieldType == FormFieldTypes.File)
                {
                    foreach (var file in field.Files)
                    {
                        builder.Append(" \\\n  --form \"")
                            .Append(EscapeShellDoubleQuotedValue(field.Name))
                            .Append("=@")
                            .Append(EscapeShellDoubleQuotedValue(file.Path))
                            .Append('"');
                    }
                }
                else
                {
                    // --form 会解析 @、< 和分号选项，文本字段使用原样发送模式。
                    builder.Append(" \\\n  --form-string \"")
                        .Append(EscapeShellDoubleQuotedValue(field.Name))
                        .Append('=')
                        .Append(EscapeShellDoubleQuotedValue(field.Value))
                        .Append('"');
                }
            }

            return builder.ToString();
        }

        if (example.BodyMode == BodyModes.Binary && !string.IsNullOrWhiteSpace(example.RequestBody))
        {
            builder.Append(" \\\n  --data-binary \"@")
                .Append(EscapeShellDoubleQuotedValue(example.RequestBody))
                .Append('"');
            return builder.ToString();
        }

        var bodyContent = ResolveBodyContent(example);
        if (example.HasBody)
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
        var url = EncodeUrlSpaces(RequestExecutionService.WithoutFragment(actual.Url));
        var builder = StartCurlSnippet(actual.Method, url, headers.Select(header => (header.Name, header.Value)));
        var truncated = actual.IsBodyTruncated ?? actual.BodyText.Length >= RequestExecutionService.ActualRequestBodyPreviewCharacterLimit;
        needsBodyFile = actual.HasBody && (truncated || bodyMode is BodyModes.Binary or BodyModes.FormData
            || string.Equals(actual.BodyContentType, "multipart/form-data", StringComparison.OrdinalIgnoreCase));
        if (needsBodyFile)
            builder.Append(" \\\n  --data-binary \"@<完整请求体文件>\"");
        else if (actual.HasBody)
            builder.Append(" \\\n  --data-raw \"").Append(EscapeShellDoubleQuotedValue(actual.BodyText)).Append('"');
        return builder.ToString();
    }

    // HttpClient 发送前会合并同名字段。保留顺序和空项，避免重放时「空值 + 非空值」变成不同的字段列表。
    private static IEnumerable<(string Name, string Value)> CombineHeaders(IEnumerable<(string Name, string Value)> headers)
    {
        foreach (var group in headers.GroupBy(header => header.Name.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            var separator = group.Key.Equals("Cookie", StringComparison.OrdinalIgnoreCase) ? "; "
                : group.Key.Equals("User-Agent", StringComparison.OrdinalIgnoreCase) ? " " : ", ";
            yield return (group.Key, string.Join(separator, group.Select(header => header.Value)));
        }
    }

    private static StringBuilder StartCurlSnippet(string method, string url, IEnumerable<(string Name, string Value)> headers)
    {
        var builder = new StringBuilder("curl --request ");
        if (method.All(char.IsAsciiLetter)) builder.Append(method);
        else builder.Append('"').Append(EscapeShellDoubleQuotedValue(method)).Append('"');
        // 引号只阻止 Shell 展开，curl 自己仍会把方括号范围和花括号列表拆成多次请求。
        builder.Append(" --globoff \"").Append(EscapeShellDoubleQuotedValue(url)).Append('"');
        foreach (var (name, value) in CombineHeaders(headers))
        {
            builder.Append(" \\\n  --header \"").Append(EscapeShellDoubleQuotedValue(name));
            // curl 的「名称:」会移除请求头，「名称;」才会发送存在且值为空的字段。
            if (string.IsNullOrWhiteSpace(value))
                builder.Append(';');
            else
                builder.Append(": ").Append(EscapeShellDoubleQuotedValue(value));
            builder.Append('"');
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
        return BuildWget(method, ResolveExample(requestUrl, currentBaseUrl, configTab, variables));
    }

    private static string BuildWget(string method, Example example)
    {
        if (example.BodyMode == BodyModes.FormData)
            return "wget 不支持直接生成 multipart/form-data 请求，请切换到 cURL、PowerShell 或 C#。";

        var builder = new StringBuilder();
        builder.Append("wget --method=")
            .Append(method)
            .Append(" \\\n  -O -");

        // wget 重复指定同名请求头时只发送最后一条，需在生成命令前按实发规则合并。
        foreach (var (name, value) in CombineHeaders(example.Headers.Select(header => (header.Name, header.Value.Trim()))))
        {
            builder.Append(" \\\n  --header=\"")
                .Append(EscapeShellDoubleQuotedValue(name))
                .Append(": ")
                .Append(EscapeShellDoubleQuotedValue(value))
                .Append('"');
        }

        if (example.BodyMode == BodyModes.Binary && !string.IsNullOrWhiteSpace(example.RequestBody))
        {
            builder.Append(" \\\n  --body-file=\"")
                .Append(EscapeShellDoubleQuotedValue(example.RequestBody))
                .Append('"');
        }
        else
        {
            var bodyContent = ResolveBodyContent(example);
            if (example.HasBody)
            {
                builder.Append(" \\\n  --body-data=\"")
                    .Append(EscapeShellDoubleQuotedValue(bodyContent))
                    .Append('"');
            }
        }

        builder.Append(" \\\n  \"")
            .Append(EscapeShellDoubleQuotedValue(example.Url))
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
        return BuildPowerShell(method, ResolveExample(requestUrl, currentBaseUrl, configTab, variables));
    }

    private static string BuildPowerShell(string method, Example example)
    {
        var headers = example.Headers;
        var builder = new StringBuilder();

        if (headers.Count > 0)
        {
            builder.AppendLine("$headers = @{");
            // PowerShell 哈希表键忽略大小写，按 HTTP 头的分隔规则合并同名行。
            foreach (var (name, value) in CombineHeaders(headers.Select(header => (header.Name, header.Value.Trim()))))
            {
                builder.Append("    \"")
                    .Append(EscapePowerShellDoubleQuotedValue(name))
                    .Append("\" = \"")
                    .Append(EscapePowerShellDoubleQuotedValue(value))
                    .AppendLine("\"");
            }

            builder.AppendLine("}");
        }

        // -Form 按键分组，无法保留交错的同名字段和文件。直接按工作台的顺序逐项添加。
        var hasForm = example.BodyMode == BodyModes.FormData && example.HasBody;
        if (hasForm)
            AppendPowerShellForm(builder, example);

        var nextParameter = hasForm ? " `\n      " : " `\n  ";
        builder.Append(hasForm ? "    Invoke-WebRequest" : "Invoke-WebRequest")
            .Append(nextParameter).Append("-Method ")
            .Append(method)
            .Append(nextParameter).Append("-Uri \"")
            .Append(EscapePowerShellDoubleQuotedValue(example.Url))
            .Append('"');

        if (headers.Count > 0)
            builder.Append(nextParameter).Append("-Headers $headers");

        if (hasForm)
        {
            builder.Append(nextParameter).AppendLine("-Body $form")
                .AppendLine("} finally {")
                .AppendLine("    $form.Dispose()")
                .Append('}');
        }
        else if (!example.HasBody)
        {
            // 不指定时 Invoke-WebRequest 会给空 POST 添加表单类型。
            if (method.Equals("POST", StringComparison.OrdinalIgnoreCase))
                builder.Append(nextParameter).Append("-ContentType \"\"");
        }
        else if (example.BodyMode == BodyModes.Binary)
        {
            builder.Append(nextParameter).Append("-InFile ([WildcardPattern]::Escape(\"")
                .Append(EscapePowerShellDoubleQuotedValue(example.RequestBody))
                .Append("\"))");
        }
        else
        {
            builder.Append(nextParameter).Append("-Body \"")
                .Append(EscapePowerShellDoubleQuotedValue(ResolveBodyContent(example)))
                .Append('"');
        }

        return builder.ToString();
    }

    private static void AppendPowerShellForm(StringBuilder builder, Example example)
    {
        builder.AppendLine("$form = [System.Net.Http.MultipartFormDataContent]::new()")
            .AppendLine("try {");
        foreach (var field in example.FormFields)
        {
            var name = EscapePowerShellDoubleQuotedValue(field.Name);
            if (field.FieldType == FormFieldTypes.File)
            {
                foreach (var file in field.Files)
                {
                    var path = EscapePowerShellDoubleQuotedValue(file.Path);
                    var filename = EscapePowerShellDoubleQuotedValue(file.Name);
                    builder.AppendLine($"    $file = Get-Item -LiteralPath \"{path}\" -ErrorAction Stop")
                        .AppendLine("    $part = [System.Net.Http.StreamContent]::new($file.OpenRead())")
                        .AppendLine("    $part.Headers.ContentType = 'application/octet-stream'")
                        .AppendLine($"    $form.Add($part, \"{name}\", \"{filename}\")");
                }
            }
            else
            {
                var value = EscapePowerShellDoubleQuotedValue(field.Value);
                builder.AppendLine($"    $form.Add([System.Net.Http.StringContent]::new(\"{value}\"), \"{name}\")");
            }
        }
    }

    public static string BuildCSharpHttpClientSnippet(
        string method,
        string requestUrl,
        string currentBaseUrl,
        RequestConfigTabViewModel configTab,
        IReadOnlyDictionary<string, string>? variables = null)
    {
        return BuildCSharp(method, ResolveExample(requestUrl, currentBaseUrl, configTab, variables));
    }

    private static string BuildCSharp(string method, Example example)
    {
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
            .Append(EscapeCSharpString(example.Url))
            .AppendLine("\");");

        AppendCSharpContent(builder, example);

        foreach (var header in example.Headers)
        {
            if (string.Equals(header.Name.Trim(), "Content-Type", StringComparison.OrdinalIgnoreCase))
            {
                if (example.BodyMode != BodyModes.FormData && !string.IsNullOrWhiteSpace(header.Value))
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

    // 单独读取正文时不解析无关的 URL、请求头或认证配置。
    public static string ResolveBodyContent(RequestConfigTabViewModel configTab) => configTab.SelectedBodyMode switch
    {
        BodyModes.FormData or BodyModes.FormUrlEncoded => EncodeFields(configTab.FormFields
            .Where(item => item.IsEnabled && !item.IsFileField && !string.IsNullOrWhiteSpace(item.Name))
            .Select(item => (item.Name, item.Value))),
        BodyModes.RawText or BodyModes.RawJson or BodyModes.RawXml => configTab.RequestBody,
        _ => string.Empty
    };

    private static string EncodeFields(IEnumerable<(string Name, string Value)> fields) =>
        string.Join("&", fields.Select(item => $"{Uri.EscapeDataString(item.Name)}={Uri.EscapeDataString(item.Value)}"));

    private static string ResolveBodyContent(Example example)
    {
        // Binary 的请求体是文件路径，正文口径由各生成器以文件参数单独表达，不作为文本正文返回
        if (example.BodyMode is BodyModes.Binary)
        {
            return string.Empty;
        }

        if (example.BodyMode == BodyModes.FormUrlEncoded)
        {
            // 与 FormUrlEncodedContent 一致。字面加号在这一步前已经编码为 %2B。
            return EncodeFields(example.FormFields.Select(item => (item.Name, item.Value)))
                .Replace("%20", "+", StringComparison.Ordinal);
        }

        return example.RequestBody;
    }

    internal static HttpDocumentRequest BuildDocumentRequest(string method, string requestUrl,
        string currentBaseUrl, RequestConfigTabViewModel config, IReadOnlyDictionary<string, string>? variables = null)
    {
        // 先按实发顺序合并，表格从合并结果读取，保留 URL 重复项及被替换项的实际顺序。
        var example = ResolveExample(requestUrl, currentBaseUrl, config, variables, document: true);
        var url = example.Url;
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

        if (example.QueryAuthApplied)
            query[^1] = new RequestKeyValueDto { Name = query[^1].Name, Value = "***", Description = "Auth · API Key" };

        var displayUrl = FormatDisplayUrl(url, currentBaseUrl);
        var curl = example.Error.Length > 0 ? $"请求示例生成失败：{example.Error}" : BuildCurl(method, example);
        return new HttpDocumentRequest(displayUrl, query, example.Headers, curl, example.HasBody, example.Error);
    }

    private sealed record Example(string Url, List<RequestKeyValueDto> Headers, string BodyMode, string RequestBody,
        List<FormFieldDto> FormFields, bool HasBody, bool QueryAuthApplied, string Error);

    private static Example ResolveExample(string requestUrl, string currentBaseUrl, RequestConfigTabViewModel config,
        IReadOnlyDictionary<string, string>? variables, bool document = false)
    {
        var context = new RequestExampleVariables(variables, currentBaseUrl, config.AuthPanel);
        var url = BuildUrlCore(requestUrl, currentBaseUrl, config.PathParameters, config.QueryParameters, context);
        var queryAuthApplied = false;
        if (context.Auth is { Mode: RequestAuthDto.ApiKey } auth)
        {
            try
            {
                var (location, name) = RequestAuthResolver.ResolveApiKeyTarget(auth, url);
                if (location == "query")
                {
                    url = RequestAuthResolver.AppendQuery(url, name, document ? "***" : "API_KEY");
                    queryAuthApplied = true;
                }
            }
            catch (RequestAuthValidationException error)
            {
                context.Report(error.Message);
            }
        }

        var mode = config.SelectedBodyMode;
        var body = mode switch
        {
            BodyModes.RawText or BodyModes.RawJson or BodyModes.RawXml => context.Body(mode, config.RequestBody),
            BodyModes.Binary => context.Expand(config.RequestBody, "二进制文件路径"),
            _ => string.Empty
        };
        var fields = new List<FormFieldDto>();
        if (mode is BodyModes.FormData or BodyModes.FormUrlEncoded)
        {
            var configured = config.FormFields.Select(RequestConfigTabViewModel.ToFormFieldDto);
            foreach (var field in RequestExecutionService.ActiveFormFields(mode, configured))
            {
                var name = mode == BodyModes.FormUrlEncoded ? context.Expand(field.Name, "表单字段名") : field.Name;
                var value = field.FieldType == FormFieldTypes.File ? string.Empty : RequestExecutionService.IsCredentialName(name)
                    ? "CREDENTIAL" : context.Expand(field.Value, $"表单 {field.Name}");
                fields.Add(new() { Name = name, Value = value, FieldType = field.FieldType, Files = field.Files });
            }
        }

        // 文本模板即使展开为空，实发仍有零字节正文及媒体类型。表单不读取其他模式保留的草稿。
        var source = mode is BodyModes.FormData or BodyModes.FormUrlEncoded ? string.Empty : config.RequestBody;
        var hasBody = RequestExecutionService.HasRequestContent(mode, source, fields);
        var headers = ResolveSnippetHeaders(config, context, hasBody, document);
        if (!document)
            context.ThrowIfInvalid();
        return new Example(url, headers, mode, body, fields, hasBody, queryAuthApplied, context.Error);
    }

    private static List<RequestKeyValueDto> ResolveSnippetHeaders(RequestConfigTabViewModel configTab,
        RequestExampleVariables context, bool hasContent, bool document)
    {
        var panel = configTab.AuthPanel;
        var auth = context.Auth;
        var manual = configTab.Headers.Where(item => item.IsEnabled && !string.IsNullOrWhiteSpace(item.Name));
        var modeName = configTab.SelectedBodyMode;
        var headers = RequestExecutionService.ResolveHeaders(manual.Select(RequestConfigTabViewModel.ToKeyValue),
                modeName, hasContent, context.Header)
            .Select(item => new RequestKeyValueDto { Name = item.Name, Value = item.Value }).ToList();

        // 这两种类型由 .NET 的内容对象设置，命令行工具缺省时可能改发为其他类型。
        if (hasContent && modeName is (BodyModes.Binary or BodyModes.FormUrlEncoded)
            && !headers.Any(header => header.Name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)))
        {
            var type = modeName == BodyModes.Binary ? "application/octet-stream" : "application/x-www-form-urlencoded";
            headers.Add(new() { Name = "Content-Type", Value = type });
        }

        try
        {
            context.ValidateHeaderKeys(manual);
        }
        catch (RequestAuthValidationException error)
        {
            context.Report(error.Message);
            return headers;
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
            .Replace("“", "`“", StringComparison.Ordinal)
            .Replace("”", "`”", StringComparison.Ordinal)
            .Replace("„", "`„", StringComparison.Ordinal)
            .Replace("$", "`$", StringComparison.Ordinal);
    }

    private static void AppendCSharpContent(StringBuilder builder, Example example)
    {
        // Binary 模式：请求体是文件流而非文本（路径经 EscapeCSharpString 翻倍反斜杠，须放普通字符串而非 verbatim）
        if (example.BodyMode == BodyModes.Binary && !string.IsNullOrWhiteSpace(example.RequestBody))
        {
            builder.Append("request.Content = new StreamContent(File.OpenRead(\"")
                .Append(EscapeCSharpString(example.RequestBody))
                .AppendLine("\"));");
            return;
        }

        if (example.BodyMode is BodyModes.FormUrlEncoded)
        {
            if (example.FormFields.Count == 0)
            {
                return;
            }
            builder.AppendLine("request.Content = new FormUrlEncodedContent(new List<KeyValuePair<string, string>>");
            builder.AppendLine("{");
            foreach (var field in example.FormFields)
            {
                builder.Append("    new(\"")
                    .Append(EscapeCSharpString(field.Name))
                    .Append("\", \"")
                    .Append(EscapeCSharpString(field.Value))
                    .AppendLine("\"),");
            }

            builder.AppendLine("});");
            return;
        }

        if (example.BodyMode is BodyModes.FormData)
        {
            if (example.FormFields.Count == 0)
            {
                return;
            }
            builder.AppendLine("var formData = new MultipartFormDataContent();");
            builder.AppendLine("request.Content = formData;");
            foreach (var field in example.FormFields)
            {
                if (field.FieldType == FormFieldTypes.File)
                {
                    foreach (var file in field.Files)
                    {
                        // 三参 Add 写入 filename 到 Content-Disposition，与服务端上传识别口径一致
                        builder.Append("formData.Add(new StreamContent(File.OpenRead(\"")
                            .Append(EscapeCSharpString(file.Path))
                            .AppendLine("\"))")
                            .Append("    { Headers = { ContentType = new(\"application/octet-stream\") } }, \"")
                            .Append(EscapeCSharpString(field.Name))
                            .Append("\", \"")
                            .Append(EscapeCSharpString(file.Name))
                            .AppendLine("\");");
                    }
                }
                else
                {
                    builder.Append("formData.Add(new StringContent(\"")
                        .Append(EscapeCSharpString(field.Value))
                        .Append("\"), \"")
                        .Append(EscapeCSharpString(field.Name))
                        .AppendLine("\");");
                }
            }

            return;
        }

        var bodyContent = ResolveBodyContent(example);
        if (!example.HasBody)
        {
            return;
        }

        var mediaType = RequestExecutionService.TextMediaType(example.BodyMode);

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
