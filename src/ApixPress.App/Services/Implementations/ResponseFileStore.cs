using System.Buffers;
using System.Net.Http.Headers;
using System.Text;

namespace ApixPress.App.Services.Implementations;

internal static class ResponseFileStore
{
    internal const int MaxBytes = 256 * 1024 * 1024;

    internal static string SuggestName(HttpContentHeaders headers, Uri? url)
    {
        var disposition = headers.ContentDisposition;
        var name = disposition?.FileNameStar;
        if (string.IsNullOrWhiteSpace(name)) name = disposition?.FileName;
        if (string.IsNullOrWhiteSpace(name) && url is { IsAbsoluteUri: true })
            name = Uri.UnescapeDataString(url.AbsolutePath);

        // 响应头与地址都不可信，只取最后一段，过滤控制符、双向覆盖字符和设备名。
        name = (name ?? "").Trim('"').Replace('\\', '/').Split('/')[^1];
        var safe = new StringBuilder();
        foreach (var ch in name)
        {
            if (char.IsControl(ch) || ch is >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069') continue;
            safe.Append("<>:\"/\\|?*".Contains(ch) ? '_' : ch);
        }

        name = safe.ToString().Trim().TrimEnd('.', ' ');
        var stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (stem is "" or "CON" or "PRN" or "AUX" or "NUL" ||
            (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3])))
            name = "response";

        var extension = headers.ContentType?.MediaType?.ToLowerInvariant() switch
        {
            "image/png" => ".png", "image/jpeg" or "image/jpg" => ".jpg", "image/gif" => ".gif",
            "image/webp" => ".webp", "image/bmp" => ".bmp", "image/svg+xml" => ".svg",
            "application/pdf" => ".pdf", "application/zip" => ".zip",
            "application/json" => ".json", "text/plain" => ".txt", "text/csv" => ".csv",
            _ => ".bin"
        };
        if (name.Length > 160)
        {
            var suffix = Path.GetExtension(name);
            name = name[..(char.IsHighSurrogate(name[139]) ? 139 : 140)] + (suffix.Length is > 0 and <= 20 ? suffix : extension);
        }
        if (name.Equals(extension[1..], StringComparison.OrdinalIgnoreCase)) name = "response";
        return Path.HasExtension(name) ? name : name + extension;
    }

    internal static async Task<(Stream? File, long Size, bool TooLarge)> CaptureAsync(
        HttpContent content, CancellationToken token, int limit = MaxBytes)
    {
        token.ThrowIfCancellationRequested();
        var declared = content.Headers.ContentLength;
        if (declared > limit) return (null, declared.Value, true);
        await using var input = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite, Share = FileShare.None,
            Options = FileOptions.Asynchronous | FileOptions.DeleteOnClose | FileOptions.SequentialScan
        };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        var buffer = ArrayPool<byte>.Shared.Rent(81920);
        FileStream? file = null;
        try
        {
            long size = 0;
            int count;
            while ((count = await input.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false)) != 0)
            {
                size += count;
                if (size > limit) return (null, size, true);
                file ??= new FileStream(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()), options);
                await file.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
            }

            token.ThrowIfCancellationRequested();
            if (declared.HasValue && declared != size) throw new InvalidDataException("文件响应长度不符。");
            if (file is null) return (null, 0, false);
            await file.FlushAsync(token).ConfigureAwait(false);
            file.Position = 0;
            var complete = file;
            file = null;
            return (complete, size, false);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
            if (file != null) await file.DisposeAsync().ConfigureAwait(false);
        }
    }

    internal static async Task SaveAsync(Stream source, string destination, CancellationToken token)
    {
        // 同目录写完后再替换，取消或磁盘写满时保留用户原文件。
        var directory = Path.GetDirectoryName(Path.GetFullPath(destination))!;
        var staging = Path.Combine(directory, Path.GetRandomFileName());
        token.ThrowIfCancellationRequested();
        source.Position = 0;
        var created = false;
        try
        {
            await using (var output = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                             81920, FileOptions.Asynchronous))
            {
                created = true;
                await source.CopyToAsync(output, token).ConfigureAwait(false);
                await output.FlushAsync(token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            File.Move(staging, destination, overwrite: true);
            created = false;
        }
        finally
        {
            if (created) File.Delete(staging);
        }
    }
}
