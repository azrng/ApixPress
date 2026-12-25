using ApixPress.App.Helpers;
using ApixPress.App.ViewModels;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace ApixPress.App.Services.Implementations;

internal sealed class BackgroundImageStore
{
    internal const string PresetId = "preset:deepseek";
    private static readonly (BackgroundPresetOption Option, string FileName)[] PresetCatalog =
    [
        (new(PresetId, "DeepSeek · 深海"), "deepseek-workbench.png"),
        (new("preset:gpt", "GPT · 月光观星台"), "gpt-moonlit-observatory.webp"),
        (new("preset:claude", "Claude · 秋日书库"), "claude-autumn-archive.webp"),
        (new("preset:gemini", "Gemini · 极光观星台"), "gemini-aurora-observatory.webp"),
        (new("preset:doubao", "豆包 · 雪夜窗边"), "doubao-snowy-window.webp"),
        (new("preset:qwen", "通义千问 · 烟雨长廊"), "qwen-rain-pavilion.webp"),
        (new("preset:loopy", "Loopy · 粉色探头"), "loopy-pink-peek.png")
    ];

    internal static IReadOnlyList<BackgroundPresetOption> Presets { get; } =
        Array.AsReadOnly(PresetCatalog.Select(preset => preset.Option).ToArray());

    private const int MaximumBytes = 20 * 1024 * 1024;
    private const long MaximumPixels = 40_000_000;
    private readonly string _directory;

    internal BackgroundImageStore(string? directory = null)
    {
        _directory = directory ?? Path.Combine(AppStoragePaths.DefaultApplicationDataDirectory, "backgrounds");
    }

    internal async Task<string> ImportAsync(string path)
    {
        var info = new FileInfo(path);
        if (info.Length > MaximumBytes)
            throw new InvalidDataException("图片不能超过 20 MB。");

        var bytes = await File.ReadAllBytesAsync(path);
        if (bytes.Length > MaximumBytes)
            throw new InvalidDataException("图片不能超过 20 MB。");
        var (extension, _) = await Task.Run(() => Validate(bytes));
        Directory.CreateDirectory(_directory);
        var name = $"{Guid.NewGuid():N}{extension}";
        try { await File.WriteAllBytesAsync(Path.Combine(_directory, name), bytes); }
        catch
        {
            DeleteManaged(name);
            throw;
        }
        return name;
    }

    internal async Task<Bitmap> LoadAsync(string id)
    {
        byte[] bytes;
        if (PresetCatalog.FirstOrDefault(preset => preset.Option.Id == id).FileName is { } presetFileName)
        {
            using var stream = AssetLoader.Open(new Uri($"avares://ApixPress/Assets/Backgrounds/{presetFileName}"));
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer);
            bytes = buffer.ToArray();
        }
        else
        {
            if (!IsManagedName(id))
                throw new InvalidDataException("背景图片标识无效。");
            var path = Path.Combine(_directory, id);
            if (new FileInfo(path).Length > MaximumBytes)
                throw new InvalidDataException("图片不能超过 20 MB。");
            bytes = await File.ReadAllBytesAsync(path);
        }

        if (bytes.Length > MaximumBytes)
            throw new InvalidDataException("图片不能超过 20 MB。");
        return await Task.Run(() =>
        {
            var (_, targetWidth) = Validate(bytes);
            using var input = new MemoryStream(bytes, writable: false);
            return Bitmap.DecodeToWidth(input, targetWidth, BitmapInterpolationMode.HighQuality);
        });
    }

    internal void DeleteManaged(string id)
    {
        if (!IsManagedName(id)) return;
        try { File.Delete(Path.Combine(_directory, id)); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning("背景图片缓存清理失败。");
        }
    }

    private static bool IsManagedName(string id) =>
        Path.GetFileName(id) == id && id.Length >= 33 && Guid.TryParseExact(id[..32], "N", out _)
        && new[] { ".png", ".jpg", ".webp" }.Contains(id[32..], StringComparer.OrdinalIgnoreCase);

    private static (string Extension, int TargetWidth) Validate(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using var codec = SKCodec.Create(stream) ?? throw new InvalidDataException("无法读取图片，请选择有效图片。");
        if (codec.FrameCount > 1)
            throw new InvalidDataException("暂不支持动态图片，请选择静态图片。");
        var info = codec.Info;
        if (info.Width <= 0 || info.Height <= 0 || (long)info.Width * info.Height > MaximumPixels)
            throw new InvalidDataException("图片尺寸过大，请选择不超过 4000 万像素的图片。");
        var extension = codec.EncodedFormat switch
        {
            SKEncodedImageFormat.Png => ".png",
            SKEncodedImageFormat.Jpeg => ".jpg",
            SKEncodedImageFormat.Webp => ".webp",
            _ => throw new InvalidDataException("请选择 PNG、JPEG 或 WebP 图片。")
        };
        var targetWidth = (int)Math.Max(1, Math.Min(info.Width, Math.Min(1920L, 1920L * info.Width / info.Height)));
        return (extension, targetWidth);
    }
}
