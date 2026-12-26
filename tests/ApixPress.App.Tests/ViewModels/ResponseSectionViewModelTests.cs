using ApixPress.App.Models.DTOs;
using ApixPress.App.ViewModels;
using Azrng.Core.Results;

namespace ApixPress.App.Tests.ViewModels;

public sealed class ResponseSectionViewModelTests
{
    [Theory]
    [InlineData(401, "missing_token", "未通过认证")]
    [InlineData(401, "token_expired", "凭据已过期")]
    [InlineData(403, "forbidden", "权限不足")]
    public void AuthError_ShouldExplainStatusAndLabelPreviousResult(int code, string error, string title)
    {
        var vm = new ResponseSectionViewModel();
        var request = new RequestSnapshotDto { Url = "/jwt/protected" };
        vm.ApplyResult(ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto
        {
            StatusCode = code, Content = "{\"error\":\"" + error + "\"}"
        }), request);
        Assert.Contains(title, vm.ResponseNoticeTitle);
        vm.BeginLoading();
        vm.EndLoading();
        Assert.Equal("本次未发送", vm.ResponseNoticeTitle);
        Assert.Contains(request.Url, vm.ResponseNoticeText);
        vm.BeginLoading();
        vm.EndLoading(wasCancelled: true);
        Assert.Equal("本次已取消", vm.ResponseNoticeTitle);
        vm.ApplyResult(ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto { StatusCode = 200 }), request);
        Assert.False(vm.ShowResponseNotice);
    }

    [Fact]
    public void BeginLoading_ShouldHidePlaceholderUntilRequestCompletes_WhenNoResponseExists()
    {
        var viewModel = new ResponseSectionViewModel();

        viewModel.BeginLoading("正在发送 HTTP 接口请求...");

        Assert.True(viewModel.IsLoading);
        Assert.False(viewModel.ShowPlaceholder);
        Assert.False(viewModel.HasResponse);
        Assert.Equal("正在发送 HTTP 接口请求...", viewModel.LoadingText);

        viewModel.EndLoading();

        Assert.False(viewModel.IsLoading);
        Assert.True(viewModel.ShowPlaceholder);
        Assert.False(viewModel.HasResponse);
    }

    [Fact]
    public void BeginLoading_ShouldKeepExistingResponseVisibleBehindLoading()
    {
        var viewModel = new ResponseSectionViewModel();
        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto
            {
                StatusCode = 200,
                DurationMs = 12,
                SizeBytes = 2,
                Content = "{}"
            }),
            new RequestSnapshotDto());

        viewModel.BeginLoading();

        Assert.True(viewModel.IsLoading);
        Assert.True(viewModel.HasResponse);
        Assert.False(viewModel.ShowPlaceholder);
        Assert.Equal("HTTP 200", viewModel.StatusText);
    }

    [Fact]
    public void CancelBodyRead_ShouldRestorePreviousResponseAndKeepItsActions()
    {
        using var viewModel = new ResponseSectionViewModel();
        viewModel.ApplyResult(ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto
        {
            StatusCode = 503,
            Content = "上一轮正文",
            Headers = [new ResponseHeaderDto { Name = "X-Response", Value = "old" }]
        }), new RequestSnapshotDto());

        viewModel.BeginLoading();
        Assert.Contains("上一次响应", viewModel.ResponseProgressText);
        Assert.Equal("上一轮正文", viewModel.CopyableBodyText);

        viewModel.BeginReadingBody(new ResponseSnapshotDto
        {
            StatusCode = 200,
            Headers = [new ResponseHeaderDto { Name = "X-Response", Value = "new" }]
        });

        Assert.True(viewModel.IsLoading);
        Assert.True(viewModel.IsReadingBody);
        Assert.Equal("HTTP 200", viewModel.StatusText);
        Assert.Equal("X-Response: new", viewModel.HeadersText);
        Assert.Empty(viewModel.CopyableBodyText);
        Assert.False(viewModel.ShowCompletedResponseNotice);

        viewModel.EndLoading(wasCancelled: true);

        Assert.False(viewModel.IsReadingBody);
        Assert.Equal("HTTP 503", viewModel.StatusText);
        Assert.Equal("X-Response: old", viewModel.HeadersText);
        Assert.Equal("上一轮正文", viewModel.CopyableBodyText);
        Assert.True(viewModel.CanRetryRequest);
    }

    [Fact]
    public void ApplyResult_ShouldKeepHeadersTabWhenNewBodyMatchesExistingSearch()
    {
        using var viewModel = new ResponseSectionViewModel();
        viewModel.BodySearchText = "匹配词";
        viewModel.SelectedResponseTab = 1;
        viewModel.BeginLoading();
        viewModel.BeginReadingBody(new ResponseSnapshotDto { StatusCode = 200 });
        viewModel.ApplyResult(ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto
        {
            StatusCode = 200,
            Content = "正文含有匹配词"
        }), new RequestSnapshotDto());

        Assert.Equal(1, viewModel.SelectedResponseTab);
        Assert.Equal("1 / 1", viewModel.BodySearchResultText);
        Assert.False(viewModel.IsReadingBody);
        Assert.Equal("正文含有匹配词", viewModel.CopyableBodyText);
    }

    [Fact]
    public void ResponseViewport_ShouldSurviveCancellationAndResetForIdenticalNewBody()
    {
        using var viewModel = new ResponseSectionViewModel();
        var result = ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto
        {
            StatusCode = 200,
            Content = "needle first\nneedle second"
        });
        var request = new RequestSnapshotDto();
        viewModel.ApplyResult(result, request);
        var first = viewModel.BodyViewState;
        first.Viewport = (2, 3, 80);
        viewModel.BodySearchText = "needle";
        viewModel.NextBodySearchMatchCommand.Execute(null);

        viewModel.BeginLoading();
        viewModel.BeginReadingBody(new ResponseSnapshotDto { StatusCode = 202 });
        viewModel.EndLoading(wasCancelled: true);

        Assert.Same(first, viewModel.BodyViewState);
        Assert.Equal((2, 3d, 80d), viewModel.BodyViewState.Viewport);
        Assert.Equal("2 / 2", viewModel.BodySearchResultText);

        viewModel.ApplyResult(result, request);

        Assert.NotSame(first, viewModel.BodyViewState);
        Assert.Equal((1, 0d, 0d), viewModel.BodyViewState.Viewport);
        Assert.Equal("needle", viewModel.BodySearchText);
        Assert.Equal("1 / 2", viewModel.BodySearchResultText);
    }

    [Fact]
    public void ApplyResult_ShouldExposeContentTypeWithoutParameters_WhenPresent()
    {
        var viewModel = new ResponseSectionViewModel();

        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto
            {
                StatusCode = 200,
                DurationMs = 12,
                SizeBytes = 2,
                Content = "{}",
                Headers =
                [
                    new ResponseHeaderDto { Name = "Content-Type", Value = "application/json; charset=utf-8" }
                ]
            }),
            new RequestSnapshotDto());

        // T123 徽标组：Content-Type 去掉 charset 参数后作为徽标文本
        Assert.Equal("application/json", viewModel.ContentTypeText);
        Assert.True(viewModel.HasContentTypeText);
    }

    [Fact]
    public void ApplyResult_ShouldClearContentType_WhenResponseFails()
    {
        var viewModel = new ResponseSectionViewModel();

        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Failure("请求超时。", "request_timeout"),
            new RequestSnapshotDto());

        Assert.False(viewModel.HasContentTypeText);
        Assert.Equal(string.Empty, viewModel.ContentTypeText);
    }

    [Fact]
    public void Reset_ShouldClearContentTypeBadge()
    {
        var viewModel = new ResponseSectionViewModel();
        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto
            {
                StatusCode = 200,
                DurationMs = 12,
                SizeBytes = 2,
                Content = "{}",
                Headers =
                [
                    new ResponseHeaderDto { Name = "Content-Type", Value = "text/plain" }
                ]
            }),
            new RequestSnapshotDto());
        Assert.True(viewModel.HasContentTypeText);

        viewModel.Reset();

        Assert.False(viewModel.HasContentTypeText);
    }

    [Theory]
    [InlineData("application/json; charset=utf-8", "application/json")]
    [InlineData("text/html;charset=UTF-8", "text/html")]
    [InlineData("application/xml", "application/xml")]
    [InlineData("", "")]
    [InlineData("  ", "")]
    public void FormatContentTypeText_ShouldStripParametersAndTrim(string raw, string expected)
    {
        var headers = raw.Length == 0
            ? new List<ResponseHeaderDto>()
            : [new ResponseHeaderDto { Name = "Content-Type", Value = raw }];

        Assert.Equal(expected, ResponseSectionViewModel.FormatContentTypeText(headers));
    }

    [Fact]
    public void ApplyResult_ShouldShowTimeoutNotice_WhenRequestTimesOut()
    {
        var viewModel = new ResponseSectionViewModel();

        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Failure("请求超时。", "request_timeout"),
            new RequestSnapshotDto());

        Assert.True(viewModel.ShowResponseNotice);
        Assert.Equal("请求超时", viewModel.ResponseNoticeTitle);
        Assert.Contains("请求超时", viewModel.BodyText);
        Assert.Contains("超时时间", viewModel.ResponseNoticeText);
    }

    [Fact]
    public void ApplyResult_ShouldExposeActualRequestSnapshot_WhenPresent()
    {
        var viewModel = new ResponseSectionViewModel();

        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto
            {
                StatusCode = 200,
                DurationMs = 12,
                SizeBytes = 2,
                Content = "{}",
                ActualRequest = new ActualRequestSnapshotDto
                {
                    Method = "GET",
                    Url = "https://api.example.com/users?expand=profile",
                    Headers =
                    [
                        new ResponseHeaderDto { Name = "Accept", Value = "*/*" }
                    ],
                    BodyContentType = "application/json",
                    BodyText = "{\"name\":\"order\"}",
                    HasBody = true
                }
            }),
            new RequestSnapshotDto());

        Assert.True(viewModel.HasActualRequest);
        Assert.Equal("GET", viewModel.ActualRequestMethod);
        Assert.Equal("https://api.example.com/users?expand=profile", viewModel.ActualRequestUrl);
        Assert.Equal("HttpMethodTextLabel HttpMethodGet", viewModel.ActualRequestMethodBadgeClass);
        Assert.True(viewModel.HasActualRequestHeaderRows);
        Assert.Equal("Accept", viewModel.ActualRequestHeaderRows[0].Name);
        Assert.Equal("*/*", viewModel.ActualRequestHeaderRows[0].Value);
        Assert.True(viewModel.HasActualRequestBodyContentType);
        Assert.Equal("application/json", viewModel.ActualRequestBodyContentType);
        Assert.True(viewModel.HasActualRequestBody);
        Assert.Equal("{\"name\":\"order\"}", viewModel.ActualRequestBodyText);
    }

    [Fact]
    public void ApplyResult_ShouldKeepActualRequestEmpty_WhenSnapshotMissing()
    {
        var viewModel = new ResponseSectionViewModel();

        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto
            {
                StatusCode = 200,
                DurationMs = 12,
                SizeBytes = 2,
                Content = "{}"
            }),
            new RequestSnapshotDto());

        Assert.False(viewModel.HasActualRequest);
        Assert.False(viewModel.HasActualRequestHeaderRows);
        Assert.False(viewModel.HasActualRequestBody);
    }

    [Fact]
    public void ApplyResult_ShouldClearActualRequest_WhenResultFails()
    {
        var viewModel = new ResponseSectionViewModel();
        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto
            {
                StatusCode = 200,
                ActualRequest = new ActualRequestSnapshotDto
                {
                    Method = "GET",
                    Url = "https://api.example.com/users"
                }
            }),
            new RequestSnapshotDto());
        Assert.True(viewModel.HasActualRequest);

        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Failure("请求超时。", "request_timeout"),
            new RequestSnapshotDto());

        Assert.False(viewModel.HasActualRequest);
        Assert.False(viewModel.HasActualRequestHeaderRows);
        Assert.False(viewModel.HasActualRequestBody);
    }

    [Fact]
    public void ApplyResult_ShouldBuildFallbackActualRequest_WhenFailureHasNoResponseData()
    {
        var viewModel = new ResponseSectionViewModel();

        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Failure("请求发送失败。", "request_http_failed"),
            new RequestSnapshotDto
            {
                Method = "POST",
                Url = "https://api.example.com/orders",
                BodyMode = BodyModes.RawJson,
                BodyContent = "{\"name\":\"中文\"}",
                Headers =
                [
                    new RequestKeyValueDto { Name = "X-Trace", Value = "trace-1", IsEnabled = true }
                ]
            });

        Assert.True(viewModel.HasActualRequest);
        Assert.Equal("POST", viewModel.ActualRequestMethod);
        Assert.Equal("https://api.example.com/orders", viewModel.ActualRequestUrl);
        Assert.Contains(viewModel.ActualRequestHeaderRows, row => row.Name == "X-Trace");
        Assert.Equal("application/json", viewModel.ActualRequestBodyContentType);
        Assert.Contains("中文", viewModel.ActualRequestBodyText);
    }

    [Fact]
    public void Reset_ShouldClearActualRequest()
    {
        var viewModel = new ResponseSectionViewModel();
        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto
            {
                StatusCode = 200,
                ActualRequest = new ActualRequestSnapshotDto
                {
                    Method = "DELETE",
                    Url = "https://api.example.com/users/1"
                }
            }),
            new RequestSnapshotDto());

        viewModel.Reset();

        Assert.False(viewModel.HasActualRequest);
        Assert.Equal(string.Empty, viewModel.ActualRequestMethod);
        Assert.Equal(string.Empty, viewModel.ActualRequestUrl);
        Assert.Equal("HttpMethodTextLabel HttpMethodOther", viewModel.ActualRequestMethodBadgeClass);
    }

    [Fact]
    public void ApplyResult_ShouldLimitActualRequestBodyText_WhenTooLarge()
    {
        var viewModel = new ResponseSectionViewModel();

        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto
            {
                StatusCode = 200,
                ActualRequest = new ActualRequestSnapshotDto
                {
                    Method = "POST",
                    Url = "https://api.example.com/orders",
                    HasBody = true,
                    BodyText = new string('a', 256 * 1024 + 1)
                }
            }),
            new RequestSnapshotDto());

        Assert.Contains("请求体过大", viewModel.ActualRequestBodyText);
    }

    [Fact]
    public void BodySearchText_ShouldUpdateMatchCount()
    {
        var viewModel = new ResponseSectionViewModel();
        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto
            {
                StatusCode = 200,
                DurationMs = 12,
                SizeBytes = 32,
                Content = "{\"name\":\"order\",\"type\":\"Order\"}",
                Headers =
                [
                    new ResponseHeaderDto
                    {
                        Name = "Content-Type",
                        Value = "application/json"
                    }
                ]
            }),
            new RequestSnapshotDto());

        viewModel.BodySearchText = "order";

        Assert.Equal("1 / 2", viewModel.BodySearchResultText);
        Assert.True(viewModel.HasBodySearchMatches);
    }

    [Fact]
    public async Task BackgroundSearch_ShouldUseLatestBodyAndQuery()
    {
        using var viewModel = new ResponseSectionViewModel { BodyText = new string('a', 20_000) + "old" };
        var latest = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        viewModel.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(viewModel.BodySearchResultText) && viewModel.BodySearchResultText == "1 / 2")
            {
                latest.TrySetResult();
            }
        };

        viewModel.BodySearchText = "old";
        Assert.Equal("正在查找…", viewModel.BodySearchResultText);
        viewModel.BodyText = new string('b', 24_000) + "one ONE";
        viewModel.BodySearchText = "one";

        await latest.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal([24_000, 24_004], viewModel.BodySearchMatchOffsets);
        viewModel.NextBodySearchMatchCommand.Execute(null);
        Assert.Equal(24_004, viewModel.CurrentBodySearchMatchOffset);
        viewModel.BodySearchText = string.Empty;
        Assert.Empty(viewModel.BodySearchMatchOffsets);
        Assert.Empty(viewModel.BodySearchResultText);
    }

    [Theory]
    [InlineData(true, 32)]
    [InlineData(false, 270_000)]
    public async Task ApplyResult_ShouldLabelTruncatedBodyAsPreview(bool captureTruncated, int contentLength)
    {
        using var viewModel = new ResponseSectionViewModel();
        viewModel.ApplyResult(ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto
        {
            StatusCode = 200,
            IsContentTruncated = captureTruncated,
            Content = new string('x', contentLength)
        }), new RequestSnapshotDto());

        await viewModel.WaitForPendingBodyFormatAsync();

        Assert.True(viewModel.IsBodyPreviewTruncated);
        Assert.Equal("响应预览", viewModel.ResponseTitle);
        Assert.Equal("复制当前预览", viewModel.CopyBodyLabel);
        viewModel.Reset();
        Assert.Equal("返回响应", viewModel.ResponseTitle);
    }

    [Fact]
    public void BodySearchText_ShouldSkipMatchCount_WhenBodyIsTooLarge()
    {
        var viewModel = new ResponseSectionViewModel
        {
            BodyText = new string('a', 1024 * 1024 + 1)
        };

        viewModel.BodySearchText = "a";

        Assert.Equal("正文较大，已跳过全文搜索", viewModel.BodySearchResultText);
        Assert.False(viewModel.HasBodySearchMatches);
    }

    [Fact]
    public void ApplyResult_ShouldFormatIndentedBody_WhenContentTypeIsApplicationJson()
    {
        var viewModel = new ResponseSectionViewModel();

        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto
            {
                StatusCode = 200,
                DurationMs = 244,
                SizeBytes = 230,
                Content = "{\"data\":[{\"id\":1,\"name\":\"organ\"}],\"isSuccess\":true}",
                Headers =
                [
                    new ResponseHeaderDto
                    {
                        Name = "Content-Type",
                        Value = "application/json; charset=utf-8"
                    }
                ]
            }),
            new RequestSnapshotDto());

        Assert.Contains(Environment.NewLine, viewModel.BodyText);
        Assert.Contains("\"data\": [", viewModel.BodyText);
        Assert.Contains("\"isSuccess\": true", viewModel.BodyText);
    }

    [Fact]
    public async Task ApplyResult_ShouldFormatLargeJsonBodyAndWrapOverlongLines()
    {
        // 本用例依赖"无 Avalonia 宿主"的同步应用路径（Application.Current 为 null）。
        // 并行套件中其它测试类可能已初始化 Avalonia，此时异步应用依赖的 UI 泵不存在，
        // BodyText 永远停留在占位符——跳过该用例（单独运行本测试时仍为真实验证）。
        if (Avalonia.Application.Current is not null)
        {
            return;
        }

        var viewModel = new ResponseSectionViewModel();
        var rawContent = "{\"data\":\"" + new string('a', 256 * 1024 + 1) + "\"}";

        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto
            {
                StatusCode = 200,
                DurationMs = 20,
                SizeBytes = rawContent.Length,
                Content = rawContent,
                Headers =
                [
                    new ResponseHeaderDto
                    {
                        Name = "Content-Type",
                        Value = "application/json"
                    }
                ]
            }),
            new RequestSnapshotDto());

        await viewModel.WaitForPendingBodyFormatAsync();

        // 大 JSON 仍要美化：紧凑原文以单行进入编辑器会令 UI 挂起（生产事故实测）
        Assert.Contains(Environment.NewLine, viewModel.BodyText);
        Assert.Contains("\"data\": \"", viewModel.BodyText);
        // 美化后超长字符串值仍是单行，展示层必须软断行兜底
        Assert.All(
            viewModel.BodyText.Split('\n'),
            line => Assert.True(line.TrimEnd('\r').Length <= 8 * 1024, "展示正文存在超过 8K 的超长行"));
        Assert.Contains("界面仅展示前", viewModel.BodyText);
        Assert.DoesNotContain(rawContent[^32..], viewModel.BodyText);
    }

    [Fact]
    public async Task ApplyResult_ShouldWrapOverlongPlainBodyLines()
    {
        // 与上一用例相同的宿主守卫：无 Avalonia 时才走可等待的同步应用路径
        if (Avalonia.Application.Current is not null)
        {
            return;
        }

        var viewModel = new ResponseSectionViewModel();
        var rawContent = new string('x', 100 * 1024);

        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto
            {
                StatusCode = 200,
                DurationMs = 20,
                SizeBytes = rawContent.Length,
                Content = rawContent,
                Headers =
                [
                    new ResponseHeaderDto
                    {
                        Name = "Content-Type",
                        Value = "text/plain"
                    }
                ]
            }),
            new RequestSnapshotDto());

        await viewModel.WaitForPendingBodyFormatAsync();

        // 非文本格式化路径（纯文本直出）同样不能把超长单行交给编辑器排版
        Assert.All(
            viewModel.BodyText.Split('\n'),
            line => Assert.True(line.TrimEnd('\r').Length <= 8 * 1024, "展示正文存在超过 8K 的超长行"));
        // 软断行只影响展示，内容字符不丢失（≤256K 不触发截断）
        Assert.Equal(rawContent.Length, viewModel.BodyText.Replace("\r", string.Empty).Replace("\n", string.Empty).Length);
    }

    [Fact]
    public async Task ApplyResult_ShouldCancelStaleBackgroundFormat_WhenNewResultArrives()
    {
        var viewModel = new ResponseSectionViewModel();
        var largeContent = "{\"data\":\"" + new string('x', 80 * 1024) + "\"}";

        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto
            {
                StatusCode = 200,
                DurationMs = 10,
                SizeBytes = largeContent.Length,
                Content = largeContent,
                Headers =
                [
                    new ResponseHeaderDto
                    {
                        Name = "Content-Type",
                        Value = "application/json"
                    }
                ]
            }),
            new RequestSnapshotDto());

        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto
            {
                StatusCode = 201,
                DurationMs = 5,
                SizeBytes = 2,
                Content = "{}",
                Headers =
                [
                    new ResponseHeaderDto
                    {
                        Name = "Content-Type",
                        Value = "application/json"
                    }
                ]
            }),
            new RequestSnapshotDto());

        await viewModel.WaitForPendingBodyFormatAsync(TimeSpan.FromSeconds(2));

        Assert.Equal("HTTP 201", viewModel.StatusText);
        Assert.Equal("{}", viewModel.BodyText);
    }

    [Fact]
    public void ApplyResult_ShouldFormatIndentedBody_WhenContentTypeUsesPlusJsonSuffix()
    {
        var viewModel = new ResponseSectionViewModel();

        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto
            {
                StatusCode = 200,
                DurationMs = 10,
                SizeBytes = 32,
                Content = "{\"title\":\"Bad Request\",\"status\":400}",
                Headers =
                [
                    new ResponseHeaderDto
                    {
                        Name = "Content-Type",
                        Value = "application/problem+json"
                    }
                ]
            }),
            new RequestSnapshotDto());

        Assert.Contains(Environment.NewLine, viewModel.BodyText);
        Assert.Contains("\"title\": \"Bad Request\"", viewModel.BodyText);
        Assert.Contains("\"status\": 400", viewModel.BodyText);
    }

    [Fact]
    public void ApplyResult_ShouldKeepChineseCharacters_WhenJsonResponseContainsUnicodeEscapes()
    {
        var viewModel = new ResponseSectionViewModel();

        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto
            {
                StatusCode = 400,
                DurationMs = 2,
                SizeBytes = 92,
                Content = "{\"isSuccess\":false,\"message\":\"\\u53c2\\u6570\\u683c\\u5f0f\\u4e0d\\u5bf9\"}",
                Headers =
                [
                    new ResponseHeaderDto
                    {
                        Name = "Content-Type",
                        Value = "application/json; charset=utf-8"
                    }
                ]
            }),
            new RequestSnapshotDto());

        Assert.Contains("\"message\": \"参数格式不对\"", viewModel.BodyText);
        Assert.DoesNotContain("\\u53c2", viewModel.BodyText);
    }

    [Fact]
    public void ApplyResult_ShouldKeepOriginalBody_WhenJsonResponseBodyIsInvalid()
    {
        var viewModel = new ResponseSectionViewModel();
        const string rawContent = "{\"data\":";

        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto
            {
                StatusCode = 200,
                DurationMs = 10,
                SizeBytes = 8,
                Content = rawContent,
                Headers =
                [
                    new ResponseHeaderDto
                    {
                        Name = "Content-Type",
                        Value = "application/json"
                    }
                ]
            }),
            new RequestSnapshotDto());

        Assert.Equal(rawContent, viewModel.BodyText);
    }

    [Fact]
    public void ApplyResult_ShouldFormatIndentedBody_WhenContentTypeIsXml()
    {
        var viewModel = new ResponseSectionViewModel();

        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto
            {
                StatusCode = 200,
                DurationMs = 8,
                SizeBytes = 32,
                Content = "<root><item id=\"1\" /></root>",
                Headers =
                [
                    new ResponseHeaderDto
                    {
                        Name = "Content-Type",
                        Value = "application/xml"
                    }
                ]
            }),
            new RequestSnapshotDto());

        Assert.Contains(Environment.NewLine, viewModel.BodyText);
        Assert.Contains("<item id=\"1\" />", viewModel.BodyText);
    }

    [Fact]
    public void ApplyResult_ShouldAppendPreviewNotice_WhenResponseBodyIsTruncated()
    {
        var viewModel = new ResponseSectionViewModel();

        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto
            {
                StatusCode = 200,
                DurationMs = 32,
                SizeBytes = 2 * 1024 * 1024,
                CapturedSizeBytes = 1024 * 1024,
                IsContentTruncated = true,
                Content = new string('a', 32),
                Headers =
                [
                    new ResponseHeaderDto
                    {
                        Name = "Content-Type",
                        Value = "text/plain"
                    }
                ]
            }),
            new RequestSnapshotDto());

        Assert.Contains("响应体过大", viewModel.BodyText);
        Assert.Contains("仅展示前 1 MB", viewModel.SizeText);
    }

    [Fact]
    public void ApplyResult_ShouldShowUnavailablePreviewNotice_WhenBodyPreviewIsDisabled()
    {
        var viewModel = new ResponseSectionViewModel();

        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto
            {
                StatusCode = 200,
                DurationMs = 16,
                SizeBytes = 5 * 1024 * 1024,
                IsBodyPreviewAvailable = false,
                Headers =
                [
                    new ResponseHeaderDto
                    {
                        Name = "Content-Type",
                        Value = "image/png"
                    }
                ]
            }),
            new RequestSnapshotDto());

        Assert.Contains("非文本内容", viewModel.BodyText);
        Assert.Contains("image/png", viewModel.BodyText);
        Assert.Equal("5 MB", viewModel.SizeText);
    }

    [Fact]
    public void CanRetryRequest_ShouldBeTrue_WhenRequestFailsAtTransportLevel()
    {
        var viewModel = new ResponseSectionViewModel();

        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Failure("请求超时。", "request_timeout"),
            new RequestSnapshotDto());

        Assert.True(viewModel.ShowResponseNotice);
        Assert.True(viewModel.CanRetryRequest);
    }

    [Fact]
    public void CanRetryRequest_ShouldBeTrueFor5xx_AndFalseFor4xx()
    {
        var viewModel = new ResponseSectionViewModel();

        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto { StatusCode = 500, DurationMs = 10 }),
            new RequestSnapshotDto());
        Assert.True(viewModel.CanRetryRequest);

        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto { StatusCode = 404, DurationMs = 10 }),
            new RequestSnapshotDto());
        Assert.False(viewModel.CanRetryRequest);

        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto { StatusCode = 200, DurationMs = 10 }),
            new RequestSnapshotDto());
        Assert.False(viewModel.CanRetryRequest);
    }

    [Fact]
    public void CanRetryRequest_ShouldBeClearedByBeginLoadingAndReset()
    {
        var viewModel = new ResponseSectionViewModel();
        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Failure("请求失败。", "request_send_failed"),
            new RequestSnapshotDto());
        Assert.True(viewModel.CanRetryRequest);

        // 重试点击后进入发送态：横幅保留但重试入口收起
        viewModel.BeginLoading();
        Assert.False(viewModel.CanRetryRequest);

        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Failure("请求失败。", "request_send_failed"),
            new RequestSnapshotDto());
        Assert.True(viewModel.CanRetryRequest);

        viewModel.Reset();
        Assert.False(viewModel.CanRetryRequest);
    }

    [Fact]
    public void CopyableBodyText_ShouldBeEmptyWhileFormatting_AndKeepFailureMessageCopyable()
    {
        var viewModel = new ResponseSectionViewModel();

        // 失败结果：正文是错误信息，应可整体复制
        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Failure("连接被对方重置。", "request_http_failed"),
            new RequestSnapshotDto());
        Assert.Equal(viewModel.BodyText, viewModel.CopyableBodyText);

        // 大正文后台格式化期间：界面文本是占位符，没有可复制内容
        viewModel.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto
            {
                StatusCode = 200,
                Content = "{\"data\":\"" + new string('x', 128 * 1024) + "\"}"
            }),
            new RequestSnapshotDto());
        Assert.Equal(string.Empty, viewModel.CopyableBodyText);
    }
}
