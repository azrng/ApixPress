using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Xml.Linq;

namespace ApixPress.App.Services.Implementations;

/// <summary>
/// WebDAV 纯协议封装（DES-T145）：PROPFIND/MKCOL/PUT/GET/DELETE + Basic 认证 +
/// multistatus XML 解析；不进 Core、不含业务编排（编排在 <see cref="SyncService"/>）。
/// 凭据逐请求设置 Authorization 头，不进静态默认头；诊断日志只记操作名+状态码，
/// 禁止出现 URL userinfo、账号、应用密码。
/// </summary>
internal sealed class WebDavClient
{
    /// <summary>元数据操作（PROPFIND/MKCOL/DELETE）超时；上传/下载靠可取消兜底不设短超时。</summary>
    private static readonly TimeSpan MetaTimeout = TimeSpan.FromSeconds(15);

    /// <summary>可注入的委托面（测试用桩替换，生产走 <see cref="HttpClient"/> 单例）。</summary>
    public delegate Task<WebDavResponse> SendHandler(
        HttpMethod method,
        string url,
        string user,
        string token,
        HttpContent? content,
        Dictionary<string, string> headers,
        bool longRunning,
        CancellationToken cancellationToken);

    private readonly SendHandler _send;

    public WebDavClient()
        : this(SendViaHttpClientAsync)
    {
    }

    public WebDavClient(SendHandler send)
    {
        _send = send;
    }

    /// <summary>基地址规范化：去空白、补 https:// 缺省、确保以 / 结尾；非法 URI 返回 null。</summary>
    public static string? NormalizeBaseUrl(string? url)
    {
        var trimmed = url?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return null;
        }

        if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = "https://" + trimmed;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || string.IsNullOrEmpty(uri.Host)
            || !uri.IsDefaultPort
               && uri.Port is < 1 or > 65535)
        {
            return null;
        }

        return trimmed.EndsWith('/') ? trimmed : trimmed + "/";
    }

    /// <summary>目录 URL = 基地址 + 相对段（各段 Uri 转义，基地址本身已规范化）。</summary>
    public static string CombineUrl(string baseUrl, params string[] segments)
    {
        var builder = new StringBuilder(baseUrl);
        foreach (var segment in segments)
        {
            if (segment.Length == 0)
            {
                continue;
            }

            builder.Append(Uri.EscapeDataString(segment));
            if (!segment.EndsWith('/'))
            {
                builder.Append('/');
            }
        }

        return builder.ToString();
    }

    /// <summary>文件 URL = 目录 URL + 转义文件名（PUT/GET/DELETE 用，不带目录式尾部 /）。</summary>
    public static string CombineFileUrl(string directoryUrl, string fileName) =>
        directoryUrl + Uri.EscapeDataString(fileName);

    /// <summary>PROPFIND Depth:0 探测资源存在性；207/200/404 均返回响应供上层判存在。</summary>
    public Task<WebDavResponse> PropfindRootAsync(string baseUrl, string user, string token, CancellationToken cancellationToken) =>
        _send(Propfind, baseUrl, user, token, BuildPropfindBody(allProps: false), new Dictionary<string, string> { ["Depth"] = "0" }, longRunning: false, cancellationToken);

    /// <summary>PROPFIND Depth:0 单资源探测（目录确保存在性检查）。</summary>
    public Task<WebDavResponse> PropfindAsync(string url, string user, string token, CancellationToken cancellationToken) =>
        _send(Propfind, url, user, token, BuildPropfindBody(allProps: false), new Dictionary<string, string> { ["Depth"] = "0" }, longRunning: false, cancellationToken);

    /// <summary>MKCOL 创建目录；调用方把 405 视为并发已存在（成功）。</summary>
    public Task<WebDavResponse> MkcolAsync(string url, string user, string token, CancellationToken cancellationToken) =>
        _send(Mkcol, url, user, token, null, new Dictionary<string, string>(), longRunning: false, cancellationToken);

    /// <summary>PROPFIND Depth:1 列目录，解析 multistatus 为条目列表（含目录自身，调用方按命名过滤）。</summary>
    public async Task<IReadOnlyList<WebDavEntry>> ListAsync(string url, string user, string token, CancellationToken cancellationToken)
    {
        var response = await _send(Propfind, url, user, token, BuildPropfindBody(allProps: true), new Dictionary<string, string> { ["Depth"] = "1" }, longRunning: false, cancellationToken);
        if (!response.IsSuccess)
        {
            throw new WebDavProtocolException($"云端目录读取失败({(int)response.StatusCode})");
        }

        return ParseMultistatus(response.Body ?? string.Empty, url);
    }

    /// <summary>PUT 上传文件流；If-None-Match:* 仅不存在时创建，412 为重名冲突。</summary>
    public Task<WebDavResponse> PutAsync(string url, string user, string token, Stream contentStream, CancellationToken cancellationToken)
    {
        var content = new SyncReadStreamContent(contentStream);
        return _send(Put, url, user, token, content, new Dictionary<string, string> { ["If-None-Match"] = "*" }, longRunning: true, cancellationToken);
    }

    /// <summary>GET 下载文件流到目标文件（流式，不整包进内存）。</summary>
    public async Task DownloadAsync(string url, string user, string token, string targetFilePath, CancellationToken cancellationToken)
    {
        var response = await _send(Get, url, user, token, null, new Dictionary<string, string>(), longRunning: true, cancellationToken);
        if (!response.IsSuccess || response.ContentStream is null)
        {
            throw new WebDavProtocolException(response.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "认证失败(401/403):请检查账号与应用密码",
                HttpStatusCode.NotFound => "云端快照不存在，请刷新列表",
                _ => $"下载失败({(int)response.StatusCode})"
            });
        }

        await using var source = response.ContentStream;
        await using var target = File.Create(targetFilePath);
        await source.CopyToAsync(target, cancellationToken);
    }

    /// <summary>DELETE 删除资源；204/200 成功，404 幂等成功由调用方判定。</summary>
    public Task<WebDavResponse> DeleteAsync(string url, string user, string token, CancellationToken cancellationToken) =>
        _send(Delete, url, user, token, null, new Dictionary<string, string>(), longRunning: false, cancellationToken);

    // ── multistatus 解析 ──

    private static readonly XNamespace Dav = "DAV:";
    private static readonly XNamespace Props = "DAV:";

    internal static List<WebDavEntry> ParseMultistatus(string xml, string collectionUrl)
    {
        XDocument document;
        try
        {
            document = XDocument.Parse(xml);
        }
        catch (Exception)
        {
            throw new WebDavProtocolException("云端目录列表格式无法解析");
        }

        var entries = new List<WebDavEntry>();
        foreach (var responseElement in document.Root?.Elements(Dav + "response") ?? [])
        {
            var href = responseElement.Element(Dav + "href")?.Value;
            if (string.IsNullOrWhiteSpace(href))
            {
                continue;
            }

            var propstat = responseElement.Elements(Dav + "propstat")
                .FirstOrDefault(e => string.Equals(e.Element(Dav + "status")?.Value, "HTTP/1.1 200 OK", StringComparison.OrdinalIgnoreCase))
                ?? responseElement.Element(Dav + "propstat");
            var prop = propstat?.Element(Dav + "prop");
            if (prop is null)
            {
                continue;
            }

            var sizeText = prop.Descendants(Dav + "getcontentlength").FirstOrDefault()?.Value;
            var modifiedText = prop.Descendants(Dav + "getlastmodified").FirstOrDefault()?.Value;
            entries.Add(new WebDavEntry
            {
                Href = href,
                Name = DecodeHrefName(href, collectionUrl),
                IsCollection = prop.Descendants(Dav + "collection").Any(),
                SizeBytes = long.TryParse(sizeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var size) ? size : 0,
                LastModified = ParseHttpDate(modifiedText)
            });
        }

        return entries;
    }

    /// <summary>href → 相对当前目录的文件名：Uri 反转义后取末段（目录条目以 / 结尾）。</summary>
    internal static string DecodeHrefName(string href, string collectionUrl)
    {
        var decoded = href;
        try
        {
            decoded = Uri.UnescapeDataString(href);
        }
        catch (UriFormatException)
        {
        }

        var collectionPath = new Uri(collectionUrl).AbsolutePath;
        var path = decoded.StartsWith('/') && decoded.StartsWith(collectionPath, StringComparison.OrdinalIgnoreCase)
            ? decoded[collectionPath.Length..]
            : decoded.TrimStart('/');
        return path.TrimEnd('/');
    }

    /// <summary>getlastmodified 为 RFC 1123 HTTP 日期（如 "Wed, 10 Dec 2025 13:30:00 +0000"），解析失败回退文件名时间戳/当前时间由调用方决定。</summary>
    internal static DateTime? ParseHttpDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (DateTimeOffset.TryParseExact(value, "r", CultureInfo.InvariantCulture, DateTimeStyles.None, out var rfc1123))
        {
            return rfc1123.LocalDateTime;
        }

        return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var fallback)
            ? fallback.LocalDateTime
            : null;
    }

    private static StringContent BuildPropfindBody(bool allProps)
    {
        // 坚果云等服务器对 allprop 支持良好；Depth:1 列表显式点名属性，兼容性最好
        var body = allProps
            ? """<?xml version="1.0" encoding="utf-8"?><propfind xmlns="DAV:"><prop><getcontentlength xmlns="DAV:"/><getlastmodified xmlns="DAV:"/><resourcetype xmlns="DAV:"/></prop></propfind>"""
            : """<?xml version="1.0" encoding="utf-8"?><propfind xmlns="DAV:"><allprop/></propfind>""";
        var content = new StringContent(body, Encoding.UTF8, "application/xml");
        content.Headers.Add("Depth", "0");
        return content;
    }

    // ── HttpClient 通道 ──

    private static readonly HttpMethod Propfind = new("PROPFIND");
    private static readonly HttpMethod Mkcol = new("MKCOL");
    private static readonly HttpMethod Put = HttpMethod.Put;
    private static readonly HttpMethod Get = HttpMethod.Get;
    private static readonly HttpMethod Delete = HttpMethod.Delete;

    /// <summary>单例静态 HttpClient：复用连接防 socket 耗尽；整体无超时（靠 CancellationToken 取消）。</summary>
    private static readonly HttpClient SharedHttpClient = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        UseCookies = false,
        AllowAutoRedirect = false
    })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    private static async Task<WebDavResponse> SendViaHttpClientAsync(
        HttpMethod method,
        string url,
        string user,
        string token,
        HttpContent? content,
        Dictionary<string, string> headers,
        bool longRunning,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, url);
        var credential = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{token}"));
        request.Headers.TryAddWithoutValidation("Authorization", $"Basic {credential}");
        foreach (var header in headers)
        {
            // 头部值来自代码常量，无用户输入注入面
            request.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        if (content is not null)
        {
            request.Content = content;
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (!longRunning)
        {
            timeoutCts.CancelAfter(MetaTimeout);
        }

        try
        {
            // 不预取 HttpCompletionOption.ResponseContentRead：PROPFIND 响应体小可安全 ReadAsString，
            // PUT/GET 用 ResponseHeadersRead 让 body 走流
            var completion = method == Get ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead;
            using var response = await SharedHttpClient.SendAsync(request, completion, timeoutCts.Token);
            Stream? bodyStream = null;
            string? bodyText = null;
            if (method == Get && response.IsSuccessStatusCode)
            {
                bodyStream = await response.Content.ReadAsStreamAsync(timeoutCts.Token);
            }
            else
            {
                bodyText = await response.Content.ReadAsStringAsync(timeoutCts.Token);
            }

            return new WebDavResponse(response.StatusCode, bodyText, bodyStream, response.Content.Headers.ContentLength);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw new WebDavProtocolException("请求超时(15s):WebDAV 服务无响应");
        }
        catch (HttpRequestException exception)
        {
            // 只透出异常消息（含 DNS/拒绝连接等），不含 URL userinfo
            throw new WebDavProtocolException($"无法连接 WebDAV 服务:{exception.Message}");
        }
    }

    /// <summary>PUT 用流内容包装（防 Content-Length 缺失导致部分服务器 411）。</summary>
    private sealed class SyncReadStreamContent(Stream stream) : StreamContent(stream);
}

/// <summary>WebDAV 协议层响应（body 小响应为文本；GET 成功时为流）。</summary>
internal sealed record WebDavResponse(
    HttpStatusCode StatusCode,
    string? Body,
    Stream? ContentStream,
    long? ContentLength)
{
    public bool IsSuccess => (int)StatusCode is >= 200 and <= 299;
}

/// <summary>PROPFIND 单条目。</summary>
internal sealed record WebDavEntry
{
    public required string Href { get; init; }

    /// <summary>相对集合目录的名字（已反转义，不含尾部 /）。</summary>
    public required string Name { get; init; }

    public bool IsCollection { get; init; }

    public long SizeBytes { get; init; }

    /// <summary>服务器报告的最后修改时间（本地时区）；解析失败为 null。</summary>
    public DateTime? LastModified { get; init; }
}

/// <summary>协议层失败（网络/超时/解析），消息可读且不含凭据。</summary>
internal sealed class WebDavProtocolException(string message) : Exception(message);
