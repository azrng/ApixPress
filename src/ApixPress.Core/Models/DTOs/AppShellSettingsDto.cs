namespace ApixPress.App.Models.DTOs;

public sealed class AppShellSettingsDto
{
    public string StorageDirectoryPath { get; init; } = string.Empty;

    public int RequestTimeoutMilliseconds { get; init; } = 30000;

    public bool ValidateSslCertificate { get; init; } = true;

    public bool AutoFollowRedirects { get; init; } = true;

    public bool SendNoCacheHeader { get; init; }

    public bool EnableVerboseLogging { get; init; }

    public bool EnableUpdateReminder { get; init; } = true;

    /// <summary>应用皮肤标识，旧配置缺少该字段时采用经典深色。</summary>
    public string SkinId { get; init; } = "classic-dark";

    /// <summary>强调色预设标识（teal/blue/purple），对应 AccentPaletteService 预设表（T123）</summary>
    public string AccentTheme { get; init; } = "teal";

    /// <summary>反馈报告是否隐藏项目与文件名称（T142），默认开启脱敏</summary>
    public bool FeedbackMaskNames { get; init; } = true;

    /// <summary>反馈报告是否附带最近的崩溃 / 耗时日志尾部（T142），默认开启</summary>
    public bool FeedbackIncludeLogs { get; init; } = true;
}
