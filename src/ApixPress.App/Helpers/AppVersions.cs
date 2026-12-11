using System.Reflection;

namespace ApixPress.App.Helpers;

/// <summary>
/// 更新链路统一版本比较：清单版本、当前程序集版本与待安装登记共用同一套
/// 归一化（剥离 +metadata、缺失段补 0）与比较语义，避免多处实现漂移。
/// </summary>
public static class AppVersions
{
    /// <summary>当前程序集版本（InformationalVersion 优先，剥离 +metadata），更新链路与关于页共用。</summary>
    public static string ResolveCurrentAppVersion()
    {
        var assembly = typeof(AppVersions).Assembly;
        var informationalVersion = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;

        if (!string.IsNullOrWhiteSpace(informationalVersion))
        {
            var metadataSeparatorIndex = informationalVersion.IndexOf('+');
            if (metadataSeparatorIndex >= 0)
            {
                informationalVersion = informationalVersion[..metadataSeparatorIndex];
            }

            informationalVersion = informationalVersion.Trim();
            if (!string.IsNullOrWhiteSpace(informationalVersion))
            {
                return informationalVersion;
            }
        }

        return assembly.GetName().Version?.ToString() ?? "1.0.0.0";
    }

    public static string Normalize(string version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return string.Empty;
        }

        var normalized = version.Trim();
        var metadataSeparatorIndex = normalized.IndexOf('+');
        if (metadataSeparatorIndex >= 0)
        {
            normalized = normalized[..metadataSeparatorIndex];
        }

        return normalized.Trim();
    }

    public static bool TryParse(string version, out Version parsedVersion)
    {
        if (!Version.TryParse(Normalize(version), out var rawVersion))
        {
            parsedVersion = new Version(0, 0, 0, 0);
            return false;
        }

        parsedVersion = new Version(
            rawVersion.Major,
            rawVersion.Minor,
            rawVersion.Build < 0 ? 0 : rawVersion.Build,
            rawVersion.Revision < 0 ? 0 : rawVersion.Revision);
        return true;
    }

    /// <summary>返回可比较版本；无法解析时按 0.0.0.0 处理（与更新清单容错语义一致）。</summary>
    public static Version Parse(string version)
    {
        return TryParse(version, out var parsedVersion)
            ? parsedVersion
            : new Version(0, 0, 0, 0);
    }
}
