using ApixPress.App.Services.Interfaces;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Irihi.Avalonia.Shared.Contracts;

namespace ApixPress.App.ViewModels;

internal sealed partial class EnvironmentManagerViewModel : ObservableObject, IDialogContext
{
    private readonly IClipboardService _clipboardService;

    internal EnvironmentManagerViewModel(EnvironmentPanelViewModel panel, IClipboardService clipboardService)
    {
        Panel = panel;
        _clipboardService = clipboardService;
    }

    public EnvironmentPanelViewModel Panel { get; }
    public bool HasEditingEnvironment => EditingEnvironment is not null;
    public bool ShowEmptyState => !IsLoading && !HasEditingEnvironment;

    public event EventHandler<object?>? RequestClose;
    internal event Action? FocusBaseUrlRequested;

    [RelayCommand]
    public void Close()
    {
        if (!IsWorking)
            RequestClose?.Invoke(this, null);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEditingEnvironment))]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    private ProjectEnvironmentItemViewModel? editingEnvironment;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    private bool isLoading = true;

    [ObservableProperty]
    private bool isWorking;

    [ObservableProperty]
    private string nameError = string.Empty;

    [ObservableProperty]
    private string status = string.Empty;

    partial void OnEditingEnvironmentChanged(ProjectEnvironmentItemViewModel? value)
    {
        NameError = string.Empty;
        Status = string.Empty;
    }

    internal async Task LoadAsync(string projectId)
    {
        try
        {
            await Panel.LoadProjectAsync(projectId);
            EditingEnvironment = Panel.SelectedEnvironment;
        }
        finally
        {
            IsLoading = false;
        }
    }

    internal void PrepareToOpen()
    {
        if (EditingEnvironment is null || !Panel.Environments.Contains(EditingEnvironment))
            EditingEnvironment = Panel.SelectedEnvironment ?? Panel.Environments.FirstOrDefault();

        IsLoading = false;
    }

    [RelayCommand]
    private async Task AddEnvironmentAsync()
    {
        await Panel.AddEnvironmentCommand.ExecuteAsync(null);
        EditingEnvironment = Panel.Environments.LastOrDefault();
    }

    [RelayCommand]
    private async Task ActivateAsync()
    {
        if (IsWorking || EditingEnvironment is not { IsPersisted: true } item)
            return;

        IsWorking = true;
        Status = "正在切换环境…";
        try
        {
            Status = await Panel.ActivateEnvironmentAsync(item)
                ? $"当前请求环境已切换为「{item.SavedName}」。"
                : "环境切换失败，请重试。";
        }
        finally
        {
            IsWorking = false;
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (EditingEnvironment is not { HasUnsavedChanges: true } item || IsWorking)
            return;

        if (!Validate(item))
        {
            Status = "请修正标出的字段后保存。";
            if (item.BaseUrlError.Length > 0) FocusBaseUrlRequested?.Invoke();
            return;
        }

        IsWorking = true;
        Status = "正在保存…";
        try
        {
            await Panel.SaveEnvironmentCommand.ExecuteAsync(item);
            Status = item.HasUnsavedChanges ? "保存失败，修改已保留，可重试。" : "环境已保存。";
        }
        finally
        {
            IsWorking = false;
        }
    }

    [RelayCommand]
    private async Task SaveAllAsync()
    {
        if (IsWorking)
            return;

        var drafts = Panel.Environments.Where(item => item.HasUnsavedChanges).ToArray();
        if (drafts.Length == 0)
        {
            Status = "没有待保存的修改。";
            return;
        }

        IsWorking = true;
        Status = "正在保存全部修改…";
        try
        {
            ProjectEnvironmentItemViewModel? firstUnsaved = null;
            var savedCount = 0;
            foreach (var item in drafts)
            {
                if (Validate(item) && await Panel.SaveEnvironmentCoreAsync(item))
                    savedCount++;
                else
                    firstUnsaved ??= item;
            }

            if (firstUnsaved is null)
            {
                Status = $"已保存 {savedCount} 个环境。";
                return;
            }

            EditingEnvironment = firstUnsaved;
            Validate(firstUnsaved);
            if (firstUnsaved.BaseUrlError.Length > 0) FocusBaseUrlRequested?.Invoke();
            Status = $"已保存 {savedCount} 个环境，{drafts.Length - savedCount} 个环境仍有未保存修改。";
        }
        finally
        {
            IsWorking = false;
        }
    }

    [RelayCommand]
    private async Task RemoveEnvironmentAsync()
    {
        if (IsWorking || EditingEnvironment is not { } item)
            return;

        if (item.IsPersisted && Panel.Environments.Count(environment => environment.IsPersisted) <= 1)
        {
            Status = "项目至少需要保留一个已保存的环境。";
            return;
        }

        IsWorking = true;
        try
        {
            await Panel.RemoveEnvironmentCommand.ExecuteAsync(item);
            if (Panel.Environments.Contains(item))
            {
                Status = "删除环境失败，请重试。";
                return;
            }

            EditingEnvironment = Panel.SelectedEnvironment ?? Panel.Environments.FirstOrDefault();
            Status = $"已移除环境「{item.Name}」。";
        }
        catch (Exception)
        {
            Status = "删除环境失败，请重试。";
        }
        finally
        {
            IsWorking = false;
        }
    }

    [RelayCommand]
    private async Task CopyReferenceAsync(EnvironmentVariableItemViewModel? variable)
    {
        if (string.IsNullOrWhiteSpace(variable?.Key))
            return;

        var reference = "{{" + variable.Key.Trim() + "}}";
        try
        {
            Status = await _clipboardService.CopyTextAsync(reference) ? $"已复制 {reference}" : "无法访问剪贴板。";
        }
        catch (Exception)
        {
            Status = "无法访问剪贴板。";
        }
    }

    private bool Validate(ProjectEnvironmentItemViewModel item)
    {
        NameError = string.IsNullOrWhiteSpace(item.Name)
            ? "请输入环境名称。"
            : Panel.Environments.Any(other => !ReferenceEquals(other, item) && other.IsPersisted
                && string.Equals(other.SavedName.Trim(), item.Name.Trim(), StringComparison.OrdinalIgnoreCase))
                ? "该环境名称已经存在。"
                : string.Empty;

        var duplicateKeys = item.Variables.GroupBy(variable => variable.Key?.Trim() ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var variable in item.Variables)
        {
            var key = variable.Key?.Trim() ?? string.Empty;
            variable.KeyError = key switch
            {
                "" => "请输入变量名。",
                _ when key.Equals("BaseUrl", StringComparison.OrdinalIgnoreCase) => "BaseUrl 请在上方「前置 URL」中设置。",
                _ when duplicateKeys.Contains(key) => "变量名重复。",
                _ => string.Empty
            };
        }

        return NameError.Length == 0 && item.BaseUrlError.Length == 0 && item.Variables.All(variable => variable.KeyError.Length == 0);
    }
}
