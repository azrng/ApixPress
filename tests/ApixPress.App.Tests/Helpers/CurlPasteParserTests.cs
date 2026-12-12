using System.Text.Json;
using ApixPress.App.Helpers;
using ApixPress.App.Models.DTOs;

namespace ApixPress.App.Tests.Helpers;

public class CurlPasteParserTests
{
    [Fact]
    public void Parse_ShouldRestoreChatExample()
    {
        const string example = """
            curl --location --request POST 'http\://127.0.0.1/groups' \\\
            \--header 'User-Agent: {{User-Agent}}' \\\
            \--header 'X-Auth-Token: {{token}}' \\\
            \--header 'Content-Type: application/json' \\\
            \--data-raw '{\
            &#x20;   "name": "测试vip组织",\
            &#x20;   "login": "azrng",\
            &#x20;   "description": "测试"\
            }'
            """;

        var (request, followRedirects) = CurlPasteParser.Parse(example);

        Assert.True(followRedirects);
        Assert.Equal("POST", request.Method);
        Assert.Equal("http://127.0.0.1/groups", request.Url);
        Assert.Equal(BodyModes.RawJson, request.BodyMode);
        Assert.Equal(new[] { "{{User-Agent}}", "{{token}}", "application/json" }, request.Headers.Select(header => header.Value));
        using var json = JsonDocument.Parse(request.BodyContent);
        Assert.Equal("测试vip组织", json.RootElement.GetProperty("name").GetString());
        Assert.Equal("azrng", json.RootElement.GetProperty("login").GetString());
        Assert.Equal("测试", json.RootElement.GetProperty("description").GetString());
    }

    [Fact]
    public void Parse_ShouldKeepUrlHeaderOrderAndQuotedEscapes()
    {
        const string command = """
            curl.exe --url='https://example.test/api?q=1&q=x+y&missing' \
            -H 'X-Tag: a:b' -H 'X-Tag: {{token}}' -H 'Content-Type: application/json; charset=utf-8' \
            --data-raw '{"path":"C:\\tmp\\new","literal":"&#x20;","amount":"$1"}'
            """;

        var (request, followRedirects) = CurlPasteParser.Parse(command.Replace("\n", "\r\n"));

        Assert.False(followRedirects);
        Assert.Equal("POST", request.Method);
        Assert.Equal("https://example.test/api?q=1&q=x+y&missing", request.Url);
        Assert.Equal(new[] { "X-Tag", "X-Tag", "Content-Type" }, request.Headers.Select(header => header.Name));
        Assert.Equal(new[] { "a:b", "{{token}}" }, request.Headers.Take(2).Select(header => header.Value));
        Assert.Equal("""{"path":"C:\\tmp\\new","literal":"&#x20;","amount":"$1"}""", request.BodyContent);
    }

    [Theory]
    [InlineData("curl https://example.test -d @file.json", "文件")]
    [InlineData("curl https://example.test --next https://example.test/next", "--next")]
    [InlineData("curl https://example.test https://example.test/next", "一条")]
    [InlineData("curl -H 'X-Test: here", "引号")]
    [InlineData("curl -X POST", "地址")]
    public void Parse_ShouldRejectIncompleteOrUnsupportedCommands(string command, string message)
    {
        var error = Assert.Throws<FormatException>(() => CurlPasteParser.Parse(command));
        Assert.Contains(message, error.Message);
    }
}
