using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using ApixPress.App.Helpers;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;
using Azrng.Core.DependencyInjection;
using Azrng.Core.Results;
using Microsoft.Extensions.Configuration;

namespace ApixPress.App.Services.Implementations;

/// <summary>
/// 反馈报告服务（T142）：聚合应用版本、系统环境、壳层设置、项目列表与最近日志尾部，
/// 生成可直接粘贴到 GitHub Issue 的 Markdown 诊断报告。
/// 脱敏模式（默认）下替换项目名、存储目录全路径与日志内的绝对路径。
/// </summary>
public sealed class FeedbackReportService : IFeedbackReportService, ISingletonDependency
{
    /// <summary>每类日志最多附带的文件数（按文件名日期倒序）。</summary>
    private const int MaxLogFilesPerCategory = 3;

    /// <summary>单个日志文件最多附带的尾部行数。</summary>
    private const int MaxTailLinesPerFile = 120;

    /// <summary>反向读取日志尾部时的块大小。</summary>
    private const int TailChunkBytes = 256 * 1024;

    private static readonly string DefaultIssuesUrl = "https://github.com/azrng/ApixPress/issues/new";

    private readonly IConfiguration _configuration;
    private readonly IAppShellSettingsService _appShellSettingsService;
    private readonly IProjectWorkspaceService _projectWorkspaceService;

    public FeedbackReportService(
        IConfiguration configuration,
        IAppShellSettingsService appShellSettingsService,
        IProjectWorkspaceService projectWorkspaceService)
    {
        _configuration = configuration;
        _appShellSettingsService = appShellSettingsService;
        _projectWorkspaceService = projectWorkspaceService;
    }

    public string IssuesUrl =>
        string.IsNullOrWhiteSpace(_configuration["Feedback:IssuesUrl"])
            ? DefaultIssuesUrl
            : _configuration["Feedback:IssuesUrl"]!.Trim();

    public string LogDirectory
    {
        get
        {
            try
            {
                return CrashLog.GetLogDirectory();
            }
            catch
            {
                return string.Empty;
            }
        }
    }

    public async Task<IResultModel<FeedbackReportDto>> BuildReportAsync(
        string currentAppVersion,
        FeedbackReportOptionsDto options,
        CancellationToken cancellationToken)
    {
        try
        {
            var settingsResult = await _appShellSettingsService.LoadAsync(cancellationToken);
            var settings = settingsResult.Data ?? new AppShellSettingsDto();

            var projects = await _projectWorkspaceService.GetProjectsAsync(cancellationToken);
            var logDirectory = LogDirectory;
            var logFiles = options.IncludeLogs ? CollectRecentLogFiles(logDirectory) : [];

            var markdown = await BuildMarkdownAsync(
                currentAppVersion, options, settings, projects, logDirectory, logFiles, cancellationToken);

            var suggestedFileName = string.Create(
                CultureInfo.InvariantCulture,
                $"apixpress-feedback-{DateTime.Now:yyyyMMdd-HHmmss}.md");

            return ResultModel<FeedbackReportDto>.Success(new FeedbackReportDto
            {
                Markdown = markdown,
                SuggestedFileName = suggestedFileName,
                LogDirectory = logDirectory
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return ResultModel<FeedbackReportDto>.Failure("反馈报告生成已取消。", "feedback_report_cancelled");
        }
        catch (Exception exception)
        {
            return ResultModel<FeedbackReportDto>.Failure($"反馈报告生成失败：{exception.Message}", "feedback_report_failed");
        }
    }

    public async Task<IResultModel<bool>> SaveReportAsync(string filePath, string markdown, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return ResultModel<bool>.Failure("保存路径不能为空。", "feedback_report_path_required");
        }

        try
        {
            var directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            await File.WriteAllTextAsync(filePath, markdown, Encoding.UTF8, cancellationToken);
            return ResultModel<bool>.Success(true);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return ResultModel<bool>.Failure("反馈报告保存已取消。", "feedback_report_save_cancelled");
        }
        catch (Exception exception)
        {
            return ResultModel<bool>.Failure($"反馈报告保存失败：{exception.Message}", "feedback_report_save_failed");
        }
    }

    public IResultModel<bool> OpenIssuesPage()
    {
        return ExternalLauncher.TryOpenUrl(IssuesUrl)
            ? ResultModel<bool>.Success(true)
            : ResultModel<bool>.Failure("无法打开浏览器，请手动访问反馈地址。", "feedback_open_url_failed");
    }

    public IResultModel<bool> OpenLogDirectory()
    {
        var directory = LogDirectory;
        if (string.IsNullOrWhiteSpace(directory))
        {
            return ResultModel<bool>.Failure("日志目录不可用。", "feedback_log_dir_unavailable");
        }

        return ExternalLauncher.TryOpenDirectory(directory)
            ? ResultModel<bool>.Success(true)
            : ResultModel<bool>.Failure("无法打开日志目录，请手动前往该路径。", "feedback_open_log_dir_failed");
    }

    private static async Task<string> BuildMarkdownAsync(
        string currentAppVersion,
        FeedbackReportOptionsDto options,
        AppShellSettingsDto settings,
        IReadOnlyList<ProjectWorkspaceDto> projects,
        string logDirectory,
        IReadOnlyList<LogFileEntry> logFiles,
        CancellationToken cancellationToken)
    {
        var maskNames = options.MaskNames;
        var builder = new StringBuilder();

        builder.AppendLine("## 环境");
        builder.AppendLine($"- ApixPress: {currentAppVersion}");
        builder.AppendLine($"- 系统: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
        builder.AppendLine($"- 区域: {CultureInfo.CurrentCulture.Name} / 时区 {TimeZoneInfo.Local.Id}");
        builder.AppendLine($"- .NET: {Environment.Version}");
        builder.AppendLine();

        builder.AppendLine("## 设置");
        builder.AppendLine($"- 请求超时: {settings.RequestTimeoutMilliseconds} ms");
        builder.AppendLine($"- SSL 证书验证: {(settings.ValidateSslCertificate ? "开启" : "关闭")}");
        builder.AppendLine($"- 自动重定向: {(settings.AutoFollowRedirects ? "开启" : "关闭")}");
        builder.AppendLine($"- 发送 no-cache 头: {(settings.SendNoCacheHeader ? "开启" : "关闭")}");
        builder.AppendLine($"- 详细日志: {(settings.EnableVerboseLogging ? "开启" : "关闭")}");
        builder.AppendLine($"- 更新提醒: {(settings.EnableUpdateReminder ? "开启" : "关闭")}");
        builder.AppendLine($"- 强调色: {settings.AccentTheme}");
        builder.AppendLine();

        builder.AppendLine("## 项目");
        builder.AppendLine($"- 共 {projects.Count} 个");

        builder.AppendLine();
        builder.AppendLine("## 最近日志");
        if (!options.IncludeLogs)
        {
            builder.AppendLine("- 未附带日志（已关闭「附上最近的日志」）");
        }
        else if (logFiles.Count == 0)
        {
            builder.AppendLine("- 未找到崩溃 / 耗时日志文件");
        }
        else
        {
            if (maskNames && !string.IsNullOrWhiteSpace(logDirectory))
            {
                builder.AppendLine($"- 日志目录: {MaskDirectoryPath(logDirectory)}（完整路径已脱敏）");
            }

            var projectNames = maskNames
                ? projects.Select(project => project.Name)
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .OrderByDescending(name => name.Length)
                    .ToArray()
                : [];

            foreach (var file in logFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var tail = await ReadTailAsStringAsync(file.FilePath, cancellationToken);
                var tailLines = RedactLogTail(tail, maskNames, projectNames).ToArray();
                builder.AppendLine();
                builder.AppendLine($"### {file.FileName}（末尾 {tailLines.Length} 行）");
                builder.AppendLine("```log");
                foreach (var line in tailLines)
                {
                    builder.AppendLine(line);
                }

                builder.AppendLine("```");
            }
        }

        return builder.ToString();
    }

    /// <summary>日志尾部脱敏：替换项目名与绝对路径（保守正则，宁多勿漏）。</summary>
    private static IEnumerable<string> RedactLogTail(string tail, bool maskNames, IReadOnlyList<string> projectNames)
    {
        foreach (var rawLine in tail.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (!maskNames)
            {
                yield return line;
                continue;
            }

            foreach (var projectName in projectNames)
            {
                line = line.Replace(projectName, "<项目>", StringComparison.Ordinal);
            }

            yield return ExternalLauncher.AbsolutePathPattern().Replace(line, "<路径>");
        }
    }

    private static string MaskDirectoryPath(string directoryPath)
    {
        return ExternalLauncher.AbsolutePathPattern().Replace(directoryPath, "<盘符>");
    }

    private static IReadOnlyList<LogFileEntry> CollectRecentLogFiles(string logDirectory)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(logDirectory) || !Directory.Exists(logDirectory))
            {
                return [];
            }

            return Directory.EnumerateFiles(logDirectory, "*.log")
                .Where(path =>
                {
                    var name = Path.GetFileName(path);
                    return name.StartsWith("crash-", StringComparison.OrdinalIgnoreCase)
                        || name.StartsWith("perf-", StringComparison.OrdinalIgnoreCase);
                })
                .OrderByDescending(Path.GetFileName)
                .GroupBy(path => Path.GetFileName(path)!.StartsWith("crash-", StringComparison.OrdinalIgnoreCase)
                    ? "crash"
                    : "perf")
                .SelectMany(group => group.Take(MaxLogFilesPerCategory))
                .Select(path => new LogFileEntry(path, Path.GetFileName(path)!))
                .ToArray();
        }
        catch
        {
            // 日志枚举失败不影响报告主体：退化为「未找到日志」
            return [];
        }
    }

    /// <summary>反向块读尾部行：文件被写进程持有时仍可共享读；超大文件只读尾部块。</summary>
    private static async Task<string> ReadTailAsStringAsync(string filePath, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var length = stream.Length;
            if (length == 0)
            {
                return string.Empty;
            }

            var readLength = (int)Math.Min(length, TailChunkBytes);
            var buffer = new byte[readLength];
            stream.Seek(length - readLength, SeekOrigin.Begin);
            var offset = 0;
            while (offset < readLength)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(offset, readLength - offset), cancellationToken);
                if (read <= 0)
                {
                    break;
                }

                offset += read;
            }

            var text = Encoding.UTF8.GetString(buffer, 0, offset);
            if (length > readLength)
            {
                // 块首行可能被切断：丢弃首个不完整行
                var firstNewLine = text.IndexOf('\n');
                text = firstNewLine >= 0 ? text[(firstNewLine + 1)..] : string.Empty;
            }

            var lines = text.Split('\n')
                .Select(line => line.TrimEnd('\r'))
                .ToList();
            // 文件以换行结尾时末元素为空行：不计入尾部
            if (lines.Count > 0 && lines[^1].Length == 0)
            {
                lines.RemoveAt(lines.Count - 1);
            }

            return string.Join('\n', lines.Count > MaxTailLinesPerFile
                ? lines[^MaxTailLinesPerFile..]
                : lines);
        }
        catch
        {
            return string.Empty;
        }
    }

    private sealed record LogFileEntry(string FilePath, string FileName);
}
