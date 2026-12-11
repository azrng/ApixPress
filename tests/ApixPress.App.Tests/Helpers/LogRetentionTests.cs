using ApixPress.App.Helpers;

namespace ApixPress.App.Tests.Helpers;

public sealed class LogRetentionTests : IDisposable
{
    private readonly string _logDirectory;

    public LogRetentionTests()
    {
        _logDirectory = Path.Combine(Path.GetTempPath(), "ApixPress.Tests", "retention-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_logDirectory);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_logDirectory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void Cleanup_ShouldDeleteLogsOlderThanRetentionPeriod()
    {
        var oldFile = WriteLogFile("crash-20260101.log", "旧崩溃日志");
        File.SetLastWriteTimeUtc(oldFile, DateTime.UtcNow - TimeSpan.FromDays(8));
        var recentFile = WriteLogFile("perf-20260107.log", "近期耗时日志");
        File.SetLastWriteTimeUtc(recentFile, DateTime.UtcNow - TimeSpan.FromDays(6));

        var deleted = LogRetention.Cleanup(_logDirectory);

        Assert.Equal(1, deleted);
        Assert.False(File.Exists(oldFile));
        Assert.True(File.Exists(recentFile));
    }

    [Fact]
    public void Cleanup_ShouldKeepNonLogFileAndMissingDirectory()
    {
        var keepFile = Path.Combine(_logDirectory, "notes.md");
        File.WriteAllText(keepFile, "非日志");
        File.SetLastWriteTimeUtc(keepFile, DateTime.UtcNow - TimeSpan.FromDays(30));

        Assert.Equal(0, LogRetention.Cleanup(_logDirectory));
        Assert.Equal(0, LogRetention.Cleanup(Path.Combine(_logDirectory, "不存在的目录")));
        Assert.True(File.Exists(keepFile));
    }

    [Fact]
    public void Cleanup_ShouldSurviveLockedFile()
    {
        var lockedFile = WriteLogFile("crash-20260102.log", "被占用");
        File.SetLastWriteTimeUtc(lockedFile, DateTime.UtcNow - TimeSpan.FromDays(8));

        using (new FileStream(lockedFile, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            // 占用窗口内删除失败但绝不抛异常，返回 0
            Assert.Equal(0, LogRetention.Cleanup(_logDirectory));
        }

        // 释放后下个周期可清掉
        Assert.Equal(1, LogRetention.Cleanup(_logDirectory));
    }

    private string WriteLogFile(string fileName, string content)
    {
        var path = Path.Combine(_logDirectory, fileName);
        File.WriteAllText(path, content);
        return path;
    }
}
