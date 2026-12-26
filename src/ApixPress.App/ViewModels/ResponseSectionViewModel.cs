using CommunityToolkit.Mvvm.ComponentModel;
using System.Text.Encodings.Web;
using System.Diagnostics;
using ApixPress.App.Helpers;
using ApixPress.App.Services.Implementations;
using ApixPress.App.Services.Interfaces;
using CommunityToolkit.Mvvm.Input;
using ApixPress.App.Models.DTOs;
using ApixPress.App.ViewModels.Base;
using Azrng.Core.Results;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Avalonia.Threading;

namespace ApixPress.App.ViewModels;

public partial class ResponseSectionViewModel : ViewModelBase
{
    // 后台美化的体量上限：超过后不再 parse/序列化（防极端响应的内存峰值），原文展示
    private const int MaxBackgroundFormattedBodyLength = 4 * 1024 * 1024;
    private const int MaxSynchronousFormatThreshold = 64 * 1024;
    private const int MaxSearchableBodyLength = 1024 * 1024;
    // 小正文即时搜索；大正文防抖后在后台扫描。
    private const int InstantSearchMaxBodyLength = 16 * 1024;
    private const int MaxDisplayBodyCharacters = 256 * 1024;
    private const int MaxActualRequestBodyCharacters = 256 * 1024;
    // 编辑器对超长单行的 TextLine 排版成本极高（256K 单行实测令 UI 挂起分钟级），
    // 展示层统一按此长度软断行兜底；pretty JSON 每行远小于该值，正常展示不受影响
    private const int MaxDisplayLineLength = 8 * 1024;
    private const string FormattingBodyPlaceholder = "正在格式化响应正文...";

    private static readonly JsonSerializerOptions PrettyJsonOptions = new(AppDocumentJsonSerializerContext.Default.Options)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly AppDocumentJsonSerializerContext PrettyJsonContext = new(PrettyJsonOptions);

    private readonly IFilePickerService? _filePicker;
    private CancellationTokenSource? _formatBodyCancellationTokenSource;

    public ResponseSectionViewModel(IFilePickerService? filePicker = null) => _filePicker = filePicker;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasAttachment), nameof(ShowTextBody), nameof(ShowFileBody))]
    private ResponseFileViewModel? attachment;
    public bool HasAttachment => Attachment != null;
    public bool ShowTextBody => !IsReadingBody && !HasAttachment;
    public bool ShowFileBody => !IsReadingBody && HasAttachment;

    partial void OnAttachmentChanged(ResponseFileViewModel? oldValue, ResponseFileViewModel? newValue) =>
        oldValue?.Dispose();
    private CancellationTokenSource? _bodySearchDebounceCancellationTokenSource;
    private int _formatBodyGeneration;
    private PreviousResponseHeaders? _headersBeforeReading;
    internal DocumentRequestSnapshot? CompletedRequest { get; private set; }
    private ActualRequestSnapshotDto? _completedActualRequest;
    private string _completedBodyMode = string.Empty;
    private bool _canRetryBeforeLoading;
    private string _previousResponse = string.Empty;
    private bool _noticeIncludesSource;
    private bool _requestChanged;
    // 当前提示的严重度：info / warning / danger，用于横幅左侧色条与标题着色
    private string _noticeSeverity = "info";

    public bool IsNoticeDanger => ShowResponseNotice && _noticeSeverity == "danger";

    public bool IsNoticeWarning => ShowResponseNotice ? _noticeSeverity == "warning" : _requestChanged;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResponseProgressText))]
    private bool hasResponse;

    [ObservableProperty]
    private bool showPlaceholder = true;

    [ObservableProperty]
    private bool isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResponseProgressText), nameof(ShowCompletedResponseNotice), nameof(ResponseTitle))]
    [NotifyPropertyChangedFor(nameof(ShowTextBody), nameof(ShowFileBody))]
    private bool isReadingBody;

    [ObservableProperty]
    private string placeholderTitle = "尚未发送请求";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResponseProgressText))]
    private string loadingText = "等待服务器响应";

    public string ResponseProgressText => HasResponse && !IsReadingBody
        ? $"{LoadingText} · 正在查看上一次响应 · {_previousResponse}"
        : LoadingText;

    [ObservableProperty]
    private string statusText = string.Empty;

    [ObservableProperty]
    private string durationText = string.Empty;

    [ObservableProperty]
    private string sizeText = string.Empty;

    /// <summary>响应 Content-Type 徽标文本（去掉 charset 等参数），失败响应为空（T123 徽标组）</summary>
    [ObservableProperty]
    private string contentTypeText = string.Empty;

    public bool HasContentTypeText => !string.IsNullOrEmpty(ContentTypeText);

    partial void OnContentTypeTextChanged(string value) => OnPropertyChanged(nameof(HasContentTypeText));

    [ObservableProperty]
    private string bodyText = string.Empty;

    public ResponseBodyViewState BodyViewState { get; private set; } = new(string.Empty);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResponseTitle), nameof(CopyBodyLabel))]
    private bool isBodyPreviewTruncated;

    public string ResponseTitle => IsBodyPreviewTruncated && !IsReadingBody ? "响应预览" : "返回响应";

    public string CopyBodyLabel => IsBodyPreviewTruncated ? "复制当前预览" : "复制响应 Body";

    [ObservableProperty]
    private string headersText = string.Empty;

    /// <summary>响应 Headers 只读键值行（对齐原型 kv-grid），每次响应整体替换</summary>
    public IReadOnlyList<ResponseHeaderRowViewModel> HeaderRows { get; private set; } = [];

    public bool HasHeaderRows => HeaderRows.Count > 0;

    [ObservableProperty]
    private string actualRequestMethod = string.Empty;

    [ObservableProperty]
    private string actualRequestUrl = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActualRequestAuth))]
    private string actualRequestAuth = string.Empty;

    public bool HasActualRequestAuth => ActualRequestAuth.Length > 0;

    [ObservableProperty]
    private string actualRequestBodyContentType = string.Empty;

    [ObservableProperty]
    private string actualRequestBodyText = string.Empty;

    /// <summary>实际请求 Header 只读键值行，每次响应整体替换</summary>
    public IReadOnlyList<ResponseHeaderRowViewModel> ActualRequestHeaderRows { get; private set; } = [];

    public bool HasActualRequestHeaderRows => ActualRequestHeaderRows.Count > 0;

    /// <summary>是否有可展示的实际请求数据；失败结果与旧历史记录没有该数据</summary>
    public bool HasActualRequest => !string.IsNullOrWhiteSpace(ActualRequestUrl);

    public bool HasActualRequestBody => !string.IsNullOrEmpty(ActualRequestBodyText);

    public bool HasActualRequestBodyContentType => !string.IsNullOrEmpty(ActualRequestBodyContentType);

    /// <summary>方法徽章配色沿用既有 Light* 惯例（GET 绿 / DELETE 红等），对齐用例列表的方法徽章</summary>
    public string ActualRequestMethodBadgeClass => ActualRequestMethod switch
    {
        "GET" => "HttpMethodTextLabel HttpMethodGet",
        "POST" => "HttpMethodTextLabel HttpMethodPost",
        "PUT" => "HttpMethodTextLabel HttpMethodPut",
        "DELETE" => "HttpMethodTextLabel HttpMethodDelete",
        "PATCH" => "HttpMethodTextLabel HttpMethodPatch",
        _ => "HttpMethodTextLabel HttpMethodOther"
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCompletedResponseNotice), nameof(CompletedNoticeTitle), nameof(CompletedNoticeText))]
    private bool showResponseNotice;

    // 只叠加来源，不覆盖原有的 HTTP 错误、历史或取消提示。恢复配置后仍能看到原始状态。
    public bool ShowCompletedResponseNotice => (ShowResponseNotice || _requestChanged) && !IsReadingBody;
    public string CompletedNoticeTitle => _requestChanged ? "上次响应" : ResponseNoticeTitle;
    public string CompletedNoticeText => !_requestChanged ? ResponseNoticeText
        : ShowResponseNotice ? $"{_previousResponse} · {ResponseNoticeTitle} · {ResponseNoticeText}" : _previousResponse;

    internal void SetRequestChanged(bool changed)
    {
        var show = changed && !_noticeIncludesSource;
        if (_requestChanged == show) return;
        _requestChanged = show;
        OnPropertyChanged(nameof(ShowCompletedResponseNotice));
        OnPropertyChanged(nameof(CompletedNoticeTitle));
        OnPropertyChanged(nameof(CompletedNoticeText));
        OnPropertyChanged(nameof(IsNoticeWarning));
    }

    /// <summary>失败结果（网络/超时/取消）或 5xx 服务端错误时为 true：横幅显示「重试」按钮一键重发。</summary>
    [ObservableProperty]
    private bool canRetryRequest;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CompletedNoticeTitle), nameof(CompletedNoticeText))]
    private string responseNoticeTitle = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CompletedNoticeText))]
    private string responseNoticeText = string.Empty;

    [ObservableProperty]
    private string bodySearchText = string.Empty;

    [ObservableProperty]
    private string bodySearchResultText = string.Empty;

    [ObservableProperty]
    private int selectedResponseTab;

    /// <summary>当前展示正文中所有匹配的字符偏移，供查看器高亮。</summary>
    public IReadOnlyList<int> BodySearchMatchOffsets { get; private set; } = [];

    public bool HasBodySearchMatches => BodySearchMatchOffsets.Count > 0;

    public int CurrentBodySearchMatchOffset => _bodySearchMatchIndex >= 0 && _bodySearchMatchIndex < BodySearchMatchOffsets.Count
        ? BodySearchMatchOffsets[_bodySearchMatchIndex] : -1;

    private int _bodySearchMatchIndex = -1;

    /// <summary>定位下一个匹配，末尾回到第一个。</summary>
    [RelayCommand(CanExecute = nameof(HasBodySearchMatches))]
    private void NextBodySearchMatch() => MoveBodySearchMatch(1);

    /// <summary>定位上一个匹配，开头回到最后一个。</summary>
    [RelayCommand(CanExecute = nameof(HasBodySearchMatches))]
    private void PreviousBodySearchMatch() => MoveBodySearchMatch(-1);

    private void MoveBodySearchMatch(int step)
    {
        if (!HasBodySearchMatches) return;
        _bodySearchMatchIndex = (_bodySearchMatchIndex + step + BodySearchMatchOffsets.Count) % BodySearchMatchOffsets.Count;
        SelectedResponseTab = 0;
        BodySearchResultText = $"{_bodySearchMatchIndex + 1} / {BodySearchMatchOffsets.Count}";
        OnPropertyChanged(nameof(CurrentBodySearchMatchOffset));
    }

    /// <summary>读取或格式化本次响应期间，暂停复制正文。</summary>
    public string CopyableBodyText =>
        IsReadingBody || string.Equals(BodyText, FormattingBodyPlaceholder, StringComparison.Ordinal) ? string.Empty : BodyText;

    public bool HasCopyableHeaders => !string.IsNullOrWhiteSpace(HeadersText);

    public string StatusBadgeClass => StatusText.StartsWith("HTTP ", StringComparison.OrdinalIgnoreCase)
        && int.TryParse(StatusText.AsSpan(5), out var code)
            ? GetStatusBadgeClass(code)
            : IsNoticeDanger ? "HttpStatusError" : "HttpStatusInfo";

    internal static string GetStatusBadgeClass(int code) => code switch
    {
        >= 200 and < 300 => "HttpStatusSuccess",
        >= 300 and < 400 => "HttpStatusInfo",
        >= 400 and < 500 => "HttpStatusWarning",
        _ => "HttpStatusError"
    };

    public void ApplyResult(IResultModel<ResponseSnapshotDto> result, RequestSnapshotDto request, DateTime? recordedAt = null) =>
        ApplyCompletedResult(result, new DocumentRequestSnapshot(request)
        {
            RecordedRequest = recordedAt.HasValue ? result.Data?.ActualRequest : null
        }, recordedAt);

    internal void RestoreHistory(RequestHistoryItemDto history, DocumentRequestSnapshot? sent)
    {
        if (history.ResponseSnapshot is not { } response || IsDisposed) return;

        var original = sent ?? new DocumentRequestSnapshot(history.RequestSnapshot);
        ApplyCompletedResult(ResultModel<ResponseSnapshotDto>.Success(response),
            original with { RecordedRequest = response.ActualRequest }, history.Timestamp);
        var source = response.ActualRequest is { Url.Length: > 0 }
            ? _previousResponse : $"{history.Timestamp.ToLocalTime():MM-dd HH:mm:ss} · 未记录实际请求地址";
        if (ShowResponseNotice)
            ResponseNoticeText = $"历史响应 · {source} · {ResponseNoticeText}";
        else
        {
            ResponseNoticeTitle = "历史响应";
            ResponseNoticeText = source;
            ShowResponseNotice = true;
        }
    }

    internal void ApplyCompletedResult(IResultModel<ResponseSnapshotDto> result, DocumentRequestSnapshot sent, DateTime? recordedAt = null)
    {
        if (IsDisposed)
        {
            result.Data?.Dispose();
            return;
        }
        // 大响应时 BodyText 写入与 JSON 格式化是响应区卡顿的主要来源，整段计时
        _noticeIncludesSource = recordedAt.HasValue;
        SetRequestChanged(false);
        CompletedRequest = recordedAt.HasValue && sent.RecordedRequest is null ? null : sent;
        PerfLog.Measure("响应·结果渲染", () => ApplyResultCore(result, sent.Request, recordedAt ?? DateTime.UtcNow));
        OnPropertyChanged(nameof(CompletedRequest));
    }

    private void ApplyResultCore(IResultModel<ResponseSnapshotDto> result, RequestSnapshotDto request, DateTime recordedAt)
    {
        CancelPendingBodyFormat();
        Attachment = null;
        _completedActualRequest = result.Data?.ActualRequest;
        _completedBodyMode = request.BodyMode;
        // 恢复历史时沿用记录时间，当前编辑器里的新地址不能替换历史实际目标。
        var address = string.IsNullOrWhiteSpace(_completedActualRequest?.Url) ? request.Url
            : RequestExecutionService.WithoutFragment(_completedActualRequest.Url);
        _previousResponse = $"{recordedAt.ToLocalTime():MM-dd HH:mm:ss} · {address}";
        _headersBeforeReading = null;
        IsLoading = false;
        HasResponse = true;
        ShowPlaceholder = false;

        if (!result.IsSuccess || result.Data is null || !string.IsNullOrWhiteSpace(result.Data.ErrorMessage))
        {
            var error = !string.IsNullOrWhiteSpace(result.Data?.ErrorMessage) ? result.Data.ErrorMessage : result.Message;
            ApplyFailureNotice(result.Code, error);
            if (result.Data is { StatusCode: not null } responseHead)
            {
                ApplyResponseHeaders(responseHead);
            }
            else
            {
                StatusText = ResponseNoticeTitle;
                DurationText = string.Empty;
                ContentTypeText = string.Empty;
                HeadersText = string.Empty;
                SetHeaderRows([]);
            }
            SizeText = string.Empty;
            IsBodyPreviewTruncated = false;
            SetResponseBodyText(error);
            ApplyActualRequest(result.Data?.ActualRequest);
            IsReadingBody = false;
            return;
        }

        var r = result.Data;
        ApplyResponseHeaders(r);
        SizeText = FormatResponseSizeText(r);
        ApplyActualRequest(r.ActualRequest);
        ApplyStatusNotice(r);
        IsBodyPreviewTruncated = r.IsContentTruncated;

        if (!string.IsNullOrWhiteSpace(r.FileName))
        {
            Attachment = new ResponseFileViewModel(r, _filePicker);
            SetResponseBodyText(string.Empty);
            if (r.IsFileTooLarge) SizeText = Attachment.Attachment.Size;
        }
        else if (r.Content is { Length: > MaxSynchronousFormatThreshold })
        {
            SetResponseBodyText(FormattingBodyPlaceholder);
            _ = FormatBodyInBackgroundAsync(r, ++_formatBodyGeneration);
        }
        else
        {
            ApplyDisplayBody(BuildDisplayBody(r));
        }

        IsReadingBody = false;
    }

    /// <summary>复制当前响应的实际请求；正在读取新响应或缺少采集记录时给出具体提示。</summary>
    internal string? BuildResponseCurl(out string message)
    {
        if (IsReadingBody || _completedActualRequest is not { Method.Length: > 0, Url.Length: > 0 } actual)
        {
            message = IsReadingBody ? "请在本次响应读取完成后复制 cURL。" : "这条响应没有实际请求快照，无法复制本次请求为 cURL。";
            return null;
        }

        var curl = ProjectHttpDocumentFormatter.BuildActualCurlSnippet(actual, _completedBodyMode, out var needsBodyFile);
        message = "本次请求的 cURL 命令已复制。";
        if (actual.AppliedAuth is not null) message += "请替换已脱敏的认证值。";
        if (needsBodyFile) message += "请将完整请求体文件填入占位位置。";
        return curl;
    }

    private void ApplyResponseHeaders(ResponseSnapshotDto response)
    {
        StatusText = response.StatusCode is { } code ? $"HTTP {code}" : "请求完成";
        DurationText = $"{response.DurationMs} ms";
        ContentTypeText = FormatContentTypeText(response.Headers);
        HeadersText = string.Join(Environment.NewLine, response.Headers.Select(header => $"{header.Name}: {header.Value}"));
        SetHeaderRows(response.Headers.Select(header => new ResponseHeaderRowViewModel(header.Name, header.Value)).ToArray());
    }

    public async Task WaitForPendingBodyFormatAsync(TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        while (DateTime.UtcNow < deadline)
        {
            if (!string.Equals(BodyText, FormattingBodyPlaceholder, StringComparison.Ordinal)
                || _formatBodyCancellationTokenSource is null)
            {
                return;
            }

            await Task.Delay(20);
        }
    }

    private async Task FormatBodyInBackgroundAsync(ResponseSnapshotDto response, int generation)
    {
        var updateOnUiThread = Avalonia.Application.Current is not null && Dispatcher.UIThread.CheckAccess();
        var cancellationToken = CancellationTokenSourceHelper
            .Refresh(ref _formatBodyCancellationTokenSource)
            .Token;

        (string Text, bool IsTruncated) body;
        var formatStopwatch = Stopwatch.StartNew();
        try
        {
            body = await Task.Run(() => BuildDisplayBody(response), cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception)
        {
            // 后台格式化失败不能让正文卡在"正在格式化…"占位符：回退原始正文展示
            if (generation != _formatBodyGeneration || IsDisposed)
            {
                return;
            }

            body = (WrapOverlongLines(LimitDisplayBody(response.Content)),
                response.IsContentTruncated || response.Content.Length > MaxDisplayBodyCharacters);
        }
        PerfLog.Log("响应·后台格式化正文", formatStopwatch.ElapsedMilliseconds, $"{response.Content.Length}chars");

        try
        {
            if (cancellationToken.IsCancellationRequested || generation != _formatBodyGeneration || IsDisposed)
            {
                return;
            }

            void ApplyBody()
            {
                if (IsDisposed || generation != _formatBodyGeneration)
                {
                    return;
                }

                ApplyDisplayBody(body);
            }

            if (!updateOnUiThread)
            {
                ApplyBody();
                return;
            }

            await Dispatcher.UIThread.InvokeAsync(ApplyBody);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private void ApplyDisplayBody((string Text, bool IsTruncated) body)
    {
        IsBodyPreviewTruncated = body.IsTruncated;
        SetResponseBodyText(body.Text);
    }

    public void Reset()
    {
        Attachment = null;
        CancelPendingBodyFormat();
        _noticeIncludesSource = false;
        SetRequestChanged(false);
        CompletedRequest = null;
        _completedActualRequest = null;
        _headersBeforeReading = null;
        IsReadingBody = false;
        IsLoading = false;
        HasResponse = false;
        ShowPlaceholder = true;
        PlaceholderTitle = "尚未发送请求";
        StatusText = string.Empty;
        DurationText = string.Empty;
        SizeText = string.Empty;
        ContentTypeText = string.Empty;
        IsBodyPreviewTruncated = false;
        SetResponseBodyText(string.Empty);
        HeadersText = string.Empty;
        SetHeaderRows([]);
        ClearActualRequest();
        ClearResponseNotice();
        BodySearchText = string.Empty;
        BodySearchResultText = string.Empty;
    }

    public void BeginLoading(string? loadingText = null)
    {
        _canRetryBeforeLoading = CanRetryRequest;
        LoadingText = string.IsNullOrWhiteSpace(loadingText) ? "等待服务器响应" : loadingText.Trim();
        IsLoading = true;
        // 正在发送时收起重试入口，避免叠加重复请求；结果到达后由 ApplyResult 重新定状态
        CanRetryRequest = false;

        if (!HasResponse)
        {
            ShowPlaceholder = false;
        }
    }

    public void BeginReadingBody(ResponseSnapshotDto response)
    {
        if (!IsLoading || IsReadingBody) return;

        // 暂存上一轮的可见元信息；正文和实际请求等到本次完成才替换。
        _headersBeforeReading = new PreviousResponseHeaders(
            HasResponse, StatusText, DurationText, SizeText, ContentTypeText, HeadersText, HeaderRows);
        IsReadingBody = true;
        LoadingText = "正在读取正文预览…";
        ApplyResponseHeaders(response);
        SizeText = string.Empty;
        HasResponse = true;
    }

    public void EndLoading(bool wasCancelled = false)
    {
        var wasLoading = IsLoading;
        IsLoading = false;
        if (_headersBeforeReading is { } previous)
        {
            _headersBeforeReading = null;
            HasResponse = previous.HasResponse;
            StatusText = previous.StatusText;
            DurationText = previous.DurationText;
            SizeText = previous.SizeText;
            ContentTypeText = previous.ContentTypeText;
            HeadersText = previous.HeadersText;
            SetHeaderRows(previous.HeaderRows);
            IsReadingBody = false;
        }

        if (!wasLoading) return;
        CanRetryRequest = _canRetryBeforeLoading;
        MarkNotSent(wasCancelled);
    }

    public void MarkNotSent(bool wasCancelled = false)
    {
        var title = wasCancelled ? "本次已取消" : "本次未发送";

        if (!HasResponse)
        {
            PlaceholderTitle = title;
            ShowPlaceholder = true;
            return;
        }

        _noticeIncludesSource = true;
        SetRequestChanged(false);
        _noticeSeverity = "warning";
        ResponseNoticeTitle = title;
        ResponseNoticeText = $"上次响应 · {_previousResponse}";
        ShowResponseNotice = true;
        OnPropertyChanged(nameof(IsNoticeDanger));
        OnPropertyChanged(nameof(IsNoticeWarning));
    }

    private sealed record PreviousResponseHeaders(
        bool HasResponse,
        string StatusText,
        string DurationText,
        string SizeText,
        string ContentTypeText,
        string HeadersText,
        IReadOnlyList<ResponseHeaderRowViewModel> HeaderRows);

    protected override void DisposeManaged()
    {
        Attachment = null;
        CancelPendingBodyFormat();
        CancellationTokenSourceHelper.CancelAndDispose(ref _bodySearchDebounceCancellationTokenSource);
    }

    private void CancelPendingBodyFormat()
    {
        _formatBodyGeneration++;
        CancellationTokenSourceHelper.CancelAndDispose(ref _formatBodyCancellationTokenSource);
    }

    partial void OnStatusTextChanged(string value)
    {
        OnPropertyChanged(nameof(StatusBadgeClass));
    }

    partial void OnBodyTextChanged(string value)
    {
        ReplaceBodyViewState(value);
    }

    private void SetResponseBodyText(string text)
    {
        if (string.Equals(BodyText, text, StringComparison.Ordinal))
        {
            // 两次请求可能返回相同文本，每次响应仍有独立的初始阅读位置。
            ReplaceBodyViewState(text);
        }
        else
        {
            BodyText = text;
        }
    }

    private void ReplaceBodyViewState(string text)
    {
        BodyViewState = new ResponseBodyViewState(text);
        OnPropertyChanged(nameof(BodyViewState));
        UpdateBodySearchResult();
    }

    partial void OnBodySearchTextChanged(string value)
    {
        UpdateBodySearchResult(selectBodyTab: true);
    }

    private void ApplyFailureNotice(string? code, string message)
    {
        ShowResponseNotice = true;
        CanRetryRequest = true;
        _noticeSeverity = "danger";
        OnPropertyChanged(nameof(IsNoticeDanger));
        OnPropertyChanged(nameof(IsNoticeWarning));
        ResponseNoticeTitle = code switch
        {
            "request_cancelled" => "请求已取消",
            "request_timeout" => "请求超时",
            "request_http_failed" => "网络请求失败",
            "request_send_failed" => "请求发送失败",
            _ => "请求失败"
        };
        ResponseNoticeText = string.IsNullOrWhiteSpace(message)
            ? ResolveFailureHint(code)
            : $"{message} {ResolveFailureHint(code)}".Trim();
    }

    private static bool ReportsExpiredToken(ResponseSnapshotDto response)
    {
        if (response.Headers.Any(header => header.Name.Equals("WWW-Authenticate", StringComparison.OrdinalIgnoreCase)
            && header.Value.Contains("token_expired", StringComparison.OrdinalIgnoreCase))) return true;
        if (string.IsNullOrWhiteSpace(response.Content) || response.Content.Length > 65536) return false;
        try
        {
            using var document = JsonDocument.Parse(response.Content);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("error", out var code)
                && code.ValueKind == JsonValueKind.String
                && code.GetString() is "token_expired" or "expired_token";
        }
        catch (JsonException) { return false; }
    }

    private void ApplyStatusNotice(ResponseSnapshotDto response)
    {
        var statusCode = response.StatusCode;
        var expired = statusCode == 401 && ReportsExpiredToken(response);
        if (statusCode is null or < 300)
        {
            ClearResponseNotice();
            return;
        }

        ShowResponseNotice = true;
        // 5xx（网关/服务端故障）与 transport 级失败一样提供重试；3xx/4xx 是请求本身的问题，重发无意义
        CanRetryRequest = statusCode >= 500;
        _noticeSeverity = statusCode switch
        {
            >= 300 and < 400 => "warning",
            >= 400 and < 500 => "warning",
            >= 500 => "danger",
            _ => "info"
        };
        OnPropertyChanged(nameof(IsNoticeDanger));
        OnPropertyChanged(nameof(IsNoticeWarning));
        ResponseNoticeTitle = statusCode switch
        {
            401 when expired => "凭据已过期 HTTP 401",
            401 => "未通过认证 HTTP 401",
            403 => "权限不足 HTTP 403",
            >= 300 and < 400 => $"重定向响应 HTTP {statusCode}",
            >= 400 and < 500 => $"客户端错误 HTTP {statusCode}",
            >= 500 => $"服务端错误 HTTP {statusCode}",
            _ => $"HTTP {statusCode}"
        };
        ResponseNoticeText = statusCode switch
        {
            401 when expired => "请重新登录，更新当前环境变量或 Auth 中的凭据后重试。",
            401 => "请检查当前环境、账号和实际发送的认证信息，确认凭据有效。",
            403 => "服务器拒绝访问，请检查当前账号的角色和资源权限。",
            >= 300 and < 400 => "服务器返回重定向响应，可检查是否关闭了自动跳转或目标地址是否变化。",
            >= 400 and < 500 => "请求已发送但服务器拒绝处理，请检查地址、参数、鉴权 Header 或请求体。",
            >= 500 => "服务器处理请求时发生错误，请结合响应正文和服务端日志排查。",
            _ => "请求已完成，但响应状态需要关注。"
        };
    }

    private void ClearResponseNotice()
    {
        ShowResponseNotice = false;
        CanRetryRequest = false;
        _noticeSeverity = "info";
        ResponseNoticeTitle = string.Empty;
        ResponseNoticeText = string.Empty;
    }

    private static string ResolveFailureHint(string? code)
    {
        return code switch
        {
            "request_cancelled" => "可以调整参数后重新发送。",
            "request_timeout" => "请检查接口是否可达，或在通用设置中调整请求超时时间。",
            "request_http_failed" => "请检查网络、DNS、代理、证书或目标服务状态。",
            "request_send_failed" => "请检查请求地址、环境 BaseUrl、变量替换结果和请求配置。",
            _ => string.Empty
        };
    }

    private void SetHeaderRows(IReadOnlyList<ResponseHeaderRowViewModel> rows)
    {
        HeaderRows = rows;
        OnPropertyChanged(nameof(HeaderRows));
        OnPropertyChanged(nameof(HasHeaderRows));
    }

    private void ApplyActualRequest(ActualRequestSnapshotDto? actualRequest)
    {
        if (actualRequest is null)
        {
            ClearActualRequest();
            return;
        }

        ActualRequestMethod = actualRequest.Method;
        ActualRequestUrl = RequestExecutionService.WithoutFragment(actualRequest.Url);
        ActualRequestAuth = actualRequest.AppliedAuth is { } auth
            ? $"{(auth.Source == "interfaceRoot" ? "接口根认证" : "请求级认证")} · {auth.Location switch { "query" => "Query", "cookie" => "Cookie", _ => "Header" }} · {auth.Name}"
            : string.Empty;
        ActualRequestBodyContentType = actualRequest.BodyContentType;
        ActualRequestBodyText = LimitActualRequestBodyText(actualRequest.BodyText);
        SetActualRequestHeaderRows(actualRequest.Headers
            .Select(h => new ResponseHeaderRowViewModel(h.Name, h.Value))
            .ToArray());
    }

    private void ClearActualRequest()
    {
        ActualRequestMethod = string.Empty;
        ActualRequestUrl = string.Empty;
        ActualRequestAuth = string.Empty;
        ActualRequestBodyContentType = string.Empty;
        ActualRequestBodyText = string.Empty;
        SetActualRequestHeaderRows([]);
    }

    private static string LimitActualRequestBodyText(string body)
    {
        if (string.IsNullOrEmpty(body) || body.Length <= MaxActualRequestBodyCharacters)
        {
            return body;
        }

        return $"{body[..MaxActualRequestBodyCharacters]}{Environment.NewLine}{Environment.NewLine}[请求体过大，界面仅展示前 {UiFormatHelper.FormatBytes(MaxActualRequestBodyCharacters)}。]";
    }

    private void SetActualRequestHeaderRows(IReadOnlyList<ResponseHeaderRowViewModel> rows)
    {
        ActualRequestHeaderRows = rows;
        OnPropertyChanged(nameof(ActualRequestHeaderRows));
        OnPropertyChanged(nameof(HasActualRequestHeaderRows));
    }

    partial void OnActualRequestUrlChanged(string value)
    {
        OnPropertyChanged(nameof(HasActualRequest));
    }

    partial void OnActualRequestMethodChanged(string value)
    {
        OnPropertyChanged(nameof(ActualRequestMethodBadgeClass));
    }

    partial void OnActualRequestBodyTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasActualRequestBody));
    }

    partial void OnActualRequestBodyContentTypeChanged(string value)
    {
        OnPropertyChanged(nameof(HasActualRequestBodyContentType));
    }

    private void UpdateBodySearchResult(bool selectBodyTab = false)
    {
        CancellationTokenSourceHelper.CancelAndDispose(ref _bodySearchDebounceCancellationTokenSource);
        SetBodySearchMatches([]);
        var body = BodyText;
        var query = BodySearchText;
        if (string.IsNullOrWhiteSpace(query) || string.IsNullOrEmpty(body)
            || string.Equals(body, FormattingBodyPlaceholder, StringComparison.Ordinal))
        {
            BodySearchResultText = string.Empty;
            return;
        }

        if (body.Length > MaxSearchableBodyLength)
        {
            BodySearchResultText = "正文较大，已跳过全文搜索";
            return;
        }

        if (body.Length > InstantSearchMaxBodyLength)
        {
            BodySearchResultText = "正在查找…";
            var cancellationToken = CancellationTokenSourceHelper.Refresh(ref _bodySearchDebounceCancellationTokenSource).Token;
            _ = SearchBodyInBackgroundAsync(body, query, selectBodyTab, cancellationToken);
            return;
        }

        ApplyBodySearchMatches(FindBodySearchMatches(body, query, CancellationToken.None), selectBodyTab);
    }

    private async Task SearchBodyInBackgroundAsync(string body, string query, bool selectBodyTab, CancellationToken cancellationToken)
    {
        var originalTab = SelectedResponseTab;
        var updateOnUiThread = Avalonia.Application.Current is not null && Dispatcher.UIThread.CheckAccess();
        try
        {
            await Task.Delay(250, cancellationToken).ConfigureAwait(false);
            var scanStopwatch = Stopwatch.StartNew();
            var matches = await Task.Run(() => FindBodySearchMatches(body, query, cancellationToken), cancellationToken).ConfigureAwait(false);
            PerfLog.Log("响应·后台正文查找扫描", scanStopwatch.ElapsedMilliseconds, $"{body.Length}chars {matches.Count}处");

            void ApplyCurrentMatches()
            {
                if (!cancellationToken.IsCancellationRequested && !IsDisposed)
                {
                    ApplyBodySearchMatches(matches, selectBodyTab && SelectedResponseTab == originalTab);
                }
            }

            if (!updateOnUiThread)
            {
                ApplyCurrentMatches();
            }
            else
            {
                await Dispatcher.UIThread.InvokeAsync(ApplyCurrentMatches, DispatcherPriority.Background, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private static IReadOnlyList<int> FindBodySearchMatches(string body, string query, CancellationToken cancellationToken)
    {
        var matches = new List<int>();
        var startIndex = 0;
        while (startIndex < body.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var index = body.IndexOf(query, startIndex, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                break;
            }

            matches.Add(index);
            startIndex = index + query.Length;
        }

        return matches;
    }

    private void ApplyBodySearchMatches(IReadOnlyList<int> matches, bool selectBodyTab)
    {
        SetBodySearchMatches(matches);
        BodySearchResultText = matches.Count == 0 ? "未找到匹配" : $"1 / {matches.Count}";
        if (selectBodyTab && !IsReadingBody && matches.Count > 0) SelectedResponseTab = 0;
    }

    private void SetBodySearchMatches(IReadOnlyList<int> matches)
    {
        if (BodySearchMatchOffsets.Count == 0 && matches.Count == 0) return;

        BodySearchMatchOffsets = matches;
        _bodySearchMatchIndex = matches.Count > 0 ? 0 : -1;
        OnPropertyChanged(nameof(BodySearchMatchOffsets));
        OnPropertyChanged(nameof(CurrentBodySearchMatchOffset));
        OnPropertyChanged(nameof(HasBodySearchMatches));
        NextBodySearchMatchCommand.NotifyCanExecuteChanged();
        PreviousBodySearchMatchCommand.NotifyCanExecuteChanged();
    }

    private static (string Text, bool IsTruncated) BuildDisplayBody(ResponseSnapshotDto response)
    {
        if (!response.IsBodyPreviewAvailable)
        {
            return (BuildUnavailablePreviewNotice(response), false);
        }

        var formattedBody = FormatResponseBody(response);
        if (!response.IsContentTruncated)
        {
            return (WrapOverlongLines(LimitDisplayBody(formattedBody)), formattedBody.Length > MaxDisplayBodyCharacters);
        }

        var notice = response.SizeBytes > response.CapturedSizeBytes
            ? $"[响应体过大，当前仅展示前 {UiFormatHelper.FormatBytes(response.CapturedSizeBytes)}，完整响应约 {UiFormatHelper.FormatBytes(response.SizeBytes)}。]"
            : $"[响应体过大，当前仅展示前 {UiFormatHelper.FormatBytes(response.CapturedSizeBytes)}，完整大小未知。]";
        var bodyWithNotice = string.IsNullOrWhiteSpace(formattedBody)
            ? notice
            : $"{formattedBody}{Environment.NewLine}{Environment.NewLine}{notice}";
        return (WrapOverlongLines(LimitDisplayBody(bodyWithNotice)), true);
    }

    private static string LimitDisplayBody(string body)
    {
        if (string.IsNullOrEmpty(body) || body.Length <= MaxDisplayBodyCharacters)
        {
            return body;
        }

        return $"{body[..MaxDisplayBodyCharacters]}{Environment.NewLine}{Environment.NewLine}[界面仅展示前 {UiFormatHelper.FormatBytes(MaxDisplayBodyCharacters)}，避免大文本导致卡顿。]";
    }

    /// <summary>
    /// 展示层软断行：AvaloniaEdit 对超长单行的 TextLine 排版成本极高（紧凑 JSON 或超长字符串值
    /// 可达数百 K 字符单行，实测令 UI 挂起分钟级），超过 <see cref="MaxDisplayLineLength"/> 的行
    /// 按固定长度折行。仅影响界面展示，不改动存储与复制语义（历史快照仍存原文）。
    /// </summary>
    private static string WrapOverlongLines(string body)
    {
        if (body.Length <= MaxDisplayLineLength)
        {
            return body;
        }

        var lines = body.Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            if (line.Length <= MaxDisplayLineLength)
            {
                continue;
            }

            var wrapped = new StringBuilder(line.Length + line.Length / MaxDisplayLineLength * Environment.NewLine.Length);
            for (var start = 0; start < line.Length; start += MaxDisplayLineLength)
            {
                if (start > 0)
                {
                    wrapped.Append(Environment.NewLine);
                }

                wrapped.Append(line, start, Math.Min(MaxDisplayLineLength, line.Length - start));
            }

            lines[index] = wrapped.ToString();
        }

        return string.Join('\n', lines);
    }

    private static string FormatResponseSizeText(ResponseSnapshotDto response)
    {
        if (!response.IsContentTruncated)
        {
            return UiFormatHelper.FormatBytes(response.SizeBytes);
        }

        return response.SizeBytes > response.CapturedSizeBytes
            ? $"{UiFormatHelper.FormatBytes(response.SizeBytes)}（仅展示前 {UiFormatHelper.FormatBytes(response.CapturedSizeBytes)}）"
            : $"至少 {UiFormatHelper.FormatBytes(response.CapturedSizeBytes)}（仅展示前 {UiFormatHelper.FormatBytes(response.CapturedSizeBytes)}）";
    }

    /// <summary>提取 Content-Type 值并去掉分号后的参数（charset 等），用于徽标展示；缺失返回空串。</summary>
    internal static string FormatContentTypeText(List<ResponseHeaderDto>? headers)
    {
        var raw = headers?.FirstOrDefault(header =>
            string.Equals(header.Name, "Content-Type", StringComparison.OrdinalIgnoreCase))?.Value;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var mediaType = raw.Split(';')[0].Trim();
        return mediaType.Length == 0 ? string.Empty : mediaType;
    }

    private static string BuildUnavailablePreviewNotice(ResponseSnapshotDto response)
    {
        var contentType = response.Headers.FirstOrDefault(header =>
            string.Equals(header.Name, "Content-Type", StringComparison.OrdinalIgnoreCase))?.Value;
        var summary = response.SizeBytes > 0
            ? UiFormatHelper.FormatBytes(response.SizeBytes)
            : "未知大小";
        return string.IsNullOrWhiteSpace(contentType)
            ? $"[当前响应为非文本内容，未加载正文预览。大小：{summary}]"
            : $"[当前响应为非文本内容，未加载正文预览。类型：{contentType}；大小：{summary}]";
    }

    private static string FormatResponseBody(ResponseSnapshotDto response)
    {
        if (string.IsNullOrWhiteSpace(response.Content))
        {
            return response.Content;
        }

        // 后台美化上限只防极端体量（4MB+）的 parse 内存峰值；正常 MB 级 JSON 必须美化，
        // 否则紧凑原文（无换行）会以超长单行进入编辑器排版，直接卡死 UI
        if (response.Content.Length > MaxBackgroundFormattedBodyLength)
        {
            return response.Content;
        }

        if (IsXmlResponse(response.Headers))
        {
            try
            {
                return XDocument.Parse(response.Content).ToString();
            }
            catch (Exception) when (response.Content.Length > 0)
            {
                return response.Content;
            }
        }

        if (!IsJsonResponse(response.Headers))
        {
            return response.Content;
        }

        try
        {
            using var document = JsonDocument.Parse(response.Content);
            return JsonSerializer.Serialize(document.RootElement, PrettyJsonContext.JsonElement);
        }
        catch (JsonException)
        {
            return response.Content;
        }
    }

    private static bool IsJsonResponse(IEnumerable<ResponseHeaderDto> headers)
    {
        var contentType = headers.FirstOrDefault(header =>
            string.Equals(header.Name, "Content-Type", StringComparison.OrdinalIgnoreCase))?.Value;
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return false;
        }

        var mediaType = contentType.Split(';', 2, StringSplitOptions.TrimEntries)[0];
        return mediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase)
               || mediaType.Equals("text/json", StringComparison.OrdinalIgnoreCase)
               || mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsXmlResponse(IEnumerable<ResponseHeaderDto> headers)
    {
        var contentType = headers.FirstOrDefault(header =>
            string.Equals(header.Name, "Content-Type", StringComparison.OrdinalIgnoreCase))?.Value;
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return false;
        }

        var mediaType = contentType.Split(';', 2, StringSplitOptions.TrimEntries)[0];
        return mediaType.Equals("application/xml", StringComparison.OrdinalIgnoreCase)
               || mediaType.Equals("text/xml", StringComparison.OrdinalIgnoreCase)
               || mediaType.EndsWith("+xml", StringComparison.OrdinalIgnoreCase);
    }
}
