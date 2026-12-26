using ApixPress.App.Helpers;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Implementations;
using ApixPress.App.Services.Interfaces;
using ApixPress.App.Tests.ViewModels;
using ApixPress.App.ViewModels;
using Azrng.Core.Results;
using System.Net.Http.Headers;

namespace ApixPress.App.Tests.Services;

public sealed class RequestExecutionServiceTests
{
    [Fact]
    public void GetOrCreateHttpClient_ShouldUseInfiniteTimeout_WhenGlobalTimeoutIsZero()
    {
        var client = RequestExecutionService.GetOrCreateHttpClient(
            ignoreSslErrors: false,
            allowAutoRedirect: true,
            timeoutMilliseconds: 0);

        Assert.Equal(Timeout.InfiniteTimeSpan, client.Timeout);
    }

    [Fact]
    public void GetOrCreateHttpClient_ShouldKeepConfiguredTimeout_WhenTimeoutIsPositive()
    {
        var client = RequestExecutionService.GetOrCreateHttpClient(
            ignoreSslErrors: false,
            allowAutoRedirect: true,
            timeoutMilliseconds: 45_000);

        Assert.Equal(TimeSpan.FromMilliseconds(45_000), client.Timeout);
    }

    [Fact]
    public void GetOrCreateHttpClient_ShouldKeepFallback_WhenTimeoutIsNegative()
    {
        var client = RequestExecutionService.GetOrCreateHttpClient(
            ignoreSslErrors: false,
            allowAutoRedirect: true,
            timeoutMilliseconds: -1);

        Assert.Equal(TimeSpan.FromSeconds(120), client.Timeout);
    }

    [Fact]
    public void ReplaceExisting_ShouldOnlyReplaceMatchingUrlKeysAndPreserveFragment()
    {
        var url = RequestExecutionService.MergeQuery("/get?%71=a&Q=b&flag&q=c&v=%20#end",
            [("q", "d", true), ("q", "e", false)]);
        Assert.Equal("/get?Q=b&flag&v=%20&q=d&q=e#end", url);
    }

    [Theory]
    [InlineData("https://dev.test:443/get", false)]
    [InlineData("http://dev.test/get", true)]
    [InlineData("https://dev.test:8443/get", true)]
    [InlineData("https://qa.test/get", true)]
    public async Task ManualCredential_ShouldRequireConfirmationBeforeCrossOriginSend(string url, bool crossOrigin)
    {
        var handler = new CapturingHttpMessageHandler();
        using var client = new HttpClient(handler);
        var service = new RequestExecutionService(new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(),
            new FakeAppShellSettingsService(), serializer: null!, (_, _, _) => client);
        var request = new RequestSnapshotDto
        {
            Method = "GET", Url = url,
            Headers = [new RequestKeyValueDto { Name = "Authorization", Value = "Bearer demo" }]
        };
        var prompted = false;
        var context = new RequestAuthExecutionContext
        {
            ConfirmCredentialTargetAsync = (_, _, source) =>
            {
                prompted = source.Contains("Authorization");
                return Task.FromResult(false);
            }
        };
        var result = await service.SendAsync(request, new ProjectEnvironmentDto { BaseUrl = "https://dev.test" },
            context, null, CancellationToken.None);
        Assert.Equal(crossOrigin, prompted);
        Assert.Equal(crossOrigin, handler.LastRequest is null);
        Assert.Equal(crossOrigin, result.Code == "request_target_cancelled");
    }

    [Theory]
    [InlineData("/get?access_token=qa-marker", "URL · access_token")]
    [InlineData("/get?other={{access_token}}", "URL · access_token")]
    [InlineData("/{{access_token}}", "URL · access_token")]
    [InlineData("/{id}", "Path · access_token")]
    [InlineData("/get?x={{access_token}}", null)]
    [InlineData("/get?limit={{page}}", null)]
    [InlineData("/get#access_token={{access_token}}", null)]
    public async Task CrossOriginUrl_ShouldCheckOnlyOutboundParameters(string path, string? expectedSource)
    {
        await CheckCrossOriginAsync(new RequestSnapshotDto
        {
            Method = "GET", Url = "https://dev.test" + path,
            PathParameters = [new() { Name = "id", Value = "{{access_token}}" }],
            QueryParameters = [new() { Name = "x", Value = "{{page}}", ReplaceExisting = true }]
        }, expectedSource);
    }

    [Theory]
    [InlineData(BodyModes.RawJson, """{"items":[{"pass\u0077ord":"qa-marker"}]}""", "JSON · password")]
    [InlineData(BodyModes.RawJson, """{"alias":"{{access_token}}"}""", "JSON · access_token")]
    [InlineData(BodyModes.RawJson, """{"page":{{page}}}""", null)]
    [InlineData(BodyModes.RawXml, "<data><secret>qa-marker</secret></data>", "正文 · secret")]
    [InlineData(BodyModes.RawText, "key={{access_token}}", "正文 · access_token")]
    [InlineData(BodyModes.FormData, "apiKey=qa-marker", "表单 · apiKey")]
    [InlineData(BodyModes.FormUrlEncoded, "key=%7B%7Baccess_token%7D%7D", "表单 · access_token")]
    public async Task CrossOriginBody_ShouldCheckCredentialFieldsAndVariables(string mode, string content, string? expectedSource)
    {
        await CheckCrossOriginAsync(new RequestSnapshotDto
        {
            Method = "POST", Url = "https://dev.test/post", BodyMode = mode, BodyContent = content
        }, expectedSource);
    }

    [Theory]
    [InlineData(true, "Query · api_key、Headers · access_token、表单 · secret")]
    [InlineData(false, null)]
    public async Task CrossOriginRows_ShouldIgnoreDisabledCredentialsAndOrdinaryVariables(bool enabled, string? expectedSource)
    {
        await CheckCrossOriginAsync(new RequestSnapshotDto
        {
            Method = "POST", Url = "https://dev.test/post",
            QueryParameters = [new() { Name = "api_key", Value = "qa-marker", IsEnabled = enabled }],
            Headers =
            [
                new() { Name = "X-Page", Value = "{{page}}" },
                new() { Name = "X-Other", Value = "{{access_token}}", IsEnabled = enabled }
            ],
            BodyMode = BodyModes.FormData, BodyContent = "secret=qa-marker",
            FormFields = [new() { Name = "secret", Value = "qa-marker", IsEnabled = enabled }]
        }, expectedSource);
    }

    private static async Task CheckCrossOriginAsync(RequestSnapshotDto request, string? expectedSource)
    {
        var handler = new CapturingHttpMessageHandler();
        using var client = new HttpClient(handler);
        var service = new RequestExecutionService(new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(),
            new FakeAppShellSettingsService(), serializer: null!, (_, _, _) => client);
        var environment = new ProjectEnvironmentDto
        {
            BaseUrl = "https://qa.test",
            ExecutionVariables =
            [
                new() { Key = "access_token", Value = "qa-marker", IsEnabled = true },
                new() { Key = "page", Value = "2", IsEnabled = true }
            ]
        };
        string? prompt = null;
        string? destination = null;
        var context = new RequestAuthExecutionContext
        {
            ConfirmCredentialTargetAsync = (origin, target, source) =>
            {
                prompt = source;
                destination = origin + " → " + target;
                return Task.FromResult(false);
            }
        };
        var result = await service.SendAsync(request, environment, context, null, CancellationToken.None);
        Assert.Equal(expectedSource, prompt);
        if (expectedSource is null)
        {
            Assert.True(result.IsSuccess, result.Message);
            Assert.NotNull(handler.LastRequest);
            // Uri 保留片段，HTTP 请求行只发送路径和查询串。
            Assert.DoesNotContain("qa-marker", handler.LastRequest.RequestUri!.PathAndQuery);
            Assert.DoesNotContain("qa-marker", handler.LastBodyText ?? string.Empty);
        }
        else
        {
            Assert.Equal("request_target_cancelled", result.Code);
            Assert.Null(handler.LastRequest);
            Assert.StartsWith("https://qa.test → https://dev.test", destination);
            Assert.DoesNotContain("qa-marker", destination);
        }
    }

    [Fact]
    public void BuildUrl_ShouldReplaceVariablesAndAppendParameters()
    {
        var request = new RequestSnapshotDto
        {
            Method = "GET",
            Url = "{{baseUrl}}/users/{id}",
            PathParameters =
            [
                new RequestKeyValueDto { Name = "id", Value = "42" }
            ],
            QueryParameters =
            [
                new RequestKeyValueDto { Name = "expand", Value = "{{scope}}" }
            ]
        };

        var url = RequestExecutionService.BuildUrl(request, "https://api.example.com", new Dictionary<string, string>
        {
            ["scope"] = "profile"
        });

        Assert.Equal("https://api.example.com/users/42?expand=profile", url);
    }

    [Theory]
    [InlineData("https://api.example.com/users/{userId}?fields=id#details")]
    [InlineData("https://api.example.com/users/:userId?fields=id#details")]
    public void BuildUrl_ShouldEncodePathParameterAndKeepQueryWithoutFragment(string requestUrl)
    {
        var request = new RequestSnapshotDto
        {
            Method = "GET",
            Url = requestUrl,
            PathParameters =
            [
                new RequestKeyValueDto { Name = "userId", Value = "group/a b" }
            ]
        };

        var url = RequestExecutionService.BuildUrl(request, "https://api.example.com", new Dictionary<string, string>());

        Assert.Equal("https://api.example.com/users/group%2Fa%20b?fields=id", url);
    }

    [Fact]
    public void BuildUrl_ShouldRejectMissingRequiredPathParameter()
    {
        var request = new RequestSnapshotDto { Url = "https://api.example.com/users/{userId}" };

        var exception = Assert.Throws<InvalidOperationException>(() =>
            RequestExecutionService.BuildUrl(request, "https://api.example.com", new Dictionary<string, string>()));

        Assert.Contains("userId", exception.Message);
    }

    [Fact]
    public void BuildUrl_ShouldSkipDisabledQueryParameters()
    {
        var request = new RequestSnapshotDto
        {
            Method = "GET",
            Url = "https://api.example.com/users",
            QueryParameters =
            [
                new RequestKeyValueDto { Name = "enabled", Value = "1", IsEnabled = true },
                new RequestKeyValueDto { Name = "disabled", Value = "0", IsEnabled = false }
            ]
        };

        var url = RequestExecutionService.BuildUrl(request, "https://api.example.com", new Dictionary<string, string>());

        Assert.Equal("https://api.example.com/users?enabled=1", url);
    }

    [Fact]
    public void BuildUrl_ShouldPreserveDuplicateAndCaseSensitiveQueryParameters()
    {
        var request = new RequestSnapshotDto
        {
            Url = "https://api.example.com/items?tag=one&tag=two&Tag=three",
            QueryParameters =
            [
                new RequestKeyValueDto { Name = "id", Value = "1", IsEnabled = true },
                new RequestKeyValueDto { Name = "id", Value = "2", IsEnabled = true }
            ]
        };

        var url = RequestExecutionService.BuildUrl(request, "", new Dictionary<string, string>());

        Assert.Equal("https://api.example.com/items?tag=one&tag=two&Tag=three&id=1&id=2", url);
    }

    [Fact]
    public void BuildUrl_ShouldPreserveExistingQueryEncodingAndNoValueParameters()
    {
        var request = new RequestSnapshotDto
        {
            Url = "https://api.example.com/items?name=first+last&flag&encoded=%2B",
            QueryParameters =
            [
                new RequestKeyValueDto { Name = "search", Value = "a b" }
            ]
        };

        var url = RequestExecutionService.BuildUrl(request, "", new Dictionary<string, string>());

        Assert.Equal("https://api.example.com/items?name=first+last&flag&encoded=%2B&search=a%20b", url);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SendAsync_FormUrlEncoded_ShouldResolveVariablesAfterDecoding(bool hasFields)
    {
        var handler = new CapturingHttpMessageHandler();
        using var client = new HttpClient(handler);
        var service = new RequestExecutionService(
            new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(),
            new FakeAppShellSettingsService(), serializer: null!, (_, _, _) => client);
        var config = new RequestConfigTabViewModel { SelectedBodyMode = BodyModes.FormUrlEncoded };
        config.FormFields.Add(new RequestParameterItemViewModel { Name = "client", Value = "{{baseUrl}}" });
        config.FormFields.Add(new RequestParameterItemViewModel { Name = "tag", Value = "~! +" });
        config.FormFields.Add(new() { Name = "spaces", Value = "   " });
        var snapshot = config.BuildRequestSnapshot("", "POST", "https://api.example.com/token");
        if (!hasFields) snapshot.FormFields.Clear();

        var result = await service.SendAsync(snapshot,
            new ProjectEnvironmentDto { Id = "env-1", BaseUrl = "https://example.com/a?x=1&y=2" }, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("client=https%3A%2F%2Fexample.com%2Fa%3Fx%3D1%26y%3D2&tag=~%21+%2B&spaces=+++", handler.LastBodyText);
        Assert.Equal(handler.LastBodyText, result.Data!.ActualRequest!.BodyText);
        Assert.False(result.Data.ActualRequest.IsBodyTruncated);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("http://[::1]:5180", true)]
    [InlineData("{{origin}}/api", true)]
    [InlineData("{{scheme}}://{{host}}:{{port}}/api", true)]
    [InlineData("https://{{region}}.example.test", true)]
    [InlineData("http://127..0.2:5182", false)]
    [InlineData("http://bad..host/{{path}}", false)]
    [InlineData("http://example.test:65536", false)]
    [InlineData("ftp://example.test", false)]
    [InlineData("https://example.test/anything?tenant=east", false)]
    [InlineData("{{origin}}/anything#v1", false)]
    [InlineData("https://example.test/?", false)]
    [InlineData("https://example.test/#", false)]
    [InlineData("https://example.test/a%3Fb%23c", true)]
    public void BaseUrl_ShouldAllowTemplatesButRejectInvalidHosts(string prefix, bool valid)
    {
        Assert.Equal(valid, EnvironmentBaseUrl.IsValidTemplate(prefix));
    }

    [Theory]
    [InlineData("{{serviceUrl}}/orders", "serviceUrl")]
    [InlineData("{{access_token}}/orders", "access_token")]
    [InlineData(" {{ disabled }}/orders", "disabled")]
    [InlineData("{{empty}}/orders", "empty")]
    [InlineData("{{alias}}/orders", "alias")]
    [InlineData("https://{{host}}/orders", "host")]
    [InlineData("{{scheme}}://qa.test:{{port}}/orders", "port")]
    [InlineData("{{bad key}}/orders", "变量")]
    public async Task MissingTarget_ShouldBlockPostAndAllExamplesBeforeUsingBaseUrl(string address, string missing)
    {
        var handler = new CapturingHttpMessageHandler();
        using var client = new HttpClient(handler);
        var service = new RequestExecutionService(new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(),
            new FakeAppShellSettingsService(), serializer: null!, (_, _, _) => client);
        var environment = new ProjectEnvironmentDto
        {
            BaseUrl = "https://dev.test/api",
            ExecutionVariables =
            [
                new() { Key = "disabled", Value = "https://qa.test", IsEnabled = false },
                new() { Key = "empty", Value = "  " },
                new() { Key = "scheme", Value = "https" },
                new() { Key = "alias", Value = "{{missing}}" }
            ]
        };
        var result = await service.SendAsync(new() { Method = "POST", Url = address }, environment, CancellationToken.None);
        Assert.Equal("request_url_invalid", result.Code);
        Assert.Contains(missing, result.Message);
        Assert.Null(handler.LastRequest);
        Assert.Null(result.Data);
        using var config = new RequestConfigTabViewModel();
        var variables = RequestExecutionService.ResolveVariables(environment, out var prefix);
        var doc = ProjectHttpDocumentFormatter.BuildDocumentRequest("POST", address, prefix, config, variables);
        Assert.Contains(missing, doc.Error);
        Assert.DoesNotContain("dev.test", doc.Url);
        Assert.Throws<InvalidOperationException>(() =>
            ProjectHttpDocumentFormatter.BuildSnippets("POST", address, prefix, config, variables));
    }

    [Fact]
    public void TargetValidation_ShouldKeepRelativePathsAndLiteralParameters()
    {
        var request = new RequestSnapshotDto { Url = "/orders/{{literal}}?tag={{optional}}" };
        Assert.Equal("https://dev.test/orders/{{literal}}?tag={{optional}}",
            RequestExecutionService.BuildUrl(request, "https://dev.test", new Dictionary<string, string>()));
    }

    [Theory]
    [InlineData("http://127.0.0.2:518200/anything/orders")]
    [InlineData("HTTPS://bad..host/orders")]
    [InlineData("https://")]
    [InlineData("{{service}}/orders")]
    [InlineData("https://qa.test:{{port}}/orders")]
    [InlineData("{{endpoint}}", "路径参数“id”")]
    public async Task InvalidHttpAddress_ShouldNotSendToCurrentEnvironment(string address, string expected = "端口")
    {
        var handler = new CapturingHttpMessageHandler();
        using var client = new HttpClient(handler);
        var service = new RequestExecutionService(new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(),
            new FakeAppShellSettingsService(), serializer: null!, (_, _, _) => client);
        var environment = new ProjectEnvironmentDto
        {
            BaseUrl = "https://dev.test/api",
            ExecutionVariables =
            [
                new() { Key = "service", Value = "https://qa.test:65536" },
                new() { Key = "port", Value = "bad" },
                new() { Key = "endpoint", Value = "https://qa.test/orders/{id}" }
            ]
        };

        var result = await service.SendAsync(new() { Method = "POST", Url = address }, environment, CancellationToken.None);

        Assert.Equal("request_url_invalid", result.Code);
        Assert.Contains(expected, result.Message);
        Assert.Null(result.Data);
        Assert.Null(handler.LastRequest);
    }

    [Theory]
    [InlineData("http://bad..host:5182")]
    [InlineData("https://example.test/anything?tenant=east")]
    [InlineData("https://example.test/anything#v1")]
    public async Task InvalidEnvironment_ShouldBlockOnlyRelativeRequestsBeforeNetworkAccess(string prefix)
    {
        var handler = new CapturingHttpMessageHandler();
        using var client = new HttpClient(handler);
        var service = new RequestExecutionService(new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(),
            new FakeAppShellSettingsService(), serializer: null!, (_, _, _) => client);
        var environment = new ProjectEnvironmentDto
        {
            BaseUrl = "{{origin}}", ExecutionVariables = [new() { Key = "origin", Value = prefix }]
        };
        foreach (var url in new[] { "/items", "{{baseUrl}}/items" })
        {
            var invalid = await service.SendAsync(new() { Method = "GET", Url = url }, environment, CancellationToken.None);
            Assert.Equal("environment_base_url_invalid", invalid.Code);
            Assert.Null(invalid.Data);
        }
        var valid = await service.SendAsync(new() { Method = "GET", Url = "https://example.test/items" }, environment, CancellationToken.None);
        Assert.True(valid.IsSuccess);
    }

    [Fact]
    public void BuildUrl_ShouldCombineRelativePathWithEnvironmentBaseUrl()
    {
        var request = new RequestSnapshotDto
        {
            Method = "POST",
            Url = "/orders"
        };

        var url = RequestExecutionService.BuildUrl(request, "https://api.example.com", new Dictionary<string, string>());

        Assert.Equal("https://api.example.com/orders", url);
    }

    [Fact]
    public void ReplaceVariables_ShouldKeepUnknownPlaceholders()
    {
        var result = RequestExecutionService.ReplaceVariables("Bearer {{token}} {{missing}}", new Dictionary<string, string>
        {
            ["token"] = "abc123"
        });

        Assert.Equal("Bearer abc123 {{missing}}", result);
    }

    [Fact]
    public async Task SendAsync_ShouldSkipDisabledHeaders()
    {
        var handler = new CapturingHttpMessageHandler();
        using var client = new HttpClient(handler);
        var service = new RequestExecutionService(
            new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(),
            new FakeAppShellSettingsService(),
            serializer: null!,
            (_, _, _) => client);

        var result = await service.SendAsync(
            new RequestSnapshotDto
            {
                Method = "GET",
                Url = "https://api.example.com/users",
                Headers =
                [
                    new RequestKeyValueDto { Name = "X-Enabled", Value = "yes", IsEnabled = true },
                    new RequestKeyValueDto { Name = "X-Disabled", Value = "no", IsEnabled = false }
                ]
            },
            new ProjectEnvironmentDto { Id = "env-1" },
            CancellationToken.None);

        Assert.NotNull(result.Data);
        Assert.Contains("X-Enabled", handler.HeaderNames);
        Assert.DoesNotContain("X-Disabled", handler.HeaderNames);
    }

    [Theory]
    [InlineData(true, "max-age=60")]
    [InlineData(false, "no-store, no-cache")]
    public async Task SendAsync_ShouldOnlyUseAutomaticCacheControlWhenNoEnabledHeaderExists(bool enabled, string expected)
    {
        var handler = new CapturingHttpMessageHandler();
        using var client = new HttpClient(handler);
        var service = new RequestExecutionService(
            new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(),
            new FakeAppShellSettingsService { Settings = new AppShellSettingsDto { SendNoCacheHeader = true } },
            serializer: null!,
            (_, _, _) => client);

        var result = await service.SendAsync(
            new RequestSnapshotDto
            {
                Method = "GET",
                Url = "https://api.example.com/users",
                Headers = [new RequestKeyValueDto { Name = "cache-control", Value = "max-age=60", IsEnabled = enabled }]
            },
            new ProjectEnvironmentDto { Id = "env-1" },
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        var header = Assert.Single(result.Data!.ActualRequest!.Headers,
            item => string.Equals(item.Name, "Cache-Control", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(expected, header.Value);
    }

    [Theory]
    [InlineData("Content-Encoding")]
    [InlineData("invalid header")]
    public async Task SendAsync_ShouldNotCreateBodyForContentOrInvalidHeader_WhenBodyIsAbsent(string name)
    {
        var handler = new CapturingHttpMessageHandler();
        using var client = new HttpClient(handler);
        var service = new RequestExecutionService(
            new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(),
            new FakeAppShellSettingsService(),
            serializer: null!,
            (_, _, _) => client);

        var result = await service.SendAsync(
            new RequestSnapshotDto
            {
                Method = "GET",
                Url = "https://api.example.com/users",
                Headers =
                [
                    new RequestKeyValueDto { Name = name, Value = "gzip", IsEnabled = true },
                    new RequestKeyValueDto { Name = "Content-Type", Value = "application/json", IsEnabled = true }
                ]
            },
            new ProjectEnvironmentDto { Id = "env-1" },
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Null(handler.LastRequest!.Content);
        Assert.False(result.Data!.ActualRequest!.HasBody);
        Assert.DoesNotContain(result.Data.ActualRequest.Headers, header => header.Name == "Content-Type");
    }

    [Fact]
    public async Task SendAsync_ShouldKeepExplicitContentHeaders_WhenBodyExists()
    {
        var handler = new CapturingHttpMessageHandler();
        using var client = new HttpClient(handler);
        var service = new RequestExecutionService(
            new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(),
            new FakeAppShellSettingsService(),
            serializer: null!,
            (_, _, _) => client);

        var result = await service.SendAsync(
            new RequestSnapshotDto
            {
                Method = "POST",
                Url = "https://api.example.com/users",
                BodyMode = BodyModes.RawText,
                BodyContent = "test",
                Headers = [new RequestKeyValueDto { Name = "Content-Language", Value = "zh-CN", IsEnabled = true }]
            },
            new ProjectEnvironmentDto { Id = "env-1" },
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Contains(result.Data!.ActualRequest!.Headers, header => header.Name == "Content-Language" && header.Value == "zh-CN");
    }

    [Fact]
    public async Task SendAsync_ShouldUseEnvironmentVariableSnapshot()
    {
        var handler = new CapturingHttpMessageHandler();
        using var client = new HttpClient(handler);
        var service = new RequestExecutionService(new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(),
            new FakeAppShellSettingsService(), serializer: null!, (_, _, _) => client);
        var result = await service.SendAsync(new RequestSnapshotDto { Method = "GET", Url = "/{{token}}" },
            new ProjectEnvironmentDto
            {
                Id = "env-1", BaseUrl = "https://api.example.com",
                ExecutionVariables = [new EnvironmentVariableDto { Key = "token", Value = "saved", IsEnabled = true }]
            }, CancellationToken.None);
        Assert.True(result.IsSuccess);
        Assert.Equal("https://api.example.com/saved", result.Data!.ActualRequest!.Url);
    }

    [Fact]
    public async Task SendAsync_ShouldResolveRootBasicAuthBeforeEncodingAndMaskTheHeader()
    {
        var handler = new CapturingHttpMessageHandler();
        using var client = new HttpClient(handler);
        var service = new RequestExecutionService(new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(),
            new FakeAppShellSettingsService(), serializer: null!, (_, _, _) => client);
        var request = new RequestSnapshotDto
        {
            Method = "GET", Url = "https://example.test/", Auth = new RequestAuthDto { Mode = RequestAuthDto.Inherit },
            Headers = [new RequestKeyValueDto { Name = "Authorization", Value = "disabled", IsEnabled = false }]
        };
        var environment = new ProjectEnvironmentDto
        {
            ExecutionVariables = [new EnvironmentVariableDto { Key = "user", Value = "demo", IsEnabled = true },
                new EnvironmentVariableDto { Key = "password", Value = " secret ", IsEnabled = true }]
        };
        var context = new RequestAuthExecutionContext
        {
            InterfaceRoot = new ProjectHttpAuthSettingsDto
            {
                AuthMode = ProjectHttpAuthSettingsDto.ModeBasic, BasicUsername = "{{user}}", BasicPassword = "{{password}}"
            }
        };
        var result = await service.SendAsync(request, environment, context, null, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("Basic " + Convert.ToBase64String("demo: secret "u8), handler.LastRequest!.Headers.GetValues("Authorization").Single());
        Assert.Equal("Basic ***", Assert.Single(result.Data!.ActualRequest!.Headers, h => h.Name == "Authorization").Value);
        Assert.Equal("interfaceRoot", result.Data.ActualRequest.AppliedAuth?.Source);
        Assert.False(Assert.Single(request.Headers).IsEnabled);
    }

    [Theory]
    [InlineData("header")]
    [InlineData("query")]
    [InlineData("cookie")]
    public async Task SendAsync_ShouldPlaceApiKeyAndMaskItInActualRequest(string location)
    {
        var handler = new CapturingHttpMessageHandler();
        using var client = new HttpClient(handler);
        var followsRedirect = true;
        var service = new RequestExecutionService(new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(),
            new FakeAppShellSettingsService(), serializer: null!, (_, follow, _) => { followsRedirect = follow; return client; });
        var request = new RequestSnapshotDto
        {
            Method = "GET", Url = "https://example.test/?page=1",
            Auth = new RequestAuthDto { Mode = RequestAuthDto.ApiKey, ApiKeyLocation = location, ApiKeyName = "X-Key" },
            Headers = [new RequestKeyValueDto { Name = "Cookie", Value = "locale=zh", IsEnabled = true }]
        };
        var result = await service.SendAsync(request, new ProjectEnvironmentDto { ExecutionVariables = [] },
            new RequestAuthExecutionContext { TemporaryCredential = "key-value" }, null, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.False(followsRedirect);
        Assert.Equal(location, result.Data!.ActualRequest!.AppliedAuth?.Location);
        var outgoing = location switch
        {
            "query" => handler.LastRequest!.RequestUri!.Query,
            "cookie" => handler.LastRequest!.Headers.GetValues("Cookie").Single(),
            _ => handler.LastRequest!.Headers.GetValues("X-Key").Single()
        };
        Assert.Contains("key-value", outgoing);
        if (location == "cookie")
            Assert.Contains("locale=zh", outgoing);
        Assert.DoesNotContain("key-value", result.Data.RequestSummary);
        Assert.DoesNotContain("key-value", result.Data.ActualRequest.Url);
        Assert.DoesNotContain(result.Data.ActualRequest.Headers, header => header.Value.Contains("key-value", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SendAsync_ShouldRejectMissingAuthReferenceBeforeSending()
    {
        var handler = new CapturingHttpMessageHandler();
        using var client = new HttpClient(handler);
        var service = new RequestExecutionService(new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(),
            new FakeAppShellSettingsService(), serializer: null!, (_, _, _) => client);
        var request = new RequestSnapshotDto
        {
            Method = "GET", Url = "https://example.test/",
            Auth = new RequestAuthDto { Mode = RequestAuthDto.Bearer, CredentialVariable = "missing" }
        };
        var result = await service.SendAsync(request, new ProjectEnvironmentDto { ExecutionVariables = [] }, CancellationToken.None);

        Assert.Equal("request_auth_invalid", result.Code);
        Assert.Contains("missing", result.Message);
        Assert.Null(handler.LastRequest);
    }

    [Fact]
    public async Task SendAsync_ShouldCaptureActualRequestSnapshot()
    {
        var handler = new CapturingHttpMessageHandler();
        using var client = new HttpClient(handler);
        var service = new RequestExecutionService(
            new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(),
            new FakeAppShellSettingsService(),
            serializer: null!,
            (_, _, _) => client);

        var result = await service.SendAsync(
            new RequestSnapshotDto
            {
                Method = "post",
                Url = "{{baseUrl}}/orders",
                BodyMode = BodyModes.RawJson,
                BodyContent = "{\"name\":\"order\"}",
                Headers =
                [
                    new RequestKeyValueDto { Name = "X-Token", Value = "{{baseUrl}}", IsEnabled = true },
                    new RequestKeyValueDto { Name = "X-Skip", Value = "0", IsEnabled = false }
                ]
            },
            new ProjectEnvironmentDto { Id = "env-1", BaseUrl = "https://api.example.com" },
            CancellationToken.None);

        var actual = result.Data!.ActualRequest;
        Assert.NotNull(actual);
        Assert.Equal("POST", actual!.Method);
        Assert.Equal("https://api.example.com/orders", actual.Url);
        Assert.Contains(actual.Headers, header => header.Name == "X-Token" && header.Value == "https://api.example.com");
        Assert.DoesNotContain(actual.Headers, header => header.Name == "X-Skip");
        Assert.Contains(actual.Headers, header => header.Name == "Content-Type");
        Assert.True(actual.HasBody);
        Assert.Equal("application/json", actual.BodyContentType);
        Assert.Equal("{\"name\":\"order\"}", actual.BodyText);
    }

    [Fact]
    public async Task SendAsync_ShouldOverrideAutoContentType_WhenExplicitContentTypeHeaderExists()
    {
        var handler = new CapturingHttpMessageHandler();
        using var client = new HttpClient(handler);
        var service = new RequestExecutionService(
            new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(),
            new FakeAppShellSettingsService(),
            serializer: null!,
            (_, _, _) => client);

        var result = await service.SendAsync(
            new RequestSnapshotDto
            {
                Method = "POST",
                Url = "https://api.example.com/connect/token",
                BodyMode = BodyModes.FormUrlEncoded,
                BodyContent = "client_id=sea-fe&scope=synyiiam",
                Headers =
                [
                    new RequestKeyValueDto { Name = "Content-Type", Value = "application/x-www-form-urlencoded", IsEnabled = true }
                ]
            },
            new ProjectEnvironmentDto { Id = "env-1" },
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        // 显式 Content-Type 只能覆盖自动值，不允许追加成重复头（服务端会因媒体类型不可解析拒收）
        var contentTypeHeader = Assert.Single(
            result.Data!.ActualRequest!.Headers,
            header => header.Name == "Content-Type");
        Assert.Equal("application/x-www-form-urlencoded", contentTypeHeader.Value);
    }

    [Fact]
    public async Task SendAsync_ShouldKeepMultipartBoundaryContentType_InFormDataMode()
    {
        var handler = new CapturingHttpMessageHandler();
        using var client = new HttpClient(handler);
        var service = new RequestExecutionService(
            new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(),
            new FakeAppShellSettingsService(),
            serializer: null!,
            (_, _, _) => client);

        var result = await service.SendAsync(
            new RequestSnapshotDto
            {
                Method = "POST",
                Url = "https://api.example.com/upload",
                BodyMode = BodyModes.FormData,
                FormFields =
                [
                    new FormFieldDto { Name = "remark", Value = "附件说明", FieldType = FormFieldTypes.Text, IsEnabled = true }
                ],
                Headers =
                [
                    new RequestKeyValueDto { Name = "Content-Type", Value = "multipart/form-data", IsEnabled = true }
                ]
            },
            new ProjectEnvironmentDto { Id = "env-1" },
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        // multipart 的 boundary 只在自动值里，显式头没有 boundary，必须保留自动值否则分片无法解析
        var contentTypeHeader = Assert.Single(
            result.Data!.ActualRequest!.Headers,
            header => header.Name == "Content-Type");
        Assert.StartsWith("multipart/form-data; boundary=", contentTypeHeader.Value);
    }

    [Fact]
    public async Task SendAsync_ShouldSkipExplicitContentType_WhenBodyModeIsNone()
    {
        var handler = new CapturingHttpMessageHandler();
        using var client = new HttpClient(handler);
        var service = new RequestExecutionService(
            new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(),
            new FakeAppShellSettingsService(),
            serializer: null!,
            (_, _, _) => client);

        var result = await service.SendAsync(
            new RequestSnapshotDto
            {
                Method = "GET",
                Url = "https://api.example.com/users",
                Headers =
                [
                    new RequestKeyValueDto { Name = "Content-Type", Value = "application/json", IsEnabled = true }
                ]
            },
            new ProjectEnvironmentDto { Id = "env-1" },
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        // 无请求体时内容头没有承载对象，不凭空造空请求体
        Assert.Null(handler.LastRequest!.Content);
        Assert.DoesNotContain(result.Data!.ActualRequest!.Headers, header => header.Name == "Content-Type");
    }

    [Fact]
    public async Task SendAsync_ShouldRejectOversizedTextRequestBodyBeforeTransport()
    {
        var handler = new CapturingHttpMessageHandler();
        using var client = new HttpClient(handler);
        var service = new RequestExecutionService(
            new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(),
            new FakeAppShellSettingsService(),
            serializer: null!,
            (_, _, _) => client);

        var result = await service.SendAsync(
            new RequestSnapshotDto
            {
                Method = "POST",
                Url = "https://api.example.com/upload",
                BodyMode = BodyModes.RawText,
                BodyContent = new string('x', RequestExecutionService.RequestBodyByteLimit + 1)
            },
            new ProjectEnvironmentDto { Id = "env-1" },
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("8 MB", result.Message);
        Assert.Null(handler.LastRequest);
    }

    [Fact]
    public async Task SendAsync_ShouldLimitActualRequestBodySnapshot()
    {
        var handler = new CapturingHttpMessageHandler();
        using var client = new HttpClient(handler);
        var service = new RequestExecutionService(
            new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(),
            new FakeAppShellSettingsService(),
            serializer: null!,
            (_, _, _) => client);

        var result = await service.SendAsync(
            new RequestSnapshotDto
            {
                Method = "POST",
                Url = "https://api.example.com/upload",
                BodyMode = BodyModes.RawText,
                BodyContent = new string('x', RequestExecutionService.ActualRequestBodyPreviewCharacterLimit + 1024)
            },
            new ProjectEnvironmentDto { Id = "env-1" },
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(RequestExecutionService.ActualRequestBodyPreviewCharacterLimit, result.Data!.ActualRequest!.BodyText.Length);
        Assert.True(result.Data.ActualRequest.IsBodyTruncated);
        Assert.Equal(RequestExecutionService.ActualRequestBodyPreviewCharacterLimit + 1024, handler.LastBodyText!.Length);
    }

    [Fact]
    public async Task SendAsync_ShouldMarkActualRequestWithoutBody_WhenBodyModeIsNone()
    {
        var handler = new CapturingHttpMessageHandler();
        using var client = new HttpClient(handler);
        var service = new RequestExecutionService(
            new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(),
            new FakeAppShellSettingsService(),
            serializer: null!,
            (_, _, _) => client);

        var result = await service.SendAsync(
            new RequestSnapshotDto
            {
                Method = "GET",
                Url = "https://api.example.com/users"
            },
            new ProjectEnvironmentDto { Id = "env-1" },
            CancellationToken.None);

        var actual = result.Data!.ActualRequest;
        Assert.NotNull(actual);
        Assert.False(actual!.HasBody);
        Assert.Equal(string.Empty, actual.BodyText);
        Assert.Equal(string.Empty, actual.BodyContentType);
    }

    [Fact]
    public async Task SendAsync_ShouldKeepActualRequestWhenTransportFails()
    {
        using var client = new HttpClient(new ThrowingHttpMessageHandler());
        var service = new RequestExecutionService(
            new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(),
            new FakeAppShellSettingsService(),
            serializer: null!,
            (_, _, _) => client);

        var result = await service.SendAsync(
            new RequestSnapshotDto
            {
                Method = "POST",
                Url = "https://api.example.com/orders",
                BodyMode = BodyModes.RawJson,
                BodyContent = "{\"name\":\"中文\"}"
            },
            new ProjectEnvironmentDto { Id = "env-1" },
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal("https://api.example.com/orders", result.Data!.ActualRequest!.Url);
        Assert.Contains("中文", result.Data.ActualRequest.BodyText);
        Assert.Contains("网络不可达", result.Data.ErrorMessage);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SendAsync_ShouldReportHeadersBeforeBodyAndKeepThemWhenReadingFails(bool failBodyRead)
    {
        var headersReceived = new TaskCompletionSource<ResponseSnapshotDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseBody = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var client = new HttpClient(new CapturingHttpMessageHandler
        {
            CreateResponse = () => new HttpResponseMessage(System.Net.HttpStatusCode.Accepted)
            {
                Content = new StreamContent(new DelayedResponseStream(releaseBody.Task, failBodyRead))
            }
        });
        var service = new RequestExecutionService(
            new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(), new FakeAppShellSettingsService(),
            serializer: null!, (_, _, _) => client);

        var pending = service.SendAsync(
            new RequestSnapshotDto { Method = "GET", Url = "https://api.example.com/slow" },
            new ProjectEnvironmentDto { Id = "env-1" },
            response =>
            {
                headersReceived.SetResult(response);
                return Task.CompletedTask;
            },
            CancellationToken.None);

        try
        {
            var head = await headersReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(pending.IsCompleted);
            Assert.Equal(202, head.StatusCode);
            Assert.Empty(head.Content);
        }
        finally
        {
            releaseBody.TrySetResult();
        }

        var result = await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(!failBodyRead, result.IsSuccess);
        Assert.Equal(202, result.Data!.StatusCode);
        if (failBodyRead)
        {
            Assert.Contains("读取响应正文失败", result.Data.ErrorMessage);
        }
        else
        {
            Assert.Equal("payload", result.Data.Content);
        }
    }

    [Fact]
    public async Task ReadResponseContentPreviewAsync_ShouldCapLargeResponseBody()
    {
        var oversizedBody = new string('a', RequestExecutionService.ResponsePreviewByteLimit + 8192);
        using var content = new StringContent(oversizedBody);
        content.Headers.ContentType = new MediaTypeHeaderValue("text/plain")
        {
            CharSet = "utf-8"
        };

        var preview = await RequestExecutionService.ReadResponseContentPreviewAsync(content, CancellationToken.None);

        Assert.True(preview.IsTruncated);
        Assert.Equal(RequestExecutionService.ResponsePreviewByteLimit, preview.CapturedSizeBytes);
        Assert.True(preview.SizeBytes > preview.CapturedSizeBytes);
        Assert.Equal(RequestExecutionService.ResponsePreviewByteLimit, preview.Content.Length);
    }

    [Fact]
    public async Task ReadResponseContentPreviewAsync_ShouldKeepFullBodyWhenSmallResponse()
    {
        const string body = "{\"ok\":true}";
        using var content = new StringContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json")
        {
            CharSet = "utf-8"
        };

        var preview = await RequestExecutionService.ReadResponseContentPreviewAsync(content, CancellationToken.None);

        Assert.False(preview.IsTruncated);
        Assert.Equal(body, preview.Content);
        Assert.Equal(preview.SizeBytes, preview.CapturedSizeBytes);
    }

    [Theory]
    [InlineData("image/png", false)]
    [InlineData("application/octet-stream", false)]
    [InlineData("application/pdf", false)]
    [InlineData("application/json", true)]
    [InlineData("text/plain", true)]
    [InlineData("", true)]
    public void IsPreviewableTextContentType_ShouldReturnExpectedResult(string mediaType, bool expected)
    {
        var normalizedMediaType = string.IsNullOrWhiteSpace(mediaType) ? null : mediaType;

        var actual = RequestExecutionService.IsPreviewableTextContentType(normalizedMediaType);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public async Task ReadResponseContentPreviewAsync_ShouldSkipBodyForBinaryResponse()
    {
        using var content = new ByteArrayContent(new byte[RequestExecutionService.ResponsePreviewByteLimit * 2]);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        content.Headers.ContentLength = RequestExecutionService.ResponsePreviewByteLimit * 2;

        var preview = await RequestExecutionService.ReadResponseContentPreviewAsync(content, shouldCaptureBodyPreview: false, CancellationToken.None);

        Assert.Equal(string.Empty, preview.Content);
        Assert.Equal(0, preview.CapturedSizeBytes);
        Assert.Equal(RequestExecutionService.ResponsePreviewByteLimit * 2, preview.SizeBytes);
        Assert.False(preview.IsTruncated);
    }

    [Fact]
    public async Task SendAsync_MultipartFormData_ShouldSendTextAndFilePartsWithFilename()
    {
        var tempFile = Path.GetTempFileName();
        try
        {
            await File.WriteAllBytesAsync(tempFile, new byte[] { 1, 2, 3 });
            var handler = new CapturingHttpMessageHandler();
            using var client = new HttpClient(handler);
            var service = new RequestExecutionService(
                new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(),
                new FakeAppShellSettingsService(),
                serializer: null!,
                (_, _, _) => client);

            var fileField = new FormFieldDto
            {
                Name = "file",
                FieldType = FormFieldTypes.File,
                Files = [new FormFieldFileDto { Path = tempFile, Name = "a.txt", SizeBytes = 3 }]
            };
            var result = await service.SendAsync(
                new RequestSnapshotDto
                {
                    Method = "POST",
                    Url = "https://api.example.com/upload",
                    BodyMode = BodyModes.FormData,
                    BodyContent = FormFieldContentCodec.Encode(
                    [
                        new FormFieldDto { Name = "title", Value = "hello" },
                        fileField,
                        new FormFieldDto { Name = "skipped", Value = "x", IsEnabled = false }
                    ]),
                    FormFields =
                    [
                        new FormFieldDto { Name = "title", Value = "hello" },
                        fileField,
                        new FormFieldDto { Name = "skipped", Value = "x", IsEnabled = false }
                    ]
                },
                new ProjectEnvironmentDto { Id = "env-1" },
                CancellationToken.None);

            Assert.True(result.IsSuccess);
            var body = handler.LastBodyText ?? string.Empty;
            // multipart 结构：boundary 分隔行 + 文件字段的 name/filename disposition
            //（.NET 序列化 disposition 值不加引号；外层 Content-Type 由传输层注入，handler 内拿不到）
            Assert.StartsWith("--", body);
            Assert.Contains("hello", body);
            Assert.Contains("name=file", body);
            Assert.Contains("filename=a.txt", body);
            Assert.DoesNotContain("skipped", body);
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task SendAsync_BinaryMode_ShouldSendFileBytesAsOctetStreamBody()
    {
        var payload = new byte[] { 0xFF, 0x00, 0xAB };
        var tempFile = Path.GetTempFileName();
        try
        {
            await File.WriteAllBytesAsync(tempFile, payload);
            var handler = new CapturingHttpMessageHandler();
            using var client = new HttpClient(handler);
            var service = new RequestExecutionService(
                new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(),
                new FakeAppShellSettingsService(),
                serializer: null!,
                (_, _, _) => client);

            var result = await service.SendAsync(
                new RequestSnapshotDto
                {
                    Method = "POST",
                    Url = "https://api.example.com/blob",
                    BodyMode = BodyModes.Binary,
                    BodyContent = tempFile
                },
                new ProjectEnvironmentDto { Id = "env-1" },
                CancellationToken.None);

            Assert.True(result.IsSuccess);
            Assert.Equal("application/octet-stream", handler.LastBodyContentType);
            Assert.Equal(payload, handler.LastBodyBytes);

            // 实际请求面板按文件标记展示，而不是暴露原始路径细节
            Assert.Contains("[二进制文件]", result.Data!.ActualRequest!.BodyText);
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task SendAsync_BinaryMode_MissingFile_ShouldFailWithReadableMessage()
    {
        var handler = new CapturingHttpMessageHandler();
        using var client = new HttpClient(handler);
        var service = new RequestExecutionService(
            new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(),
            new FakeAppShellSettingsService(),
            serializer: null!,
            (_, _, _) => client);

        var result = await service.SendAsync(
            new RequestSnapshotDto
            {
                Method = "POST",
                Url = "https://api.example.com/blob",
                BodyMode = BodyModes.Binary,
                BodyContent = @"C:\__apixpress_not_exist__.bin"
            },
            new ProjectEnvironmentDto { Id = "env-1" },
            CancellationToken.None);

        // 文件缺失不抛未处理异常，转为用户可读的失败结果
        Assert.False(result.IsSuccess);
        Assert.Contains("上传文件不存在", result.Message);
    }

    [Fact]
    public async Task SendAsync_FormDataWithEmptyBodyContent_ShouldStillSendFormFields()
    {
        // BodyContent 为空但 FormFields 携带有效字段时不得静默丢请求体
        var handler = new CapturingHttpMessageHandler();
        using var client = new HttpClient(handler);
        var service = new RequestExecutionService(
            new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(),
            new FakeAppShellSettingsService(),
            serializer: null!,
            (_, _, _) => client);

        var result = await service.SendAsync(
            new RequestSnapshotDto
            {
                Method = "POST",
                Url = "https://api.example.com/upload",
                BodyMode = BodyModes.FormData,
                FormFields =
                [
                    new FormFieldDto { Name = "only", Value = "field" }
                ]
            },
            new ProjectEnvironmentDto { Id = "env-1" },
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Contains("--", handler.LastBodyText);
        Assert.Contains("field", handler.LastBodyText);
    }

    [Theory]
    [InlineData("application/pdf", null, "report.pdf")]
    [InlineData("image/png", null, "report.png")]
    [InlineData("image/svg+xml", null, "report.svg")]
    [InlineData("text/csv", "导出数据.csv", "导出数据.csv")]
    [InlineData("application/octet-stream", "../../temp/下载.zip", "下载.zip")]
    public async Task SendAsync_ShouldTransferFileOnce_AndKeepOnlyMetadataInHistory(
        string type, string? fileName, string expectedName)
    {
        var bytes = new byte[RequestExecutionService.ResponsePreviewByteLimit + 1];
        bytes[^1] = 42;
        using var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(type);
        if (fileName != null)
            content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment")
                { FileName = "fallback", FileNameStar = fileName };
        var count = 0;
        using var client = new HttpClient(new CapturingHttpMessageHandler
        {
            CreateResponse = () =>
            {
                count++;
                return new HttpResponseMessage { Content = content };
            }
        });
        var service = new RequestExecutionService(new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(),
            new FakeAppShellSettingsService(), null!, (_, _, _) => client);
        var request = new RequestSnapshotDto { Url = "https://example.test/report?secret=private", Method = "POST" };
        var result = await service.SendAsync(request, new ProjectEnvironmentDto(), CancellationToken.None);
        Assert.True(result.IsSuccess, result.Message);
        using var response = Assert.IsType<ResponseSnapshotDto>(result.Data);
        Assert.Equal(expectedName, response.FileName);
        Assert.False(response.IsBodyPreviewAvailable);
        Assert.Empty(response.Content);
        Assert.Equal(bytes.Length, response.CapturedSizeBytes);
        var context = AppPersistedJsonSerializerContext.Default.ResponseSnapshotDto;
        var json = System.Text.Json.JsonSerializer.Serialize(response, context);
        Assert.DoesNotContain("fileContent", json, StringComparison.OrdinalIgnoreCase);
        Assert.True(json.Length < 4096);
        using var restored = System.Text.Json.JsonSerializer.Deserialize(json, context)!;
        Assert.Equal(expectedName, restored.FileName);
        Assert.Null(restored.TakeFileContent());

        var picker = new ViewModelSharedTestDoubles.FakeFilePickerService();
        using var section = new ResponseSectionViewModel(picker);
        section.ApplyResult(result, request);
        Assert.Null(response.TakeFileContent());
        var file = Assert.IsType<ResponseFileViewModel>(section.Attachment);
        await file.PreviewTask;
        Assert.Null(file.ImagePreview);
        Assert.True(file.CanSaveAttachment);
        Assert.Empty(section.CopyableBodyText);
        await file.SaveAttachmentCommand.ExecuteAsync(null);
        Assert.NotEqual("已保存", file.Feedback);
        var path = Path.GetTempFileName();
        try
        {
            picker.ResponseSavePath = path;
            await file.SaveAttachmentCommand.ExecuteAsync(null);
            Assert.Equal("已保存", file.Feedback);
            Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
            Assert.Equal(1, count);
        }
        finally { File.Delete(path); }

        section.ApplyResult(ResultModel<ResponseSnapshotDto>.Success(restored), request);
        Assert.False(section.Attachment!.CanSaveAttachment);
        Assert.Contains("历史", section.Attachment.Feedback);
    }

    [Theory]
    [InlineData("HEAD", 200)]
    [InlineData("GET", 204)]
    [InlineData("GET", 304)]
    public async Task SendAsync_ShouldNotReadFileForResponsesWithoutBody(string method, int status)
    {
        using var content = new StreamContent(new DelayedResponseStream(Task.CompletedTask, true));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        content.Headers.ContentLength = 947;
        using var client = new HttpClient(new CapturingHttpMessageHandler
        {
            CreateResponse = () => new HttpResponseMessage((System.Net.HttpStatusCode)status) { Content = content }
        });
        var service = new RequestExecutionService(new ViewModelSharedTestDoubles.FakeEnvironmentVariableService(),
            new FakeAppShellSettingsService(), null!, (_, _, _) => client);
        var result = await service.SendAsync(new RequestSnapshotDto { Url = "https://example.test/", Method = method },
            new ProjectEnvironmentDto(), CancellationToken.None);
        Assert.True(result.IsSuccess, result.Message);
        using var response = Assert.IsType<ResponseSnapshotDto>(result.Data);
        Assert.Null(response.FileName);
        Assert.Null(response.TakeFileContent());
        Assert.Equal(947, response.SizeBytes);
        Assert.Equal(0, response.CapturedSizeBytes);
    }

    private sealed class FakeAppShellSettingsService : IAppShellSettingsService
    {
        public AppShellSettingsDto Settings { get; init; } = new();

        public Task<IResultModel<AppShellSettingsDto>> LoadAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IResultModel<AppShellSettingsDto>>(ResultModel<AppShellSettingsDto>.Success(Settings));

        public Task<IResultModel<AppShellSettingsDto>> SaveAsync(AppShellSettingsDto settings, CancellationToken cancellationToken) =>
            Task.FromResult<IResultModel<AppShellSettingsDto>>(ResultModel<AppShellSettingsDto>.Success(settings));

        public Task<IResultModel<AppShellSettingsDto>> UpdateAsync(
            Func<AppShellSettingsDto, AppShellSettingsDto> update, CancellationToken cancellationToken) =>
            SaveAsync(update(Settings), cancellationToken);
    }

    private sealed class CapturingHttpMessageHandler : HttpMessageHandler
    {
        public Func<HttpResponseMessage> CreateResponse { get; init; } = () => new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent("{}")
        };

        public IReadOnlyList<string> HeaderNames { get; private set; } = [];

        public HttpRequestMessage? LastRequest { get; private set; }

        /// <summary>请求体在 SendAsync 内读取（请求对象随发送结束被 Dispose，事后无法回读）。</summary>
        public string? LastBodyText { get; private set; }

        public byte[]? LastBodyBytes { get; private set; }

        public string? LastBodyContentType { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            HeaderNames = request.Headers.Select(header => header.Key).ToArray();
            if (request.Content is not null)
            {
                // 请求体只可读取一次（流式内容），单次读 byte 后派生文本；multipart 的 boundary
                // 由传输层发送时注入，handler 内拿不到外层 Content-Type
                LastBodyBytes = await request.Content.ReadAsByteArrayAsync(cancellationToken);
                LastBodyText = System.Text.Encoding.UTF8.GetString(LastBodyBytes);
                LastBodyContentType = request.Content.Headers.ContentType?.MediaType;
            }

            return CreateResponse();
        }
    }

    private sealed class DelayedResponseStream : MemoryStream
    {
        private readonly Task _releaseBody;
        private readonly bool _failBodyRead;

        public DelayedResponseStream(Task releaseBody, bool failBodyRead) : base("payload"u8.ToArray())
        {
            _releaseBody = releaseBody;
            _failBodyRead = failBodyRead;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await _releaseBody.WaitAsync(cancellationToken);
            if (_failBodyRead) throw new IOException("连接在正文结束前中断");
            return await base.ReadAsync(buffer, cancellationToken);
        }
    }

    private sealed class ThrowingHttpMessageHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            throw new HttpRequestException("网络不可达");
        }
    }
}
