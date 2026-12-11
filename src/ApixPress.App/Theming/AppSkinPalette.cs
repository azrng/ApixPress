using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;

namespace ApixPress.App.Theming;

internal sealed class AppSkinPalette
{
    private readonly Application _application;
    private readonly Dictionary<SolidColorBrush, Color> _originalColors = new();

    internal AppSkinPalette(Application application)
    {
        _application = application;
    }

    internal static event Action? Changed;

    internal void Apply(AppSkin skin, string accentId)
    {
        Dispatcher.UIThread.VerifyAccess();
        _application.RequestedThemeVariant = skin.Variant;

        if (skin.Id == AppSkins.ClassicId)
        {
            foreach (var (brush, color) in _originalColors)
                brush.Color = color;
        }
        else
        {
            ApplySurfaces(skin);
            ApplySemanticColors(skin);
        }

        var accent = Color.Parse((accentId, skin.IsLight) switch
        {
            ("teal", true) => "#0B645D",
            ("blue", true) => "#2459AD",
            ("purple", true) => "#69449D",
            ("teal", false) => "#44E7D4",
            ("blue", false) => "#4C9AF0",
            ("purple", false) => "#A797FF",
            _ => skin.Accent.ToString()
        });
        ApplyAccent(skin, accent);

        var resources = _application.Resources;
        resources["Radius.Appearance.Panel"] = new CornerRadius(skin.CornerRadius);
        resources["Radius.Appearance.Large"] = new CornerRadius(skin.CornerRadius + 4);
        resources["Shadow.Appearance.Panel"] = BoxShadows.Parse(skin.IsLight
            ? "0 5 18 0 #1A33271F"
            : "0 5 18 0 #300C0C10");
        resources["SystemChromeMediumColor"] = skin.Id == AppSkins.ClassicId
            ? Color.Parse("#232D37") : Mix(skin.Surface, skin.Foreground, 0.07);
        resources["SystemBaseLowColor"] = skin.Id == AppSkins.ClassicId
            ? Color.Parse("#394754") : Mix(skin.Surface, skin.Foreground, 0.22);
        Changed?.Invoke();
    }

    private void ApplySurfaces(AppSkin skin)
    {
        var subtle = Mix(skin.Surface, skin.Foreground, 0.055);
        var elevated = skin.IsLight ? skin.Surface : Mix(skin.Surface, skin.Foreground, 0.085);
        var border = Mix(skin.Surface, skin.Foreground, 0.23);
        var quietBorder = Mix(skin.Surface, skin.Foreground, 0.14);
        var strongBorder = Mix(skin.Surface, skin.Foreground, 0.43);
        Set(skin.Window, "Brush.Background.App");
        Set(skin.Chrome, "Brush.Background.Chrome");
        Set(skin.Surface, "Brush.Background.Surface");
        Set(subtle, "Brush.Background.Subtle", "Brush.Background.TableHeader");
        Set(elevated, "Brush.Background.Elevated", "ToolTipBackground");
        Set(skin.Editor, "Brush.Background.Input", "Brush.Background.CodeEditor");
        Set(Mix(skin.Surface, skin.Foreground, 0.1), "Brush.Background.Disabled");
        Set(border, "Brush.Border.Default", "Brush.Border.Table", "Brush.Border.CodeEditor");
        Set(quietBorder, "Brush.Border.Subtle", "Brush.Border.Chrome");
        Set(strongBorder, "Brush.Border.Strong", "ToolTipBorderBrush");
        Set(skin.Foreground, "Brush.Text.Primary", "ToolTipForeground", "Brush.Code.Plain");
        Set(skin.Secondary, "Brush.Text.Secondary", "Brush.Text.Tertiary", "Brush.Code.Punctuation",
            "Brush.StatusCode.3xx", "Brush.StatusCode.Error", "Brush.Method.Default");

        Set(Mix(skin.Surface, Color.Parse("#249C91"), 0.22), "Brush.Project.Avatar.Teal");
        Set(Mix(skin.Surface, Color.Parse("#E5A34C"), 0.23), "Brush.Project.Avatar.Amber");
        Set(Mix(skin.Surface, Color.Parse("#5A8DCF"), 0.27), "Brush.Project.Avatar.Blue");
        Set(Mix(skin.Surface, Color.Parse("#C16999"), 0.22), "Brush.Project.Avatar.Rose");
    }

    private void ApplySemanticColors(AppSkin skin)
    {
        var info = Color.Parse(skin.IsLight ? "#234F91" : "#93BCFF");
        var success = Color.Parse(skin.IsLight ? "#176747" : "#7BDFA8");
        var warning = Color.Parse(skin.IsLight ? "#8B4A12" : "#F2BF70");
        var error = Color.Parse(skin.IsLight ? "#A32A39" : "#FF8D94");
        Set(info, "Brush.Status.Info.Text", "Brush.Method.Put");
        Set(success, "Brush.Status.Success.Text", "Brush.Method.Get", "Brush.StatusCode.2xx");
        Set(warning, "Brush.Status.Warning.Text", "Brush.Method.Post", "Brush.StatusCode.4xx");
        Set(error, "Brush.Status.Error.Text", "Brush.Text.Danger", "Brush.Method.Delete", "Brush.StatusCode.5xx");
        Set(Mix(skin.Surface, info, 0.12), "Brush.Status.Info.Background");
        Set(Mix(skin.Surface, success, 0.12), "Brush.Status.Success.Background");
        Set(Mix(skin.Surface, warning, 0.12), "Brush.Status.Warning.Background");
        Set(Mix(skin.Surface, error, 0.12), "Brush.Status.Error.Background", "Brush.Status.Error.Subtle.Background");
        Set(Mix(skin.Surface, error, 0.45), "Brush.Border.Danger.Subtle");
        Set(error, "Brush.Border.Danger");
        Set(Color.Parse(skin.Id == "rose-pink" ? "#6F3A81" : skin.IsLight ? "#24509B" : "#BDB0FB"), "Brush.Code.Key");
        Set(success, "Brush.Code.String");
        Set(warning, "Brush.Code.Number");
    }

    private void ApplyAccent(AppSkin skin, Color accent)
    {
        var useOriginal = skin.Id == AppSkins.ClassicId && accent == skin.Accent;
        var hover = useOriginal ? Color.Parse("#6BF0E2") :
            Mix(accent, skin.IsLight ? Colors.Black : Colors.White, 0.14);
        var strong = useOriginal ? Color.Parse("#22C7B8") : Mix(accent, Colors.Black, 0.14);
        var onAccent = accent == skin.Accent ? skin.OnAccent :
            Color.Parse(skin.IsLight ? "#FFFFFF" : "#101523");
        Set(accent, "Brush.Brand.Primary", "Brush.Text.Link", "Brush.Border.Focus", "Brush.Method.Patch");
        Set(hover, "Brush.Brand.Hover");
        Set(strong, "Brush.Brand.Primary.Strong");
        Set(onAccent, "Brush.Text.OnBrand");

        if (!useOriginal)
        {
            var subtle = Mix(skin.Surface, accent, 0.14);
            Set(subtle, "Brush.Background.Selected", "Brush.Brand.Subtle.Background");
            Set(accent, "Brush.Selection.Primary", "Brush.Brand.Subtle.Text");
            Set(hover, "Brush.Selection.Hover");
            Set(skin.Foreground, "Brush.Selection.Text");
            Set(Mix(skin.Surface, accent, 0.56), "Brush.Selection.Border", "Brush.Brand.Subtle.Border");
            Set(Color.FromArgb(65, accent.R, accent.G, accent.B), "Brush.Focus.Ring");
        }

        var resources = _application.Resources;
        if (resources.TryGetResource("Brush.Brand.Gradient", skin.Variant, out var resource)
            && resource is LinearGradientBrush gradient)
        {
            gradient.GradientStops[0].Color = accent;
            gradient.GradientStops[1].Color = strong;
        }
        resources["SystemAccentColor"] = accent;
        resources["Shadow.Focus.Ring"] = BoxShadows.Parse($"0 0 0 3 #3D{accent.R:X2}{accent.G:X2}{accent.B:X2}");
    }

    private void Set(Color color, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (!_application.Resources.TryGetResource(key, _application.ActualThemeVariant, out var resource)
                || resource is not SolidColorBrush brush)
                continue;

            _originalColors.TryAdd(brush, brush.Color);
            if (brush.Color != color)
                brush.Color = color;
        }
    }

    private static Color Mix(Color background, Color tint, double amount)
    {
        byte Blend(byte first, byte second) => (byte)Math.Round(first + (second - first) * amount);
        return Color.FromRgb(Blend(background.R, tint.R), Blend(background.G, tint.G), Blend(background.B, tint.B));
    }
}
