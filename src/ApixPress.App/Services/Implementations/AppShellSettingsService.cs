using System.Text.Encodings.Web;
using System.Text;
using System.Text.Json;
using ApixPress.App.Helpers;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;
using Azrng.Core.DependencyInjection;
using Azrng.Core.Results;

namespace ApixPress.App.Services.Implementations;

public sealed class AppShellSettingsService : IAppShellSettingsService, ISingletonDependency
{
    private static readonly JsonSerializerOptions SerializerOptions = new(AppDocumentJsonSerializerContext.Default.Options)
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly AppDocumentJsonSerializerContext SerializerContext = new(SerializerOptions);

    private readonly string _settingsFilePath;
    private readonly Lock _cacheLock = new();
    private readonly SemaphoreSlim _saveSemaphore = new(1, 1);
    private AppShellSettingsDto? _cachedSettings;
    private bool _hasLoaded;

    public AppShellSettingsService()
        : this(ResolveDefaultSettingsFilePath())
    {
    }

    public AppShellSettingsService(string settingsFilePath)
    {
        _settingsFilePath = settingsFilePath;
    }

    public async Task<IResultModel<AppShellSettingsDto>> LoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            lock (_cacheLock)
            {
                if (_hasLoaded && _cachedSettings is not null)
                {
                    return ResultModel<AppShellSettingsDto>.Success(CloneSettings(_cachedSettings));
                }
            }

            var readableSettingsFilePath = ResolveReadableSettingsFilePath(_settingsFilePath);
            if (string.IsNullOrWhiteSpace(readableSettingsFilePath))
            {
                var emptySettings = new AppShellSettingsDto();
                return ResultModel<AppShellSettingsDto>.Success(CacheFirstLoadedSettings(emptySettings));
            }

            var json = await File.ReadAllTextAsync(readableSettingsFilePath, Encoding.UTF8, cancellationToken);
            if (string.IsNullOrWhiteSpace(json))
            {
                var emptySettings = new AppShellSettingsDto();
                return ResultModel<AppShellSettingsDto>.Success(CacheFirstLoadedSettings(emptySettings));
            }

            var settings = JsonSerializer.Deserialize(json, SerializerContext.AppShellSettingsDto) ?? new AppShellSettingsDto();
            return ResultModel<AppShellSettingsDto>.Success(CacheFirstLoadedSettings(settings));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return ResultModel<AppShellSettingsDto>.Failure("设置读取已取消。", "app_shell_settings_load_cancelled");
        }
        catch (JsonException exception)
        {
            return ResultModel<AppShellSettingsDto>.Failure($"设置文件格式无效：{exception.Message}", "app_shell_settings_invalid_json");
        }
        catch (Exception exception)
        {
            return ResultModel<AppShellSettingsDto>.Failure($"设置读取失败：{exception.Message}", "app_shell_settings_load_failed");
        }
    }

    public async Task<IResultModel<AppShellSettingsDto>> SaveAsync(AppShellSettingsDto settings, CancellationToken cancellationToken)
    {
        try
        {
            await _saveSemaphore.WaitAsync(cancellationToken);
            try
            {
                return await SaveCoreAsync(settings, cancellationToken);
            }
            finally
            {
                _saveSemaphore.Release();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return ResultModel<AppShellSettingsDto>.Failure("设置保存已取消。", "app_shell_settings_save_cancelled");
        }
        catch (Exception exception)
        {
            return ResultModel<AppShellSettingsDto>.Failure($"设置保存失败：{exception.Message}", "app_shell_settings_save_failed");
        }
    }

    public async Task<IResultModel<AppShellSettingsDto>> UpdateAsync(
        Func<AppShellSettingsDto, AppShellSettingsDto> update, CancellationToken cancellationToken)
    {
        try
        {
            await _saveSemaphore.WaitAsync(cancellationToken);
            try
            {
                var result = await LoadAsync(cancellationToken);
                return result.IsSuccess && result.Data is not null
                    ? await SaveCoreAsync(update(result.Data), cancellationToken)
                    : result;
            }
            finally
            {
                _saveSemaphore.Release();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return ResultModel<AppShellSettingsDto>.Failure("设置保存已取消。", "app_shell_settings_save_cancelled");
        }
        catch (Exception exception)
        {
            return ResultModel<AppShellSettingsDto>.Failure($"设置保存失败：{exception.Message}", "app_shell_settings_save_failed");
        }
    }

    private async Task<IResultModel<AppShellSettingsDto>> SaveCoreAsync(
        AppShellSettingsDto settings, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_settingsFilePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(settings, SerializerContext.AppShellSettingsDto);
        var temporaryPath = _settingsFilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temporaryPath, json, Encoding.UTF8, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, _settingsFilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }

        CacheSettings(settings);
        return ResultModel<AppShellSettingsDto>.Success(CloneSettings(settings));
    }

    private AppShellSettingsDto CacheFirstLoadedSettings(AppShellSettingsDto settings)
    {
        lock (_cacheLock)
        {
            if (!_hasLoaded || _cachedSettings is null)
            {
                _cachedSettings = CloneSettings(settings);
                _hasLoaded = true;
            }

            return CloneSettings(_cachedSettings);
        }
    }

    public static string ResolveDefaultSettingsFilePath()
    {
        return Path.Combine(AppStoragePaths.DefaultApplicationDataDirectory, "app-shell-settings.json");
    }

    public static AppShellSettingsDto LoadFromFileOrDefault(string settingsFilePath)
    {
        try
        {
            var readableSettingsFilePath = ResolveReadableSettingsFilePath(settingsFilePath);
            if (string.IsNullOrWhiteSpace(readableSettingsFilePath))
            {
                return new AppShellSettingsDto();
            }

            var json = File.ReadAllText(readableSettingsFilePath, Encoding.UTF8);
            return string.IsNullOrWhiteSpace(json)
                ? new AppShellSettingsDto()
                : JsonSerializer.Deserialize(json, SerializerContext.AppShellSettingsDto) ?? new AppShellSettingsDto();
        }
        catch
        {
            return new AppShellSettingsDto();
        }
    }

    private static string? ResolveReadableSettingsFilePath(string settingsFilePath)
    {
        if (File.Exists(settingsFilePath))
        {
            return settingsFilePath;
        }

        var defaultSettingsFilePath = ResolveDefaultSettingsFilePath();
        if (!string.Equals(Path.GetFullPath(settingsFilePath), Path.GetFullPath(defaultSettingsFilePath), StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var legacySettingsFilePath = WorkspacePaths.ResolveFromBaseDirectory(Path.Combine("Data", "app-shell-settings.json"));
        return File.Exists(legacySettingsFilePath) ? legacySettingsFilePath : null;
    }

    private void CacheSettings(AppShellSettingsDto settings)
    {
        lock (_cacheLock)
        {
            _cachedSettings = CloneSettings(settings);
            _hasLoaded = true;
        }
    }

    private static AppShellSettingsDto CloneSettings(AppShellSettingsDto settings)
    {
        return new AppShellSettingsDto
        {
            StorageDirectoryPath = settings.StorageDirectoryPath,
            RequestTimeoutMilliseconds = settings.RequestTimeoutMilliseconds,
            ValidateSslCertificate = settings.ValidateSslCertificate,
            AutoFollowRedirects = settings.AutoFollowRedirects,
            SendNoCacheHeader = settings.SendNoCacheHeader,
            EnableVerboseLogging = settings.EnableVerboseLogging,
            EnableUpdateReminder = settings.EnableUpdateReminder,
            SkinId = settings.SkinId,
            AccentTheme = settings.AccentTheme,
            BackgroundImageFileName = settings.BackgroundImageFileName,
            BackgroundOverlayPercent = settings.BackgroundOverlayPercent,
            FeedbackMaskNames = settings.FeedbackMaskNames,
            FeedbackIncludeLogs = settings.FeedbackIncludeLogs,
            SyncEnabled = settings.SyncEnabled,
            SyncUrl = settings.SyncUrl,
            SyncUser = settings.SyncUser,
            SyncToken = settings.SyncToken,
            SyncBackupKey = settings.SyncBackupKey,
            SyncIntervalMinutes = settings.SyncIntervalMinutes,
            SyncKeepCount = settings.SyncKeepCount,
            SyncIncludeHistory = settings.SyncIncludeHistory,
            SyncLastAt = settings.SyncLastAt,
            SyncLastOk = settings.SyncLastOk,
            SyncLastError = settings.SyncLastError
        };
    }
}
