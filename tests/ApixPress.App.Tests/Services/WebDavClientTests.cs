using ApixPress.App.Services.Implementations;

namespace ApixPress.App.Tests.Services;

/// <summary>WebDAV 协议层纯函数测试（DES-T145）：地址规范化、URL 拼接、multistatus 解析与命名过滤前置信息。</summary>
public sealed class WebDavClientTests
{
    [Theory]
    [InlineData("https://dav.jianguoyun.com/dav", "https://dav.jianguoyun.com/dav/")]
    [InlineData("dav.jianguoyun.com/dav/", "https://dav.jianguoyun.com/dav/")]
    [InlineData("  http://host:8080/dav  ", "http://host:8080/dav/")]
    public void NormalizeBaseUrl_ShouldAddSchemeAndTrailingSlash(string input, string expected)
    {
        Assert.Equal(expected, WebDavClient.NormalizeBaseUrl(input));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a url at all !!")]
    public void NormalizeBaseUrl_Invalid_ShouldReturnNull(string? input)
    {
        Assert.Null(WebDavClient.NormalizeBaseUrl(input));
    }

    [Fact]
    public void CombineUrl_ShouldEscapeSegmentsAndAppendSlashes()
    {
        var combined = WebDavClient.CombineUrl("https://dav.test/dav/", "ApixPress", "apixpress-20261211-120000.ape");

        Assert.Equal("https://dav.test/dav/ApixPress/apixpress-20261211-120000.ape/", combined);
    }

    [Fact]
    public void ParseMultistatus_ShouldDecodeHrefSizeAndCollectionFlag()
    {
        const string xml = """
                           <?xml version="1.0" encoding="utf-8"?>
                           <d:multistatus xmlns:d="DAV:">
                             <d:response>
                               <d:href>/dav/ApixPress/</d:href>
                               <d:propstat>
                                 <d:prop><d:resourcetype><d:collection/></d:resourcetype></d:prop>
                                 <d:status>HTTP/1.1 200 OK</d:status>
                               </d:propstat>
                             </d:response>
                             <d:response>
                               <d:href>/dav/ApixPress/apixpress-20261210-213000.ape</d:href>
                               <d:propstat>
                                 <d:prop>
                                   <d:getcontentlength>1842177</d:getcontentlength>
                                   <d:getlastmodified>Wed, 10 Dec 2025 13:30:00 GMT</d:getlastmodified>
                                   <d:resourcetype/>
                                 </d:prop>
                                 <d:status>HTTP/1.1 200 OK</d:status>
                               </d:propstat>
                             </d:response>
                           </d:multistatus>
                           """;

        var entries = WebDavClient.ParseMultistatus(xml, "https://dav.test/dav/ApixPress/");

        Assert.Collection(entries,
            directory =>
            {
                Assert.Empty(directory.Name);
                Assert.True(directory.IsCollection);
            },
            file =>
            {
                Assert.Equal("apixpress-20261210-213000.ape", file.Name);
                Assert.False(file.IsCollection);
                Assert.Equal(1_842_177, file.SizeBytes);
                Assert.NotNull(file.LastModified);
            });
    }

    [Fact]
    public void ParseMultistatus_InvalidXml_ShouldThrowProtocolException()
    {
        Assert.Throws<WebDavProtocolException>(() => WebDavClient.ParseMultistatus("<broken", "https://dav.test/dav/ApixPress/"));
    }

    [Fact]
    public void DecodeHrefName_EncodedPath_ShouldUnescapeAndTrimSlashes()
    {
        var name = WebDavClient.DecodeHrefName("/dav/ApixPress/apixpress%202026.ape", "https://dav.test/dav/ApixPress/");

        Assert.Equal("apixpress 2026.ape", name);
    }

    [Fact]
    public void ParseNameTimestamp_ContractName_ShouldParseLocalTimestamp()
    {
        var timestamp = SyncService.ParseNameTimestamp("apixpress-20261210-213000.ape");

        Assert.Equal(new DateTime(2026, 12, 10, 21, 30, 0), timestamp);
        Assert.Null(SyncService.ParseNameTimestamp("readme.txt"));
    }
}
