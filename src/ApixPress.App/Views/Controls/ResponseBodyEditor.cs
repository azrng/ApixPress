using System.Diagnostics;
using System.Xml;
using ApixPress.App.Helpers;
using ApixPress.App.Theming;
using ApixPress.App.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Folding;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Highlighting.Xshd;

namespace ApixPress.App.Views.Controls;

/// <summary>
/// 响应 Body 只读查看器：基于 AvaloniaEdit 只做可视区排版，大正文（界面截断上限 256K 字符）不再整页构建 Run 阻塞 UI 线程。
/// JSON 语法高亮来自内嵌 Json.xshd；颜色与字体在挂树时从 Colors.axaml / Fonts.axaml 的 token 解析，不脱离设计 token 管线。
/// 换肤后只更新显示用的颜色，保留文档、折叠和滚动状态。
/// </summary>
public class ResponseBodyEditor : TextEditor
{
    // 下标一一对应：xshd 中的命名颜色 <-> 资源 token
    private static readonly string[] HighlightColorNames =
    [
        "JsonKey",
        "JsonString",
        "JsonNumber",
        "JsonPunctuation"
    ];

    private static readonly string[] HighlightResourceKeys =
    [
        "Brush.Code.Key",
        "Brush.Code.String",
        "Brush.Code.Number",
        "Brush.Code.Punctuation"
    ];

    private const string PlainForegroundKey = "Brush.Code.Plain";
    private const string MonospaceFontKey = "Font.Monospace";
    private const string BodyFontSizeKey = "Font.Size.BodySmall";

    /// <summary>
    /// 展示文本绑定入口：AvaloniaEdit 12 的 TextEditor.Text 是普通 CLR 属性不可绑定，
    /// 这里注册 StyledProperty 并转发到当前文档（有意遮蔽基类同名属性，故用 new）。
    /// </summary>
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<ResponseBodyEditor, string?>(nameof(Text));

    public new string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    // 子类必须回退到基类的样式键，才能命中 AvaloniaEdit 主题的 ControlTheme；
    // 否则查不到模板，TextView 保持 0 尺寸，Body 区整体空白
    protected override Type StyleKeyOverride => typeof(TextEditor);

    public ResponseBodyEditor()
    {
        IsReadOnly = true;
        ShowLineNumbers = true;
        WordWrap = false;
        // 关闭 AvaloniaEdit 内置超链接渲染：URL 会被染成硬编码深蓝+下划线，与 JSON 字符串色冲突；
        // 且响应查看器是只读展示，链接点击行为无意义（T123 用户反馈）
        Options.EnableHyperlinks = false;
        Options.EnableEmailHyperlinks = false;
        Background = Brushes.Transparent;
        BorderThickness = new Thickness(0);
        SyntaxHighlighting = LoadJsonHighlighting();
        TextArea.TextView.LineTransformers.Add(new ResponseSearchHighlighter(this));
        AttachedToVisualTree += (_, _) => QueueViewportRestore();
    }

    private const int InlineFoldingLimit = 16 * 1024;

    private FoldingManager? _foldingManager;
    private CancellationTokenSource? _foldingCancellation;
    private string? _cachedFoldingText;
    private IReadOnlyList<NewFolding>? _cachedFoldings;
    private bool _searchHighlightQueued;
    private bool _navigateOnSearchHighlight;
    private ScrollViewer? _bodyScrollViewer;
    private bool _viewportRestorePending;
    private bool _restoredTopLine;

    /// <summary>是否启用 JSON 折叠边栏；可编辑子类（请求 Body 编辑器）关闭，避免折叠与输入互相干扰。</summary>
    protected virtual bool EnableFolding => true;

    public static readonly StyledProperty<ResponseBodyViewState?> BodyViewStateProperty =
        AvaloniaProperty.Register<ResponseBodyEditor, ResponseBodyViewState?>(nameof(BodyViewState));

    public ResponseBodyViewState? BodyViewState
    {
        get => GetValue(BodyViewStateProperty);
        set => SetValue(BodyViewStateProperty, value);
    }

    public static readonly StyledProperty<IReadOnlyList<int>> SearchMatchOffsetsProperty =
        AvaloniaProperty.Register<ResponseBodyEditor, IReadOnlyList<int>>(nameof(SearchMatchOffsets), Array.Empty<int>());

    public IReadOnlyList<int> SearchMatchOffsets
    {
        get => GetValue(SearchMatchOffsetsProperty);
        set => SetValue(SearchMatchOffsetsProperty, value);
    }

    public static readonly StyledProperty<int> SearchMatchLengthProperty =
        AvaloniaProperty.Register<ResponseBodyEditor, int>(nameof(SearchMatchLength));

    public int SearchMatchLength
    {
        get => GetValue(SearchMatchLengthProperty);
        set => SetValue(SearchMatchLengthProperty, value);
    }

    public static readonly StyledProperty<int> CurrentSearchMatchOffsetProperty =
        AvaloniaProperty.Register<ResponseBodyEditor, int>(nameof(CurrentSearchMatchOffset), -1);

    public int CurrentSearchMatchOffset
    {
        get => GetValue(CurrentSearchMatchOffsetProperty);
        set => SetValue(CurrentSearchMatchOffsetProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BodyViewStateProperty)
        {
            QueueViewportRestore();
            SetCurrentValue(TextProperty, BodyViewState?.Text);
            Select(0, 0);
            QueueSearchHighlight();
            return;
        }

        if (change.Property == IsVisibleProperty && IsVisible)
        {
            QueueViewportRestore();
        }

        if (change.Property == TextProperty)
        {
            var text = change.NewValue as string ?? string.Empty;
            if (!string.Equals(Document.Text, text, StringComparison.Ordinal))
            {
                CancellationTokenSourceHelper.CancelAndDispose(ref _foldingCancellation);
                UninstallFolding();
                Document.Text = text;
                UpdateFolding(text);
            }
        }

        if ((change.Property == TextProperty && CurrentSearchMatchOffset >= 0) || change.Property == SearchMatchOffsetsProperty
            || change.Property == SearchMatchLengthProperty || change.Property == CurrentSearchMatchOffsetProperty)
        {
            QueueSearchHighlight();
        }
    }

    private void QueueSearchHighlight()
    {
        if (!((ILogical)this).IsAttachedToLogicalTree)
        {
            RefreshSearchHighlight(navigate: !_viewportRestorePending);
            return;
        }

        if (_searchHighlightQueued) return;

        // 同一次查找会更新偏移、长度和当前结果，合并为一次重绘和定位。
        _searchHighlightQueued = true;
        _navigateOnSearchHighlight = !_viewportRestorePending;
        Dispatcher.UIThread.Post(() =>
        {
            _searchHighlightQueued = false;
            if (((ILogical)this).IsAttachedToLogicalTree)
            {
                RefreshSearchHighlight(_navigateOnSearchHighlight);
            }
        }, DispatcherPriority.Background);
    }

    private void RefreshSearchHighlight(bool navigate)
    {
        TextArea.TextView.Redraw();
        var offset = CurrentSearchMatchOffset;
        var length = SearchMatchLength;
        if (offset < 0 || length <= 0 || offset > Document.TextLength - length) return;

        if (navigate && _foldingManager is { } manager)
        {
            foreach (var folding in manager.GetFoldingsContaining(offset))
            {
                if (offset < folding.EndOffset) folding.IsFolded = false;
            }
        }

        Select(offset, length);
        if (navigate) ScrollToLine(Document.GetLineByOffset(offset).LineNumber);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        if (_bodyScrollViewer is not null) _bodyScrollViewer.ScrollChanged -= OnBodyScrollChanged;

        base.OnApplyTemplate(e);
        _bodyScrollViewer = e.NameScope.Find<ScrollViewer>("PART_ScrollViewer");
        if (_bodyScrollViewer is not null) _bodyScrollViewer.ScrollChanged += OnBodyScrollChanged;
        QueueViewportRestore();
    }

    private void QueueViewportRestore()
    {
        if (BodyViewState is null) return;

        _navigateOnSearchHighlight = false;
        _restoredTopLine = false;
        if (!_viewportRestorePending)
        {
            _viewportRestorePending = true;
            LayoutUpdated += RestoreBodyViewport;
        }

        InvalidateMeasure();
    }

    private void RestoreBodyViewport(object? sender, EventArgs e)
    {
        if (BodyViewState is not { } state)
        {
            _viewportRestorePending = false;
            LayoutUpdated -= RestoreBodyViewport;
            return;
        }

        if (!IsEffectivelyVisible || _bodyScrollViewer is not { Viewport.Height: > 0 } scrollViewer) return;

        var (topLine, offsetInLine, horizontalOffset) = state.Viewport;
        if (!_restoredTopLine)
        {
            _restoredTopLine = true;
            var top = TextArea.TextView.GetVisualTopByDocumentLine(topLine) + offsetInLine;
            var y = Math.Min(top, Math.Max(0, scrollViewer.Extent.Height - scrollViewer.Viewport.Height));
            if (Math.Abs(scrollViewer.Offset.Y - y) > 0.25)
            {
                // 水平范围由可见行决定，先定位目标行，待该行完成布局后再还原横向位置。
                scrollViewer.Offset = new Vector(0, y);
                return;
            }
        }

        _viewportRestorePending = false;
        LayoutUpdated -= RestoreBodyViewport;
        scrollViewer.Offset = new Vector(horizontalOffset, scrollViewer.Offset.Y);
    }

    private void OnBodyScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (_viewportRestorePending || !IsEffectivelyVisible || e.OffsetDelta == default
            || BodyViewState is not { } state || _bodyScrollViewer is not { Viewport.Height: > 0 }) return;

        var textView = TextArea.TextView;
        var topLine = textView.GetDocumentLineByVisualTop(textView.VerticalOffset).LineNumber;
        state.Viewport = (topLine, textView.VerticalOffset - textView.GetVisualTopByDocumentLine(topLine), textView.HorizontalOffset);
    }

    /// <summary>解析内嵌 xshd；颜色不带值，统一在挂入逻辑树后从 token 映射。</summary>
    private static IHighlightingDefinition LoadJsonHighlighting()
    {
        var resourceName = "ApixPress.App.Assets.Highlighting.Json.xshd";
        var stream = typeof(ResponseBodyEditor).Assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            throw new InvalidOperationException($"缺少内嵌资源 {resourceName}，JSON 高亮不可用。");
        }

        using var reader = XmlReader.Create(stream);
        return HighlightingLoader.Load(reader, HighlightingManager.Instance);
    }

    protected override void OnAttachedToLogicalTree(LogicalTreeAttachmentEventArgs e)
    {
        base.OnAttachedToLogicalTree(e);
        MapTokenBindings();
        AppSkinPalette.Changed += RefreshAppearance;
        UpdateFolding(Document.Text);
        if (CurrentSearchMatchOffset >= 0) QueueSearchHighlight();
    }

    private void RefreshAppearance()
    {
        MapTokenBindings();
        TextArea.TextView.Redraw();
    }

    protected override void OnDetachedFromLogicalTree(LogicalTreeAttachmentEventArgs e)
    {
        AppSkinPalette.Changed -= RefreshAppearance;
        // FoldingManager 与当前 TextArea/Document 绑定，卸树即拆（换文档前必须卸载的契约）
        CancellationTokenSourceHelper.CancelAndDispose(ref _foldingCancellation);
        UninstallFolding();
        base.OnDetachedFromLogicalTree(e);
    }

    private void UpdateFolding(string text)
    {
        if (!EnableFolding || !((ILogical)this).IsAttachedToLogicalTree) return;

        if (_cachedFoldings is { } cached && string.Equals(text, _cachedFoldingText, StringComparison.Ordinal))
        {
            ApplyFoldings(cached);
            return;
        }

        _cachedFoldingText = null;
        _cachedFoldings = null;
        if (text.Length <= InlineFoldingLimit)
        {
            CacheAndApplyFoldings(text, JsonFoldingStrategy.CreateFoldings(text));
            return;
        }

        var cancellationToken = CancellationTokenSourceHelper.Refresh(ref _foldingCancellation).Token;
        _ = PrepareFoldingsAsync(text, cancellationToken);
    }

    private async Task PrepareFoldingsAsync(string text, CancellationToken cancellationToken)
    {
        var foldStopwatch = Stopwatch.StartNew();
        try
        {
            var foldings = await Task.Run(() => JsonFoldingStrategy.CreateFoldings(text, cancellationToken), cancellationToken).ConfigureAwait(false);
            PerfLog.Log("响应·后台折叠扫描", foldStopwatch.ElapsedMilliseconds, $"{text.Length}chars {foldings.Count}段");
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!cancellationToken.IsCancellationRequested && ((ILogical)this).IsAttachedToLogicalTree)
                {
                    CacheAndApplyFoldings(text, foldings);
                }
            }, DispatcherPriority.Background, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private void CacheAndApplyFoldings(string text, IReadOnlyList<NewFolding> foldings)
    {
        _cachedFoldingText = text;
        _cachedFoldings = foldings;
        ApplyFoldings(foldings);
    }

    private void ApplyFoldings(IReadOnlyList<NewFolding> foldings)
    {
        if (foldings.Count == 0) return;

        _foldingManager ??= FoldingManager.Install(TextArea);
        _foldingManager.UpdateFoldings(foldings, -1);
    }

    private void UninstallFolding()
    {
        if (_foldingManager is null)
        {
            return;
        }

        FoldingManager.Uninstall(_foldingManager);
        _foldingManager = null;
    }

    private void MapTokenBindings()
    {
        var plainBrush = ResolveBrush(PlainForegroundKey);
        if (plainBrush is not null)
        {
            Foreground = plainBrush;
        }

        if (this.FindResource(MonospaceFontKey) is FontFamily fontFamily)
        {
            FontFamily = fontFamily;
        }

        if (this.FindResource(BodyFontSizeKey) is double fontSize)
        {
            FontSize = fontSize;
        }

        var definition = SyntaxHighlighting;
        if (definition is null)
        {
            return;
        }

        for (var index = 0; index < HighlightColorNames.Length; index++)
        {
            var brush = ResolveBrush(HighlightResourceKeys[index]);
            if (brush is null)
            {
                continue;
            }

            // AvaloniaEdit 12 的高亮色以 Color 为载体；token 均为纯色画刷，取色后映射
            definition.GetNamedColor(HighlightColorNames[index]).Foreground =
                new SimpleHighlightingBrush(brush.Color);
        }
    }

    private ISolidColorBrush? ResolveBrush(string resourceKey)
    {
        return this.FindResource(resourceKey) as ISolidColorBrush;
    }
}
