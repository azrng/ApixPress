using ApixPress.App.Helpers;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Implementations;
using ApixPress.App.Services.Interfaces;
using ApixPress.App.ViewModels.Base;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkiaSharp;

namespace ApixPress.App.ViewModels;

public sealed partial class ResponseFileViewModel : ViewModelBase
{
    private readonly Stream? _content;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Func<Task<string>>? _save;
    private Bitmap? _bitmap;

    public ResponseAttachment Attachment { get; }
    public bool CanSaveAttachment => _save != null;
    [ObservableProperty] private IImage? imagePreview;
    [ObservableProperty] private string feedback = "";
    internal Task PreviewTask { get; } = Task.CompletedTask;

    internal ResponseFileViewModel(ResponseAttachment attachment, Func<Task<string>>? save = null, IImage? image = null)
    {
        Attachment = attachment;
        _save = save;
        ImagePreview = image;
        if (save == null) Feedback = "历史仅保留文件信息";
    }

    internal ResponseFileViewModel(ResponseSnapshotDto response, IFilePickerService? picker)
    {
        var type = ResponseSectionViewModel.FormatContentTypeText(response.Headers);
        Attachment = new(response.FileName!, string.IsNullOrWhiteSpace(type) ? "application/octet-stream" : type,
            response.IsFileTooLarge ? $"超过 {ResponseFileStore.MaxBytes / 1024 / 1024} MB" : UiFormatHelper.FormatBytes(response.SizeBytes));
        _content = response.TakeFileContent();
        if (_content == null)
        {
            Feedback = response.IsFileTooLarge ? "超出接收上限，未保存" : "历史仅保留文件信息";
            return;
        }
        if (picker != null) _save = () => SaveToDiskAsync(picker, _lifetime.Token);
        var imageType = type.ToLowerInvariant() is "image/png" or "image/jpeg" or "image/jpg" or "image/gif" or "image/webp" or "image/bmp";
        var imageFile = Path.GetExtension(response.FileName)?.ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".bmp";
        if (imageType || (imageFile && Attachment.ContentType.Equals("application/octet-stream", StringComparison.OrdinalIgnoreCase)))
            PreviewTask = ShowImageAsync(_content, _lifetime.Token);
    }

    private async Task ShowImageAsync(Stream stream, CancellationToken token)
    {
        try
        {
            if (stream.Length > 20 * 1024 * 1024)
            {
                Feedback = "图片过大，仅支持另存为";
                return;
            }

            var bitmap = await Task.Run(async () =>
            {
                var bytes = new byte[checked((int)stream.Length)];
                await stream.ReadExactlyAsync(bytes, token);
                token.ThrowIfCancellationRequested();
                return DecodeImage(bytes);
            }, token);
            if (IsDisposed) bitmap.Dispose();
            else ImagePreview = _bitmap = bitmap;
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            // 预览失败不影响用户保存原始字节，也不把解码器异常暴露给界面。
            Feedback = "无法预览图片，可另存为";
        }
    }

    internal static Bitmap DecodeImage(byte[] bytes)
    {
        using var source = new MemoryStream(bytes, writable: false);
        using var codec = SKCodec.Create(source) ?? throw new InvalidDataException("无法读取图片。");
        var info = codec.Info;
        if (codec.EncodedFormat is not (SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Gif
            or SKEncodedImageFormat.Webp or SKEncodedImageFormat.Bmp)
            || info.Width is <= 0 or > 16384 || info.Height is <= 0 or > 16384 || (long)info.Width * info.Height > 16_000_000)
            throw new InvalidDataException("无法预览此图片。");

        // 使用独立的只读流，动画只取首帧，原始文件不做转换。
        using var input = new MemoryStream(bytes, writable: false);
        return new Bitmap(input);
    }

    [RelayCommand]
    private async Task SaveAttachmentAsync()
    {
        if (_save == null || IsDisposed) return;
        var previous = Feedback;
        try
        {
            var message = await _save();
            if (!IsDisposed) Feedback = message.Length == 0 ? previous : message;
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            if (!IsDisposed) Feedback = "保存失败，请检查路径和磁盘空间";
        }
    }

    private async Task<string> SaveToDiskAsync(IFilePickerService picker, CancellationToken token)
    {
        var path = await picker.PickResponseSavePathAsync(Attachment.Name, token);
        if (string.IsNullOrWhiteSpace(path)) return "";
        // 解码和保存共用一个临时流，先等预览读完再回到开头。
        await PreviewTask;
        token.ThrowIfCancellationRequested();
        Feedback = "正在保存…";
        await ResponseFileStore.SaveAsync(_content!, path, token);
        return "已保存";
    }

    protected override void DisposeManaged()
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
        _content?.Dispose();
        ImagePreview = null;
        _bitmap?.Dispose();
    }
}
