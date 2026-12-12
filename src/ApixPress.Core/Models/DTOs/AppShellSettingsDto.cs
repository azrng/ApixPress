namespace ApixPress.App.Models.DTOs;

public sealed record AppShellSettingsDto
{
    public const string ProxySystem = "system";
    public const string ProxyDirect = "direct";
    public const string ProxyManual = "manual";

    public string StorageDirectoryPath { get; init; } = string.Empty;

    public int RequestTimeoutMilliseconds { get; init; } = 30000;

    public bool ValidateSslCertificate { get; init; } = true;

    public bool AutoFollowRedirects { get; init; } = true;

    public bool SendNoCacheHeader { get; init; }

    public string RequestProxyMode { get; init; } = ProxySystem;

    public string RequestProxyAddress { get; init; } = string.Empty;

    public bool RequestProxyBypassLocal { get; init; } = true;

    public bool EnableVerboseLogging { get; init; }

    public bool EnableUpdateReminder { get; init; } = true;

    /// <summary>应用皮肤标识，旧配置缺少该字段时采用经典深色。</summary>
    public string SkinId { get; init; } = "classic-dark";

    /// <summary>强调色预设标识（teal/blue/purple），对应 AccentPaletteService 预设表（T123）</summary>
    public string AccentTheme { get; init; } = "teal";

    /// <summary>背景图标识；空值关闭背景图，内置图使用固定标识，其余为应用管理的文件名。</summary>
    public string BackgroundImageFileName { get; init; } = string.Empty;

    /// <summary>背景遮罩强度（百分比）。</summary>
    public int BackgroundOverlayPercent { get; init; } = 75;

    /// <summary>同时在首页、项目起始页和请求历史详情显示背景。</summary>
    public bool BackgroundOnAdditionalPages { get; init; }

    /// <summary>反馈报告是否隐藏项目与文件名称（T142），默认开启脱敏</summary>
    public bool FeedbackMaskNames { get; init; } = true;

    /// <summary>反馈报告是否附带最近的崩溃 / 耗时日志尾部（T142），默认开启</summary>
    public bool FeedbackIncludeLogs { get; init; } = true;

    // ── WebDAV 云同步（T145 / CON-T145 §1）：旧 settings.json 缺这些字段时按默认值兼容 ──

    /// <summary>自动备份开关；关闭时仍可手动立即备份与拉取</summary>
    public bool SyncEnabled { get; init; }

    /// <summary>WebDAV 基地址，规范化后以 / 结尾；默认空，输入框占位符提示坚果云地址</summary>
    public string SyncUrl { get; init; } = string.Empty;

    /// <summary>WebDAV 账号</summary>
    public string SyncUser { get; init; } = string.Empty;

    /// <summary>WebDAV 应用密码（本机密文持久化口径见 REQ-T145 业务规则 9）</summary>
    public string SyncToken { get; init; } = string.Empty;

    /// <summary>快照加密口令（空=未设置，不允许任何上云操作；丢失=云端备份作废）</summary>
    public string SyncBackupKey { get; init; } = string.Empty;

    /// <summary>自动备份间隔档位分钟数，允许 30 / 60 / 180 / 1440</summary>
    public int SyncIntervalMinutes { get; init; } = 60;

    /// <summary>云端保留快照数，最小 1</summary>
    public int SyncKeepCount { get; init; } = 10;

    /// <summary>快照是否包含请求历史，默认不含</summary>
    public bool SyncIncludeHistory { get; init; }

    /// <summary>上次备份结束时刻 ISO 8601；空=从未备份</summary>
    public string SyncLastAt { get; init; } = string.Empty;

    /// <summary>上次备份结果</summary>
    public bool SyncLastOk { get; init; }

    /// <summary>上次失败可读原因（不含凭据与口令）</summary>
    public string SyncLastError { get; init; } = string.Empty;

    // 避免记录类型默认展开同步密钥等字段。
    public override string ToString() => nameof(AppShellSettingsDto);
}
