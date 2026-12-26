using ApixPress.App.Models.DTOs;

namespace ApixPress.App.Services.Interfaces;

public sealed class RequestAuthExecutionContext
{
    public ProjectHttpAuthSettingsDto? InterfaceRoot { get; init; }
    public Func<string, string, string, Task<bool>>? ConfirmCredentialTargetAsync { get; init; }
    public string TemporaryCredential { get; init; } = string.Empty;
}
