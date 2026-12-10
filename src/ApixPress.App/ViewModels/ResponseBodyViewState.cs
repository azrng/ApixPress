namespace ApixPress.App.ViewModels;

/// <summary>当前响应正文的文本与会话内阅读位置。</summary>
public sealed class ResponseBodyViewState
{
    public ResponseBodyViewState(string text)
    {
        Text = text;
    }

    public string Text { get; }

    internal (int TopLine, double OffsetInLine, double HorizontalOffset) Viewport { get; set; } = (1, 0, 0);
}
