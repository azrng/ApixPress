using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using ApixPress.App.Helpers;
using ApixPress.App.Messages;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;
using ApixPress.App.ViewModels.Base;

namespace ApixPress.App.ViewModels;

public partial class EnvironmentPanelViewModel : ViewModelBase
{
    private readonly IEnvironmentVariableService _environmentVariableService;
    private readonly IMessenger? _messenger;
    private CancellationTokenSource? _loadProjectCancellationTokenSource;
    private CancellationTokenSource? _activateEnvironmentCancellationTokenSource;
    private string _currentProjectId = string.Empty;
    private bool _activationInProgress;

    public event Action<ProjectEnvironmentItemViewModel?>? SelectedEnvironmentChanged;

    public event Action? SelectedBaseUrlChanged;

    public EnvironmentPanelViewModel(
        IEnvironmentVariableService environmentVariableService,
        IMessenger? messenger = null)
    {
        _environmentVariableService = environmentVariableService;
        _messenger = messenger;
    }

    public BatchObservableCollection<ProjectEnvironmentItemViewModel> Environments { get; } = [];

    [ObservableProperty]
    private ProjectEnvironmentItemViewModel? selectedEnvironment;

    [ObservableProperty]
    private bool isRemoveEnvironmentConfirmOpen;

    public bool HasSelectedEnvironment => SelectedEnvironment is not null && !string.IsNullOrWhiteSpace(SelectedEnvironment.Id);

    public string ActiveEnvironmentName => SelectedEnvironment?.SavedName ?? string.Empty;

    public string EnvironmentChipText => string.IsNullOrWhiteSpace(ActiveEnvironmentName) ? "环境" : ActiveEnvironmentName;

    protected override void DisposeManaged()
    {
        CancellationTokenSourceHelper.CancelAndDispose(ref _loadProjectCancellationTokenSource);
        CancellationTokenSourceHelper.CancelAndDispose(ref _activateEnvironmentCancellationTokenSource);
        SelectedEnvironmentChanged = null;
        SelectedBaseUrlChanged = null;
    }

    public async Task LoadProjectAsync(string projectId, string? preferredEnvironmentId = null)
    {
        if (IsDisposed)
        {
            return;
        }

        var cancellationToken = CancellationTokenSourceHelper.Refresh(ref _loadProjectCancellationTokenSource).Token;
        CancellationTokenSourceHelper.CancelAndDispose(ref _activateEnvironmentCancellationTokenSource);
        try
        {
            var drafts = string.Equals(_currentProjectId, projectId, StringComparison.OrdinalIgnoreCase)
                ? Environments.Where(item => item.HasUnsavedChanges).ToDictionary(item => item.Id, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, ProjectEnvironmentItemViewModel>(StringComparer.OrdinalIgnoreCase);

            if (string.IsNullOrWhiteSpace(projectId))
            {
                ClearProjectContext();
                return;
            }

            var environments = await _environmentVariableService.GetEnvironmentsAsync(projectId, cancellationToken);
            var items = environments.Select(environment =>
                drafts.TryGetValue(environment.Id, out var draft) ? draft : CreateEnvironmentItem(environment)).ToList();
            items.AddRange(drafts.Values.Where(item => !item.IsPersisted));

            // 一次性加载变量，配置就绪后再替换请求使用的环境快照。
            var variablesByEnvironment = await _environmentVariableService.GetVariablesByEnvironmentIdsAsync(
                items.Select(item => item.Id),
                cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var item in items)
            {
                variablesByEnvironment.TryGetValue(item.Id, out var variables);
                var environment = environments.FirstOrDefault(value => value.Id == item.Id);
                if (environment is null) continue;
                if (!drafts.ContainsKey(item.Id))
                {
                    item.Variables.ReplaceWith((variables ?? []).Select(CreateVariableItem));
                }
                item.SetSavedState(environment, variables ?? []);
            }

            _currentProjectId = projectId;
            Environments.ReplaceWith(items);
            SelectedEnvironment = ResolveSelection(items, preferredEnvironmentId);
            UpdateActiveFlags(SelectedEnvironment?.Id ?? string.Empty);
            NotifySelectionState();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    public void ClearProjectContext()
    {
        CancellationTokenSourceHelper.CancelAndDispose(ref _loadProjectCancellationTokenSource);
        CancellationTokenSourceHelper.CancelAndDispose(ref _activateEnvironmentCancellationTokenSource);
        _currentProjectId = string.Empty;
        Environments.Clear();
        SelectedEnvironment = null;
        NotifySelectionState();
    }

    public ProjectEnvironmentDto? GetSelectedEnvironmentDto()
    {
        if (SelectedEnvironment is null)
        {
            return null;
        }

        return new ProjectEnvironmentDto
        {
            Id = SelectedEnvironment.Id,
            ProjectId = SelectedEnvironment.ProjectId,
            Name = SelectedEnvironment.SavedName,
            BaseUrl = SelectedEnvironment.SavedBaseUrl,
            ExecutionVariables = SelectedEnvironment.SavedVariables,
            IsActive = SelectedEnvironment.IsActive,
            SortOrder = SelectedEnvironment.SortOrder
        };
    }

    public async Task<bool> ApplyImportedBaseUrlAsync(string baseUrl)
    {
        if (IsDisposed || string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(_currentProjectId))
        {
            return false;
        }

        var applied = await _environmentVariableService.ApplyImportedBaseUrlAsync(_currentProjectId, baseUrl, CancellationToken.None);
        if (applied is null)
        {
            return false;
        }

        var existing = Environments.FirstOrDefault(item => string.Equals(item.Id, applied.Id, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            return false;
        }

        if (existing.BaseUrl == existing.SavedBaseUrl)
        {
            existing.BaseUrl = applied.BaseUrl;
        }
        existing.SetSavedState(applied, existing.SavedVariables);
        if (ReferenceEquals(existing, SelectedEnvironment)) SelectedBaseUrlChanged?.Invoke();
        return true;
    }

    [RelayCommand]
    private async Task SelectEnvironmentAsync(ProjectEnvironmentItemViewModel? item) =>
        await ActivateEnvironmentAsync(item);

    internal async Task<bool> ActivateEnvironmentAsync(ProjectEnvironmentItemViewModel? item)
    {
        if (IsDisposed || _activationInProgress || item is not { IsPersisted: true }
            || string.IsNullOrWhiteSpace(_currentProjectId) || !Environments.Contains(item))
            return false;
        if (ReferenceEquals(item, SelectedEnvironment))
            return true;

        _activationInProgress = true;
        var cancellationToken = CancellationTokenSourceHelper.Refresh(ref _activateEnvironmentCancellationTokenSource).Token;
        try
        {
            var result = await _environmentVariableService.SetActiveEnvironmentAsync(_currentProjectId, item.Id, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!result.IsSuccess)
            {
                _messenger?.Send(new StatusMessageRequest($"环境切换失败：{result.Message}"));
                return false;
            }

            UpdateActiveFlags(item.Id);
            SelectedEnvironment = item;
            SelectedEnvironmentChanged?.Invoke(item);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception)
        {
            _messenger?.Send(new StatusMessageRequest("环境切换失败，请重试。"));
            return false;
        }
        finally
        {
            _activationInProgress = false;
        }
    }

    [RelayCommand]
    private Task AddEnvironmentAsync()
    {
        if (string.IsNullOrWhiteSpace(_currentProjectId))
        {
            return Task.CompletedTask;
        }

        Environments.Add(new ProjectEnvironmentItemViewModel
        {
            Id = Guid.NewGuid().ToString("N"),
            ProjectId = _currentProjectId,
            Name = BuildNextEnvironmentName(),
            BaseUrl = string.Empty,
            SortOrder = Environments.Count + 1
        });
        return Task.CompletedTask;
    }

    // 抽屉底部全局保存：把全部环境与其变量依次入库
    [RelayCommand]
    private async Task SaveAllEnvironmentsAsync()
    {
        var failedCount = 0;
        var lastFailure = string.Empty;
        foreach (var item in Environments.ToList())
        {
            if (!await SaveEnvironmentCoreAsync(item))
            {
                failedCount++;
                lastFailure = item.Name;
            }
        }

        if (failedCount > 0)
        {
            _messenger?.Send(new StatusMessageRequest(
                failedCount == Environments.Count
                    ? $"环境保存全部失败（{failedCount} 个），请检查后重试。"
                    : $"环境保存完成，{failedCount} 个失败（如「{lastFailure}」），请检查后重新保存。"));
        }
        else
        {
            _messenger?.Send(new StatusMessageRequest($"已保存全部环境（{Environments.Count} 个）。"));
        }
    }

    [RelayCommand]
    private async Task SaveEnvironmentAsync(ProjectEnvironmentItemViewModel? item)
    {
        if (await SaveEnvironmentCoreAsync(item) && item is not null)
        {
            _messenger?.Send(new StatusMessageRequest($"环境「{item.Name}」已保存。"));
        }
    }

    /// <summary>保存单个环境与其变量；返回是否全部成功，失败时经状态栏反馈原因。</summary>
    internal async Task<bool> SaveEnvironmentCoreAsync(ProjectEnvironmentItemViewModel? item)
    {
        if (item is null || string.IsNullOrWhiteSpace(_currentProjectId))
        {
            return false;
        }

        var draft = new ProjectEnvironmentDto
        {
            Id = item.Id,
            ProjectId = _currentProjectId,
            Name = item.Name,
            BaseUrl = item.BaseUrl,
            IsActive = item.IsActive,
            SortOrder = item.SortOrder
        };
        var variables = item.Variables.Select(variable => new EnvironmentVariableDto
        {
            Id = variable.Id,
            EnvironmentId = item.Id,
            EnvironmentName = item.Name,
            Key = variable.Key,
            Value = variable.Value,
            IsEnabled = variable.IsEnabled
        }).ToList();
        Azrng.Core.Results.IResultModel<EnvironmentConfigurationDto> saveResult;
        try
        {
            saveResult = await _environmentVariableService.SaveConfigurationAsync(draft, variables, CancellationToken.None);
        }
        catch (Exception)
        {
            _messenger?.Send(new StatusMessageRequest($"环境「{item.Name}」保存失败，请检查数据后重试。"));
            return false;
        }

        if (!saveResult.IsSuccess || saveResult.Data is null)
        {
            _messenger?.Send(new StatusMessageRequest($"环境「{item.Name}」保存失败：{saveResult.Message}"));
            return false;
        }

        var saved = saveResult.Data;
        if (item.BaseUrl == draft.BaseUrl)
        {
            item.BaseUrl = saved.Environment.BaseUrl;
        }
        ApplySavedEnvironment(item, saved.Environment);
        ApplySavedVariables(item, saved.Variables);
        item.SetSavedState(saved.Environment, saved.Variables);
        if (SelectedEnvironment is null && saved.Environment.IsActive)
        {
            UpdateActiveFlags(item.Id);
            SelectedEnvironment = item;
            SelectedEnvironmentChanged?.Invoke(item);
        }
        if (ReferenceEquals(item, SelectedEnvironment))
        {
            NotifySelectionState();
            SelectedBaseUrlChanged?.Invoke();
            _messenger?.Send(new WorkspaceStateChangedMessage(WorkspaceStateChangeFlags.ShellState));
        }
        return true;
    }

    [RelayCommand]
    private async Task RemoveEnvironmentAsync(ProjectEnvironmentItemViewModel? item)
    {
        if (item is null || string.IsNullOrWhiteSpace(_currentProjectId))
        {
            return;
        }

        if (!item.IsPersisted)
        {
            Environments.Remove(item);
            return;
        }

        var result = await _environmentVariableService.DeleteEnvironmentAsync(_currentProjectId, item.Id, CancellationToken.None);
        if (result.IsSuccess)
        {
            Environments.Remove(item);
            if (ReferenceEquals(SelectedEnvironment, item))
            {
                var nextSelection = Environments.FirstOrDefault(environment => environment.IsActive) ?? Environments.FirstOrDefault(environment => environment.IsPersisted);
                UpdateActiveFlags(nextSelection?.Id ?? string.Empty);
                SelectedEnvironment = nextSelection;
                SelectedEnvironmentChanged?.Invoke(nextSelection);
            }
        }
    }

    [RelayCommand]
    private void AddVariable(ProjectEnvironmentItemViewModel? item)
    {
        if (item is null || string.IsNullOrWhiteSpace(item.Id))
        {
            return;
        }

        item.Variables.Add(new EnvironmentVariableItemViewModel
        {
            EnvironmentId = item.Id,
            EnvironmentName = item.Name,
            Key = string.Empty,
            Value = string.Empty,
            IsEnabled = true
        });
    }

    [RelayCommand]
    private void RemoveVariable(EnvironmentVariableItemViewModel? variable)
    {
        if (variable is null)
        {
            return;
        }

        var owner = Environments.FirstOrDefault(environment => string.Equals(environment.Id, variable.EnvironmentId, StringComparison.OrdinalIgnoreCase));
        owner?.Variables.Remove(variable);
    }

    private ProjectEnvironmentItemViewModel? ResolveSelection(IReadOnlyList<ProjectEnvironmentItemViewModel> items, string? preferredEnvironmentId)
    {
        if (!string.IsNullOrWhiteSpace(preferredEnvironmentId))
        {
            var preferred = items.FirstOrDefault(item => string.Equals(item.Id, preferredEnvironmentId, StringComparison.OrdinalIgnoreCase));
            if (preferred is not null)
            {
                return preferred;
            }
        }

        if (!string.IsNullOrWhiteSpace(SelectedEnvironment?.Id))
        {
            var current = items.FirstOrDefault(item => string.Equals(item.Id, SelectedEnvironment.Id, StringComparison.OrdinalIgnoreCase));
            if (current is not null)
            {
                return current;
            }
        }

        return items.FirstOrDefault(item => item.IsActive) ?? items.FirstOrDefault();
    }

    private string BuildNextEnvironmentName()
    {
        var index = 1;
        while (true)
        {
            var name = $"新环境 {index}";
            if (!Environments.Any(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                return name;
            }

            index++;
        }
    }

    private void UpdateActiveFlags(string environmentId)
    {
        foreach (var environment in Environments)
        {
            environment.IsActive = string.Equals(environment.Id, environmentId, StringComparison.OrdinalIgnoreCase);
        }
    }

    private void NotifySelectionState()
    {
        OnPropertyChanged(nameof(HasSelectedEnvironment));
        OnPropertyChanged(nameof(ActiveEnvironmentName));
        OnPropertyChanged(nameof(EnvironmentChipText));
    }

    private void ApplySavedEnvironment(ProjectEnvironmentItemViewModel item, ProjectEnvironmentDto environment)
    {
        // 新增场景：保存成功后把服务端分配的 Id 回填到卡片
        if (string.IsNullOrWhiteSpace(item.Id))
        {
            item.Id = environment.Id;
        }

        item.ProjectId = environment.ProjectId;
        item.SortOrder = environment.SortOrder;
        UpdateActiveFlags(item.IsActive ? item.Id : (SelectedEnvironment?.Id ?? string.Empty));
    }

    private void ApplySavedVariables(ProjectEnvironmentItemViewModel item, IReadOnlyList<EnvironmentVariableDto> variables)
    {
        // 以服务端返回为准回填 Id/EnvironmentId（新增变量入库后才有 Id），不整表替换避免打断编辑
        foreach (var variable in item.Variables)
        {
            var saved = variables.FirstOrDefault(candidate => string.Equals(candidate.Key, variable.Key, StringComparison.Ordinal)
                && string.Equals(candidate.Value, variable.Value, StringComparison.Ordinal)
                && candidate.IsEnabled == variable.IsEnabled);
            if (saved is null)
            {
                continue;
            }

            variable.Id = saved.Id;
            variable.EnvironmentId = saved.EnvironmentId;
            variable.EnvironmentName = saved.EnvironmentName;
        }
    }

    private static ProjectEnvironmentItemViewModel CreateEnvironmentItem(ProjectEnvironmentDto environment)
    {
        return new ProjectEnvironmentItemViewModel
        {
            Id = environment.Id,
            ProjectId = environment.ProjectId,
            Name = environment.Name,
            BaseUrl = environment.BaseUrl,
            IsActive = environment.IsActive,
            SortOrder = environment.SortOrder
        };
    }

    private static EnvironmentVariableItemViewModel CreateVariableItem(EnvironmentVariableDto item)
    {
        return new EnvironmentVariableItemViewModel
        {
            Id = item.Id,
            EnvironmentId = item.EnvironmentId,
            EnvironmentName = item.EnvironmentName,
            Key = item.Key,
            Value = item.Value,
            IsEnabled = item.IsEnabled
        };
    }

    partial void OnSelectedEnvironmentChanged(ProjectEnvironmentItemViewModel? value)
    {
        if (IsDisposed)
        {
            return;
        }

        UpdateSelectionFlags(value);
        NotifySelectionState();
    }

    private void UpdateSelectionFlags(ProjectEnvironmentItemViewModel? selected)
    {
        foreach (var environment in Environments)
        {
            environment.IsSelected = ReferenceEquals(environment, selected);
        }
    }

}
