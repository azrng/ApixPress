using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EchoDiff;

sealed record Field(string Group, string Key, string Value, string Stamp, bool Noise);
sealed record Snapshot(string Time, string Client, string Method, string Path, int Size, List<Field> Fields);

sealed class Inspector
{
    // 会话随机密钥使掩码下的值仍可比较，退出后丢弃。
    static readonly byte[] Salt = RandomNumberGenerator.GetBytes(32);
    static readonly Regex Secret = new("auth|cookie|token|secret|pass(word|wd)?|pwd|api[-_. ]?key|signature|session|credential|private[-_]?key|^key$|^sig$|^jwt$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly HashSet<string> AutoHeaders = new(StringComparer.OrdinalIgnoreCase)
        { "Host", "User-Agent", "Connection", "Accept-Encoding", "Content-Length", "Transfer-Encoding", "Expect", "traceparent", "tracestate" };
    static readonly UTF8Encoding Utf8 = new(false, true);
    readonly List<Field> fields = [];
    int textSize;
    static string Fingerprint(byte[] data) => Convert.ToHexString(HMACSHA256.HashData(Salt, data));
    static string Short(string s, int max) => s.Length > max ? s[..max] + "…" : s;

    void Add(string group, string key, string value, bool mask = false, bool noise = false, byte[]? original = null)
    {
        if (fields.Count >= 1000 || (textSize += key.Length + Math.Min(4096, value.Length)) > 180000 || key.Length > 1024)
            throw new InvalidDataException();
        var stamp = Fingerprint(original ?? Encoding.UTF8.GetBytes(value));
        var display = mask ? "••••••  #" + stamp[..6] : Short(value, 4096);
        if (!mask && value.Length > 4096) display += "  #" + stamp[..8];
        fields.Add(new(group, key, display, stamp, noise));
    }

    public static Snapshot Read(string method, string target, IHeaderDictionary headers, byte[] body)
    {
        var p = new Inspector();
        var parts = target.Split('?', 2);
        var path = parts[0];
        p.Add("route", "Method", method);
        p.Add("route", "Path", path);
        if (parts.Length > 1)
        {
            try { p.Pairs("query", parts[1]); }
            catch (InvalidDataException)
            {
                p.fields.RemoveRange(2, p.fields.Count - 2);
                p.textSize = 0;
                p.Add("query", "完整查询串（超限）", parts[1], true);
            }
        }
        var type = headers.ContentType.ToString();
        var multipart = type.StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase);
        foreach (var header in headers)
        {
            var key = header.Key.ToLowerInvariant();
            var i = 0;
            foreach (var v in header.Value)
            {
                string val = v ?? "";
                if (multipart && key == "content-type" && MediaTypeHeaderValue.TryParse(val, out var parsed))
                {
                    p.Add("headers", "boundary", parsed.Boundary.ToString(), false, true);
                    parsed.Boundary = default;
                    val = parsed.ToString();
                }
                p.Add("headers", key + (++i > 1 ? $" [{i}]" : ""), val, Secret.IsMatch(key), AutoHeaders.Contains(key));
            }
        }
        var start = p.fields.Count;
        var budget = p.textSize;
        try
        {
            if (body.Length > 0)
            {
                p.Body(type, body, multipart);
                p.Add("body", "原始字节", $"{body.Length} B · #{Fingerprint(body)[..10]}", false, true, body);
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or ArgumentException or FormatException or InvalidDataException or InvalidOperationException)
        {
            // 截断、格式错误或超出展开限制时退回逐字节比较，不展示未脱敏原文。
            p.fields.RemoveRange(start, p.fields.Count - start);
            p.textSize = budget;
            p.Binary("正文（未展开）", body);
        }
        string agent = headers.UserAgent.ToString();
        string name = agent switch
        {
            _ when agent.Contains("PowerShell", StringComparison.OrdinalIgnoreCase) => "PowerShell",
            _ when agent.StartsWith("curl/", StringComparison.OrdinalIgnoreCase) => "cURL",
            _ when agent.StartsWith("Wget/", StringComparison.OrdinalIgnoreCase) => "wget",
            _ when agent.Contains("ApixPress", StringComparison.OrdinalIgnoreCase) => "ApixPress",
            _ when agent.Length == 0 => "未标识客户端",
            _ => Short(agent.Split(' ', '/')[0], 32)
        };
        return new(DateTime.Now.ToString("HH:mm:ss"), name, method, Short(path, 512), body.Length, p.fields);
    }

    void Pairs(string group, string raw)
    {
        var pairs = raw.Split('&', 401);
        if (pairs.Length > 400) throw new InvalidDataException();
        var seen = new Dictionary<string, int>();
        var keys = new List<string>();
        foreach (var entry in pairs)
        {
            var pair = entry.Split('=', 2);
            var key = WebUtility.UrlDecode(pair[0]);
            var count = seen[key] = seen.GetValueOrDefault(key) + 1;
            keys.Add(pair[0]);
            var label = (key == "" ? "〈空键〉" : pair[0]) + (count > 1 ? $" [{count}]" : "");
            Add(group, label, pair.Length == 1 ? "〈无等号〉" : pair[1], Secret.IsMatch(key),
                original: Encoding.UTF8.GetBytes(entry));
        }
        if (keys.Count > 1) Add(group, "参数次序", string.Join(" → ", keys));
    }

    void Binary(string label, byte[] data) =>
        Add("body", label, $"{data.Length} B · #{Fingerprint(data)[..10]}", original: data);

    void Body(string type, byte[] bytes, bool multipart)
    {
        var mime = type.Split(';')[0].Trim().ToLowerInvariant();
        if (multipart)
        {
            var boundary = HeaderUtilities.RemoveQuotes(MediaTypeHeaderValue.Parse(type).Boundary).Value;
            if (string.IsNullOrEmpty(boundary) || boundary.Length > 200) throw new InvalidDataException();
            using var input = new MemoryStream(bytes);
            var reader = new MultipartReader(boundary, input);
            int i = 0;
            while (reader.ReadNextSectionAsync().GetAwaiter().GetResult() is { } part)
            {
                if (++i > 175) throw new InvalidDataException();
                var disposition = ContentDispositionHeaderValue.Parse(part.ContentDisposition!);
                var key = HeaderUtilities.RemoveQuotes(disposition.Name).ToString();
                string prefix = $"[{i}] ";
                Add("body", prefix + "name", key);
                Add("body", prefix + "content-type", part.ContentType ?? "〈未设置〉");
                using var data = new MemoryStream();
                part.Body.CopyTo(data);
                var buf = data.ToArray();
                if (disposition.FileName.HasValue || disposition.FileNameStar.HasValue)
                {
                    Add("body", prefix + "filename", (disposition.FileName + " " + disposition.FileNameStar).Trim());
                    Binary(prefix + "文件字节", buf);
                }
                else Add("body", prefix + "value", Utf8.GetString(buf), Secret.IsMatch(key));
            }
            if (i == 0) throw new InvalidDataException();
        }
        else if (bytes.Length > 512000) Binary("大正文", bytes);
        else if (mime.EndsWith("/json") || mime.EndsWith("+json"))
        {
            using var doc = JsonDocument.Parse(bytes);
            Walk(doc.RootElement, "$", false);
        }
        else if (mime == "application/x-www-form-urlencoded") Pairs("body", Utf8.GetString(bytes));
        else if (mime.StartsWith("text/") && !mime.Contains("xml"))
        {
            var text = Utf8.GetString(bytes);
            Add("body", "文本", text, Secret.IsMatch(text));
        }
        else Binary("原始正文", bytes);
    }

    void Walk(JsonElement node, string path, bool sensitive)
    {
        if (sensitive) { Add("body", path, node.GetRawText(), true); return; }
        switch (node.ValueKind)
        {
            case JsonValueKind.Object:
                var names = new HashSet<string>();
                foreach (var item in node.EnumerateObject())
                {
                    if (!names.Add(item.Name)) throw new InvalidDataException();
                    var child = Regex.IsMatch(item.Name, @"^[\p{L}_][\p{L}\d_]*$") ? "." + item.Name : "[" + JsonSerializer.Serialize(item.Name) + "]";
                    Walk(item.Value, path + child, Secret.IsMatch(item.Name));
                }
                if (names.Count == 0) Add("body", path, "{}");
                break;
            case JsonValueKind.Array:
                int index = 0;
                foreach (var item in node.EnumerateArray()) Walk(item, $"{path}[{index++}]", false);
                if (index == 0) Add("body", path, "[]");
                break;
            default:
                Add("body", path, node.ValueKind == JsonValueKind.String
                    ? JsonSerializer.Serialize(node.GetString(), Readable) : node.GetRawText());
                break;
        }
    }

    static readonly JsonSerializerOptions Readable = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
}

static class Examples
{
    public static IEnumerable<Snapshot> All()
    {
        string[] clients = ["ApixPress", "curl/8.23", "C#", "PowerShell/7.6"];
        for (int i = 0; i < clients.Length; i++)
        {
            var headers = new HeaderDictionary();
            headers["User-Agent"] = clients[i];
            headers["Content-Type"] = "application/json";
            headers["Authorization"] = "Bearer example";
            headers["X-Project"] = i == 3 ? "staging" : "dev";
            if (i != 3) headers["X-Trace-Id"] = "test-042";
            string target = "/api/orders/search?tag=book&tag=" + (i == 3 ? "C++" : "C%2B%2B") + "&page=1";
            string content = """{"filter":{"status":"paid","limit":20},"sort":"desc"}""";
            if (i == 3) content = content.Replace("20", "\"20\"");
            if (i == 1) target += "&debug=1";
            yield return Inspector.Read("POST", target, headers, Encoding.UTF8.GetBytes(content)) with { Time = $"10:24:{11 + i * 7}" };
        }
    }
}
