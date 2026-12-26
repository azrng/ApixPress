using System.Text.RegularExpressions;

namespace ApixPress.App.Helpers;

internal static partial class EnvironmentBaseUrl
{
    internal const string Error = "前置 URL 无效，请检查 HTTP 或 HTTPS 协议、主机名和端口。";

    internal static bool IsValidTemplate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return true;

        // 变量可以代替完整地址、协议、主机或端口。保存时仅检查确定的错误，发送前再校验展开结果。
        var template = value.Trim();
        var sample = Variable().Replace(template, match =>
        {
            if (match.Index > 0) return "1";
            return template.AsSpan(match.Length).StartsWith("://") ? "https" : "https://example.test";
        });
        return IsValidAddress(sample);
    }

    internal static bool IsValidAddress(string value) =>
        !value.Contains("{{", StringComparison.Ordinal)
        && !value.Contains("}}", StringComparison.Ordinal)
        && Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.Scheme is "http" or "https" && uri.Host.Length > 0;

    [GeneratedRegex(@"\{\{\s*[\w.-]+\s*\}\}")]
    private static partial Regex Variable();
}
