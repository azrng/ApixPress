using System.Net;
using System.Net.Http.Headers;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;

namespace ApixPress.App.Services.Implementations;

internal sealed class OpenApiImportSourceReader
{
    private const long MaxSwaggerFileSizeBytes = 20 * 1024 * 1024;
    private static readonly TimeSpan SwaggerUrlDownloadTimeout = TimeSpan.FromSeconds(20);
    private static readonly HttpClient SharedHttpClient = CreateSwaggerImportHttpClient(RequestProxyOptions.System);

    private readonly Func<Uri, CancellationToken, Task<string>> _downloadOpenApiDocumentAsync;
    private readonly Func<string, CancellationToken, Task<string>> _readOpenApiFileAsync;

    public OpenApiImportSourceReader()
        : this((uri, token) => DownloadOpenApiDocumentAsync(SharedHttpClient, uri, token), ReadOpenApiFileAsync)
    {
    }

    internal OpenApiImportSourceReader(IAppShellSettingsService settingsService)
        : this(async (uri, token) =>
        {
            var settings = await settingsService.LoadAsync(token);
            token.ThrowIfCancellationRequested();
            var proxy = RequestProxyOptions.FromSettings(settings.Data ?? new AppShellSettingsDto());
            using var dedicatedClient = proxy == RequestProxyOptions.System ? null : CreateSwaggerImportHttpClient(proxy);
            return await DownloadOpenApiDocumentAsync(dedicatedClient ?? SharedHttpClient, uri, token);
        }, ReadOpenApiFileAsync)
    {
    }

    public OpenApiImportSourceReader(
        Func<Uri, CancellationToken, Task<string>> downloadOpenApiDocumentAsync,
        Func<string, CancellationToken, Task<string>> readOpenApiFileAsync)
    {
        _downloadOpenApiDocumentAsync = downloadOpenApiDocumentAsync;
        _readOpenApiFileAsync = readOpenApiFileAsync;
    }

    public Task<string> ReadFromUrlAsync(Uri targetUri, CancellationToken cancellationToken)
    {
        return _downloadOpenApiDocumentAsync(targetUri, cancellationToken);
    }

    public async Task<string> ReadFromFileAsync(string filePath, CancellationToken cancellationToken)
    {
        if (!File.Exists(filePath))
        {
            throw new OpenApiImportSourceException("未找到指定的本地文件。", "swagger_file_not_found");
        }

        var fileInfo = new FileInfo(filePath);
        if (fileInfo.Length > MaxSwaggerFileSizeBytes)
        {
            throw new OpenApiImportSourceException("Swagger 文件超过 20MB 限制。", "swagger_file_too_large");
        }

        return await _readOpenApiFileAsync(filePath, cancellationToken);
    }

    private static Task<string> ReadOpenApiFileAsync(string filePath, CancellationToken cancellationToken)
    {
        return File.ReadAllTextAsync(filePath, cancellationToken);
    }

    private static async Task<string> DownloadOpenApiDocumentAsync(
        HttpClient client, Uri targetUri, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, targetUri);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/yaml"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/yaml"));

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(SwaggerUrlDownloadTimeout);

        using var response = await client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            timeoutCts.Token);

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"远程服务返回 {(int)response.StatusCode} {response.ReasonPhrase}".Trim(),
                null,
                response.StatusCode);
        }

        if (response.Content.Headers.ContentLength is > MaxSwaggerFileSizeBytes)
        {
            throw new InvalidOperationException("Swagger 文档超过 20MB 限制。");
        }

        return await ReadLimitedDocumentAsync(response.Content, timeoutCts.Token);
    }

    internal static async Task<string> ReadLimitedDocumentAsync(HttpContent content, CancellationToken cancellationToken)
    {
        await using var source = await content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int count;
        while ((count = await source.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + count > MaxSwaggerFileSizeBytes)
            {
                throw new InvalidOperationException("Swagger 文档超过 20MB 限制。");
            }
            await buffer.WriteAsync(chunk.AsMemory(0, count), cancellationToken);
        }

        using var boundedContent = new ByteArrayContent(buffer.ToArray());
        boundedContent.Headers.ContentType = content.Headers.ContentType;
        return await boundedContent.ReadAsStringAsync(cancellationToken);
    }

    private static HttpClient CreateSwaggerImportHttpClient(RequestProxyOptions proxy)
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli
        };
        proxy.ApplyTo(handler);
        var httpClient = new HttpClient(handler)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };

        httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("ApixPress/1.0");
        return httpClient;
    }
}
