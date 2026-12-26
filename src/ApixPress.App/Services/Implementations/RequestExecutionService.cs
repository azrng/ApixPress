using ApixPress.App.Helpers;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;
using Azrng.Core;
using Azrng.Core.DependencyInjection;
using Azrng.Core.Json;
using Azrng.Core.Results;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Buffers;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Concurrent;

namespace ApixPress.App.Services.Implementations;

public sealed partial class RequestExecutionService : IRequestExecutionService, ITransientDependency
{
    internal const int ResponsePreviewByteLimit = 1024 * 1024;
    internal const int ActualRequestBodyPreviewCharacterLimit = 256 * 1024;
    internal const int RequestBodyByteLimit = 8 * 1024 * 1024;
    private const int MaxSharedHttpClients = 16;
    private static readonly ConcurrentDictionary<RequestClientOptions, SharedHttpClientEntry> SharedHttpClients = new();
    private static long _lastClientCleanupTicks;

    private readonly IAppShellSettingsService _appShellSettingsService;
    private readonly IEnvironmentVariableService _environmentVariableService;
    private readonly IJsonSerializer _serializer;
    private readonly Func<bool, bool, int, RequestProxyOptions, HttpClient> _httpClientFactory;

    public RequestExecutionService(
        IEnvironmentVariableService environmentVariableService,
        IAppShellSettingsService appShellSettingsService,
        IJsonSerializer serializer)
        : this(environmentVariableService, appShellSettingsService, serializer, GetOrCreateRoutedHttpClient)
    {
    }

    internal RequestExecutionService(
        IEnvironmentVariableService environmentVariableService,
        IAppShellSettingsService appShellSettingsService,
        IJsonSerializer serializer,
        Func<bool, bool, int, HttpClient> httpClientFactory)
        : this(environmentVariableService, appShellSettingsService, serializer,
            (ignoreSslErrors, allowAutoRedirect, timeout, _) => httpClientFactory(ignoreSslErrors, allowAutoRedirect, timeout))
    {
    }

    private RequestExecutionService(
        IEnvironmentVariableService environmentVariableService,
        IAppShellSettingsService appShellSettingsService,
        IJsonSerializer serializer,
        Func<bool, bool, int, RequestProxyOptions, HttpClient> httpClientFactory)
    {
        _environmentVariableService = environmentVariableService;
        _appShellSettingsService = appShellSettingsService;
        _serializer = serializer;
        _httpClientFactory = httpClientFactory;
    }

    public Task<IResultModel<ResponseSnapshotDto>> SendAsync(
        RequestSnapshotDto request,
        ProjectEnvironmentDto environment,
        CancellationToken cancellationToken) => SendAsync(request, environment, null, cancellationToken);

    public Task<IResultModel<ResponseSnapshotDto>> SendAsync(
        RequestSnapshotDto request,
        ProjectEnvironmentDto environment,
        Func<ResponseSnapshotDto, Task>? onHeadersReceived,
        CancellationToken cancellationToken)
    {
        return PerfLog.MeasureAsync("请求·发送总耗时", () => SendCoreAsync(request, environment, null, onHeadersReceived, cancellationToken));
    }

    public Task<IResultModel<ResponseSnapshotDto>> SendAsync(RequestSnapshotDto request, ProjectEnvironmentDto environment,
        RequestAuthExecutionContext authentication, Func<ResponseSnapshotDto, Task>? onHeadersReceived, CancellationToken cancellationToken) =>
        PerfLog.MeasureAsync("请求·发送总耗时", () => SendCoreAsync(request, environment, authentication, onHeadersReceived, cancellationToken));

    private async Task<IResultModel<ResponseSnapshotDto>> SendCoreAsync(
        RequestSnapshotDto request,
        ProjectEnvironmentDto environment,
        RequestAuthExecutionContext? authentication,
        Func<ResponseSnapshotDto, Task>? onHeadersReceived,
        CancellationToken cancellationToken)
    {
        ActualRequestSnapshotDto? actualRequest = null;
        ResponseSnapshotDto? responseHead = null;
        OutgoingRequestAuth? auth = null;
        var assemblyStopwatch = Stopwatch.StartNew();
        try
        {
            var shellSettingsResult = await _appShellSettingsService.LoadAsync(cancellationToken);
            var shellSettings = shellSettingsResult.Data ?? new AppShellSettingsDto();
            var savedVariables = environment.ExecutionVariables is null
                ? await _environmentVariableService.GetActiveDictionaryAsync(environment.Id, cancellationToken)
                : null;
            var activeVariables = ResolveVariables(environment, out var resolvedBaseUrl, savedVariables);

            string finalUrl;
            try
            {
                finalUrl = BuildUrl(request, resolvedBaseUrl, activeVariables);
            }
            catch (InvalidOperationException error)
            {
                // 地址或路径参数可能在展开变量后才发现错误，尚未发送，不记为网络失败。
                var code = error is InvalidEnvironmentUrlException ? "environment_base_url_invalid" : "request_url_invalid";
                return ResultModel<ResponseSnapshotDto>.Failure(error.Message, code);
            }
            auth = RequestAuthResolver.Resolve(request, authentication, activeVariables, finalUrl);
            // 变量和路径已展开，用实际出站地址判定，确认前不创建带凭据的网络请求。
            if (authentication?.ConfirmCredentialTargetAsync is { } confirm
                && Uri.TryCreate(resolvedBaseUrl, UriKind.Absolute, out var origin)
                && origin.Scheme is "http" or "https"
                && Uri.TryCreate(finalUrl, UriKind.Absolute, out var target)
                && (origin.Scheme != target.Scheme || origin.Port != target.Port
                    || !string.Equals(origin.IdnHost, target.IdnHost, StringComparison.OrdinalIgnoreCase)))
            {
                var sources = CollectCredentialSources(request, activeVariables, target, auth);
                if (sources.Count != 0 && !await confirm(Origin(origin), DescribeTarget(target, request),
                        string.Join("、", sources)))
                    return ResultModel<ResponseSnapshotDto>.Failure("已取消跨环境发送。", "request_target_cancelled");
                cancellationToken.ThrowIfCancellationRequested();
            }
            var displayUrl = finalUrl;
            if (auth is { Details.Location: "query" })
            {
                displayUrl = RequestAuthResolver.AppendQuery(finalUrl, auth.Details.Name, auth.MaskedValue);
                finalUrl = RequestAuthResolver.AppendQuery(finalUrl, auth.Details.Name, auth.Value);
            }
            var ignoreSslErrors = request.IgnoreSslErrors || !shellSettings.ValidateSslCertificate;
            var httpClient = _httpClientFactory(
                ignoreSslErrors,
                shellSettings.AutoFollowRedirects && auth?.Details.Mode != RequestAuthDto.ApiKey,
                shellSettings.RequestTimeoutMilliseconds,
                RequestProxyOptions.FromSettings(shellSettings));
            using var message = new HttpRequestMessage(new HttpMethod(request.Method), finalUrl);

            message.Content = BuildHttpContent(request, activeVariables);

            foreach (var (name, value) in ResolveHeaders(request.Headers, request.BodyMode, message.Content is not null,
                         (_, value) => ReplaceVariables(value, activeVariables)))
            {
                if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
                    message.Content!.Headers.Remove("Content-Type");
                if (!message.Headers.TryAddWithoutValidation(name, value))
                    message.Content?.Headers.TryAddWithoutValidation(name, value);
            }

            // 显式缓存策略优先，禁用的头不会阻止自动值。
            if (shellSettings.SendNoCacheHeader && !message.Headers.Contains("Cache-Control"))
            {
                message.Headers.CacheControl = new CacheControlHeaderValue
                {
                    NoCache = true,
                    NoStore = true
                };
            }

            ApplyAuthentication(message, auth);
            actualRequest = await CaptureActualRequestAsync(request, message, displayUrl, activeVariables, auth, cancellationToken);
            PerfLog.Log("请求·组装(变量/URL/头部)", assemblyStopwatch.ElapsedMilliseconds, $"{request.Method.ToUpperInvariant()} {displayUrl}");

            var stopwatch = Stopwatch.StartNew();
            using var response = await httpClient.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            stopwatch.Stop();

            var mediaType = response.Content.Headers.ContentType?.MediaType;
            var disposition = response.Content.Headers.ContentDisposition;
            var noBody = message.Method == HttpMethod.Head || (int)response.StatusCode is 204 or 205 or 304;
            var isFile = !noBody && (!IsPreviewableTextContentType(mediaType)
                || mediaType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true
                || string.Equals(disposition?.DispositionType, "attachment", StringComparison.OrdinalIgnoreCase)
                || disposition?.FileNameStar != null || disposition?.FileName != null);
            var headers = response.Headers.Concat(response.Content.Headers)
                .SelectMany(header => header.Value.Select(value => new ResponseHeaderDto
                {
                    Name = header.Key,
                    Value = value
                }))
                .ToList();
            var requestSummary = $"{request.Method.ToUpperInvariant()} {displayUrl}";
            responseHead = new ResponseSnapshotDto
            {
                StatusCode = (int)response.StatusCode,
                DurationMs = stopwatch.ElapsedMilliseconds,
                Headers = headers,
                RequestSummary = requestSummary,
                ActualRequest = actualRequest
            };

            if (onHeadersReceived is not null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await onHeadersReceived(responseHead);
            }

            var contentReadStopwatch = Stopwatch.StartNew();
            if (isFile)
            {
                var name = ResponseFileStore.SuggestName(response.Content.Headers, response.RequestMessage?.RequestUri ?? message.RequestUri);
                // ResponseHeadersRead 后 HttpClient.Timeout 已结束，下载时继续遵守超时与手动取消。
                using var download = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                if (httpClient.Timeout != Timeout.InfiniteTimeSpan) download.CancelAfter(httpClient.Timeout);
                var (file, size, tooLarge) = await ResponseFileStore.CaptureAsync(response.Content, download.Token);
                PerfLog.Log("请求·读取文件", contentReadStopwatch.ElapsedMilliseconds, $"{size}B");
                return ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto
                {
                    StatusCode = responseHead.StatusCode,
                    DurationMs = responseHead.DurationMs,
                    SizeBytes = size,
                    CapturedSizeBytes = file?.Length ?? 0,
                    IsBodyPreviewAvailable = file == null && !tooLarge,
                    FileName = file != null || tooLarge ? name : null,
                    IsFileTooLarge = tooLarge,
                    FileContent = file,
                    Headers = headers,
                    RequestSummary = requestSummary,
                    ActualRequest = actualRequest
                });
            }

            var contentPreview = noBody
                ? new ResponseContentPreviewResult("", response.Content.Headers.ContentLength ?? 0, 0, false)
                : await ReadResponseContentPreviewAsync(response.Content, true, cancellationToken);
            PerfLog.Log("请求·读取正文", contentReadStopwatch.ElapsedMilliseconds,
                $"{contentPreview.SizeBytes}B{(contentPreview.IsTruncated ? " 截断" : string.Empty)}");

            return ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto
            {
                StatusCode = responseHead.StatusCode,
                DurationMs = responseHead.DurationMs,
                SizeBytes = contentPreview.SizeBytes,
                CapturedSizeBytes = contentPreview.CapturedSizeBytes,
                IsContentTruncated = contentPreview.IsTruncated,
                IsBodyPreviewAvailable = true,
                Content = contentPreview.Content,
                Headers = headers,
                RequestSummary = requestSummary,
                ActualRequest = actualRequest
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return BuildFailureResult("请求已取消。", "request_cancelled", actualRequest);
        }
        catch (RequestAuthValidationException exception)
        {
            return ResultModel<ResponseSnapshotDto>.Failure(exception.Message,
                exception.FocusApiKeyName ? "request_auth_key_invalid" : "request_auth_invalid");
        }
        catch (TaskCanceledException exception)
        {
            return BuildFailureResult(auth is null ? $"请求超时：{exception.Message}" : "请求超时，请检查连接后重试。",
                "request_timeout", actualRequest, responseHead);
        }
        catch (HttpRequestException exception)
        {
            var operation = responseHead is null ? "请求发送失败" : "读取响应正文失败";
            return BuildFailureResult(auth is null ? $"{operation}：{exception.Message}" : $"{operation}，请检查连接和请求设置。",
                "request_http_failed", actualRequest, responseHead);
        }
        catch (Exception exception)
        {
            var operation = responseHead is null ? "请求发送失败" : "读取响应正文失败";
            return BuildFailureResult(auth is null ? $"{operation}：{exception.Message}" : $"{operation}，请检查请求设置。",
                "request_send_failed", actualRequest, responseHead);
        }
    }

    private static void ApplyAuthentication(HttpRequestMessage message, OutgoingRequestAuth? auth)
    {
        if (auth is { Details.Location: "header" })
        {
            if (!message.Headers.TryAddWithoutValidation(auth.Details.Name, auth.Value))
                throw new RequestAuthValidationException("这个 API Key 键名无法作为请求头发送。", focusApiKeyName: true);
        }
        else if (auth is { Details.Location: "cookie" })
        {
            var existing = message.Headers.TryGetValues("Cookie", out var values) ? string.Join("; ", values) : string.Empty;
            message.Headers.Remove("Cookie");
            var cookie = $"{auth.Details.Name}={auth.Value}";
            message.Headers.TryAddWithoutValidation("Cookie", existing.Length == 0 ? cookie : $"{existing}; {cookie}");
        }
    }

    private static IResultModel<ResponseSnapshotDto> BuildFailureResult(
        string message,
        string code,
        ActualRequestSnapshotDto? actualRequest,
        ResponseSnapshotDto? responseHead = null)
    {
        if (actualRequest is null)
        {
            return ResultModel<ResponseSnapshotDto>.Failure(message, code);
        }

        // Azrng 的 Failure 工厂不承载 Data；请求已经组装完成时保留失败结果中的实际请求快照。
        return new ResultModel<ResponseSnapshotDto>
        {
            IsSuccess = false,
            Code = code,
            Message = message,
            Data = new ResponseSnapshotDto
            {
                ActualRequest = actualRequest,
                ErrorMessage = message,
                StatusCode = responseHead?.StatusCode,
                DurationMs = responseHead?.DurationMs ?? 0,
                Headers = responseHead?.Headers ?? [],
                RequestSummary = responseHead?.RequestSummary ?? string.Empty
            }
        };
    }

    // 三处共用启用行与覆盖规则。只处理最后一个有效 Content-Type，multipart 的分隔符由框架生成。
    internal static IEnumerable<(string Name, string Value)> ResolveHeaders(IEnumerable<RequestKeyValueDto> rows,
        string mode, bool hasContent, Func<string, string, string> expand)
    {
        var contentTypes = new List<RequestKeyValueDto>();
        foreach (var row in rows)
        {
            if (!row.IsEnabled || string.IsNullOrWhiteSpace(row.Name)) continue;
            var name = row.Name.Trim();
            if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
                contentTypes.Add(row);
            else
                yield return (name, expand(name, row.Value));
        }
        if (!hasContent || mode == BodyModes.FormData) yield break;
        for (var index = contentTypes.Count - 1; index >= 0; index--)
        {
            var name = contentTypes[index].Name.Trim();
            var value = expand(name, contentTypes[index].Value);
            if (string.IsNullOrWhiteSpace(value)) continue;
            yield return (name, value);
            yield break;
        }
        if (mode is BodyModes.RawJson or BodyModes.RawXml or BodyModes.RawText)
            yield return ("Content-Type", $"{TextMediaType(mode)}; charset=utf-8");
    }

    internal static string TextMediaType(string mode) => mode switch
    {
        BodyModes.RawJson => "application/json",
        BodyModes.RawXml => "application/xml",
        _ => "text/plain"
    };

    internal static bool HasRequestContent(string mode, string body, IEnumerable<FormFieldDto> fields) =>
        mode != BodyModes.None && (!string.IsNullOrWhiteSpace(body)
            || mode is BodyModes.FormData or BodyModes.FormUrlEncoded && ActiveFormFields(mode, fields).Any());

    // multipart 允许文件且保留字段名，URL 编码表单只发文本。文档、快照和发送都按同一顺序筛选。
    internal static IEnumerable<FormFieldDto> ActiveFormFields(string mode, IEnumerable<FormFieldDto> fields) =>
        fields.Where(field => field.IsEnabled && !string.IsNullOrWhiteSpace(field.Name)
            && (field.FieldType != FormFieldTypes.File || mode == BodyModes.FormData && field.Files.Count > 0));

    private static HttpContent? BuildHttpContent(RequestSnapshotDto request, IReadOnlyDictionary<string, string> activeVariables)
    {
        if (!HasRequestContent(request.BodyMode, request.BodyContent, request.FormFields))
        {
            return null;
        }

        var bodyContent = request.BodyMode == BodyModes.FormUrlEncoded
            ? request.BodyContent
            : ReplaceVariables(request.BodyContent, activeVariables);
        if (request.BodyMode != BodyModes.FormData && request.BodyMode != BodyModes.Binary
            && request.BodyMode != BodyModes.FormUrlEncoded)
        {
            EnsureTextRequestBodySize(bodyContent);
        }

        return request.BodyMode switch
        {
            BodyModes.FormUrlEncoded => BuildFormUrlEncodedContent(request, bodyContent, activeVariables),
            BodyModes.FormData => BuildFormDataContent(request, bodyContent, activeVariables),
            BodyModes.Binary => BuildBinaryFileContent(bodyContent),
            _ => new StringContent(bodyContent, Encoding.UTF8, TextMediaType(request.BodyMode))
        };
    }

    // 纯空格也是表单数据，不能按空配置处理。
    private static string ResolveFormValue(string value, IReadOnlyDictionary<string, string> variables) =>
        string.IsNullOrWhiteSpace(value) ? value ?? string.Empty : ReplaceVariables(value, variables);

    /// <summary>组装 URL 编码表单，按字段替换环境变量后再编码。</summary>
    private static HttpContent BuildFormUrlEncodedContent(
        RequestSnapshotDto request, string encodedBodyContent, IReadOnlyDictionary<string, string> activeVariables)
    {
        var resolved = ResolveFormUrlEncodedPairs(request, encodedBodyContent, activeVariables);
        EnsureTextRequestBodySize(string.Join("&", resolved.Select(field =>
            $"{Uri.EscapeDataString(field.Key)}={Uri.EscapeDataString(field.Value)}")));
        return new FormUrlEncodedContent(resolved);
    }

    private static List<KeyValuePair<string, string>> ResolveFormUrlEncodedPairs(
        RequestSnapshotDto request, string encodedBodyContent, IReadOnlyDictionary<string, string> activeVariables)
    {
        var fields = request.FormFields.Count > 0
            ? ActiveFormFields(request.BodyMode, request.FormFields)
                .Select(field => new KeyValuePair<string, string>(field.Name, field.Value))
            : ParseKeyValuePairs(encodedBodyContent);
        return fields.Select(field => new KeyValuePair<string, string>(
            ReplaceVariables(field.Key, activeVariables), ResolveFormValue(field.Value, activeVariables))).ToList();
    }

    /// <summary>
    /// 组装 multipart 请求体：快照 FormFields 优先（文本 + 文件 part），旧快照无 FormFields 时
    /// 回退按 URL 编码串组装纯文本 part，与既有行为保持一致。
    /// </summary>
    private static MultipartFormDataContent BuildFormDataContent(
        RequestSnapshotDto request,
        string encodedBodyContent,
        IReadOnlyDictionary<string, string> activeVariables)
    {
        var fields = request.FormFields.Count > 0
            ? request.FormFields
            : FormFieldContentCodec.Parse(encodedBodyContent);

        var content = new MultipartFormDataContent();
        var hasPart = false;
        var textBodyBytes = 0L;
        foreach (var field in ActiveFormFields(request.BodyMode, fields))
        {
            if (field.FieldType == FormFieldTypes.File)
            {
                foreach (var file in field.Files)
                {
                    var part = new StreamContent(OpenFileForUpload(file.Path));
                    part.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                    // 三参 Add 才会写入 filename 到 Content-Disposition，服务端靠它识别上传文件名
                    content.Add(part, field.Name, file.Name);
                    hasPart = true;
                }
            }
            else
            {
                var fieldValue = ResolveFormValue(field.Value, activeVariables);
                textBodyBytes = checked(textBodyBytes + Encoding.UTF8.GetByteCount(fieldValue));
                EnsureTextRequestBodySize(textBodyBytes);
                content.Add(new StringContent(fieldValue), field.Name);
                hasPart = true;
            }
        }

        // 仅旧格式解码为空时兜底，避免从正文重新发出已禁用的表单字段。
        if (!hasPart && fields.Count == 0)
        {
            foreach (var pair in ParseKeyValuePairs(encodedBodyContent))
            {
                content.Add(new StringContent(pair.Value), pair.Key);
            }
        }

        return content;
    }

    private static void EnsureTextRequestBodySize(string body)
    {
        EnsureTextRequestBodySize(Encoding.UTF8.GetByteCount(body));
    }

    private static void EnsureTextRequestBodySize(long byteCount)
    {
        if (byteCount > RequestBodyByteLimit)
        {
            throw new InvalidOperationException("文本请求体超过 8 MB 限制，请缩小内容或改用文件上传。");
        }
    }

    /// <summary>按路径构建单个文件 part；文件缺失抛业务可读异常，由发送入口统一转为失败结果。</summary>
    private static StreamContent BuildBinaryFileContent(string path)
    {
        var content = new StreamContent(OpenFileForUpload(path));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return content;
    }

    private static FileStream OpenFileForUpload(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            throw new InvalidOperationException($"上传文件不存在：{path}");
        }

        // FileShare.Read 允许文件同时被其他程序打开；流随 HttpRequestMessage.Dispose 一并释放
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    /// <summary>
    /// 采集实际发送的请求：URL 已完成变量替换与参数合并，Headers 为消息上真实携带的
    /// 请求头与内容头（不含传输层发送时才注入的 Host、Accept-Encoding 等）。
    /// </summary>
    private static async Task<ActualRequestSnapshotDto> CaptureActualRequestAsync(
        RequestSnapshotDto request,
        HttpRequestMessage message,
        string finalUrl,
        IReadOnlyDictionary<string, string> activeVariables,
        OutgoingRequestAuth? auth,
        CancellationToken cancellationToken)
    {
        var headers = new List<ResponseHeaderDto>();
        headers.AddRange(EnumerateActualHeaders(message.Headers));
        if (message.Content is not null)
        {
            headers.AddRange(EnumerateActualHeaders(message.Content.Headers));
        }

        if (auth is not null && auth.Details.Location != "query")
        {
            var headerName = auth.Details.Location == "cookie" ? "Cookie" : auth.Details.Name;
            for (var i = 0; i < headers.Count; i++)
            {
                var header = headers[i];
                if (!string.Equals(header.Name, headerName, StringComparison.OrdinalIgnoreCase))
                    continue;
                var value = auth.Details.Location == "cookie" && header.Value.EndsWith($"{auth.Details.Name}={auth.Value}", StringComparison.Ordinal)
                    ? $"{header.Value[..^auth.Value.Length]}{auth.MaskedValue}" : auth.MaskedValue;
                headers[i] = new ResponseHeaderDto { Name = header.Name, Value = value };
            }
        }

        // URL 编码表单直接取将要发送的字节，保留空格、标点和重复字段的实际编码。
        var body = message.Content switch
        {
            null => string.Empty,
            FormUrlEncodedContent form => Encoding.ASCII.GetString(await form.ReadAsByteArrayAsync(cancellationToken)),
            _ => ResolveActualBodyText(request, activeVariables)
        };
        return new ActualRequestSnapshotDto
        {
            Method = request.Method.ToUpperInvariant(),
            Url = finalUrl,
            AppliedAuth = auth?.Details,
            Headers = headers,
            BodyContentType = message.Content?.Headers.ContentType?.MediaType ?? string.Empty,
            BodyText = body.Length > ActualRequestBodyPreviewCharacterLimit ? body[..ActualRequestBodyPreviewCharacterLimit] : body,
            IsBodyTruncated = body.Length > ActualRequestBodyPreviewCharacterLimit,
            HasBody = message.Content is not null
        };
    }

    /// <summary>
    /// 实际请求体展示口径：FormData 含文件字段时 BodyContent 是 JSON 编码，对用户无意义，
    /// 改按「字段=值 / 文件名」汇总；Binary 展示文件路径标记；其余模式保持变量替换后的原文。
    /// </summary>
    private static string ResolveActualBodyText(RequestSnapshotDto request, IReadOnlyDictionary<string, string> activeVariables)
    {
        if (request.BodyMode == BodyModes.FormData && request.FormFields.Count > 0)
        {
            var lines = ActiveFormFields(request.BodyMode, request.FormFields)
                .Select(field => field.FieldType == FormFieldTypes.File
                    ? $"{field.Name}={string.Join(", ", field.Files.Select(file => file.Name))}（文件）"
                    : $"{field.Name}={ResolveFormValue(field.Value, activeVariables)}");
            return string.Join("\n", lines);
        }

        if (request.BodyMode == BodyModes.Binary && !string.IsNullOrWhiteSpace(request.BodyContent))
        {
            return $"[二进制文件] {request.BodyContent}";
        }

        return ReplaceVariables(request.BodyContent, activeVariables);
    }

    private static IEnumerable<ResponseHeaderDto> EnumerateActualHeaders(HttpHeaders headers)
    {
        return headers.SelectMany(header => header.Value.Select(value => new ResponseHeaderDto
        {
            Name = header.Key,
            Value = value
        }));
    }

    private static IEnumerable<KeyValuePair<string, string>> ParseKeyValuePairs(string encoded)
    {
        foreach (var pair in encoded.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            var key = Uri.UnescapeDataString(parts[0]);
            var value = parts.Length > 1 ? Uri.UnescapeDataString(parts[1]) : string.Empty;
            yield return new KeyValuePair<string, string>(key, value);
        }
    }

    private sealed class InvalidEnvironmentUrlException(string message) : InvalidOperationException(message);

    internal const string InvalidHttpUrlMessage = "请求地址无效，请检查 HTTP 或 HTTPS 协议、主机名和端口。";

    // 解析失败的显式 HTTP 地址不能再当作相对路径发送到当前环境。
    internal static bool HasHttpScheme(string url)
    {
        var address = url.AsSpan().TrimStart();
        return address.StartsWith("http:", StringComparison.OrdinalIgnoreCase)
            || address.StartsWith("https:", StringComparison.OrdinalIgnoreCase);
    }

    // HTTP 请求目标不包含片段。只截断原始分隔符，保留参数值中的 %23。
    internal static string WithoutFragment(string url)
    {
        var index = url.IndexOf('#');
        return index < 0 ? url : url[..index];
    }

    internal static Dictionary<string, string> ResolveVariables(ProjectEnvironmentDto? environment, out string baseUrl,
        IEnumerable<KeyValuePair<string, string>>? savedVariables = null)
    {
        var variables = new Dictionary<string, string>(savedVariables ?? [], StringComparer.OrdinalIgnoreCase);
        foreach (var item in environment?.ExecutionVariables ?? [])
            if (item.IsEnabled && !string.IsNullOrWhiteSpace(item.Key))
                variables[item.Key] = item.Value;
        baseUrl = ReplaceVariables(environment?.BaseUrl ?? string.Empty, variables);
        if (!string.IsNullOrWhiteSpace(baseUrl))
            variables["baseUrl"] = baseUrl;
        return variables;
    }

    public static string BuildUrl(RequestSnapshotDto request, string baseUrl, IReadOnlyDictionary<string, string> variables)
    {
        var effectiveVariables = new Dictionary<string, string>(variables, StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(baseUrl) && !effectiveVariables.ContainsKey("baseUrl"))
        {
            effectiveVariables["baseUrl"] = baseUrl;
        }

        return ResolveUrl(request.Url, () => baseUrl,
            value => ReplaceVariables(value, effectiveVariables),
            request.PathParameters.Select(item => (item.Name, (string?)item.Value)),
            value => ReplaceVariables(value, effectiveVariables),
            request.QueryParameters.Where(item => item.IsEnabled && !string.IsNullOrWhiteSpace(item.Name))
                .Select(item => (item.Name, ReplaceVariables(item.Value, effectiveVariables), item.ReplaceExisting)));
    }

    // 发送、预览、响应比对与示例共享地址解析顺序。示例的展开函数只提供可展示的值，
    // 遇到错误时收集原因并保留原配置，实发则在创建网络请求之前中止。
    internal static string ResolveUrl(string template, Func<string> resolvePrefix, Func<string, string> expand,
        IEnumerable<(string Name, string? Value)> path, Func<string, string> expandPath,
        IEnumerable<(string Name, string Value, bool ReplaceExisting)> query, Action<string>? reportError = null)
    {
        template = WithoutFragment(template.Trim());
        var targetError = TargetVariableError(template, expand);
        if (targetError is not null)
        {
            if (reportError is null) throw new InvalidOperationException(targetError);
            reportError(targetError);
            // 未知目标不能拼接环境地址，即使只是在生成文档。
            return MergeQuery(template, query);
        }

        var usesPrefix = EnvironmentBaseUrl.StartsWithBaseUrl(template);
        var url = RequestPathParameterTemplate.ReplaceValues(WithoutFragment(expand(template)), path, expandPath, reportError);
        var absolute = Uri.TryCreate(url, UriKind.Absolute, out _);
        var relative = !absolute && !HasHttpScheme(url);
        if (relative || usesPrefix)
        {
            var prefix = resolvePrefix();
            if (string.IsNullOrWhiteSpace(prefix))
            {
                if (reportError is null)
                    throw new InvalidEnvironmentUrlException("当前环境未配置 BaseUrl，请在环境管理中填写前置 URL 后发送相对路径请求。");
            }
            else
            {
                if (EnvironmentBaseUrl.GetAddressError(prefix) is { Length: > 0 } error)
                {
                    if (reportError is null) throw new InvalidEnvironmentUrlException(error);
                    reportError(error);
                }
                if (relative && !usesPrefix)
                    url = $"{prefix.TrimEnd('/')}/{url.TrimStart('/')}";
            }
        }
        if (!absolute && !relative)
        {
            if (reportError is null) throw new InvalidOperationException(InvalidHttpUrlMessage);
            reportError(InvalidHttpUrlMessage);
        }
        return MergeQuery(url, query);
    }

    internal static string? TargetVariableError(string template, Func<string, string> expand)
    {
        // 只检查可能决定目标的起始变量和显式主机、端口中的变量。路径和 Query 仍可包含字面模板。
        if (!template.Contains("{{", StringComparison.Ordinal) || EnvironmentBaseUrl.StartsWithBaseUrl(template))
            return null;

        var leading = template.StartsWith("{{", StringComparison.Ordinal);
        if (!leading && !HasHttpScheme(template)) return null;
        var scheme = template.IndexOf("://", StringComparison.Ordinal);
        var start = scheme >= 0 && !template.AsSpan(0, scheme).ContainsAny('/', '?') ? scheme + 3 : 0;
        var suffix = template.AsSpan(start).IndexOfAny('/', '?');
        var target = suffix < 0 ? template : template[..(start + suffix)];
        // 用户信息不决定主机。只校验协议和 @ 后的主机、端口。
        var userInfo = target.LastIndexOf('@');
        if (start > 0 && userInfo >= start)
            target = target[..start] + target[(userInfo + 1)..];
        foreach (Match match in VariableRegex().Matches(target))
        {
            var value = expand(match.Value);
            if (string.IsNullOrWhiteSpace(value) || value.Contains("{{", StringComparison.Ordinal))
                return $"请求地址 缺少变量 {match.Groups[1].Value}。";
        }
        return VariableRegex().Replace(target, "").Contains("{{", StringComparison.Ordinal)
            ? "请求地址的目标变量格式无效，请检查变量名和双花括号。" : null;
    }

    internal static string MergeQuery(string url, IEnumerable<(string Name, string Value, bool ReplaceExisting)> parameters)
    {
        var rows = parameters.ToList();
        if (rows.Count == 0) return url;
        var appendedQuery = string.Join("&", rows.Select(item =>
            $"{Uri.EscapeDataString(item.Name)}={Uri.EscapeDataString(item.Value)}"));
        var fragmentStart = url.IndexOf('#');
        var fragment = fragmentStart >= 0 ? url[fragmentStart..] : string.Empty;
        var urlWithoutFragment = fragmentStart >= 0 ? url[..fragmentStart] : url;
        var queryStart = urlWithoutFragment.IndexOf('?');
        if (queryStart < 0)
        {
            return $"{urlWithoutFragment}?{appendedQuery}{fragment}";
        }

        var existingQuery = urlWithoutFragment[(queryStart + 1)..];
        // 替换只针对 URL 自带项，保留表格中的重复键及其他参数原始编码。
        var replaced = rows.Where(row => row.ReplaceExisting).Select(row => row.Name).ToHashSet(StringComparer.Ordinal);
        if (replaced.Count > 0)
        {
            existingQuery = string.Join("&", existingQuery.Split('&')
                .Where(pair => !replaced.Contains(System.Net.WebUtility.UrlDecode(pair.Split('=', 2)[0]))));
            urlWithoutFragment = urlWithoutFragment[..(queryStart + 1)] + existingQuery;
        }
        var separator = string.IsNullOrEmpty(existingQuery) || existingQuery.EndsWith('&') ? string.Empty : "&";
        return $"{urlWithoutFragment}{separator}{appendedQuery}{fragment}";
    }

    public static string ReplaceVariables(string input, IReadOnlyDictionary<string, string> variables)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        return VariableRegex().Replace(input, match =>
        {
            var key = match.Groups[1].Value;
            return variables.TryGetValue(key, out var value) ? value : match.Value;
        });
    }

    internal static async Task<ResponseContentPreviewResult> ReadResponseContentPreviewAsync(HttpContent content, CancellationToken cancellationToken)
    {
        return await ReadResponseContentPreviewAsync(
            content,
            IsPreviewableTextContentType(content.Headers.ContentType?.MediaType),
            cancellationToken);
    }

    internal static async Task<ResponseContentPreviewResult> ReadResponseContentPreviewAsync(
        HttpContent content,
        bool shouldCaptureBodyPreview,
        CancellationToken cancellationToken)
    {
        if (!shouldCaptureBodyPreview)
        {
            return new ResponseContentPreviewResult(
                string.Empty,
                content.Headers.ContentLength ?? 0,
                0,
                false);
        }

        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        var detectionLimit = ResponsePreviewByteLimit + 1;
        using var previewBuffer = new MemoryStream(Math.Min(ResponsePreviewByteLimit, (int)Math.Min(content.Headers.ContentLength ?? ResponsePreviewByteLimit, ResponsePreviewByteLimit)));
        var rentedBuffer = ArrayPool<byte>.Shared.Rent(81920);

        var storedBytes = 0;
        var streamEnded = false;
        try
        {
            while (storedBytes < detectionLimit)
            {
                var read = await stream.ReadAsync(rentedBuffer.AsMemory(0, rentedBuffer.Length), cancellationToken);
                if (read == 0)
                {
                    streamEnded = true;
                    break;
                }

                var bytesToWrite = Math.Min(read, detectionLimit - storedBytes);
                previewBuffer.Write(rentedBuffer, 0, bytesToWrite);
                storedBytes += bytesToWrite;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rentedBuffer);
        }

        var capturedSizeBytes = Math.Min(storedBytes, ResponsePreviewByteLimit);
        var isTruncated = !streamEnded || storedBytes > ResponsePreviewByteLimit;
        var totalSizeBytes = content.Headers.ContentLength ?? capturedSizeBytes;
        if (content.Headers.ContentLength is long declaredLength && declaredLength > capturedSizeBytes)
        {
            isTruncated = true;
        }

        var previewBytes = previewBuffer.ToArray();
        if (previewBytes.Length > capturedSizeBytes)
        {
            Array.Resize(ref previewBytes, (int)capturedSizeBytes);
        }

        var encoding = ResolveEncoding(content.Headers.ContentType?.CharSet);
        return new ResponseContentPreviewResult(
            encoding.GetString(previewBytes),
            totalSizeBytes,
            capturedSizeBytes,
            isTruncated);
    }

    private static Encoding ResolveEncoding(string? charset)
    {
        if (string.IsNullOrWhiteSpace(charset))
        {
            return Encoding.UTF8;
        }

        try
        {
            return Encoding.GetEncoding(charset.Trim('"'));
        }
        catch (ArgumentException)
        {
            return Encoding.UTF8;
        }
    }

    internal static bool IsPreviewableTextContentType(string? mediaType)
    {
        if (string.IsNullOrWhiteSpace(mediaType))
        {
            return true;
        }

        if (mediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return mediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase)
               || mediaType.Equals("text/json", StringComparison.OrdinalIgnoreCase)
               || mediaType.Equals("application/xml", StringComparison.OrdinalIgnoreCase)
               || mediaType.Equals("text/xml", StringComparison.OrdinalIgnoreCase)
               || mediaType.Equals("application/javascript", StringComparison.OrdinalIgnoreCase)
               || mediaType.Equals("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase)
               || mediaType.Equals("application/graphql-response+json", StringComparison.OrdinalIgnoreCase)
               || mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase)
               || mediaType.EndsWith("+xml", StringComparison.OrdinalIgnoreCase);
    }

    private static void CleanupExpiredClientsIfNeeded()
    {
        var nowTicks = DateTimeOffset.UtcNow.UtcTicks;
        var cleanupInterval = TimeSpan.FromMinutes(5).Ticks;
        var lastTicks = Interlocked.Read(ref _lastClientCleanupTicks);

        if (nowTicks - lastTicks < cleanupInterval)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _lastClientCleanupTicks, nowTicks, lastTicks) != lastTicks)
        {
            return;
        }

        if (SharedHttpClients.Count <= MaxSharedHttpClients)
        {
            return;
        }

        var overflowCount = SharedHttpClients.Count - MaxSharedHttpClients;
        var keysToRemove = SharedHttpClients
            .OrderBy(item => item.Value.LastAccessedAt)
            .Take(overflowCount)
            .Select(item => item.Key)
            .ToList();
        foreach (var key in keysToRemove)
        {
            // 只从字典移除，不主动 Dispose：进行中的请求可能仍持有该 client，
            // 直接 Dispose 会导致请求中途 ObjectDisposedException；未引用后交给 GC 终结回收。
            if (SharedHttpClients.TryRemove(key, out _))
            {
            }
        }
    }

    /// <summary>根据全局设置创建或复用 HTTP 客户端。</summary>
    internal static HttpClient GetOrCreateHttpClient(bool ignoreSslErrors, bool allowAutoRedirect, int timeoutMilliseconds) =>
        GetOrCreateRoutedHttpClient(ignoreSslErrors, allowAutoRedirect, timeoutMilliseconds, RequestProxyOptions.System);

    private static HttpClient GetOrCreateRoutedHttpClient(bool ignoreSslErrors, bool allowAutoRedirect, int timeoutMilliseconds,
        RequestProxyOptions proxy)
    {
        CleanupExpiredClientsIfNeeded();

        var options = new RequestClientOptions(ignoreSslErrors, allowAutoRedirect, timeoutMilliseconds, proxy);
        var entry = SharedHttpClients.GetOrAdd(options, static key =>
        {
            var handler = new SocketsHttpHandler
            {
                AllowAutoRedirect = key.AllowAutoRedirect,
                // 与 Postman/浏览器一致：按 Content-Encoding 透明解压（gzip/deflate/br），
                // 否则压缩响应会以二进制乱码进入响应区
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
                // 定期回收连接池，让 DNS 变更生效；同一 client 长期复用不再缓存过期连接
                PooledConnectionLifetime = TimeSpan.FromMinutes(5)
            };
            key.Proxy.ApplyTo(handler);
            if (key.IgnoreSslErrors)
            {
                handler.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;
            }

            var client = new HttpClient(handler, disposeHandler: true);
            // 全局设置以 0 明确表示不限时；负数仍视为非法值并使用 120 秒兜底。
            client.Timeout = key.TimeoutMilliseconds switch
            {
                0 => Timeout.InfiniteTimeSpan,
                < 0 => TimeSpan.FromSeconds(120),
                _ => TimeSpan.FromMilliseconds(Math.Min(key.TimeoutMilliseconds, 600_000))
            };
            return new SharedHttpClientEntry(client);
        });

        entry.Touch();
        return entry.Client;
    }



    [GeneratedRegex("\\{\\{\\s*([\\w.-]+)\\s*\\}\\}")]
    internal static partial Regex VariableRegex();

    internal readonly record struct ResponseContentPreviewResult(
        string Content,
        long SizeBytes,
        long CapturedSizeBytes,
        bool IsTruncated);

    private readonly record struct RequestClientOptions(bool IgnoreSslErrors, bool AllowAutoRedirect, int TimeoutMilliseconds,
        RequestProxyOptions Proxy);

    private sealed class SharedHttpClientEntry
    {
        public SharedHttpClientEntry(HttpClient client)
        {
            Client = client;
            Touch();
        }

        public HttpClient Client { get; }
        public DateTimeOffset LastAccessedAt { get; private set; }

        public void Touch()
        {
            LastAccessedAt = DateTimeOffset.UtcNow;
        }
    }
}
