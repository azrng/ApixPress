namespace ApixPress.App.Helpers;

/// <summary>
/// crash/perf 日志保留策略（T143）：日志按日滚动只增不减，长期运行会无限堆积。
/// 删除最后写入时间早于 7 天前的 crash/perf 日志；删除失败静默跳过
/// （文件可能被占用），与 CrashLog/PerfLog 同款「诊断设施绝不干扰主流程」约束。
/// 启动挂点与历史保留服务同节奏：主窗口 Opened 即清一次，之后每 24 小时重复。
/// </summary>
internal static class LogRetention
{
    /// <summary>日志保留期：删除 7 天未写入的日志文件（用户确认的策略，2026-12-11）。</summary>
    public static readonly TimeSpan RetentionPeriod = TimeSpan.FromDays(7);

    /// <summary>清理周期：与历史保留服务同节奏，低频足够。</summary>
    private static readonly TimeSpan CleanupInterval = TimeSpan.FromHours(24);

    private static System.Threading.Timer? _timer;

    /// <summary>启动保留策略：立即清理一次（线程池，不占 UI），之后每 24 小时重复。</summary>
    public static void Start()
    {
        _ = Task.Run(CleanupCurrentLogDirectory);
        _timer ??= new System.Threading.Timer(
            _ => CleanupCurrentLogDirectory(),
            null,
            CleanupInterval,
            CleanupInterval);
    }

    public static void Stop()
    {
        _timer?.Dispose();
        _timer = null;
    }

    /// <summary>按目录清理（单测入口），返回删除数量。</summary>
    public static int Cleanup(string logDirectory)
    {
        var deleted = 0;
        try
        {
            if (!Directory.Exists(logDirectory))
            {
                return 0;
            }

            var cutoffUtc = DateTime.UtcNow - RetentionPeriod;
            foreach (var path in Directory.EnumerateFiles(logDirectory, "*.log"))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(path) < cutoffUtc)
                    {
                        File.Delete(path);
                        deleted++;
                    }
                }
                catch
                {
                    // 单个文件删除失败（占用/权限）跳过，下个周期再清
                }
            }
        }
        catch
        {
            // 目录枚举失败静默
        }

        return deleted;
    }

    /// <summary>清理当前生效的日志目录（含 APIXPRESS_LOG_DIR 重定向）。</summary>
    public static int CleanupCurrentLogDirectory()
    {
        try
        {
            return Cleanup(CrashLog.GetLogDirectory());
        }
        catch
        {
            return 0;
        }
    }
}
