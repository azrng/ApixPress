using ApixPress.App.Models.DTOs;

namespace ApixPress.App.Services.Interfaces;

public sealed class RequestAuthExecutionContext
{
    public ProjectHttpAuthSettingsDto? InterfaceRoot { get; init; }
    public string TemporaryCredential { get; init; } = string.Empty;
}
