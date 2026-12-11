namespace ApixPress.App.Theming;

internal static class AppSkins
{
    internal const string ClassicId = "classic-dark";
    internal const string SkinAccentId = "skin-default";

    internal static readonly IReadOnlyList<AppSkin> All =
    [
        new(ClassicId, "经典深色", false, "#11171D", "#171E25", "#1A222B", "#131A20",
            "#F0F5F8", "#AEBCC9", "#44E7D4", "#08201E", 12),
        new("graphite-purple", "石墨紫", false, "#191A20", "#1D1E25", "#23242C", "#1A1B23",
            "#F0EFF5", "#B5B4C5", "#B9A4FF", "#231738", 6),
        new("mist-blue", "雾白蓝", true, "#EDF2F7", "#F3F7FB", "#FFFFFF", "#F8FAFD",
            "#18283C", "#4B5E74", "#2459AD", "#FFFFFF", 10),
        new("warm-sand", "暖砂浅色", true, "#EFE7DA", "#F6EDDF", "#FFFBF3", "#FBF2E4",
            "#33271F", "#665144", "#885239", "#FFF9F0", 16),
        new("rose-pink", "少女粉", true, "#F3CBE0", "#F9DAEB", "#FFEAF5", "#FFF4FA",
            "#39243A", "#64475E", "#AA1F63", "#FFF7FB", 14)
    ];

    internal static AppSkin Resolve(string? id) =>
        All.FirstOrDefault(skin => string.Equals(skin.Id, id, StringComparison.OrdinalIgnoreCase)) ?? All[0];
}
