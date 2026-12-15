using System.Collections.ObjectModel;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ApixPress.App.ViewModels;

public partial class MethodFilterViewModel(string label, Action changed) : ObservableObject
{
    public string Label { get; } = label;
    [ObservableProperty] private bool selected;
    partial void OnSelectedChanged(bool value) => changed();
}

public partial class WorkbenchToolsViewModel : ObservableObject
{
    public const int RecentRunLimit = 3;
    private readonly IWorkbenchToolsService _service;
    private readonly ProjectTabViewModel _project;
    private readonly HashSet<InterfaceSummary> _expanded = [];
    private IReadOnlyList<InterfaceSummary> _items = [];
    private int _generation;

    public WorkbenchToolsViewModel(ProjectTabViewModel project, IWorkbenchToolsService service)
    {
        _project = project;
        _service = service;
        Response = new(service);
        HistoryResponse = new(service);
        Methods = project.Editor.HttpMethods.Select(x => new MethodFilterViewModel(x, RefreshRows)).ToArray();
    }

    public ResponseToolsViewModel Response { get; }
    public ResponseToolsViewModel HistoryResponse { get; }
    public IReadOnlyList<MethodFilterViewModel> Methods { get; }
    public ObservableCollection<ExplorerItemViewModel> Rows { get; } = [];
    public IReadOnlyList<string> Categories { get; } = ["未分类", "正向", "反向", "边界", "其他"];
    public string VariableHint(string name) => _service.DescribeVariable(name);

    [ObservableProperty] private string search = string.Empty;
    [ObservableProperty] private int caseFilter;
    [ObservableProperty] private bool filtering;
    [ObservableProperty] private string listMessage = string.Empty;
    [ObservableProperty] private string status = string.Empty;
    [ObservableProperty] private InterfaceSummary? current;
    [ObservableProperty] private bool showHistory;
    [ObservableProperty] private bool showCases;
    [ObservableProperty] private bool editingCase;
    [ObservableProperty] private string caseName = string.Empty;
    [ObservableProperty] private string note = string.Empty;
    [ObservableProperty] private string category = "未分类";
    [ObservableProperty] private string saveError = string.Empty;
    [ObservableProperty] private string historyMessage = string.Empty;
    [ObservableProperty] private RunSummary? selectedRun;
    [ObservableProperty] private IReadOnlyList<RunSummary> runs = [];

    partial void OnSearchChanged(string value) => RefreshRows();
    partial void OnCaseFilterChanged(int value) => RefreshRows();

    partial void OnSelectedRunChanged(RunSummary? value)
    {
        if (value?.Attachment is { } file) HistoryResponse.ShowAttachment(file, canSave: false);
        else HistoryResponse.Show(value?.Body ?? "", value?.Body ?? "");
    }

    public async Task LoadAsync()
    {
        CloseDrawer();
        var generation = ++_generation;
        Rows.Clear();
        _items = [];
        _expanded.Clear();
        Current = null;
        ListMessage = "正在加载接口…";
        try
        {
            var result = await _service.GetInterfacesAsync();
            if (generation != _generation) return;
            _items = result;
            Current = result.FirstOrDefault();
            Status = "";
            RefreshRows();
        }
        catch (InvalidOperationException ex)
        {
            if (generation == _generation) ListMessage = ex.Message;
        }
    }

    [RelayCommand]
    private void ClearFilter()
    {
        foreach (var method in Methods) method.Selected = false;
        Search = "";
        CaseFilter = 0;
    }

    private void RefreshRows()
    {
        Rows.Clear();
        var methods = Methods.Where(x => x.Selected).Select(x => x.Label).ToHashSet();
        foreach (var item in _items)
        {
            if (methods.Count > 0 && !methods.Contains(item.Method)) continue;
            if (CaseFilter == 1 && item.Cases.Count == 0 || CaseFilter == 2 && item.Cases.Count > 0) continue;
            if (!(item.Name + " " + item.Path).Contains(Search.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            var node = new ExplorerItemViewModel
            {
                NodeKey = item.Method + " " + item.Path, NodeType = "http-interface", Title = item.Name, CanLoad = true,
                CaseCount = item.Cases.Count, IsExpanded = _expanded.Contains(item),
                Endpoint = new ApiEndpointDto { Method = item.Method }
            };
            foreach (var child in item.Cases)
                node.Children.Add(new ExplorerItemViewModel
                {
                    NodeKey = node.NodeKey, NodeType = "http-case", Title = child.Name, Subtitle = child.LastRun,
                    DisplayDepth = 1, CanLoad = true
                });
            node.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(node.IsExpanded)) return;
                if (node.IsExpanded) _expanded.Add(item); else _expanded.Remove(item);
                RefreshRows();
            };
            Rows.Add(node);
            if (node.IsExpanded)
                foreach (var child in node.Children) Rows.Add(child);
        }
        ListMessage = Rows.Count > 0 ? "" : _items.Count == 0 ? "暂无接口" : "没有匹配的接口";
    }

    public void Select(ExplorerItemViewModel node, bool drawer = false)
    {
        var item = _items.FirstOrDefault(x => x.Method + " " + x.Path == node.NodeKey);
        if (item == null) return;
        CloseDrawer();
        Current = item;
        _project.Editor.SelectedMethod = item.Method;
        _project.Editor.RequestUrl = item.Path;
        Status = node.IsRequestCaseNode ? "已加载用例 · " + node.Title : "";
        ShowCases = drawer;
    }

    [RelayCommand]
    private void CloseDrawer()
    {
        ++_generation;
        ShowHistory = ShowCases = EditingCase = false;
        SelectedRun = null;
    }

    [RelayCommand]
    private async Task OpenHistoryAsync()
    {
        if (Current == null) return;
        CloseDrawer();
        var generation = _generation;
        ShowHistory = true;
        HistoryMessage = "正在加载历史…";
        Runs = [];
        try
        {
            var recent = await _service.GetRunsAsync(Current, RecentRunLimit);
            if (generation != _generation) return;
            Runs = recent;
            HistoryMessage = recent.Count == 0 ? "暂无记录" : "";
            SelectedRun = recent.FirstOrDefault();
        }
        catch (InvalidOperationException ex)
        {
            if (generation == _generation) HistoryMessage = ex.Message;
        }
    }

    [RelayCommand]
    private void ContinueRequest()
    {
        if (SelectedRun == null) return;
        Status = "已载入 " + SelectedRun.Time + " 的请求";
        CloseDrawer();
    }

    [RelayCommand]
    private void EditCase(CaseSummary? item)
    {
        CaseName = item?.Name ?? "";
        Category = item?.Category ?? Categories[0];
        Note = item?.Note ?? "";
        SaveError = "";
        EditingCase = true;
    }

    [RelayCommand]
    private void CancelCase() => EditingCase = false;

    [RelayCommand]
    private async Task SaveCaseAsync()
    {
        if (Current is null) return;
        if (string.IsNullOrWhiteSpace(CaseName)) { SaveError = "请填写用例名称"; return; }
        var item = Current;
        SaveError = await _service.SaveCaseAsync(item, new(CaseName.Trim(), Category, Note, "暂无记录")) ?? "";
        if (SaveError.Length > 0 || Current != item) return;
        EditingCase = false;
        ShowCases = true;
        RefreshRows();
        OnPropertyChanged(nameof(Current));
    }
}
