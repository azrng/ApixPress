using ApixPress.App.Views.Controls;

namespace ApixPress.App.Tests.Views;

public sealed class JsonFoldingStrategyTests
{
    [Theory]
    [InlineData("{\"a\":1}", true)]
    [InlineData("[1,2,3]", true)]
    [InlineData("  {\n  \"a\": 1\n}", true)]
    [InlineData("<root><a>1</a></root>", false)]
    [InlineData("plain text", false)]
    [InlineData("", false)]
    public void LooksLikeJson_ShouldDetectJsonByFirstSignificantCharacter(string text, bool expected)
    {
        Assert.Equal(expected, JsonFoldingStrategy.LooksLikeJson(text));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public void CreateFoldings_ShouldFoldMultiLineObjectsAndArrays(string lineBreak)
    {
        var text = "{\n  \"list\": [\n    1,\n    2\n  ],\n  \"ok\": true\n}".Replace("\n", lineBreak);

        var foldings = JsonFoldingStrategy.CreateFoldings(text);

        // 根对象 + list 数组各一个折叠（跨行才折叠）
        Assert.Equal(2, foldings.Count);
        Assert.Equal(0, foldings[0].StartOffset);
        Assert.False(foldings[0].DefaultClosed);
        Assert.Equal(text.IndexOf('['), foldings[1].StartOffset);
    }

    [Fact]
    public void CreateFoldings_ShouldSkipSingleLineBraces()
    {
        var foldings = JsonFoldingStrategy.CreateFoldings("{\n  \"a\": { \"b\": 1 },\n  \"c\": 2\n}");

        // 内层单行对象不生成折叠，仅根对象跨行
        Assert.Single(foldings);
        Assert.Equal(0, foldings[0].StartOffset);
    }

    [Fact]
    public void CreateFoldings_ShouldIgnoreBracesInsideStrings()
    {
        var foldings = JsonFoldingStrategy.CreateFoldings("{\n  \"tpl\": \"a{b[1]}c\",\n  \"esc\": \"x\\\"y\",\n  \"n\": 1\n}");

        // 字符串内的 { [ } ] 与转义引号不参与配对，仅根对象折叠
        Assert.Single(foldings);
    }

    [Fact]
    public void CreateFoldings_ShouldReturnEmpty_ForXmlOrPlainText()
    {
        Assert.Empty(JsonFoldingStrategy.CreateFoldings("<root>\n  <a>1</a>\n</root>"));
        Assert.Empty(JsonFoldingStrategy.CreateFoldings("hello\nworld"));
    }

    [Fact]
    public void CreateFoldings_ShouldSortByStartOffset_ForNestedStructures()
    {
        var offsets = JsonFoldingStrategy.CreateFoldings("[\n  {\"a\": 1},\n  {\"b\": {\"c\": 2}}\n]")
            .Select(folding => folding.StartOffset)
            .ToArray();

        Assert.Equal(offsets.OrderBy(offset => offset), offsets);
    }
}
