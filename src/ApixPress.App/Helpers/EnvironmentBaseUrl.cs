using System.Text.RegularExpressions;

namespace ApixPress.App.Helpers;

internal static partial class EnvironmentBaseUrl
{
    private const string Error = "前置 URL 无效，请检查 HTTP 或 HTTPS 协议、主机名和端口。";

    internal static bool IsValidTemplate(string? value) => GetTemplateError(value).Length == 0;

    internal static string GetTemplateError(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;

        // 变量可以代替完整地址、协议、主机或端口。保存时仅检查确定的错误，发送前再校验展开结果。
        var template = value.Trim();
        var sample = Variable().Replace(template, match =>
        {
            if (match.Index > 0) return "1";
            return template.AsSpan(match.Length).StartsWith("://") ? "https" : "https://example.test";
        });
        return GetAddressError(sample);
    }

    internal static string GetAddressError(string value)
    {
        if (value.Contains('?') || value.Contains('#'))
            return "前置 URL 不能含查询串或片段，请将查询参数移到请求配置并移除片段。";

        return !value.Contains("{{", StringComparison.Ordinal)
            && !value.Contains("}}", StringComparison.Ordinal)
            && Uri.TryCreate(value, UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https" && uri.Host.Length > 0 ? string.Empty : Error;
    }

    // 显式使用前置地址的请求在展开后也是绝对地址，仍需检查原前缀。
    internal static bool StartsWithBaseUrl(string url)
    {
        var match = Variable().Match(url.TrimStart());
        return match.Success && match.Index == 0 && match.Groups[1].Value.Equals("baseUrl", StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"\{\{\s*([\w.-]+)\s*\}\}")]
    private static partial Regex Variable();
}
