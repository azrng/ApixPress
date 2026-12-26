using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ApixPress.App.Helpers;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Implementations;

namespace ApixPress.App.ViewModels;

/// <summary>仅用于文档与代码示例。保留未解析的模板和错误位置，不改写编辑器或实际发送的数据。</summary>
internal sealed partial class RequestExampleVariables(
    IReadOnlyDictionary<string, string>? values, string baseUrl, RequestAuthPanelViewModel? auth = null)
{
    public RequestAuthDto? Auth { get; } = auth?.BuildSnapshot();
    private readonly HashSet<string> _errors = [];

    public string Error => string.Join(" ", _errors);
    public void Report(string message) => _errors.Add(message);

    public void ThrowIfInvalid()
    {
        if (_errors.Count > 0)
            throw new InvalidOperationException(Error);
    }

    public string Prefix()
    {
        if (string.IsNullOrWhiteSpace(baseUrl)) return string.Empty;
        var prefix = Expand(baseUrl, "前置 URL", allowBaseUrl: false);
        if (EnvironmentBaseUrl.GetAddressError(prefix) is { Length: > 0 } error)
            Report(error);
        return prefix;
    }

    public string Expand(string input, string location, bool deferMissing = false, bool allowBaseUrl = true)
    {
        return RequestExecutionService.VariableRegex().Replace(input, match =>
        {
            var key = match.Groups[1].Value;
            if (allowBaseUrl && key.Equals("baseUrl", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(baseUrl))
                return Prefix();
            if (RequestExecutionService.IsCredentialName(key) || key.Equals(Auth?.CredentialVariable, StringComparison.OrdinalIgnoreCase)
                || auth is { IsInherited: true } && auth.InheritedCredentialVariables.Contains(key, StringComparer.OrdinalIgnoreCase))
            {
                // 单独核对目标时，凭据占位符不能被误判为可拼接 BaseUrl 的相对路径。
                return deferMissing && input.Length == match.Length ? match.Value : "CREDENTIAL";
            }
            if (values is not null && values.TryGetValue(key, out var value))
                return value;
            if (!deferMissing)
                Missing(location, key);
            return match.Value;
        });
    }

    public void CheckMergedUrl(string url)
    {
        // URL 自带参数可被 Query 表格替换，合并前不能断定未定义的变量仍然生效。
        var start = url.IndexOf('?');
        foreach (Match match in RequestExecutionService.VariableRegex().Matches(url))
            Missing(start >= 0 && match.Index > start ? "URL 的 Query" : "请求地址", match.Groups[1].Value);
    }

    private void Missing(string location, string key) => Report($"{location} 缺少变量 {key}。");

    public void ValidateHeaderKeys(IEnumerable<RequestParameterItemViewModel> manual)
    {
        // Cookie 冲突要在替换凭据前检查，真实值只用于判断，不写入示例。
        if (Auth?.Mode is not (RequestAuthDto.ApiKey or RequestAuthDto.Basic or RequestAuthDto.Bearer)) return;
        var active = values;
        if (Auth.ApiKeyLocation == "cookie" && values is not null && baseUrl.Length > 0)
            active = new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase)
            {
                ["baseUrl"] = RequestExecutionService.ReplaceVariables(baseUrl, values)
            };
        RequestAuthResolver.EnsureHeaderKeysAvailable(Auth, manual.Select(item =>
            new RequestKeyValueDto { Name = item.Name, Value = item.Value }), active);
    }

    public string Header(string name, string value)
    {
        if (name.Trim().Equals("Cookie", StringComparison.OrdinalIgnoreCase))
        {
            // Cookie 保留键名和顺序，值沿用凭据占位符。整行由变量提供时不展开该变量。
            return string.Join(";", value.Split(';').Select(pair =>
            {
                var index = pair.IndexOf('=');
                return index > 0 ? pair[..(index + 1)] + "CREDENTIAL" : "CREDENTIAL";
            }));
        }
        if (!RequestExecutionService.IsCredentialName(name))
            return Expand(value, $"Header {name}");
        foreach (var scheme in new[] { "Bearer ", "Basic " })
            if (value.StartsWith(scheme, StringComparison.OrdinalIgnoreCase))
                return scheme + "CREDENTIAL";
        return "CREDENTIAL";
    }

    public string Body(string mode, string text)
    {
        // 优先遮住凭据字段的模板，避免普通别名的值含引号时破坏正文结构。展开后再检查动态字段名。
        var template = text.Contains("{{") ? MaskFields(mode, text) : text;
        var body = Expand(template, mode == BodyModes.RawJson ? "JSON 正文" : "请求正文");
        return MaskFields(mode, body);
    }

    private static string MaskFields(string mode, string body)
    {
        if (mode == BodyModes.RawJson)
        {
            try
            {
                return MaskJson(body);
            }
            catch (Exception error) when (error is JsonException or InvalidOperationException)
            {
                // 未加引号的变量可能使模板暂时不是合法 JSON，仍按文本字段识别凭据。
            }
        }
        return TextField().Replace(body, match => RequestExecutionService.IsCredentialName(match.Groups[2].Value)
            ? match.Groups[1].Value + "CREDENTIAL" : match.Value);
    }

    // 只替换敏感字段的值，普通 JSON 的空格、转义、字段顺序及重复键保持原样。
    private static string MaskJson(string body)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var reader = new Utf8JsonReader(bytes);
        StringBuilder? output = null;
        var offset = 0;
        while (reader.Read())
        {
            if (reader.TokenType != JsonTokenType.PropertyName
                || !RequestExecutionService.IsCredentialName(reader.GetString()!) || !reader.Read())
                continue;
            output ??= new StringBuilder();
            output.Append(Encoding.UTF8.GetString(bytes, offset, (int)reader.TokenStartIndex - offset));
            output.Append("\"CREDENTIAL\"");
            reader.Skip();
            offset = (int)reader.BytesConsumed;
        }
        return output?.Append(Encoding.UTF8.GetString(bytes, offset, bytes.Length - offset)).ToString() ?? body;
    }

    [GeneratedRegex("""((?:^|[<\s&{,])["']?([\w.-]+)["']?\s*[:=>]\s*["']?)(?:\{\{\s*[\w.-]+\s*\}\}|[^<"'&\r\n,}])*""")]
    private static partial Regex TextField();
}
