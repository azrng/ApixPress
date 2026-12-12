using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Implementations;
namespace ApixPress.App.Tests.Services;

public sealed class AppShellSettingsServiceTests
{
    [Fact]
    public async Task AppShellSettingsService_ShouldPersistSettingsToJsonFile()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"app-shell-settings-{Guid.NewGuid():N}.json");
        var service = new AppShellSettingsService(tempFile);

        try
        {
            var saveResult = await service.SaveAsync(new AppShellSettingsDto
            {
                StorageDirectoryPath = @"D:\ApixPressData",
                RequestTimeoutMilliseconds = 45000,
                ValidateSslCertificate = false,
                AutoFollowRedirects = false,
                SendNoCacheHeader = true,
                SyncServerChanged = true,
                SkinId = "rose-pink",
                AccentTheme = "skin-default",
                BackgroundImageFileName = "preset:deepseek",
                BackgroundOverlayPercent = 66,
                BackgroundOnAdditionalPages = true
            }, CancellationToken.None);

            Assert.True(saveResult.IsSuccess);

            var loadResult = await service.LoadAsync(CancellationToken.None);

            Assert.True(loadResult.IsSuccess);
            Assert.NotNull(loadResult.Data);
            Assert.Equal(@"D:\ApixPressData", loadResult.Data!.StorageDirectoryPath);
            Assert.Equal(45000, loadResult.Data.RequestTimeoutMilliseconds);
            Assert.False(loadResult.Data.ValidateSslCertificate);
            Assert.False(loadResult.Data.AutoFollowRedirects);
            Assert.True(loadResult.Data.SendNoCacheHeader);
            Assert.Equal("rose-pink", loadResult.Data.SkinId);
            Assert.Equal("skin-default", loadResult.Data.AccentTheme);
            Assert.Equal("preset:deepseek", loadResult.Data.BackgroundImageFileName);
            Assert.Equal(66, loadResult.Data.BackgroundOverlayPercent);
            Assert.True(loadResult.Data.BackgroundOnAdditionalPages);

            var restarted = await new AppShellSettingsService(tempFile).LoadAsync(CancellationToken.None);
            Assert.Equal("rose-pink", restarted.Data!.SkinId);
            Assert.True(restarted.Data.SyncServerChanged);
            Assert.Equal("preset:deepseek", restarted.Data.BackgroundImageFileName);
            Assert.Equal(66, restarted.Data.BackgroundOverlayPercent);
            Assert.True(restarted.Data.BackgroundOnAdditionalPages);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Fact]
    public async Task LegacyReminderAndLoggingOptions_ShouldBeIgnoredAndOmittedOnSave()
    {
        var tempFile = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(tempFile, """{"enableUpdateReminder":false,"enableVerboseLogging":true,"requestTimeoutMilliseconds":9000}""");
            var service = new AppShellSettingsService(tempFile);
            var loaded = await service.LoadAsync(CancellationToken.None);
            Assert.True(loaded.IsSuccess);
            Assert.Equal(9000, loaded.Data!.RequestTimeoutMilliseconds);
            var saved = await service.SaveAsync(loaded.Data, CancellationToken.None);
            Assert.True(saved.IsSuccess);
            var savedJson = await File.ReadAllTextAsync(tempFile);
            Assert.DoesNotContain("enableUpdateReminder", savedJson, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("enableVerboseLogging", savedJson, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task AppShellSettingsService_CancelledSave_ShouldPreservePreviousSettings()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"app-shell-settings-cancel-{Guid.NewGuid():N}.json");
        var service = new AppShellSettingsService(tempFile);

        try
        {
            var saved = await service.SaveAsync(new AppShellSettingsDto { SkinId = "rose-pink" }, CancellationToken.None);
            Assert.True(saved.IsSuccess);

            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            var cancelled = await service.SaveAsync(new AppShellSettingsDto { SkinId = "mist-blue" }, cancellation.Token);

            Assert.False(cancelled.IsSuccess);
            var reloaded = await new AppShellSettingsService(tempFile).LoadAsync(CancellationToken.None);
            Assert.Equal("rose-pink", reloaded.Data!.SkinId);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task AppShellSettingsService_ShouldReuseCachedSettingsAfterInitialLoad()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"app-shell-settings-cache-{Guid.NewGuid():N}.json");
        var service = new AppShellSettingsService(tempFile);

        try
        {
            await File.WriteAllTextAsync(tempFile, """
                                              {
                                                "requestTimeoutMilliseconds": 30000,
                                                "validateSslCertificate": true,
                                                "autoFollowRedirects": true,
                                                "sendNoCacheHeader": false,
                                                "enableVerboseLogging": false
                                              }
                                              """);

            var firstLoad = await service.LoadAsync(CancellationToken.None);
            Assert.True(firstLoad.IsSuccess);
            Assert.Equal(30000, firstLoad.Data!.RequestTimeoutMilliseconds);
            Assert.Equal("classic-dark", firstLoad.Data.SkinId);
            Assert.Equal("teal", firstLoad.Data.AccentTheme);
            Assert.Equal(string.Empty, firstLoad.Data.BackgroundImageFileName);
            Assert.Equal(75, firstLoad.Data.BackgroundOverlayPercent);
            Assert.False(firstLoad.Data.BackgroundOnAdditionalPages);

            await File.WriteAllTextAsync(tempFile, """
                                              {
                                                "requestTimeoutMilliseconds": 9000,
                                                "validateSslCertificate": false,
                                                "autoFollowRedirects": false,
                                                "sendNoCacheHeader": true,
                                                "enableVerboseLogging": true
                                              }
                                              """);

            var secondLoad = await service.LoadAsync(CancellationToken.None);

            Assert.True(secondLoad.IsSuccess);
            Assert.Equal(30000, secondLoad.Data!.RequestTimeoutMilliseconds);
            Assert.True(secondLoad.Data.ValidateSslCertificate);
            Assert.True(secondLoad.Data.AutoFollowRedirects);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }
}
