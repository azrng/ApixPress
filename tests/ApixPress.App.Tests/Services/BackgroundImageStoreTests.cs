using ApixPress.App.Services.Implementations;
using SkiaSharp;

namespace ApixPress.App.Tests.Services;

public sealed class BackgroundImageStoreTests
{
    [Fact]
    public async Task ImportChecksImageContentAndRejectsPathTraversal()
    {
        var root = Path.Combine(Path.GetTempPath(), $"apix-background-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var input = Path.Combine(root, "input.bin");
            using var image = new SKBitmap(8, 8);
            using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
            await File.WriteAllBytesAsync(input, encoded.ToArray());
            var store = new BackgroundImageStore(Path.Combine(root, "managed"));
            var id = await store.ImportAsync(input);
            Assert.EndsWith(".png", id);
            Assert.True(File.Exists(Path.Combine(root, "managed", id)));
            await Assert.ThrowsAsync<InvalidDataException>(() => store.LoadAsync("../input.bin"));
            store.DeleteManaged("../input.bin");
            Assert.True(File.Exists(input));
            store.DeleteManaged(id);
            Assert.False(File.Exists(Path.Combine(root, "managed", id)));
            await File.WriteAllTextAsync(input, "不是图片");
            await Assert.ThrowsAsync<InvalidDataException>(() => store.ImportAsync(input));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
