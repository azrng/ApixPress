using ApixPress.App.Helpers;
using ApixPress.App.Models.DTOs;
using ApixPress.App.ViewModels;

namespace ApixPress.App.Tests.ViewModels;

public sealed class ProjectHttpDocumentFormatterTests
{
    private static RequestConfigTabViewModel CreateConfig(string bodyMode, Action<RequestConfigTabViewModel>? setup = null)
    {
        var viewModel = new RequestConfigTabViewModel
        {
            SelectedBodyMode = bodyMode
        };
        setup?.Invoke(viewModel);
        return viewModel;
    }

    [Theory]
    [InlineData(BodyModes.RawJson, """{"area":"{{region}}","other":[{"password":"{{alias}}"}]}""")]
    [InlineData(BodyModes.RawXml, "<area>{{region}}</area><password>{{alias}}</password>")]
    [InlineData(BodyModes.RawText, "area={{region}}&password={{alias}}")]
    public void Examples_ShouldResolveHeadersAndBodyWithoutWritingBack(string mode, string template)
    {
        using var config = CreateConfig(mode);
        config.RequestBody = template;
        config.Headers.Add(new() { Name = "X-Region", Value = "{{region}}" });
        config.Headers.Add(new() { Name = "X-Off", Value = "{{undefined}}", IsEnabled = false });
        config.Headers.Add(new() { Name = "X-Api-Key", Value = "{{alias}}" });
        config.Headers.Add(new() { Name = "X-Other", Value = "{{access_token}}" });
        config.Headers.Add(new() { Name = "Content-Type", Value = "{{ignored}}" });
        config.Headers.Add(new() { Name = "Content-Type", Value = "{{type}}" });
        var values = new Dictionary<string, string>
        {
            ["region"] = "east", ["alias"] = "private-value", ["access_token"] = "private-token", ["type"] = "application/custom"
        };
        const string url = "/regions?area={{region}}";
        var document = ProjectHttpDocumentFormatter.BuildDocumentRequest("POST", url, "", config, values);
        Assert.Equal("east", document.Headers.Single(row => row.Name == "X-Region").Value);
        var examples = ProjectHttpDocumentFormatter.BuildSnippets("POST", url, "", config, values);
        foreach (var code in new[] { document.Curl, examples.Curl, examples.Wget, examples.PowerShell, examples.CSharp })
        {
            Assert.Contains("area=east", code);
            Assert.True(code.Split("east").Length >= 4);
            Assert.Contains("application/custom", code);
            Assert.DoesNotContain("private-", code);
            Assert.Contains("CREDENTIAL", code);
            Assert.DoesNotContain("{{", code);
        }
        Assert.Equal(template, config.RequestBody);
        Assert.Equal("{{region}}", config.Headers.First().Value);
    }

    [Theory]
    [InlineData(BodyModes.FormUrlEncoded)]
    [InlineData(BodyModes.FormData)]
    public void Examples_ShouldExpandOnlyEnabledTextFieldsBeforeEncoding(string mode)
    {
        using var config = CreateConfig(mode);
        config.FormFields.Add(new() { Name = mode == BodyModes.FormUrlEncoded ? "{{key}}" : "note", Value = "{{value}}" });
        config.FormFields.Add(new() { Name = "region", Value = "{{off}}", IsEnabled = false });
        config.FormFields.Add(new() { Name = "password", Value = "{{secretAlias}}" });
        var variables = new Dictionary<string, string> { ["key"] = "note", ["value"] = "  a + b&  ", ["secretAlias"] = "private" };
        var commands = ProjectHttpDocumentFormatter.BuildSnippets("POST", "/orders", "", config, variables);
        const string encoded = "note=++a+%2B+b%26++";
        Assert.Contains(mode == BodyModes.FormData ? "--form-string \"note=  a + b&  \"" : encoded, commands.Curl);
        if (mode == BodyModes.FormData)
            Assert.Contains("wget 不支持", commands.Wget);
        else
            Assert.Contains(encoded + "&password=CREDENTIAL", commands.Wget);
        Assert.Contains(mode == BodyModes.FormData ? "\"  a + b&  \"" : encoded, commands.PowerShell);
        Assert.Contains("\"  a + b&  \"", commands.CSharp);
        foreach (var code in new[] { commands.Curl, commands.PowerShell, commands.CSharp })
        {
            Assert.Contains("CREDENTIAL", code);
            Assert.DoesNotContain("private", code);
            Assert.DoesNotContain("{{", code);
        }
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public void ReplacedQuery_ShouldValidateMissingValuesOnlyAfterMerge(bool replace, bool enabled, bool valid)
    {
        using var config = CreateConfig(BodyModes.None);
        config.QueryParameters.Add(new() { Name = "mode", Value = "lite", ReplaceExisting = replace, IsEnabled = enabled });
        const string url = "https://dev.test/regions?m%6Fde={{legacyMode}}&fixed=ok&mode={{legacyMode}}#{{fragment}}";
        var document = ProjectHttpDocumentFormatter.BuildDocumentRequest("GET", url, "", config);
        if (valid)
        {
            Assert.Equal("https://dev.test/regions?fixed=ok&mode=lite", document.Url);
            Assert.Empty(document.Error);
            Assert.Equal(document.Curl, ProjectHttpDocumentFormatter.BuildCurlSnippet("GET", url, "", config));
        }
        else
        {
            Assert.Contains("Query 缺少变量 legacyMode", document.Error);
            Assert.DoesNotContain("fragment", document.Error);
            Assert.Throws<InvalidOperationException>(() => ProjectHttpDocumentFormatter.BuildCurlSnippet("GET", url, "", config));
        }
    }

    [Theory]
    [InlineData(BodyModes.RawJson, "application/json")]
    [InlineData(BodyModes.RawXml, "application/xml")]
    [InlineData(BodyModes.RawText, "text/plain")]
    public void Curl_ShouldUseOutboundTextContentTypeUnlessExplicitlyOverridden(string bodyMode, string mediaType)
    {
        using var config = CreateConfig(bodyMode);
        config.RequestBody = "{}";
        config.Headers.Add(new() { Name = "Content-Type", Value = "disabled", IsEnabled = false });
        string Curl() => ProjectHttpDocumentFormatter.BuildCurlSnippet("POST", "/login", "https://example.test", config);
        Assert.Contains($"Content-Type: {mediaType}; charset=utf-8", Curl());
        config.Headers.Add(new() { Name = "Content-Type", Value = "application/old" });
        config.Headers.Add(new() { Name = "content-type", Value = "application/custom" });
        var snippet = Curl();
        Assert.Contains("content-type: application/custom", snippet);
        Assert.Single(snippet.Split('\n'), line => line.Contains("Content-Type:", StringComparison.OrdinalIgnoreCase));
        config.RequestBody = string.Empty;
        Assert.DoesNotContain("content-type:", Curl(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void GeneratedSnippets_ShouldSkipDisabledHeadersAndEscapeShellExpansion()
    {
        var config = CreateConfig(BodyModes.RawText, vm =>
        {
            vm.RequestBody = "$(echo bad) `cmd` $token";
            vm.Headers.Add(new RequestParameterItemViewModel { Name = "X-Off", Value = "secret", IsEnabled = false });
            vm.Headers.Add(new RequestParameterItemViewModel { Name = "X-On", Value = "ok", IsEnabled = true });
        });
        var curl = ProjectHttpDocumentFormatter.BuildCurlSnippet("POST", "https://example.com", "", config);
        var wget = ProjectHttpDocumentFormatter.BuildWgetSnippet("POST", "https://example.com", "", config);
        var ps = ProjectHttpDocumentFormatter.BuildPowerShellSnippet("POST", "https://example.com", "", config);
        var cs = ProjectHttpDocumentFormatter.BuildCSharpHttpClientSnippet("POST", "https://example.com", "", config);
        foreach (var snippet in new[] { curl, wget, ps, cs })
        {
            Assert.DoesNotContain("X-Off", snippet);
            Assert.Contains("X-On", snippet);
        }
        Assert.Contains("\\$(echo bad) \\`cmd\\` \\$token", curl);
        Assert.Contains("\\$(echo bad) \\`cmd\\` \\$token", wget);
        Assert.Contains("`$(echo bad) ``cmd`` `$token", ps);
    }

    [Theory]
    [InlineData("https://api.example.com")]
    [InlineData("")]
    public void GeneratedSnippets_ShouldResolvePathParametersAndKeepQueryWithoutFragment(string baseUrl)
    {
        var config = CreateConfig(BodyModes.None, vm =>
        {
            vm.PathParameters.Add(new RequestParameterItemViewModel { Name = "teamId", Value = "group/a b" });
            vm.QueryParameters.Add(new RequestParameterItemViewModel { Name = "expand", Value = "profile" });
            vm.QueryParameters.Add(new RequestParameterItemViewModel { Name = "skip", Value = "off", IsEnabled = false });
        });

        const string path = "/teams/:teamId?existing=1#details";
        var expected = baseUrl + "/teams/group%2Fa%20b?existing=1&expand=profile";
        var preview = ProjectHttpDocumentFormatter.BuildUrl(path, baseUrl, config.PathParameters, config.QueryParameters);
        Assert.Equal(baseUrl.Length == 0 ? "未配置 BaseUrl " + expected : expected, preview);
        Assert.Equal($"curl --request GET --globoff \"{expected}\"", ProjectHttpDocumentFormatter.BuildCurlSnippet("GET", path, baseUrl, config));
        Assert.Contains(expected, ProjectHttpDocumentFormatter.BuildWgetSnippet("GET", path, baseUrl, config));
        Assert.Contains(expected, ProjectHttpDocumentFormatter.BuildPowerShellSnippet("GET", path, baseUrl, config));
        Assert.Contains(expected, ProjectHttpDocumentFormatter.BuildCSharpHttpClientSnippet("GET", path, baseUrl, config));
    }

    [Theory]
    [InlineData("{{service}}/orders/{id}", "https://qa.test/orders/")]
    [InlineData("{{baseUrl}}/orders/{id}", "https://dev.test/api/orders/")]
    [InlineData("https://qa.test/orders/{id}", "https://qa.test/orders/")]
    [InlineData("/orders/{id}", "https://dev.test/api/orders/")]
    public void Examples_ShouldResolveTargetAndEncodeTableValuesOnce(string template, string expectedPrefix)
    {
        using var config = CreateConfig(BodyModes.None);
        config.PathParameters.Add(new() { Name = "id", Value = "{{segment}}" });
        config.QueryParameters.Add(new() { Name = "region", Value = "{{region}}", ReplaceExisting = true });
        config.QueryParameters.Add(new() { Name = "region", Value = "x+y" });
        config.QueryParameters.Add(new() { Name = "off", Value = "{{absent}}", IsEnabled = false });
        var variables = new Dictionary<string, string>
        {
            ["service"] = "https://qa.test", ["origin"] = "https://dev.test",
            ["segment"] = "a/b", ["region"] = "a + b#2"
        };
        var url = template + "?region=old&keep=%23tag#ignored";
        const string prefix = "{{origin}}/api";
        var expected = expectedPrefix + "a%2Fb?keep=%23tag&region=a%20%2B%20b%232&region=x%2By";
        var document = ProjectHttpDocumentFormatter.BuildDocumentRequest("POST", url, prefix, config, variables);
        Assert.Equal(expected, document.Url);
        Assert.Equal(["#tag", "a + b#2", "x+y"], document.Query.Select(row => row.Value));
        Assert.Contains(expected, document.Curl);
        Assert.Contains(expected, ProjectHttpDocumentFormatter.BuildCurlSnippet("POST", url, prefix, config, variables));
        Assert.Contains(expected, ProjectHttpDocumentFormatter.BuildWgetSnippet("POST", url, prefix, config, variables));
        Assert.Contains(expected, ProjectHttpDocumentFormatter.BuildPowerShellSnippet("POST", url, prefix, config, variables));
        Assert.Contains(expected, ProjectHttpDocumentFormatter.BuildCSharpHttpClientSnippet("POST", url, prefix, config, variables));
    }

    [Theory]
    [InlineData("{{service}}/orders")]
    [InlineData("http://user:private@qa.test:518200/orders")]
    public void InvalidTarget_ShouldKeepDocumentDetailsWithoutUsingCurrentBaseUrl(string url)
    {
        using var config = CreateConfig(BodyModes.RawJson);
        config.RequestBody = "{}";
        config.Headers.Add(new() { Name = "X-Order", Value = "123" });
        var variables = new Dictionary<string, string> { ["service"] = "http://user:private@qa.test:518200" };
        const string prefix = "https://dev.test/api";
        var document = ProjectHttpDocumentFormatter.BuildDocumentRequest("POST", url, prefix, config, variables);
        Assert.Equal("http://CREDENTIAL@qa.test:518200/orders", document.Url);
        Assert.Contains("端口", document.Error);
        Assert.DoesNotContain("curl --", document.Curl);
        Assert.True(document.HasBody);
        Assert.Contains(document.Headers, row => row.Name == "X-Order");
        Assert.Throws<InvalidOperationException>(() =>
            ProjectHttpDocumentFormatter.BuildSnippets("POST", url, prefix, config, variables));
    }

    [Theory]
    [InlineData("/orders/{id}", "id", "")]
    [InlineData("/orders/:id", "id", "   ")]
    [InlineData("/orders/{apiKey}", "apiKey", "")]
    [InlineData("/orders/{id}", "id", "{{empty}}")]
    public void MissingPath_ShouldPreserveTemplateAndPreventExampleCopy(string path, string key, string value)
    {
        using var config = CreateConfig(BodyModes.None);
        config.PathParameters.Add(new() { Name = key, Value = value });
        var variables = new Dictionary<string, string> { ["empty"] = "" };
        const string prefix = "https://dev.test";
        var document = ProjectHttpDocumentFormatter.BuildDocumentRequest("GET", path, prefix, config, variables);
        Assert.Equal(prefix + path, document.Url);
        Assert.Contains($"路径参数“{key}”", document.Error);
        Assert.DoesNotContain("curl --", document.Curl);
        Assert.Throws<InvalidOperationException>(() =>
            ProjectHttpDocumentFormatter.BuildSnippets("GET", path, prefix, config, variables));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void TextVariable_ShouldKeepContentWhenExpandedValueIsEmpty(string value)
    {
        using var config = CreateConfig(BodyModes.RawText);
        config.RequestBody = "{{message}}";
        var variables = new Dictionary<string, string> { ["message"] = value };
        var snippets = ProjectHttpDocumentFormatter.BuildSnippets("POST", "/orders", "https://qa.test", config, variables);
        var doc = ProjectHttpDocumentFormatter.BuildDocumentRequest("POST", "/orders", "https://qa.test", config, variables);
        Assert.True(doc.HasBody);
        Assert.Contains("text/plain; charset=utf-8", snippets.Curl);
        Assert.Contains($"--data-raw \"{value}\"", snippets.Curl);
        Assert.Contains($"--body-data=\"{value}\"", snippets.Wget);
        Assert.Contains($"-Body \"{value}\"", snippets.PowerShell);
        Assert.Contains($"new StringContent(\"{value}\"", snippets.CSharp);
    }

    [Theory]
    [InlineData("", null, "X-Note;", "")]
    [InlineData("ok", null, "X-Note: ok", "ok")]
    [InlineData("", "second", "X-Note: , second", ", second")]
    public void Curl_ShouldPreserveEmptyAndRepeatedHeadersAcrossAllSources(
        string first, string? second, string header, string value)
    {
        using var config = CreateConfig(BodyModes.None);
        config.Headers.Add(new() { Name = "X-Note", Value = first });
        config.Headers.Add(new() { Name = "X-Off", Value = "", IsEnabled = false });
        if (second is not null) config.Headers.Add(new() { Name = "x-note", Value = second });
        const string url = "https://qa.test/orders";
        var actual = new ActualRequestSnapshotDto { Method = "GET", Url = url, Headers = [new() { Name = "X-Note", Value = first }] };
        if (second is not null) actual.Headers.Add(new() { Name = "x-note", Value = second });
        foreach (var cmd in new[]
        {
            ProjectHttpDocumentFormatter.BuildCurlSnippet("GET", url, "", config),
            ProjectHttpDocumentFormatter.BuildDocumentRequest("GET", url, "", config).Curl,
            ProjectHttpDocumentFormatter.BuildActualCurlSnippet(actual, BodyModes.None, out _)
        })
        {
            Assert.Contains($"--header \"{header}\"", cmd);
            Assert.DoesNotContain("X-Off", cmd);
            var row = Assert.Single(CurlPasteParser.Parse(cmd).Snapshot.Headers);
            Assert.Equal("X-Note", row.Name);
            Assert.Equal(value, row.Value);
            Assert.True(row.IsEnabled);
        }
        Assert.Throws<FormatException>(() => CurlPasteParser.Parse($"curl -H 'X-Note:' {url}"));
    }

    [Theory]
    [InlineData("window=[1-3]")]
    [InlineData("window=%5B1-3%5D")]
    [InlineData("tag[]=a&tag[]=b")]
    [InlineData("scope={one,two}")]
    public void Curl_ShouldReplayOneLiteralUrlAndAllowPastingItBack(string query)
    {
        using var config = CreateConfig(BodyModes.RawJson);
        config.RequestBody = """{"order":"F-90"}""";
        var url = "https://dev.test/reports?" + query;
        var document = ProjectHttpDocumentFormatter.BuildDocumentRequest("POST", url, "", config);
        var command = ProjectHttpDocumentFormatter.BuildCurlSnippet("POST", url, "", config);
        var actual = ProjectHttpDocumentFormatter.BuildActualCurlSnippet(new()
        {
            Method = "POST", Url = url, HasBody = true, BodyText = config.RequestBody,
            Headers = [new() { Name = "Content-Type", Value = "application/json" }]
        }, BodyModes.RawJson, out _);
        foreach (var curl in new[] { command, document.Curl, actual })
        {
            Assert.Contains("--globoff", curl);
            var (parsed, _) = CurlPasteParser.Parse(curl);
            Assert.Equal(url, parsed.Url);
            Assert.Equal("POST", parsed.Method);
            Assert.Equal(config.RequestBody, parsed.BodyContent);
        }
    }

    [Fact]
    public void Spaces_ShouldBeEncodedOnlyOnceInExamplesAndRecordedCurl()
    {
        using var config = CreateConfig(BodyModes.None);
        const string prefix = "https://dev.test";
        const string path = "/order A/B%20C?name=first last&name=a+b&name=x%2By&flag&empty=&tag=%23#details";
        const string encoded = "/order%20A/B%20C?name=first%20last&name=a+b&name=x%2By&flag&empty=&tag=%23";
        var document = ProjectHttpDocumentFormatter.BuildDocumentRequest("GET", path, prefix, config);
        Assert.Equal(prefix + encoded, document.Url);
        Assert.Equal(["first last", "a b", "x+y", "", "", "#"], document.Query.Select(row => row.Value));
        var (curl, wget, ps, cs) = ProjectHttpDocumentFormatter.BuildSnippets("GET", path, prefix, config, new Dictionary<string, string>());
        var actual = ProjectHttpDocumentFormatter.BuildActualCurlSnippet(new() { Method = "GET", Url = prefix + path }, BodyModes.None, out _);
        foreach (var command in new[] { document.Curl, curl, wget, ps, cs, actual })
            Assert.Contains(prefix + encoded, command);
        Assert.Equal("未配置 BaseUrl " + encoded, ProjectHttpDocumentFormatter.BuildUrl(path, "", []));
    }

    [Theory]
    [InlineData("https")]
    [InlineData("ftp")]
    public void Examples_ShouldKeepCredentialsOutOfResolvedUrlAndDocumentTable(string scheme)
    {
        using var config = CreateConfig(BodyModes.None);
        config.QueryParameters.Add(new() { Name = "key", Value = "{{access_token}}" });
        config.QueryParameters.Add(new() { Name = "apiKey", Value = "{{alias}}" });
        var variables = new Dictionary<string, string>
        {
            ["service"] = $"{scheme}://user:private-pass@qa.test/a?%74oken=private-value",
            ["access_token"] = "private-token", ["alias"] = "private-key"
        };
        var document = ProjectHttpDocumentFormatter.BuildDocumentRequest("GET", "{{service}}", "https://dev.test", config, variables);
        Assert.Contains("@qa.test/a", document.Url);
        Assert.DoesNotContain("private", document.Curl);
        Assert.Equal(3, document.Query.Count);
        Assert.All(document.Query, row => Assert.Equal("CREDENTIAL", row.Value));
        Assert.DoesNotContain("private", ProjectHttpDocumentFormatter.BuildCurlSnippet("GET", "{{service}}", "", config, variables));
    }

    [Fact]
    public void ShellExamples_ShouldCombineRepeatedHeadersInInputOrderIgnoringCase()
    {
        using var config = CreateConfig(BodyModes.None);
        config.Headers.Add(new() { Name = "X-Tag", Value = "red" });
        config.Headers.Add(new() { Name = "x-tag", Value = "skip", IsEnabled = false });
        config.Headers.Add(new() { Name = "x-TAG", Value = "blue" });
        config.Headers.Add(new() { Name = "X-Empty", Value = "" });
        var wget = ProjectHttpDocumentFormatter.BuildWgetSnippet("POST", "/refund", "https://dev.test", config);
        Assert.Contains("--header=\"X-Tag: red, blue\"", wget);
        Assert.Contains("--header=\"X-Empty: \"", wget);
        Assert.Single(wget.Split('\n'), line => line.Contains("X-Tag", StringComparison.OrdinalIgnoreCase));
        var ps = ProjectHttpDocumentFormatter.BuildPowerShellSnippet("POST", "/refund", "https://dev.test", config);
        Assert.Contains("\"X-Tag\" = \"red, blue\"", ps);
        Assert.DoesNotContain("skip", ps);
        Assert.Single(ps.Split('\n'), line => line.Contains("X-Tag", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void BuildCSharpSnippet_ShouldApplyContentHeadersAfterContentCreation()
    {
        var config = CreateConfig(BodyModes.FormUrlEncoded, vm =>
        {
            vm.FormFields.Add(new RequestParameterItemViewModel { Name = "id", Value = "1" });
            vm.FormFields.Add(new RequestParameterItemViewModel { Name = "id", Value = "2" });
            vm.Headers.Add(new RequestParameterItemViewModel { Name = "Content-Type", Value = "application/custom; charset=utf-8" });
            vm.Headers.Add(new RequestParameterItemViewModel { Name = "Content-Language", Value = "zh-CN" });
        });
        var cs = ProjectHttpDocumentFormatter.BuildCSharpHttpClientSnippet("POST", "https://example.com", "", config);
        Assert.Contains("new(\"id\", \"1\")", cs);
        Assert.Contains("new(\"id\", \"2\")", cs);
        Assert.Contains("request.Content.Headers.Remove(\"Content-Type\")", cs);
        Assert.Contains("application/custom; charset=utf-8", cs);
        Assert.Contains("request.Content?.Headers.TryAddWithoutValidation(\"Content-Language\", \"zh-CN\")", cs);
        Assert.True(cs.IndexOf("request.Content =", StringComparison.Ordinal) < cs.IndexOf("Content-Language", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("  alpha  ", "++alpha++")]
    [InlineData("   ", "+++")]
    [InlineData("", "")]
    [InlineData("a+b", "a%2Bb")]
    [InlineData("@literal;type=x", "%40literal%3Btype%3Dx")]
    public void Curl_ShouldPreserveLiteralFormValues(string value, string encoded)
    {
        foreach (var mode in new[] { BodyModes.FormUrlEncoded, BodyModes.FormData })
        {
            using var config = CreateConfig(mode);
            config.FormFields.Add(new() { Name = "note", Value = value });
            var curl = ProjectHttpDocumentFormatter.BuildCurlSnippet("POST", "/submit", "", config);
            Assert.Contains(mode == BodyModes.FormData
                ? $"--form-string \"note={value}\"" : $"--data-raw \"note={encoded}\"", curl);
            Assert.Equal(curl, ProjectHttpDocumentFormatter.BuildDocumentRequest("POST", "/submit", "", config).Curl);
        }
    }

    [Fact]
    public void BuildCurlSnippet_FormDataWithFileField_ShouldUseFormUploadSyntax()
    {
        var configTab = CreateConfig(BodyModes.FormData, vm =>
        {
            vm.FormFields.Add(new RequestParameterItemViewModel { Name = "title", Value = "hello" });
            var fileField = new RequestParameterItemViewModel { Name = "file", FieldType = FormFieldTypes.File };
            fileField.Files.Add(new FormFieldFileViewModel { Path = @"C:\temp\a.txt", Name = "a.txt" });
            vm.FormFields.Add(fileField);
        });

        var curl = ProjectHttpDocumentFormatter.BuildCurlSnippet("POST", "/upload", "https://api.example.com", configTab);

        // 文件字段走 -F 上传口径（shell 双引号内反斜杠按既有口径翻倍）；含 -F 时不再输出误导性的 --data-raw 空值
        Assert.Contains("--form-string \"title=hello\"", curl);
        Assert.Contains("--form \"file=@C:\\\\temp\\\\a.txt\"", curl);
        Assert.DoesNotContain("--data-raw", curl);
    }

    [Fact]
    public void BuildCurlSnippet_BinaryMode_ShouldUseDataBinaryFileSyntax()
    {
        var configTab = CreateConfig(BodyModes.Binary, vm => vm.RequestBody = @"C:\temp\blob.bin");

        var curl = ProjectHttpDocumentFormatter.BuildCurlSnippet("POST", "/blob", "https://api.example.com", configTab);

        // 文件路径不得作为正文文本输出
        Assert.Contains("--data-binary \"@C:\\\\temp\\\\blob.bin\"", curl);
        Assert.DoesNotContain("--data-raw", curl);
    }

    [Fact]
    public void BuildCurlSnippet_FormUrlEncoded_ShouldKeepLegacyDataRaw()
    {
        var configTab = CreateConfig(BodyModes.FormUrlEncoded, vm =>
            vm.FormFields.Add(new RequestParameterItemViewModel { Name = "a", Value = "1" }));

        var curl = ProjectHttpDocumentFormatter.BuildCurlSnippet("POST", "/submit", "https://api.example.com", configTab);

        Assert.Contains("--data-raw \"a=1\"", curl);
    }

    [Theory]
    [InlineData(BodyModes.Binary, "application/octet-stream")]
    [InlineData(BodyModes.FormUrlEncoded, "application/x-www-form-urlencoded")]
    public void Examples_ShouldMatchBodyTypeAndRespectManualOverride(string mode, string defaultType)
    {
        using var config = CreateConfig(mode);
        config.RequestBody = "{{upload}}";
        config.FormFields.Add(new() { Name = "key name", Value = " + %20" });
        var variables = new Dictionary<string, string> { ["upload"] = "a[1].txt" };
        var commands = ProjectHttpDocumentFormatter.BuildSnippets("PUT", "/files", "", config, variables);
        foreach (var command in new[] { commands.Curl, commands.PowerShell, commands.Wget })
        {
            Assert.Contains(defaultType, command);
            Assert.Contains(mode == BodyModes.Binary ? "a[1].txt" : "key+name=+%2B+%2520", command);
        }
        if (mode == BodyModes.Binary)
        {
            Assert.Contains("a[1].txt", commands.CSharp);
            Assert.Contains("二进制文件路径 缺少变量 upload", Assert.Throws<InvalidOperationException>(() =>
                ProjectHttpDocumentFormatter.BuildSnippets("PUT", "/files", "", config, new Dictionary<string, string>())).Message);
        }

        config.Headers.Add(new() { Name = "content-type", Value = "application/custom" });
        commands = ProjectHttpDocumentFormatter.BuildSnippets("PUT", "/files", "", config, variables);
        foreach (var command in new[] { commands.Curl, commands.PowerShell, commands.Wget, commands.CSharp })
        {
            Assert.Contains("application/custom", command);
            Assert.DoesNotContain(defaultType, command);
        }
    }

    [Fact]
    public void PowerShell_ShouldKeepSmartQuotesAndSuppressDefaultFormTypeForEmptyPost()
    {
        using var config = CreateConfig(BodyModes.RawText);
        string Script() => ProjectHttpDocumentFormatter.BuildPowerShellSnippet("POST", "/test", "", config);
        Assert.Contains("-ContentType \"\"", Script());
        config.RequestBody = "“中文”";
        Assert.Contains("-Body \"`“中文`”\"", Script());
        Assert.DoesNotContain("-ContentType \"\"", Script());
    }

    [Fact]
    public void BuildWgetSnippet_FormDataWithFiles_ShouldEmitReadableHintInsteadOfBrokenCommand()
    {
        var configTab = CreateConfig(BodyModes.FormData, vm =>
        {
            var fileField = new RequestParameterItemViewModel { Name = "file", FieldType = FormFieldTypes.File };
            fileField.Files.Add(new FormFieldFileViewModel { Path = @"C:\a.txt", Name = "a.txt" });
            vm.FormFields.Add(fileField);
        });

        var wget = ProjectHttpDocumentFormatter.BuildWgetSnippet("POST", "/upload", "https://api.example.com", configTab);

        // wget 无 multipart 能力，给可读提示而非看似可用实则错误的命令
        Assert.Contains("multipart/form-data", wget);
        Assert.DoesNotContain("--method", wget);
        Assert.DoesNotContain("/upload", wget);
    }

    [Fact]
    public void BuildWgetSnippet_BinaryMode_ShouldUseBodyFile()
    {
        var configTab = CreateConfig(BodyModes.Binary, vm => vm.RequestBody = @"C:\temp\blob.bin");

        var wget = ProjectHttpDocumentFormatter.BuildWgetSnippet("POST", "/blob", "https://api.example.com", configTab);

        Assert.Contains("--body-file=\"C:\\\\temp\\\\blob.bin\"", wget);
    }

    [Fact]
    public void BuildPowerShellSnippet_FormDataWithFileField_ShouldUseLiteralPathAndDisposeStream()
    {
        var configTab = CreateConfig(BodyModes.FormData, vm =>
        {
            var fileField = new RequestParameterItemViewModel { Name = "file", FieldType = FormFieldTypes.File };
            fileField.Files.Add(new FormFieldFileViewModel { Path = @"C:\temp\a.txt", Name = "a.txt" });
            vm.FormFields.Add(fileField);
        });

        var ps = ProjectHttpDocumentFormatter.BuildPowerShellSnippet("POST", "/upload", "https://api.example.com", configTab);

        // PowerShell 转义不翻倍反斜杠，路径保持原样
        Assert.Contains("-Body $form", ps);
        Assert.Contains("Get-Item -LiteralPath \"C:\\temp\\a.txt\" -ErrorAction Stop", ps);
        Assert.Contains("$form.Add($part, \"file\", \"a.txt\")", ps);
        Assert.Contains("application/octet-stream", ps);
        Assert.Contains("finally", ps);
        Assert.Contains("$form.Dispose()", ps);
    }

    [Fact]
    public void BuildPowerShellSnippet_ShouldPreserveInterleavedFormValuesAndFilesInOrder()
    {
        var config = CreateConfig(BodyModes.FormData, vm =>
        {
            vm.FormFields.Add(new() { Name = "note", Value = "  alpha  " });
            vm.FormFields.Add(new() { Name = "note", Value = "skip", IsEnabled = false });
            vm.FormFields.Add(new() { Name = "Note", Value = "case" });
            vm.FormFields.Add(new() { Name = "note", Value = "  beta  " });
            var field = new RequestParameterItemViewModel { Name = "upload", FieldType = FormFieldTypes.File };
            field.Files.Add(new() { Name = "a.txt", Path = @"C:\[a].txt" });
            field.Files.Add(new() { Name = "b.txt", Path = @"C:\b.txt" });
            vm.FormFields.Add(field);
        });

        var ps = ProjectHttpDocumentFormatter.BuildPowerShellSnippet("POST", "/refund", "https://example.test", config);

        Assert.DoesNotContain("skip", ps);
        var parts = ps.Split('\n').Where(line => line.Contains("$form.Add(")).Select(line => line.Trim());
        Assert.Equal([
            "$form.Add([System.Net.Http.StringContent]::new(\"  alpha  \"), \"note\")",
            "$form.Add([System.Net.Http.StringContent]::new(\"case\"), \"Note\")",
            "$form.Add([System.Net.Http.StringContent]::new(\"  beta  \"), \"note\")",
            "$form.Add($part, \"upload\", \"a.txt\")",
            "$form.Add($part, \"upload\", \"b.txt\")"
        ], parts);
        Assert.Contains("Get-Item -LiteralPath \"C:\\[a].txt\"", ps);
    }

    [Fact]
    public void BuildPowerShellSnippet_BinaryMode_ShouldUseInFile()
    {
        var configTab = CreateConfig(BodyModes.Binary, vm => vm.RequestBody = @"C:\temp\blob.bin");

        var ps = ProjectHttpDocumentFormatter.BuildPowerShellSnippet("POST", "/blob", "https://api.example.com", configTab);

        Assert.Contains("-InFile ([WildcardPattern]::Escape(\"C:\\temp\\blob.bin\"))", ps);
        Assert.Contains("application/octet-stream", ps);
    }

    [Fact]
    public void BuildCSharpSnippet_FormDataWithFileField_ShouldUseStreamContentWithFilename()
    {
        var configTab = CreateConfig(BodyModes.FormData, vm =>
        {
            var fileField = new RequestParameterItemViewModel { Name = "file", FieldType = FormFieldTypes.File };
            fileField.Files.Add(new FormFieldFileViewModel { Path = @"C:\temp\a.txt", Name = "a.txt" });
            vm.FormFields.Add(fileField);
        });

        var csharp = ProjectHttpDocumentFormatter.BuildCSharpHttpClientSnippet("POST", "/upload", "https://api.example.com", configTab);

        Assert.Contains("ContentType = new(\"application/octet-stream\")", csharp);
        // 三参 Add 写入 filename（反斜杠在普通字符串里翻倍转义）；不得把文件字段当空文本发送
        Assert.True(csharp.Contains("File.OpenRead(\"C:\\\\temp\\\\a.txt\")"), $"ACTUAL={csharp}");
        Assert.True(csharp.Contains(", \"file\", \"a.txt\");"), $"ACTUAL2={csharp}");
        Assert.DoesNotContain("StringContent(\"\"), \"file\"", csharp);
    }

    [Fact]
    public void BuildCSharpSnippet_BinaryMode_ShouldUseStreamContent()
    {
        var configTab = CreateConfig(BodyModes.Binary, vm => vm.RequestBody = @"C:\temp\blob.bin");

        var csharp = ProjectHttpDocumentFormatter.BuildCSharpHttpClientSnippet("POST", "/blob", "https://api.example.com", configTab);

        Assert.Contains("new StreamContent(File.OpenRead(\"C:\\\\temp\\\\blob.bin\"))", csharp);
    }

    [Fact]
    public void ResolveBodyContent_BinaryMode_ShouldReturnEmptyInsteadOfFilePath()
    {
        var configTab = CreateConfig(BodyModes.Binary, vm => vm.RequestBody = @"C:\temp\blob.bin");

        // 文件路径不是正文文本，混进 --data-raw/-Body 会生成错误代码
        Assert.Equal(string.Empty, ProjectHttpDocumentFormatter.ResolveBodyContent(configTab));
    }
}
