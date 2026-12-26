using System.Text.Json;
using System.Text.RegularExpressions;
using ApixPress.App.Helpers;
using ApixPress.App.Models.DTOs;

namespace ApixPress.App.Services.Implementations;

public sealed partial class RequestExecutionService
{
    private static string Origin(Uri uri) => uri.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped);

    private static string DescribeTarget(Uri target, RequestSnapshotDto request)
    {
        // 查询串、用户信息及展开后的路径参数都可能带值。只在路径为固定文本时显示它。
        var path = request.Url.Split('?', '#')[0];
        return path.Contains("{{", StringComparison.Ordinal) || RequestPathParameterTemplate.ExtractNames(path).Count > 0
            ? Origin(target)
            : Origin(target) + target.AbsolutePath;
    }

    internal static bool IsCredentialName(string name) =>
        name.Trim().Replace("-", "").Replace("_", "").Replace(".", "").ToLowerInvariant() is
            "authorization" or "proxyauthorization" or "cookie" or "setcookie" or "sessionid"
            or "token" or "accesstoken" or "refreshtoken" or "idtoken" or "authtoken" or "xauthtoken"
            or "apitoken" or "xaccesstoken" or "sessiontoken" or "bearer" or "bearertoken" or "jwt" or "apikey" or "xapikey" or "accesskey"
            or "password" or "passwd" or "pwd" or "secret" or "clientsecret" or "apisecret" or "secretkey";

    private static HashSet<string> CollectCredentialSources(RequestSnapshotDto request,
        IReadOnlyDictionary<string, string> variables, Uri target, OutgoingRequestAuth? auth)
    {
        var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (auth is not null)
            sources.Add(auth.Details.Source == "interfaceRoot" ? "接口根认证" : "请求认证");

        // 只收集模板中的名称，绝不把展开后的字段值拼进确认框。
        void Inspect(string location, string name, string value)
        {
            if (IsCredentialName(name) && !string.IsNullOrWhiteSpace(ReplaceVariables(value, variables)))
                sources.Add($"{location} · {name.Trim()}");
            foreach (Match match in VariableRegex().Matches(value))
            {
                var key = match.Groups[1].Value;
                if (IsCredentialName(key) && variables.TryGetValue(key, out var resolved) && !string.IsNullOrWhiteSpace(resolved))
                    sources.Add($"{location} · {key}");
            }
        }

        var url = request.Url.Split('#', 2)[0].Split('?', 2);
        Inspect("URL", "", url[0]);
        if (target.UserInfo.Length > 0) sources.Add("URL · 用户信息");
        foreach (var name in RequestPathParameterTemplate.ExtractNames(url[0]))
        {
            var parameter = request.PathParameters.FirstOrDefault(row =>
                string.Equals(row.Name.Trim(), name, StringComparison.OrdinalIgnoreCase));
            if (parameter is not null) Inspect("Path", name, parameter.Value);
        }

        var query = request.QueryParameters.Where(row => row.IsEnabled && !string.IsNullOrWhiteSpace(row.Name)).ToList();
        if (url.Length == 2)
        {
            var replaced = query.Where(row => row.ReplaceExisting).Select(row => row.Name).ToHashSet(StringComparer.Ordinal);
            foreach (var pair in ParseKeyValuePairs(url[1]))
            {
                if (replaced.Contains(ReplaceVariables(pair.Key, variables))) continue;
                Inspect("URL", "", pair.Key);
                Inspect("URL", "", pair.Value);
            }
        }
        // 整个地址也可能来自普通变量，补查合并后 URL 自带的字段名，排除表格追加的部分。
        foreach (var pair in ParseKeyValuePairs(target.Query.TrimStart('?')).SkipLast(query.Count))
            if (IsCredentialName(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value))
                sources.Add($"URL · {pair.Key.Trim()}");
        foreach (var row in query) Inspect("Query", row.Name, row.Value);
        foreach (var row in request.Headers.Where(row => row.IsEnabled && !string.IsNullOrWhiteSpace(row.Name)))
            Inspect("Headers", row.Name, row.Value);

        if (request.BodyMode is BodyModes.FormData or BodyModes.FormUrlEncoded)
        {
            var fields = request.FormFields.Count > 0 ? request.FormFields : FormFieldContentCodec.Parse(request.BodyContent);
            foreach (var field in fields.Where(field => field.IsEnabled && field.FieldType != FormFieldTypes.File
                         && !string.IsNullOrWhiteSpace(field.Name)))
            {
                if (request.BodyMode == BodyModes.FormUrlEncoded)
                    Inspect("表单", "", field.Name);
                Inspect("表单", field.Name, field.Value);
            }
        }
        else if (request.BodyMode is BodyModes.RawJson or BodyModes.RawXml or BodyModes.RawText)
        {
            Inspect(request.BodyMode == BodyModes.RawJson ? "JSON" : "正文", "", request.BodyContent);
            if (request.BodyMode == BodyModes.RawJson)
            {
                try
                {
                    using var json = JsonDocument.Parse(request.BodyContent);
                    InspectJson(json.RootElement);
                    return sources;
                }
                catch (JsonException)
                {
                    // 未加引号的变量占位符会令模板暂时不符合 JSON 语法，继续按文本检查字段名。
                }
            }
            foreach (Match match in BodyFieldRegex().Matches(request.BodyContent))
            {
                var key = match.Groups[1].Value;
                if (IsCredentialName(key)) sources.Add($"正文 · {key}");
            }
        }
        return sources;

        void InspectJson(JsonElement value)
        {
            if (value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in value.EnumerateArray()) InspectJson(item);
            }
            else if (value.ValueKind == JsonValueKind.Object)
            {
                foreach (var field in value.EnumerateObject())
                {
                    if (IsCredentialName(field.Name) && field.Value.ValueKind != JsonValueKind.Null
                        && (field.Value.ValueKind != JsonValueKind.String || !string.IsNullOrWhiteSpace(field.Value.GetString())))
                        sources.Add($"JSON · {field.Name}");
                    InspectJson(field.Value);
                }
            }
        }
    }

    [GeneratedRegex("""(?:^|[<\s&{,])["']?([\w.-]+)["']?\s*[:=>]""")]
    private static partial Regex BodyFieldRegex();
}
