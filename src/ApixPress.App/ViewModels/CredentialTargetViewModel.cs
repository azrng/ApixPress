using CommunityToolkit.Mvvm.Input;
using Irihi.Avalonia.Shared.Contracts;
using Ursa.Controls;

namespace ApixPress.App.ViewModels;

public sealed partial class CredentialTargetViewModel(
    string environment, string origin, string target, string source) : IDialogContext
{
    public string Origin { get; } = $"当前环境  {environment} · {origin}";
    public string Target { get; } = target;
    public string Source { get; } = $"凭据来源  {source}";

    public event EventHandler<object?>? RequestClose;
    public void Close() => RequestClose?.Invoke(this, DialogResult.Cancel);

    [RelayCommand]
    private void Cancel() => Close();

    [RelayCommand]
    private void Confirm() => RequestClose?.Invoke(this, DialogResult.OK);
}
