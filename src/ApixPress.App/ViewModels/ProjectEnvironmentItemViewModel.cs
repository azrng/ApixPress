using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using ApixPress.App.Helpers;
using ApixPress.App.Models.DTOs;
using ApixPress.App.ViewModels.Base;

namespace ApixPress.App.ViewModels;

public partial class ProjectEnvironmentItemViewModel : ViewModelBase
{
    private readonly HashSet<EnvironmentVariableItemViewModel> _observedVariables = [];
    private IReadOnlyList<EnvironmentVariableDto> _savedVariables = [];
    private string _savedName = string.Empty;
    private string _savedBaseUrl = string.Empty;

    [ObservableProperty]
    private bool isPersisted;

    [ObservableProperty]
    private bool hasUnsavedChanges;

    public string SavedName => _savedName;
    public string MenuDisplayName => IsPersisted ? SavedName : Name;
    public string SavedBaseUrl => _savedBaseUrl;
    public IReadOnlyList<EnvironmentVariableDto> SavedVariables => _savedVariables;

    [ObservableProperty]
    private string id = string.Empty;

    [ObservableProperty]
    private string projectId = string.Empty;

    [ObservableProperty]
    private string name = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BaseUrlError))]
    private string baseUrl = string.Empty;

    public string BaseUrlError => EnvironmentBaseUrl.IsValidTemplate(BaseUrl) ? string.Empty : EnvironmentBaseUrl.Error;

    [ObservableProperty]
    private bool isActive;

    [ObservableProperty]
    private int sortOrder;

    // 环境抽屉内当前展开编辑的卡片
    [ObservableProperty]
    private bool isSelected;

    public ProjectEnvironmentItemViewModel()
    {
        Variables.CollectionChanged += OnVariablesCollectionChanged;
    }

    // 变量集合挂环境自身：抽屉多卡片平铺时每个环境的变量可同时展开编辑；批量集合避免加载时 Clear+Add 逐条通知
    public BatchObservableCollection<EnvironmentVariableItemViewModel> Variables { get; } = [];

    public bool HasVariables => Variables.Count > 0;

    // 变量小节标题（对齐原型 07）：“变量 N”；{{变量名}} 替换规则由抽屉顶行提示承担
    public string VariableCountText => $"变量 {Variables.Count}";

    public string DisplayName => IsActive ? $"{Name}（当前）" : Name;
    public string CompactDisplayName => Name;
    public string DisplayBaseUrl => string.IsNullOrWhiteSpace(BaseUrl) ? "未配置前置 URL" : BaseUrl;

    partial void OnNameChanged(string value)
    {
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(CompactDisplayName));
        OnPropertyChanged(nameof(MenuDisplayName));
        UpdateDirtyState();
    }

    partial void OnIsActiveChanged(bool value)
    {
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(CompactDisplayName));
    }

    partial void OnBaseUrlChanged(string value)
    {
        OnPropertyChanged(nameof(DisplayBaseUrl));
        UpdateDirtyState();
    }

    private void OnVariablesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var item in _observedVariables.Where(item => !Variables.Contains(item)).ToList())
        {
            item.PropertyChanged -= OnVariablePropertyChanged;
            _observedVariables.Remove(item);
        }
        foreach (var item in Variables.Where(item => _observedVariables.Add(item)))
        {
            item.PropertyChanged += OnVariablePropertyChanged;
        }
        OnPropertyChanged(nameof(HasVariables));
        OnPropertyChanged(nameof(VariableCountText));
        UpdateDirtyState();
    }

    public void SetSavedState(ProjectEnvironmentDto environment, IReadOnlyList<EnvironmentVariableDto> variables)
    {
        _savedName = environment.Name;
        _savedBaseUrl = environment.BaseUrl;
        _savedVariables = variables.ToList();
        IsPersisted = true;
        OnPropertyChanged(nameof(SavedName));
        OnPropertyChanged(nameof(MenuDisplayName));
        OnPropertyChanged(nameof(SavedBaseUrl));
        UpdateDirtyState();
    }

    private void OnVariablePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(EnvironmentVariableItemViewModel.Key) or nameof(EnvironmentVariableItemViewModel.Value) or nameof(EnvironmentVariableItemViewModel.IsEnabled))
        {
            UpdateDirtyState();
        }
    }

    private void UpdateDirtyState()
    {
        HasUnsavedChanges = !IsPersisted || Name != _savedName || BaseUrl != _savedBaseUrl
            || Variables.Count != _savedVariables.Count
            || Variables.Where((item, index) => index < _savedVariables.Count &&
                (item.Key != _savedVariables[index].Key || item.Value != _savedVariables[index].Value || item.IsEnabled != _savedVariables[index].IsEnabled)).Any();
    }
}
