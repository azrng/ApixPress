using Avalonia.Media;
using Avalonia.Styling;

namespace ApixPress.App.Theming;

public sealed class AppSkin
{
    internal AppSkin(string id, string name, bool light, string window, string chrome, string surface,
        string editor, string foreground, string secondary, string accent, string onAccent, double cornerRadius)
    {
        Id = id;
        Name = name;
        IsLight = light;
        Window = Color.Parse(window);
        Chrome = Color.Parse(chrome);
        Surface = Color.Parse(surface);
        Editor = Color.Parse(editor);
        Foreground = Color.Parse(foreground);
        Secondary = Color.Parse(secondary);
        Accent = Color.Parse(accent);
        OnAccent = Color.Parse(onAccent);
        CornerRadius = cornerRadius;
    }

    public string Id { get; }
    public string Name { get; }
    public IBrush PreviewWindow => new SolidColorBrush(Window);
    public IBrush PreviewSidebar => new SolidColorBrush(Chrome);
    public IBrush PreviewEditor => new SolidColorBrush(Editor);
    public IBrush PreviewText => new SolidColorBrush(Secondary);
    public IBrush PreviewAccent => new SolidColorBrush(Accent);

    internal bool IsLight { get; }
    internal ThemeVariant Variant => IsLight ? ThemeVariant.Light : ThemeVariant.Dark;
    internal Color Window { get; }
    internal Color Chrome { get; }
    internal Color Surface { get; }
    internal Color Editor { get; }
    internal Color Foreground { get; }
    internal Color Secondary { get; }
    internal Color Accent { get; }
    internal Color OnAccent { get; }
    internal double CornerRadius { get; }
}
