using System.Text;
using ApixPress.App.Models.DTOs;

namespace ApixPress.App.Helpers;

internal static class CurlPasteParser
{
    internal static bool IsCurlCommand(string text)
    {
        var trimmed = text.AsSpan().TrimStart();
        var separator = trimmed.IndexOfAny(" \t\r\n");
        var command = separator < 0 ? trimmed : trimmed[..separator];
        return command.Equals("curl", StringComparison.OrdinalIgnoreCase)
            || command.Equals("curl.exe", StringComparison.OrdinalIgnoreCase);
    }

    internal static (RequestSnapshotDto Snapshot, bool FollowRedirects) Parse(string text)
    {
        var arguments = ReadArguments(RestoreChatFormatting(text));
        string? url = null;
        string? method = null;
        var followRedirects = false;
        var headers = new List<RequestKeyValueDto>();
        var bodyParts = new List<string>();
        for (var index = 1; index < arguments.Count; index++)
        {
            var argument = arguments[index];
            var equals = argument.StartsWith("--", StringComparison.Ordinal) ? argument.IndexOf('=') : -1;
            var option = equals < 0 ? argument : argument[..equals];
            string ReadValue()
            {
                if (equals >= 0) return argument[(equals + 1)..];
                if (++index == arguments.Count) throw new FormatException($"参数 {option} 缺少值。");
                return arguments[index];
            }

            switch (option)
            {
                case "-g" or "--globoff" when equals < 0:
                    // 工作台只发送一个地址，直接保留 URL 中的方括号和花括号。
                    break;
                case "-L" or "--location" when equals < 0:
                    followRedirects = true;
                    break;
                case "-X" or "--request":
                    method = ReadValue().ToUpperInvariant();
                    break;
                case "-H" or "--header":
                    headers.Add(ReadHeader(ReadValue()));
                    break;
                case "-d" or "--data" or "--data-raw" or "--data-binary" or "--data-ascii":
                    var bodyPart = ReadValue();
                    if (option != "--data-raw" && bodyPart.StartsWith('@'))
                        throw new FormatException("带文件路径的正文请在工作台中手动选择。");
                    bodyParts.Add(bodyPart);
                    break;
                case "--url":
                    if (url is not null) throw new FormatException("一次只能粘贴一条请求地址。");
                    url = ReadValue();
                    break;
                default:
                    if (argument.StartsWith('-'))
                        throw new FormatException($"暂不支持参数 {option}。");
                    if (url is not null) throw new FormatException("一次只能粘贴一条请求地址。");
                    url = argument;
                    break;
            }
        }

        url = NormalizeUrl(url);
        var body = string.Join("&", bodyParts);
        if (bodyParts.Count > 0 && string.IsNullOrWhiteSpace(body))
            throw new FormatException("工作台暂不支持仅由空白字符组成的正文。");

        return (new RequestSnapshotDto
        {
            Method = method ?? (bodyParts.Count == 0 ? "GET" : "POST"),
            Url = url,
            Headers = headers,
            BodyMode = bodyParts.Count == 0 ? BodyModes.None : ResolveBodyMode(headers),
            BodyContent = body
        }, followRedirects);
    }

    private static RequestKeyValueDto ReadHeader(string value)
    {
        var separator = value.IndexOf(':');
        var empty = separator < 0 && value.EndsWith(';');
        var name = empty ? value[..^1].Trim() : separator < 0 ? string.Empty : value[..separator].Trim();
        if (name.Length == 0 || name.Any(c => !char.IsAsciiLetterOrDigit(c) && !"!#$%&'*+-.^`_|~".Contains(c))
            || value.Contains('\r') || value.Contains('\n'))
            throw new FormatException("请求头须采用「名称: 值」格式，每项占一行。");

        var headerValue = empty ? string.Empty : value[(separator + 1)..].Trim();
        if (!empty && headerValue.Length == 0)
            throw new FormatException($"工作台暂不支持用空值移除请求头 {name}。");
        return new RequestKeyValueDto { Name = name, Value = headerValue, IsEnabled = true };
    }

    private static string ResolveBodyMode(List<RequestKeyValueDto> headers)
    {
        var contentType = headers.LastOrDefault(header => header.Name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))?.Value;
        if (contentType is null)
        {
            // cURL 的内联数据原样保留，同时补足其默认媒体类型。
            headers.Add(new RequestKeyValueDto { Name = "Content-Type", Value = "application/x-www-form-urlencoded", IsEnabled = true });
            return BodyModes.RawText;
        }

        var mediaType = contentType.Split(';', 2)[0].Trim().ToLowerInvariant();
        if (mediaType == "application/json" || mediaType.EndsWith("+json", StringComparison.Ordinal)) return BodyModes.RawJson;
        if (mediaType is "application/xml" or "text/xml" || mediaType.EndsWith("+xml", StringComparison.Ordinal)) return BodyModes.RawXml;
        return BodyModes.RawText;
    }

    private static string NormalizeUrl(string? value)
    {
        if (value is null) throw new FormatException("命令缺少请求地址。");
        // 聊天中转义的协议只还原开头这一处，保留后面的地址和查询参数。
        if (value.StartsWith("http\\://", StringComparison.OrdinalIgnoreCase)) value = value.Remove(4, 1);
        if (value.StartsWith("https\\://", StringComparison.OrdinalIgnoreCase)) value = value.Remove(5, 1);
        if (value.Any(char.IsWhiteSpace) || !Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https") || uri.Host.Length == 0)
            throw new FormatException("请输入完整的 HTTP 或 HTTPS 地址。");
        return value;
    }

    private static string RestoreChatFormatting(string text)
    {
        var lines = text.Split('\n');
        if (!lines.Any(line => line.TrimStart().StartsWith("\\--", StringComparison.Ordinal)))
            return text;

        // 带转义选项的聊天文本用额外的反斜杠标记换行，缩进可能被写成空格实体。
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index].TrimEnd().TrimEnd('\\');
            var indent = 0;
            while (line.AsSpan(indent).StartsWith("&#x20;", StringComparison.OrdinalIgnoreCase)) indent += 6;
            lines[index] = indent == 0 ? line : new string(' ', indent / 6) + line[indent..];
        }
        return string.Join('\n', lines);
    }

    private static List<string> ReadArguments(string text)
    {
        var arguments = new List<string>();
        var token = new StringBuilder();
        var quote = '\0';
        var tokenStarted = false;
        for (var index = 0; index < text.Length; index++)
        {
            var current = text[index];
            if (current == '\\' && quote != '\'' && index + 1 < text.Length)
            {
                var next = text[index + 1];
                if (next is '\r' or '\n')
                {
                    index += next == '\r' && index + 2 < text.Length && text[index + 2] == '\n' ? 2 : 1;
                    continue;
                }
                if (quote == '\0' || next is '"' or '\\' or '$' or '`')
                {
                    token.Append(next);
                    tokenStarted = true;
                    index++;
                    continue;
                }
            }

            if (quote != '\0')
            {
                if (current == quote) quote = '\0';
                else token.Append(current);
            }
            else if (current is '\'' or '"')
            {
                quote = current;
                tokenStarted = true;
            }
            else if (char.IsWhiteSpace(current))
            {
                if (!tokenStarted) continue;
                arguments.Add(token.ToString());
                token.Clear();
                tokenStarted = false;
            }
            else
            {
                if (current is ';' or '|' or '&' or '<' or '>')
                    throw new FormatException("请粘贴单条 cURL 命令。地址或正文含特殊字符时请加引号。");
                token.Append(current);
                tokenStarted = true;
            }
        }

        if (quote != '\0') throw new FormatException("命令中的引号没有闭合。");
        if (tokenStarted) arguments.Add(token.ToString());
        return arguments;
    }
}
