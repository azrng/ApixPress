namespace ApixPress.App.Models.DTOs;

public sealed class RequestAuthDto
{
    public const string Inherit = "inherit";
    public const string None = "none";
    public const string Bearer = "bearer";
    public const string Basic = "basic";
    public const string ApiKey = "apiKey";

    public string Mode { get; init; } = None;
    public string? CredentialVariable { get; init; }
    public string? BasicUsername { get; init; }
    public string? ApiKeyName { get; init; }
    public string? ApiKeyLocation { get; init; }
}

public sealed class AppliedRequestAuthDto
{
    public string Mode { get; init; } = string.Empty;
    public string Source { get; init; } = string.Empty;
    public string Location { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
}
