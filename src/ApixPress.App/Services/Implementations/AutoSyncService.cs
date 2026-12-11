using ApixPress.App.Helpers;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;
using Azrng.Core.DependencyInjection;

namespace ApixPress.App.Services.Implementations;

/// <summary>
/// WebDAV 自动备份定时调度（DES-T145）：仿 <see cref="RequestHistoryRetentionService"/>，
/// 固定 60s 心跳 + 每 tick 现读设置判定是否到间隔；启动时若已欠账则 5s 后补一次
/// （桌面短会话每次重启计时清零会永远等不到周期）。
/// 只推不拉：tick 没有任何写本机数据的路径，覆盖只发生在用户显式拉取。
/// 失败也写 SyncLastAt，下个满足间隔的心跳才重试（60s 心跳 ≠ 60s 重试，满足网盘限频退避）。
/// </summary>
public sealed class AutoSyncService : IAutoSyncService, ISingletonDependency
{
    /// <summary>心跳周期：只决定判定的时间粒度，不等于备份/重试间隔。</summary>
    internal static readonly TimeSpan Heartbeat = TimeSpan.FromMinutes(1);

    /// <summary>启动补备延迟：让窗口先完成初始化与首轮设置保存，避免抢跑。</summary>
    internal static readonly TimeSpan StartupCatchUpDelay = TimeSpan.FromSeconds(5);

    private readonly ISyncService _syncService;
    private readonly IAppShellSettingsService _appShellSettingsService;
    private System.Threading.Timer? _timer;
    private CancellationTokenSource? _lifetimeCancellationTokenSource;
    private int _isRunning;

    public AutoSyncService(ISyncService syncService, IAppShellSettingsService appShellSettingsService)
    {
        _syncService = syncService;
        _appShellSettingsService = appShellSettingsService;
    }

    /// <summary>一次自动备份结束（成功/失败都广播）：参数 = 是否成功 + 展示文案，供设置页刷新上次同步行与状态栏。</summary>
    public event Action<bool, string>? UploadCompleted;

    public void Start()
    {
        if (_timer is not null)
        {
            return;
        }

        _lifetimeCancellationTokenSource = new CancellationTokenSource();
        _timer = new System.Threading.Timer(_ => _ = RunTickAsync(), null, Heartbeat, Heartbeat);
        _ = RunStartupCatchUpAsync(_lifetimeCancellationTokenSource.Token);
    }

    public void Stop()
    {
        CancellationTokenSourceHelper.CancelAndDispose(ref _lifetimeCancellationTokenSource);
        _timer?.Dispose();
        _timer = null;
    }

    /// <summary>启动判定：上次备份（无论成败）距今已超过当前间隔 → 延迟补一次；间隔每次现读设置。</summary>
    private async Task RunStartupCatchUpAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(StartupCatchUpDelay, cancellationToken);
            var settings = (await _appShellSettingsService.LoadAsync(cancellationToken)).Data;
            if (settings is not null && IsDue(settings, DateTime.Now))
            {
                await RunTickAsync();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            CrashLog.Write(exception, "AutoSyncCatchUp");
        }
    }

    /// <summary>心跳判定 + 上传（定时器回调与启动补备可能重叠：防重入直接返回）。</summary>
    internal async Task RunTickAsync()
    {
        if (Interlocked.Exchange(ref _isRunning, 1) != 0)
        {
            return;
        }

        try
        {
            var loadResult = await _appShellSettingsService.LoadAsync(CancellationToken.None);
            if (loadResult.Data is not { } settings || !IsDue(settings, DateTime.Now))
            {
                return;
            }

            var result = await _syncService.UploadAsync(BuildRequest(settings), CancellationToken.None);
            var completedAt = DateTime.Now;
            var message = result.IsSuccess && result.Data is { } snapshot
                ? $"自动备份完成：{snapshot.Name}"
                : $"自动备份失败：{result.Message}";

            // 失败也记 LastAt：距上次尝试（含失败）满间隔才再试，天然退避
            await _appShellSettingsService.UpdateAsync(
                current => WithSyncResult(current, result.IsSuccess, message, completedAt), CancellationToken.None);
            UploadCompleted?.Invoke(result.IsSuccess, message);
            if (!result.IsSuccess)
            {
                CrashLog.Write(null, $"AutoSync warning: {message}");
            }
        }
        catch (Exception exception)
        {
            // 后台维护任务失败不弹窗打扰用户，落崩溃日志便于排查
            CrashLog.Write(exception, "AutoSync");
        }
        finally
        {
            Interlocked.Exchange(ref _isRunning, 0);
        }
    }

    /// <summary>到点判定：开关开 + 凭据与备份口令齐 + 距上次尝试（含失败）≥ 当前间隔；从未备份过视为立即到点。</summary>
    internal static bool IsDue(AppShellSettingsDto settings, DateTime now)
    {
        if (!settings.SyncEnabled
            || string.IsNullOrWhiteSpace(settings.SyncUrl)
            || string.IsNullOrWhiteSpace(settings.SyncUser)
            || string.IsNullOrEmpty(settings.SyncToken)
            || string.IsNullOrEmpty(settings.SyncBackupKey))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(settings.SyncLastAt)
            || !DateTime.TryParse(settings.SyncLastAt, null, System.Globalization.DateTimeStyles.RoundtripKind, out var lastAt))
        {
            return true;
        }

        return now - lastAt >= TimeSpan.FromMinutes(Math.Max(1, settings.SyncIntervalMinutes));
    }

    internal static SyncRequestDto BuildRequest(AppShellSettingsDto settings) => new()
    {
        Url = settings.SyncUrl.Trim(),
        User = settings.SyncUser.Trim(),
        Token = settings.SyncToken,
        BackupKey = settings.SyncBackupKey,
        KeepCount = Math.Max(1, settings.SyncKeepCount),
        IncludeHistory = settings.SyncIncludeHistory
    };

    private static AppShellSettingsDto WithSyncResult(AppShellSettingsDto settings, bool ok, string message, DateTime completedAt) => new()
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
        SyncLastAt = completedAt.ToString("O"),
        SyncLastOk = ok,
        SyncLastError = ok ? string.Empty : message
    };
}
