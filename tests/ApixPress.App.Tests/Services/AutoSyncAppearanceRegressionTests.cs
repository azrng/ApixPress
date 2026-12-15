using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Implementations;
using ApixPress.App.Services.Interfaces;
using Azrng.Core.Results;

namespace ApixPress.App.Tests.Services;

public sealed class AutoSyncAppearanceRegressionTests
{
    [Fact]
    public async Task CompletingBackup_PreservesAppearanceChangedDuringUpload()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"skin-sync-{Guid.NewGuid():N}.json");
        var settings = new AppShellSettingsService(tempFile);
        var fakeSync = new DelayedSyncService();
        var autoSync = new AutoSyncService(fakeSync, settings);

        try
        {
            static AppShellSettingsDto SettingsWithSkin(string skin) => new()
            {
                SkinId = skin,
                AccentTheme = "purple",
                BackgroundImageFileName = "preset:deepseek",
                BackgroundOverlayPercent = 66,
                BackgroundOnAdditionalPages = true,
                SyncEnabled = true,
                SyncUrl = "https://example.test/",
                SyncUser = "user",
                SyncToken = "token",
                SyncBackupKey = "key"
            };

            Assert.True((await settings.SaveAsync(SettingsWithSkin("classic-dark"), CancellationToken.None)).IsSuccess);
            var backup = autoSync.RunTickAsync();
            await fakeSync.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.True((await settings.SaveAsync(SettingsWithSkin("rose-pink"), CancellationToken.None)).IsSuccess);
            fakeSync.Completion.SetResult(ResultModel<SyncSnapshotDto>.Success(new SyncSnapshotDto { Name = "backup.ape" }));
            await backup.WaitAsync(TimeSpan.FromSeconds(5));

            var saved = await new AppShellSettingsService(tempFile).LoadAsync(CancellationToken.None);
            Assert.True(saved.IsSuccess);
            Assert.Equal("rose-pink", saved.Data!.SkinId);
            Assert.Equal("purple", saved.Data.AccentTheme);
            Assert.Equal("preset:deepseek", saved.Data.BackgroundImageFileName);
            Assert.Equal(66, saved.Data.BackgroundOverlayPercent);
            Assert.True(saved.Data.BackgroundOnAdditionalPages);
            Assert.True(saved.Data.SyncLastOk);
            Assert.NotEmpty(saved.Data.SyncLastAt);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task CompletingBackup_AfterAccountChange_DoesNotRecordOrAnnounceOldResult()
    {
        var path = Path.Combine(Path.GetTempPath(), $"account-sync-{Guid.NewGuid():N}.json");
        var settings = new AppShellSettingsService(path);
        var sync = new DelayedSyncService();
        var autoSync = new AutoSyncService(sync, settings);
        var announced = false;
        autoSync.UploadCompleted += (_, _) => announced = true;
        try
        {
            var first = new AppShellSettingsDto
            {
                SyncEnabled = true, SyncUrl = "https://example.test/", SyncUser = "first",
                SyncToken = "token", SyncBackupKey = "key"
            };
            Assert.True((await settings.SaveAsync(first, CancellationToken.None)).IsSuccess);
            var backup = autoSync.RunTickAsync();
            await sync.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True((await settings.SaveAsync(first with { SyncUser = "second" }, CancellationToken.None)).IsSuccess);
            sync.Completion.SetResult(ResultModel<SyncSnapshotDto>.Success(new() { Name = "old.ape" }));
            await backup.WaitAsync(TimeSpan.FromSeconds(5));

            var saved = await settings.LoadAsync(CancellationToken.None);
            Assert.Equal("second", saved.Data!.SyncUser);
            Assert.Empty(saved.Data.SyncLastAt);
            Assert.False(announced);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class DelayedSyncService : ISyncService
    {
        public TaskCompletionSource<bool> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<IResultModel<SyncSnapshotDto>> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<IResultModel<SyncSnapshotDto>> UploadAsync(SyncRequestDto request, CancellationToken cancellationToken)
        {
            Started.TrySetResult(true);
            return Completion.Task;
        }

        public Task<IResultModel<bool>> TestConnectionAsync(SyncRequestDto request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IResultModel<IReadOnlyList<SyncSnapshotDto>>> ListAsync(SyncRequestDto request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IResultModel<SyncRestoreResultDto>> PullAsync(SyncRequestDto request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IResultModel<bool>> DeleteAsync(SyncRequestDto request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
