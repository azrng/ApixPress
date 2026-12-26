using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ApixPress.App.Helpers;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;
using ApixPress.App.ViewModels.Base;
using Azrng.Core.Results;
using System.Windows.Input;

namespace ApixPress.App.ViewModels;

public partial class RequestHistoryPanelViewModel : ViewModelBase
{
    private const int SearchDebounceMilliseconds = 250;

    private readonly IRequestHistoryService _requestHistoryService;
    private CancellationTokenSource? _loadHistoryCancellationTokenSource;
    private CancellationTokenSource? _loadHistoryDetailCancellationTokenSource;
    private CancellationTokenSource? _searchDebounceCancellationTokenSource;
    private readonly HistoryPageList _browse = new();
    private readonly HistoryPageList _search = new();
    private RequestHistoryItemViewModel? _selectionBeforeSearch;
    private string _currentProjectId = string.Empty;
    private bool _hasLoadedHistory;
    private ICommand? _resendRowCommand;

    private HistoryPageList CurrentList => HasSearchText ? _search : _browse;
    public BatchObservableCollection<RequestHistoryItemViewModel> HistoryItems => _browse.Items;
    public BatchObservableCollection<RequestHistoryItemViewModel> VisibleHistoryItems => CurrentList.Items;

    // 浏览和搜索各自保留游标，清空关键词时可直接恢复原来的分页位置。
    private sealed class HistoryPageList
    {
        public BatchObservableCollection<RequestHistoryItemViewModel> Items { get; } = [];
        public RequestHistoryItemDto? Cursor { get; set; }
        public bool HasMore { get; set; }

        public void Clear()
        {
            Items.Clear();
            Cursor = null;
            HasMore = false;
        }
    }

    /// <summary>扁平化显示集合：日期分组行与记录行交替（对齐原型 h-group-cap 分组）</summary>
    public BatchObservableCollection<object> HistoryDisplayItems { get; } = [];

    public bool HasHistory => HistoryItems.Count > 0;
    public bool HasVisibleHistory => VisibleHistoryItems.Count > 0;
    public bool HasSearchText => !string.IsNullOrWhiteSpace(SearchText);
    public bool ShowHistorySearchBox => HasHistory || _browse.HasMore || HasSearchText;
    public bool HasMoreHistory => CurrentList.HasMore;
    public bool ShowHistoryPaginationFooter => HasVisibleHistory || HasMoreHistory;
    public bool ShowHistorySearchScopeHint => HasSearchText && HasMoreHistory;
    public string HistoryPaginationStatusText => HasSearchText
        ? $"已显示 {VisibleHistoryItems.Count} 条匹配记录"
        : HasMoreHistory ? $"已加载最近 {HistoryItems.Count} 条" : $"已加载全部 {HistoryItems.Count} 条历史";
    public string HistorySearchScopeHint => "搜索范围为本项目全部保留的历史记录。";
    public bool CanLoadMoreHistory => HasMoreHistory && !IsHistoryLoading && !IsLoadingMoreHistory;
    public string LoadMoreHistoryButtonText => IsLoadingMoreHistory ? "正在加载…" : HasSearchText ? "加载更多匹配记录" : "加载更早历史";
    public string HistorySearchEmptyDescription => "已搜索本项目全部保留的历史记录，换个方法、URL 或状态码试试。";

    /// <summary>空态文案的展示条件：没有可见记录且不是加载失败——失败态由错误块独占，不与“还没有发送记录”共存。</summary>
    public bool ShowHistoryEmptyText => !HasVisibleHistory && !HasHistoryLoadError;

    public bool ShowHistoryEmptyState => _hasLoadedHistory && !HasSearchText && !HasHistory && !HasMoreHistory && !IsHistoryLoading && !HasHistoryLoadError;
    public bool ShowHistorySearchEmptyState => HasSearchText
        && !HasVisibleHistory && !HasMoreHistory && !IsHistoryLoading && !HasHistoryLoadError;
    public string HistoryEmptyStateText => HasSearchText ? "没有匹配的请求历史" : "还没有发送记录";
    public bool HasSelectedHistory => SelectedHistoryItem is not null;

    public ResponseSectionViewModel SelectedResponseSection { get; } = new();

    [ObservableProperty]
    private string searchText = string.Empty;

    [ObservableProperty]
    private bool isHistoryLoading;

    [ObservableProperty]
    private bool isLoadingMoreHistory;

    [ObservableProperty]
    private string historyLoadMoreErrorText = string.Empty;

    public bool HasHistoryLoadMoreError => !string.IsNullOrWhiteSpace(HistoryLoadMoreErrorText);

    /// <summary>历史列表加载失败（区别于空态）：侧栏显示错误原因与「重试」入口。</summary>
    [ObservableProperty]
    private bool hasHistoryLoadError;

    /// <summary>加载失败的错误说明（含底层原因），空态文案不承载错误信息。</summary>
    [ObservableProperty]
    private string historyLoadErrorText = string.Empty;

    [ObservableProperty]
    private RequestHistoryItemViewModel? selectedHistoryItem;

    [ObservableProperty]
    private bool isClearHistoryArmed;

    public RequestHistoryPanelViewModel(IRequestHistoryService requestHistoryService)
    {
        _requestHistoryService = requestHistoryService;
    }

    protected override void DisposeManaged()
    {
        CancellationTokenSourceHelper.CancelAndDispose(ref _loadHistoryCancellationTokenSource);
        CancellationTokenSourceHelper.CancelAndDispose(ref _loadHistoryDetailCancellationTokenSource);
        CancellationTokenSourceHelper.CancelAndDispose(ref _searchDebounceCancellationTokenSource);
        SelectedResponseSection.Dispose();
    }

    public void SetProjectContext(string projectId)
    {
        CancellationTokenSourceHelper.CancelAndDispose(ref _loadHistoryDetailCancellationTokenSource);
        _currentProjectId = projectId;
        _hasLoadedHistory = false;
        ResetHistoryLists();
    }

    public void ClearProjectContext() => SetProjectContext(string.Empty);

    private void ResetHistoryLists()
    {
        CancellationTokenSourceHelper.CancelAndDispose(ref _loadHistoryCancellationTokenSource);
        CancellationTokenSourceHelper.CancelAndDispose(ref _searchDebounceCancellationTokenSource);
        _browse.Clear();
        _search.Clear();
        _selectionBeforeSearch = null;
        SearchText = string.Empty;
        SelectedHistoryItem = null;
        IsHistoryLoading = false;
        IsLoadingMoreHistory = false;
        HasHistoryLoadError = false;
        HistoryLoadErrorText = string.Empty;
        HistoryLoadMoreErrorText = string.Empty;
        RefreshVisibleHistoryItems();
    }

    public async Task EnsureHistoryLoadedAsync()
    {
        if (_hasLoadedHistory)
        {
            return;
        }

        await LoadHistoryAsync();
    }

    /// <summary>读取当前浏览或搜索条件的第一页，也用于失败后的重试。</summary>
    [RelayCommand]
    public Task LoadHistoryAsync() => ReadHistoryPageAsync(append: false);

    /// <summary>使用当前条件和游标继续读取更早的匹配记录。</summary>
    [RelayCommand]
    public Task LoadMoreHistoryAsync() => CanLoadMoreHistory ? ReadHistoryPageAsync(append: true) : Task.CompletedTask;

    private async Task ReadHistoryPageAsync(bool append)
    {
        if (IsDisposed || string.IsNullOrWhiteSpace(_currentProjectId)) return;

        var list = CurrentList;
        var cursor = append ? list.Cursor : null;
        if (append && cursor is null) return;
        CancellationTokenSourceHelper.CancelAndDispose(ref _searchDebounceCancellationTokenSource);
        var cancellationToken = CancellationTokenSourceHelper.Refresh(ref _loadHistoryCancellationTokenSource).Token;
        IsHistoryLoading = !append;
        IsLoadingMoreHistory = append;
        HasHistoryLoadError = false;
        HistoryLoadErrorText = string.Empty;
        HistoryLoadMoreErrorText = string.Empty;
        try
        {
            var page = await _requestHistoryService.GetHistoryPageAsync(
                _currentProjectId, cursor?.Timestamp, cursor?.Id, cancellationToken, SearchText?.Trim());
            cancellationToken.ThrowIfCancellationRequested();
            if (append)
            {
                var ids = list.Items.Select(item => item.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var merged = list.Items.ToList();
                merged.AddRange(page.Items.Where(item => ids.Add(item.Id)).Select(CreateHistoryItem));
                list.Items.ReplaceWith(merged);
            }
            else
            {
                list.Items.ReplaceWith(page.Items.Select(CreateHistoryItem));
            }
            list.Cursor = page.Items.LastOrDefault();
            list.HasMore = page.HasMore;
            if (list == _browse) _hasLoadedHistory = true;
            RefreshVisibleHistoryItems();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // 新的搜索或项目已经接管列表。
        }
        catch (Exception exception)
        {
            if (cancellationToken.IsCancellationRequested) return;
            if (append)
                HistoryLoadMoreErrorText = $"加载更早历史失败：{exception.Message}";
            else
            {
                HasHistoryLoadError = true;
                HistoryLoadErrorText = $"请求历史加载失败：{exception.Message}";
                list.Clear();
                if (list == _browse) _hasLoadedHistory = false;
                RefreshVisibleHistoryItems();
            }
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                IsHistoryLoading = false;
                IsLoadingMoreHistory = false;
                NotifyHistoryVisibilityChanged();
            }
        }
    }

    public async Task<RequestHistoryItemDto?> EnsureHistoryDetailLoadedAsync(RequestHistoryItemViewModel item, bool refresh = false)
    {
        if (!refresh && item.HasLoadedDetail)
        {
            return new RequestHistoryItemDto
            {
                Id = item.Id,
                Timestamp = item.Timestamp,
                HasResponse = item.HasResponse,
                StatusCode = ParseStatusCode(item.StatusText),
                DurationMs = ParseDurationMilliseconds(item.DurationText),
                SizeBytes = 0,
                RequestSnapshot = item.RequestSnapshot,
                ResponseSnapshot = item.ResponseSnapshot
            };
        }

        var cancellationToken = CancellationTokenSourceHelper.Refresh(ref _loadHistoryDetailCancellationTokenSource).Token;
        try
        {
            var detail = await _requestHistoryService.GetDetailAsync(_currentProjectId, item.Id, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (detail is null)
            {
                return null;
            }

            item.ApplyDetail(detail);
            return detail;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>把新记录加入浏览列表，同时更新当前搜索中的匹配行。</summary>
    public void PrependHistoryItem(RequestHistoryItemDto item) => PrependHistoryItem(item, null);

    internal void PrependHistoryItem(RequestHistoryItemDto item, DocumentRequestSnapshot? sentRequest)
    {
        var viewModel = CreateHistoryItem(item);
        viewModel.SentRequest = sentRequest;
        PerfLog.Measure("历史·前置插入", () =>
        {
            RemoveById(HistoryItems, item.Id);
            HistoryItems.Insert(0, viewModel);
            if (HasSearchText)
            {
                RemoveById(_search.Items, item.Id);
                if (MatchesSearch(viewModel, item.ResponseSnapshot?.ActualRequest?.Url, SearchText.Trim()))
                    _search.Items.Insert(0, viewModel);
            }
            RefreshVisibleHistoryItems();
            RestartPendingPage();
        });
    }

    private void RestartPendingPage()
    {
        if (IsHistoryLoading || IsLoadingMoreHistory)
        {
            // 写入可能晚于进行中的读取快照，重新读取同一页以免旧结果覆盖写入。
            _ = ReadHistoryPageAsync(append: IsLoadingMoreHistory);
        }
    }

    private static void RemoveById(BatchObservableCollection<RequestHistoryItemViewModel> items, string id)
    {
        var existing = items.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) items.Remove(existing);
    }

    [RelayCommand]
    public async Task ClearHistoryAsync()
    {
        if (string.IsNullOrWhiteSpace(_currentProjectId))
        {
            return;
        }

        var projectId = _currentProjectId;
        var result = await _requestHistoryService.ClearAsync(projectId, CancellationToken.None);
        if (!result.IsSuccess || projectId != _currentProjectId || IsDisposed) return;
        CancellationTokenSourceHelper.CancelAndDispose(ref _loadHistoryDetailCancellationTokenSource);
        _hasLoadedHistory = true;
        ResetHistoryLists();
    }

    partial void OnSelectedHistoryItemChanged(RequestHistoryItemViewModel? value)
    {
        OnPropertyChanged(nameof(HasSelectedHistory));
        CancellationTokenSourceHelper.CancelAndDispose(ref _loadHistoryDetailCancellationTokenSource);
        SelectedResponseSection.Reset();

        if (value is not null)
        {
            _ = LoadSelectedHistoryDetailAsync(value);
        }
    }

    private async Task LoadSelectedHistoryDetailAsync(RequestHistoryItemViewModel item)
    {
        RequestHistoryItemDto? detail;
        try
        {
            detail = await EnsureHistoryDetailLoadedAsync(item);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception exception)
        {
            // 详情加载失败不能静默（fire-and-forget 的异常无人观察）：复用响应区失败态展示给用户
            if (!IsDisposed && ReferenceEquals(SelectedHistoryItem, item))
            {
                SelectedResponseSection.ApplyResult(
                    ResultModel<ResponseSnapshotDto>.Failure($"历史详情加载失败：{exception.Message}"),
                    new RequestSnapshotDto());
            }

            return;
        }

        if (IsDisposed || !ReferenceEquals(SelectedHistoryItem, item) || detail?.ResponseSnapshot is null)
        {
            return;
        }

        SelectedResponseSection.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Success(detail.ResponseSnapshot),
            detail.RequestSnapshot, detail.Timestamp);
    }

    partial void OnSearchTextChanged(string? oldValue, string newValue)
    {
        if (string.Equals(oldValue?.Trim(), newValue?.Trim(), StringComparison.Ordinal)) return;

        if (string.IsNullOrWhiteSpace(oldValue)) _selectionBeforeSearch = SelectedHistoryItem;
        OnPropertyChanged(nameof(HasSearchText));
        CancellationTokenSourceHelper.CancelAndDispose(ref _loadHistoryCancellationTokenSource);
        CancellationTokenSourceHelper.CancelAndDispose(ref _searchDebounceCancellationTokenSource);
        IsLoadingMoreHistory = false;
        IsHistoryLoading = HasSearchText;
        HasHistoryLoadError = false;
        HistoryLoadErrorText = string.Empty;
        HistoryLoadMoreErrorText = string.Empty;
        _search.Clear();
        SelectedHistoryItem = null;
        RefreshVisibleHistoryItems();
        if (HasSearchText)
            _ = DebounceSearchAsync();
        else
        {
            SelectedHistoryItem = _selectionBeforeSearch is { } saved ? HistoryItems.FirstOrDefault(item => item.Id == saved.Id) : null;
            _selectionBeforeSearch = null;
        }
    }

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    partial void OnIsHistoryLoadingChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowHistoryEmptyState));
        OnPropertyChanged(nameof(ShowHistorySearchEmptyState));
    }

    partial void OnIsLoadingMoreHistoryChanged(bool value)
    {
        OnPropertyChanged(nameof(CanLoadMoreHistory));
        OnPropertyChanged(nameof(LoadMoreHistoryButtonText));
    }

    private async Task DebounceSearchAsync()
    {
        var cancellationToken = CancellationTokenSourceHelper
            .Refresh(ref _searchDebounceCancellationTokenSource)
            .Token;

        try
        {
            await Task.Delay(SearchDebounceMilliseconds, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        if (IsDisposed || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        await ReadHistoryPageAsync(append: false);
    }

    private void RefreshVisibleHistoryItems()
    {
        SyncHistoryDisplayItems();
        NotifyHistoryVisibilityChanged();
    }

    /// <summary>按当前可见集合重算期望的分组展示行，并以差量方式应用到展示集合。</summary>
    private void SyncHistoryDisplayItems()
    {
        ApplyDisplayItemsDifferentially(BuildHistoryDisplayItems());
    }

    /// <summary>
    /// 按本地日期把可见记录切分为 今天 / 昨天 / 更早日期 的分组行 + 记录行
    /// </summary>
    private List<object> BuildHistoryDisplayItems()
    {
        var displayItems = new List<object>(VisibleHistoryItems.Count + 4);
        var today = DateTime.Today;
        var index = 0;
        while (index < VisibleHistoryItems.Count)
        {
            var localDate = VisibleHistoryItems[index].Timestamp.ToLocalTime().Date;
            var groupStart = index;
            while (index < VisibleHistoryItems.Count && VisibleHistoryItems[index].Timestamp.ToLocalTime().Date == localDate)
            {
                index++;
            }

            displayItems.Add(new HistoryDateGroupHeaderViewModel(ResolveDateGroupTitle(localDate, today), index - groupStart));
            for (var itemIndex = groupStart; itemIndex < index; itemIndex++)
            {
                displayItems.Add(VisibleHistoryItems[itemIndex]);
            }
        }

        return displayItems;
    }

    /// <summary>
    /// 期望行与现有展示行的指针合并：记录行按引用匹配、分组头按标题匹配，
    /// 只对差异位置做 Insert/Remove/Replace——高频的新增/删除单条历史不再整表 Reset。
    /// </summary>
    private void ApplyDisplayItemsDifferentially(IReadOnlyList<object> desired)
    {
        var target = HistoryDisplayItems;
        var consumed = 0;
        for (var index = 0; index < desired.Count; index++)
        {
            var desiredItem = desired[index];
            var matchIndex = FindDisplayMatch(target, desiredItem, consumed);
            if (matchIndex < 0)
            {
                target.Insert(consumed, desiredItem);
                consumed++;
                continue;
            }

            // 每删一行，匹配位置随之左移：matchIndex 同步递减，只移除真正过期的行
            while (consumed < matchIndex)
            {
                target.RemoveAt(consumed);
                matchIndex--;
            }

            // 分组头不可变：计数变化用新实例 Replace，避免引入可变状态
            if (desiredItem is HistoryDateGroupHeaderViewModel header
                && target[consumed] is HistoryDateGroupHeaderViewModel existing
                && existing.Count != header.Count)
            {
                target[consumed] = header;
            }

            consumed++;
        }

        while (target.Count > consumed)
        {
            target.RemoveAt(target.Count - 1);
        }
    }

    private static int FindDisplayMatch(BatchObservableCollection<object> target, object desiredItem, int startIndex)
    {
        if (desiredItem is HistoryDateGroupHeaderViewModel header)
        {
            for (var index = startIndex; index < target.Count; index++)
            {
                if (target[index] is HistoryDateGroupHeaderViewModel existing
                    && string.Equals(existing.Title, header.Title, StringComparison.Ordinal))
                {
                    return index;
                }
            }

            return -1;
        }

        for (var index = startIndex; index < target.Count; index++)
        {
            if (ReferenceEquals(target[index], desiredItem))
            {
                return index;
            }
        }

        return -1;
    }

    private static string ResolveDateGroupTitle(DateTime date, DateTime today)
    {
        if (date == today)
        {
            return "今天";
        }

        if (date == today.AddDays(-1))
        {
            return "昨天";
        }

        return date.ToString("yyyy-MM-dd");
    }

    [RelayCommand]
    private async Task ArmClearHistoryAsync()
    {
        // 两段式确认：第一次点击进入待确认态，3 秒未确认自动还原
        if (IsClearHistoryArmed)
        {
            return;
        }

        IsClearHistoryArmed = true;
        try
        {
            await Task.Delay(3000);
        }
        finally
        {
            if (!IsDisposed)
            {
                IsClearHistoryArmed = false;
            }
        }
    }

    [RelayCommand]
    public async Task DeleteHistoryItemAsync(RequestHistoryItemViewModel? item)
    {
        if (item is null || string.IsNullOrWhiteSpace(_currentProjectId))
        {
            return;
        }

        var projectId = _currentProjectId;
        var result = await _requestHistoryService.DeleteAsync(projectId, item.Id, CancellationToken.None);
        if (!result.IsSuccess || projectId != _currentProjectId || IsDisposed)
        {
            return;
        }

        if (ReferenceEquals(SelectedHistoryItem, item))
        {
            SelectedHistoryItem = null;
        }

        RemoveById(HistoryItems, item.Id);
        RemoveById(_search.Items, item.Id);
        RefreshVisibleHistoryItems();
        RestartPendingPage();
    }

    private void NotifyHistoryVisibilityChanged()
    {
        OnPropertyChanged(nameof(VisibleHistoryItems));
        OnPropertyChanged(nameof(HasMoreHistory));
        OnPropertyChanged(nameof(CanLoadMoreHistory));
        OnPropertyChanged(nameof(LoadMoreHistoryButtonText));
        OnPropertyChanged(nameof(HasHistory));
        OnPropertyChanged(nameof(ShowHistorySearchBox));
        OnPropertyChanged(nameof(HasVisibleHistory));
        OnPropertyChanged(nameof(ShowHistoryEmptyState));
        OnPropertyChanged(nameof(ShowHistorySearchEmptyState));
        OnPropertyChanged(nameof(ShowHistoryEmptyText));
        OnPropertyChanged(nameof(HistoryEmptyStateText));
        OnPropertyChanged(nameof(ShowHistoryPaginationFooter));
        OnPropertyChanged(nameof(HistoryPaginationStatusText));
        OnPropertyChanged(nameof(HistorySearchScopeHint));
        OnPropertyChanged(nameof(ShowHistorySearchScopeHint));
        OnPropertyChanged(nameof(HistorySearchEmptyDescription));
    }

    partial void OnHasHistoryLoadErrorChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowHistoryEmptyText));
        OnPropertyChanged(nameof(ShowHistoryEmptyState));
        OnPropertyChanged(nameof(ShowHistorySearchEmptyState));
    }

    partial void OnHistoryLoadMoreErrorTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasHistoryLoadMoreError));
    }

    private static bool MatchesSearch(RequestHistoryItemViewModel item, string? actualUrl, string keyword)
    {
        return Contains(item.Method, keyword)
            || Contains(item.Url, keyword)
            || Contains(actualUrl, keyword)
            || Contains(item.StatusText, keyword)
            || Contains(item.TimestampText, keyword);
    }

    private static bool Contains(string? value, string keyword)
    {
        return !string.IsNullOrWhiteSpace(value)
            && value.Contains(keyword, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>注入历史行右键「重新发送」命令（来自宿主 ProjectTabViewModel）；行内删除直接用本面板命令。</summary>
    public void SetRowCommands(ICommand resendCommand)
    {
        _resendRowCommand = resendCommand;
    }

    private RequestHistoryItemViewModel CreateHistoryItem(RequestHistoryItemDto item)
    {
        var snapshot = item.RequestSnapshot;
        return new RequestHistoryItemViewModel
        {
            Id = item.Id,
            Method = snapshot.Method,
            Url = snapshot.Url,
            Timestamp = item.Timestamp,
            HasResponse = item.HasResponse,
            StatusText = item.StatusCode?.ToString() ?? "-",
            DurationText = item.DurationMs > 0 ? $"{item.DurationMs}ms" : "-",
            SizeText = item.SizeBytes > 0 ? UiFormatHelper.FormatBytes(item.SizeBytes) : "-",
            RequestSnapshot = snapshot,
            ResponseSnapshot = null,
            ResendCommand = _resendRowCommand,
            DeleteCommand = DeleteHistoryItemCommand
        };
    }

    private static int? ParseStatusCode(string value)
    {
        return int.TryParse(value, out var statusCode) ? statusCode : null;
    }

    private static long ParseDurationMilliseconds(string value)
    {
        return value.EndsWith("ms", StringComparison.OrdinalIgnoreCase)
               && long.TryParse(value[..^2], out var duration)
            ? duration
            : 0;
    }
}
