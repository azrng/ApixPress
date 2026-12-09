using System.Collections.ObjectModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ApixPress.App.Helpers;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;
using ApixPress.App.ViewModels.Base;
using Azrng.Core.Results;

namespace ApixPress.App.ViewModels;

public partial class ProjectPanelViewModel : ViewModelBase
{
    private readonly IProjectWorkspaceService _projectWorkspaceService;
    private CancellationTokenSource? _loadProjectsCancellationTokenSource;
    private CancellationTokenSource? _searchDebounceCancellationTokenSource;
    private bool _isUpdatingSelection;
    private List<ProjectWorkspaceItemViewModel> _allProjects = [];
    private ICommand? _openProjectCardCommand;
    private ICommand? _openProjectSettingsCardCommand;

    public event Action<ProjectWorkspaceItemViewModel?>? SelectedProjectChanged;
    public event Action? ProjectCreated;

    public ProjectPanelViewModel(IProjectWorkspaceService projectWorkspaceService)
    {
        _projectWorkspaceService = projectWorkspaceService;
        Creation = new ProjectCreationViewModel(BuildNextProjectName, CreateProjectAsync);
    }

    public BatchObservableCollection<ProjectWorkspaceItemViewModel> Projects { get; } = [];
    public BatchObservableCollection<ProjectWorkspaceItemViewModel> FilteredProjects { get; } = [];
    public ProjectCreationViewModel Creation { get; }

    [ObservableProperty]
    private ProjectWorkspaceItemViewModel? selectedProject;

    [ObservableProperty]
    private string searchText = string.Empty;

    [ObservableProperty]
    private string sortErrorMessage = string.Empty;

    [ObservableProperty]
    private bool isSavingProjectOrder;

    public bool CanReorderProjects => string.IsNullOrWhiteSpace(SearchText) && !IsSavingProjectOrder;

    public bool HasSortError => !string.IsNullOrWhiteSpace(SortErrorMessage);

    public bool HasSelectedProject => SelectedProject is not null;
    public bool HasProjects => FilteredProjects.Count > 0;
    public bool HasAnyProjects => Projects.Count > 0;

    /// <summary>清除首页关键词并恢复完整项目列表。</summary>
    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    protected override void DisposeManaged()
    {
        CancellationTokenSourceHelper.CancelAndDispose(ref _loadProjectsCancellationTokenSource);
        CancellationTokenSourceHelper.CancelAndDispose(ref _searchDebounceCancellationTokenSource);
        SelectedProjectChanged = null;
        ProjectCreated = null;
    }

    public async Task LoadProjectsAsync(string? preferredProjectId = null, bool autoSelect = true)
    {
        if (IsDisposed)
        {
            return;
        }

        var cancellationToken = CancellationTokenSourceHelper.Refresh(ref _loadProjectsCancellationTokenSource).Token;
        try
        {
            var projects = await PerfLog.MeasureAsync("首页·项目列表加载",
                () => _projectWorkspaceService.GetProjectsAsync(cancellationToken));
            _allProjects = projects.Select(project => new ProjectWorkspaceItemViewModel
            {
                Id = project.Id,
                Name = project.Name,
                Description = project.Description,
                IsDefault = project.IsDefault,
                OpenProjectCommand = _openProjectCardCommand,
                OpenProjectSettingsCommand = _openProjectSettingsCardCommand
            }).ToList();

            Projects.ReplaceWith(_allProjects);
            RefreshFilteredProjects();

            _isUpdatingSelection = true;
            SelectedProject = autoSelect ? ResolveSelection(_allProjects, preferredProjectId) : null;
            _isUpdatingSelection = false;
            OnPropertyChanged(nameof(HasSelectedProject));
            OnPropertyChanged(nameof(HasProjects));
            OnPropertyChanged(nameof(HasAnyProjects));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    public void ClearProjects()
    {
        if (IsDisposed)
        {
            return;
        }

        _allProjects.Clear();
        Projects.Clear();
        FilteredProjects.Clear();
        _isUpdatingSelection = true;
        SelectedProject = null;
        _isUpdatingSelection = false;
        SearchText = string.Empty;
        OnPropertyChanged(nameof(HasSelectedProject));
        OnPropertyChanged(nameof(HasProjects));
        OnPropertyChanged(nameof(HasAnyProjects));
    }

    public async Task MoveProjectAsync(string sourceProjectId, string targetProjectId)
    {
        if (!CanReorderProjects)
        {
            return;
        }

        var sourceIndex = _allProjects.FindIndex(item => string.Equals(item.Id, sourceProjectId, StringComparison.OrdinalIgnoreCase));
        var targetIndex = _allProjects.FindIndex(item => string.Equals(item.Id, targetProjectId, StringComparison.OrdinalIgnoreCase));
        if (sourceIndex < 0 || targetIndex < 0 || sourceIndex == targetIndex)
        {
            return;
        }

        var originalOrder = _allProjects.ToList();
        var reordered = originalOrder.ToList();
        var movingProject = reordered[sourceIndex];
        reordered.RemoveAt(sourceIndex);
        reordered.Insert(targetIndex, movingProject);
        _allProjects = reordered;
        Projects.ReplaceWith(reordered);
        FilteredProjects.ReplaceWith(reordered);
        SortErrorMessage = string.Empty;
        IsSavingProjectOrder = true;

        try
        {
            var result = await _projectWorkspaceService.SetProjectOrderAsync(
                reordered.Select(item => item.Id).ToList(),
                CancellationToken.None);
            if (result.IsSuccess)
            {
                return;
            }
        }
        catch (Exception)
        {
            // 保存失败时恢复内存顺序，并在首页显示简短反馈。
        }
        finally
        {
            IsSavingProjectOrder = false;
        }

        _allProjects = originalOrder;
        Projects.ReplaceWith(originalOrder);
        RefreshFilteredProjects();
        SortErrorMessage = "项目顺序保存失败，已恢复原顺序。";
    }

    private async Task<string?> CreateProjectAsync(string projectName, string projectDescription)
    {
        IResultModel<ProjectWorkspaceDto> result;
        try
        {
            result = await _projectWorkspaceService.SaveAsync(new ProjectWorkspaceDto
            {
                Name = projectName,
                Description = projectDescription,
                IsDefault = Projects.Count == 0
            }, CancellationToken.None);
        }
        catch (Exception exception)
        {
            CrashLog.Write(exception, "新建项目");
            return "项目创建失败，请稍后重试。";
        }

        if (!result.IsSuccess || result.Data is null)
        {
            return string.IsNullOrWhiteSpace(result.Message)
                ? "项目创建失败，请稍后重试。"
                : result.Message;
        }

        var created = CreateProjectItem(result.Data);
        _allProjects.Add(created);
        Projects.Add(created);
        RefreshFilteredProjects();
        _isUpdatingSelection = true;
        SelectedProject = created;
        _isUpdatingSelection = false;
        OnPropertyChanged(nameof(HasSelectedProject));
        OnPropertyChanged(nameof(HasProjects));
        OnPropertyChanged(nameof(HasAnyProjects));
        ProjectCreated?.Invoke();
        return null;
    }

    [RelayCommand]
    private async Task SaveSelectedProjectAsync()
    {
        if (SelectedProject is null)
        {
            return;
        }

        var result = await _projectWorkspaceService.SaveAsync(new ProjectWorkspaceDto
        {
            Id = SelectedProject.Id,
            Name = SelectedProject.Name,
            Description = SelectedProject.Description,
            IsDefault = SelectedProject.IsDefault
        }, CancellationToken.None);

        if (result.IsSuccess && result.Data is not null)
        {
            ApplySavedProject(result.Data);
        }
    }

    [RelayCommand]
    private async Task DeleteSelectedProjectAsync()
    {
        if (SelectedProject is null)
        {
            return;
        }

        await _projectWorkspaceService.DeleteAsync(SelectedProject.Id, CancellationToken.None);
        var deletedProjectId = SelectedProject.Id;
        var deletedItem = SelectedProject;
        _allProjects.RemoveAll(item => string.Equals(item.Id, deletedProjectId, StringComparison.OrdinalIgnoreCase));
        if (deletedItem is not null)
        {
            Projects.Remove(deletedItem);
            FilteredProjects.Remove(deletedItem);
        }

        _isUpdatingSelection = true;
        SelectedProject = null;
        _isUpdatingSelection = false;
        RefreshFilteredProjects();
        OnPropertyChanged(nameof(HasSelectedProject));
        OnPropertyChanged(nameof(HasProjects));
        OnPropertyChanged(nameof(HasAnyProjects));
    }

    [RelayCommand]
    private async Task SetSelectedProjectAsDefaultAsync()
    {
        if (SelectedProject is null)
        {
            return;
        }

        var result = await _projectWorkspaceService.SetDefaultAsync(SelectedProject.Id, CancellationToken.None);
        if (result.IsSuccess && result.Data is not null)
        {
            ApplySavedProject(result.Data);
        }
    }

    private ProjectWorkspaceItemViewModel? ResolveSelection(IReadOnlyList<ProjectWorkspaceItemViewModel> items, string? preferredProjectId)
    {
        if (!string.IsNullOrWhiteSpace(preferredProjectId))
        {
            var preferred = items.FirstOrDefault(item => string.Equals(item.Id, preferredProjectId, StringComparison.OrdinalIgnoreCase));
            if (preferred is not null)
            {
                return preferred;
            }
        }

        if (!string.IsNullOrWhiteSpace(SelectedProject?.Id))
        {
            var current = items.FirstOrDefault(item => string.Equals(item.Id, SelectedProject.Id, StringComparison.OrdinalIgnoreCase));
            if (current is not null)
            {
                return current;
            }
        }

        return items.FirstOrDefault(item => item.IsDefault) ?? items.FirstOrDefault();
    }

    private string BuildNextProjectName()
    {
        var index = 1;
        while (true)
        {
            var name = $"新项目 {index}";
            if (!_allProjects.Any(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                return name;
            }

            index++;
        }
    }

    partial void OnSelectedProjectChanged(ProjectWorkspaceItemViewModel? value)
    {
        OnPropertyChanged(nameof(HasSelectedProject));
        if (_isUpdatingSelection)
        {
            return;
        }

        SelectedProjectChanged?.Invoke(value);
    }

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(CanReorderProjects));
        SortErrorMessage = string.Empty;
        if (string.IsNullOrWhiteSpace(value))
        {
            CancellationTokenSourceHelper.CancelAndDispose(ref _searchDebounceCancellationTokenSource);
            RefreshFilteredProjects();
            OnPropertyChanged(nameof(HasProjects));
            return;
        }

        _ = DebounceSearchAsync();
    }

    partial void OnIsSavingProjectOrderChanged(bool value)
    {
        OnPropertyChanged(nameof(CanReorderProjects));
    }

    partial void OnSortErrorMessageChanged(string value)
    {
        OnPropertyChanged(nameof(HasSortError));
    }

    private async Task DebounceSearchAsync()
    {
        var cts = CancellationTokenSourceHelper.Refresh(ref _searchDebounceCancellationTokenSource);
        try
        {
            await Task.Delay(300, cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        RefreshFilteredProjects();
        OnPropertyChanged(nameof(HasProjects));
        OnPropertyChanged(nameof(HasAnyProjects));
    }

    private void RefreshFilteredProjects()
    {
        var keyword = SearchText.Trim();
        var items = string.IsNullOrWhiteSpace(keyword)
            ? _allProjects
            : _allProjects.Where(item =>
                    item.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                    || item.Description.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                .ToList();

        FilteredProjects.ReplaceWith(items);
    }

    private void ApplySavedProject(ProjectWorkspaceDto project)
    {
        foreach (var item in _allProjects)
        {
            item.IsDefault = string.Equals(item.Id, project.Id, StringComparison.OrdinalIgnoreCase)
                ? project.IsDefault
                : item.IsDefault && !project.IsDefault
                    ? false
                    : item.IsDefault;
        }

        var existing = _allProjects.FirstOrDefault(item => string.Equals(item.Id, project.Id, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            existing = CreateProjectItem(project);
            _allProjects.Add(existing);
            Projects.Add(existing);
        }
        else
        {
            existing.Name = project.Name;
            existing.Description = project.Description;
            existing.IsDefault = project.IsDefault;
        }

        if (project.IsDefault)
        {
            foreach (var item in _allProjects.Where(item => !string.Equals(item.Id, project.Id, StringComparison.OrdinalIgnoreCase)))
            {
                item.IsDefault = false;
            }
        }

        RefreshFilteredProjects();
        _isUpdatingSelection = true;
        SelectedProject = existing;
        _isUpdatingSelection = false;
        OnPropertyChanged(nameof(HasSelectedProject));
        OnPropertyChanged(nameof(HasProjects));
        OnPropertyChanged(nameof(HasAnyProjects));
    }

    /// <summary>注入首页项目卡右键菜单命令（打开项目 / 打开项目设置），行项跨 ContextMenu PopupRoot 保持绑定可用。</summary>
    public void SetProjectCardCommands(ICommand openProjectCommand, ICommand openProjectSettingsCommand)
    {
        _openProjectCardCommand = openProjectCommand;
        _openProjectSettingsCardCommand = openProjectSettingsCommand;
    }

    private ProjectWorkspaceItemViewModel CreateProjectItem(ProjectWorkspaceDto project)
    {
        return new ProjectWorkspaceItemViewModel
        {
            Id = project.Id,
            Name = project.Name,
            Description = project.Description,
            IsDefault = project.IsDefault,
            OpenProjectCommand = _openProjectCardCommand,
            OpenProjectSettingsCommand = _openProjectSettingsCardCommand
        };
    }
}
