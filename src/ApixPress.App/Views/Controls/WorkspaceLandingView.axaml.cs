using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace ApixPress.App.Views.Controls;

public partial class WorkspaceLandingView : UserControl
{
    private const double IllustrationLayoutMinWidth = 720;
    private static readonly Lazy<Bitmap> RequestFlowBitmap = new(() =>
    {
        using var stream = AssetLoader.Open(new Uri("avares://ApixPress/Assets/WorkspaceRequestFlow.png"));
        return Bitmap.DecodeToWidth(stream, 640, BitmapInterpolationMode.HighQuality);
    });

    public static Bitmap RequestFlowIllustration => RequestFlowBitmap.Value;

    public WorkspaceLandingView()
    {
        InitializeComponent();
        SizeChanged += (_, change) => Classes.Set("WorkspaceLandingWide", change.NewSize.Width >= IllustrationLayoutMinWidth);
    }
}
