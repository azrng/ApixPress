using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Implementations;
using ApixPress.App.ViewModels;
using Azrng.Core.Results;
using System.Net.Http.Headers;

namespace ApixPress.App.Tests.Services;

public sealed class ResponseFileStoreTests
{
    [Theory]
    [InlineData(@"C:\hidden\test.pdf", "test.pdf")]
    [InlineData("..", "response.pdf")]
    [InlineData("CON.pdf", "response.pdf")]
    [InlineData("a:secret.pdf", "a_secret.pdf")]
    [InlineData("a\u202epdf.pdf", "apdf.pdf")]
    public void SuggestedName_ShouldOnlyUseSafeLeafName(string value, string expected)
    {
        using var content = new ByteArrayContent([]);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment") { FileNameStar = value };
        Assert.Equal(expected, ResponseFileStore.SuggestName(content.Headers, null));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CaptureAsync_ShouldNeverOfferPartialFile(bool hasLength)
    {
        using var content = new StreamContent(new MemoryStream(new byte[1024]));
        content.Headers.ContentLength = hasLength ? 1024 : null;
        var result = await ResponseFileStore.CaptureAsync(content, CancellationToken.None, limit: 128);
        Assert.True(result.TooLarge);
        Assert.Null(result.File);
    }

    [Fact]
    public async Task CaptureAsync_ShouldRejectIncompleteResponse()
    {
        using var content = new ByteArrayContent([1, 2]);
        content.Headers.ContentLength = 20;
        await Assert.ThrowsAsync<InvalidDataException>(() => ResponseFileStore.CaptureAsync(content, CancellationToken.None));
    }

    [Fact]
    public async Task SaveAsync_ShouldKeepOriginalFileOnWriteFailure()
    {
        var target = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(target, "原文件");
            using var failed = new FailingStream();
            await Assert.ThrowsAsync<IOException>(() => ResponseFileStore.SaveAsync(failed, target, CancellationToken.None));
            Assert.Equal("原文件", await File.ReadAllTextAsync(target));
        }
        finally { File.Delete(target); }
    }

    [Fact]
    public async Task ResponseSection_ShouldKeepPreviousFileOnCancellation_AndReleaseOnReplacementOrClose()
    {
        using var first = new RequestWorkspaceTabViewModel();
        using var second = new RequestWorkspaceTabViewModel();
        var path1 = await AttachAsync(first.ResponseSection);
        var path2 = await AttachAsync(second.ResponseSection);
        first.ResponseSection.BeginLoading();
        first.ResponseSection.BeginReadingBody(new ResponseSnapshotDto { StatusCode = 200 });
        first.ResponseSection.EndLoading(wasCancelled: true);
        Assert.True(File.Exists(path1));
        first.ResponseSection.ApplyResult(ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto { Content = "json" }),
            new RequestSnapshotDto());
        Assert.False(first.ResponseSection.HasAttachment);
        Assert.False(File.Exists(path1));
        Assert.True(File.Exists(path2));
        second.Dispose();
        Assert.False(File.Exists(path2));
    }

    private static async Task<string> AttachAsync(ResponseSectionViewModel section)
    {
        using var content = new ByteArrayContent([4, 8, 15, 16]);
        var result = await ResponseFileStore.CaptureAsync(content, CancellationToken.None);
        var stream = Assert.IsType<FileStream>(result.File);
        using var response = new ResponseSnapshotDto { FileName = "data.bin", SizeBytes = result.Size, FileContent = stream };
        section.ApplyResult(ResultModel<ResponseSnapshotDto>.Success(response), new RequestSnapshotDto());
        return stream.Name;
    }

    private sealed class FailingStream : MemoryStream
    {
        public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
        {
            await destination.WriteAsync(new byte[] { 42 }, cancellationToken);
            throw new IOException("模拟写入失败");
        }
    }
}
