using System.Collections.Specialized;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;
using ApixPress.App.ViewModels;

namespace ApixPress.App.Tests.ViewModels;

public sealed class RequestHistoryPanelViewModelTests
{
    [Fact]
    public async Task LoadHistoryAsync_Should_BuildDateGroupedDisplayItems()
    {
        var (viewModel, _) = CreatePanel();
        viewModel.SetProjectContext("proj-1");
        await viewModel.LoadHistoryAsync();

        // 今天 2 条 + 昨天 2 条：分组头与记录行交替
        Assert.Equal(6, viewModel.HistoryDisplayItems.Count);
        Assert.Equal("今天", GroupTitle(viewModel.HistoryDisplayItems[0]));
        Assert.Equal(2, GroupCount(viewModel.HistoryDisplayItems[0]));
        Assert.Equal("昨天", GroupTitle(viewModel.HistoryDisplayItems[3]));
        Assert.Equal(2, GroupCount(viewModel.HistoryDisplayItems[3]));
    }

    [Fact]
    public async Task PrependHistoryItem_WithoutSearch_ShouldApplyDisplayDifferentially()
    {
        var (viewModel, _) = CreatePanel();
        viewModel.SetProjectContext("proj-1");
        await viewModel.LoadHistoryAsync();

        var actions = new List<NotifyCollectionChangedAction>();
        viewModel.HistoryDisplayItems.CollectionChanged += (_, e) => actions.Add(e.Action);

        viewModel.PrependHistoryItem(CreateDto("new-1", DateTime.UtcNow));

        // 期望：分组头计数 Replace 1 次 + 新记录行 Add 1 次，禁止整表 Reset 重建
        Assert.Equal([NotifyCollectionChangedAction.Replace, NotifyCollectionChangedAction.Add], actions);
        Assert.Equal("今天", GroupTitle(viewModel.HistoryDisplayItems[0]));
        Assert.Equal(3, GroupCount(viewModel.HistoryDisplayItems[0]));
        Assert.Same(viewModel.HistoryItems[0], viewModel.HistoryDisplayItems[1]);
        Assert.Same(viewModel.HistoryItems[0], viewModel.VisibleHistoryItems[0]);
        Assert.Equal(7, viewModel.HistoryDisplayItems.Count);
    }

    [Fact]
    public async Task PrependHistoryItem_NewDate_ShouldInsertNewGroupAtFrontWithoutReset()
    {
        var (viewModel, service) = CreatePanel(yesterdayOnly: true);
        viewModel.SetProjectContext("proj-1");
        await viewModel.LoadHistoryAsync();

        var actions = new List<NotifyCollectionChangedAction>();
        viewModel.HistoryDisplayItems.CollectionChanged += (_, e) => actions.Add(e.Action);

        viewModel.PrependHistoryItem(CreateDto("new-today", DateTime.UtcNow));

        // 新日期在最前：插入新分组头 + 新记录行，原有昨天分组保持不动
        Assert.Equal([NotifyCollectionChangedAction.Add, NotifyCollectionChangedAction.Add], actions);
        Assert.Equal("今天", GroupTitle(viewModel.HistoryDisplayItems[0]));
        Assert.Equal(1, GroupCount(viewModel.HistoryDisplayItems[0]));
        Assert.Equal("昨天", GroupTitle(viewModel.HistoryDisplayItems[2]));
    }

    [Fact]
    public async Task PrependHistoryItem_AfterFirstPage_ShouldKeepLoadedHistoryWithoutTrimming()
    {
        var service = new ViewModelSharedTestDoubles.FakeRequestHistoryService();
        for (var index = 0; index < 51; index++)
        {
            service.Items.Add(CreateDto($"hist-{index:D2}", DateTime.UtcNow.AddDays(-2).AddSeconds(-index)));
        }

        var viewModel = new RequestHistoryPanelViewModel(service);
        viewModel.SetProjectContext("proj-1");
        await viewModel.LoadHistoryAsync();
        Assert.Equal(50, viewModel.HistoryItems.Count);

        viewModel.PrependHistoryItem(CreateDto("new-1", DateTime.UtcNow));

        Assert.Equal(51, viewModel.HistoryItems.Count);
        Assert.Equal(51, viewModel.VisibleHistoryItems.Count);
        Assert.True(viewModel.HasMoreHistory);
        // 展示行 = 今天头(1) + 今天 1 条 + 更早日期头(1) + 更早日期 50 条 = 53
        Assert.Equal(53, viewModel.HistoryDisplayItems.Count);
        Assert.Equal(50, GroupCount(viewModel.HistoryDisplayItems[2]));
    }

    [Fact]
    public async Task Search_ShouldFindAnUnloadedRowAndRestoreBrowsePageAndSelection()
    {
        var service = new ViewModelSharedTestDoubles.FakeRequestHistoryService();
        var timestamp = DateTime.UtcNow.AddDays(-2);
        for (var index = 0; index < 102; index++)
        {
            service.Items.Add(CreateDto($"hist-{index:D2}", timestamp.AddSeconds(-index)));
        }

        var viewModel = new RequestHistoryPanelViewModel(service);
        viewModel.SetProjectContext("proj-1");
        await viewModel.LoadHistoryAsync();

        Assert.Equal(50, viewModel.HistoryItems.Count);
        Assert.True(viewModel.HasMoreHistory);

        await viewModel.LoadMoreHistoryAsync();
        var originalSelection = viewModel.HistoryItems[70];
        viewModel.SelectedHistoryItem = originalSelection;

        viewModel.SearchText = "hist-101";
        await WaitUntilAsync(() => viewModel.VisibleHistoryItems.Any(item => item.Id == "hist-101"));
        Assert.False(viewModel.HasMoreHistory);
        Assert.Equal("hist-101", Assert.Single(viewModel.VisibleHistoryItems).Id);

        viewModel.ClearSearchCommand.Execute(null);
        Assert.Same(originalSelection, viewModel.SelectedHistoryItem);
        Assert.Equal(100, viewModel.VisibleHistoryItems.Count);
        Assert.True(viewModel.HasMoreHistory);
        await viewModel.LoadMoreHistoryAsync();
        Assert.Equal(102, viewModel.VisibleHistoryItems.Count);
        Assert.False(viewModel.HasMoreHistory);
    }

    [Fact]
    public async Task Search_ShouldUseFilteredCursorAndKeepEmptySearchEditable()
    {
        var service = new ViewModelSharedTestDoubles.FakeRequestHistoryService();
        var timestamp = DateTime.UtcNow;
        for (var index = 0; index < 110; index++)
            service.Items.Add(CreateDto($"{(index % 2 == 0 ? "even" : "odd")}-{index:D3}", timestamp));
        using var panel = new RequestHistoryPanelViewModel(service);
        panel.SetProjectContext("project");
        await panel.LoadHistoryAsync();
        panel.SearchText = "even";
        await WaitUntilAsync(() => panel.VisibleHistoryItems.Count == 50);
        await panel.LoadMoreHistoryAsync();
        Assert.Equal(55, panel.VisibleHistoryItems.Select(item => item.Id).Distinct().Count());
        Assert.All(panel.VisibleHistoryItems, item => Assert.StartsWith("even", item.Id));
        panel.SearchText = "missing";
        await WaitUntilAsync(() => panel.ShowHistorySearchEmptyState);
        Assert.True(panel.HasHistory);
        Assert.False(panel.ShowHistoryEmptyState);
    }

    [Fact]
    public async Task DeleteHistoryItem_WithoutSearch_ShouldRemoveRowAndDecrementGroupCount()
    {
        var (viewModel, _) = CreatePanel();
        viewModel.SetProjectContext("proj-1");
        await viewModel.LoadHistoryAsync();

        var target = viewModel.HistoryItems[1];
        var actions = new List<NotifyCollectionChangedAction>();
        viewModel.HistoryDisplayItems.CollectionChanged += (_, e) => actions.Add(e.Action);

        await viewModel.DeleteHistoryItemAsync(target);

        // 分组头计数 Replace + 记录行 Remove，无 Reset
        Assert.Equal([NotifyCollectionChangedAction.Replace, NotifyCollectionChangedAction.Remove], actions);
        Assert.Equal(5, viewModel.HistoryDisplayItems.Count);
        Assert.Equal(1, GroupCount(viewModel.HistoryDisplayItems[0]));
        Assert.DoesNotContain(target, viewModel.HistoryDisplayItems.OfType<RequestHistoryItemViewModel>());
    }

    [Theory]
    [InlineData("https://api.example.test:8443/v1/books?tag=a%20b", "/v1/books?tag=a%20b", "api.example.test:8443")]
    [InlineData("/v1/books/{id}", "/v1/books/{id}", "")]
    [InlineData("{{baseUrl}}/v1/books", "{{baseUrl}}/v1/books", "")]
    public void HistoryItem_ShouldShowPathAndKeepOriginalUrl(string url, string expectedPath, string expectedHost)
    {
        var item = new RequestHistoryItemViewModel
        {
            Id = "history-1",
            Method = "GET",
            Url = url,
            Timestamp = new DateTime(2026, 12, 10, 14, 30, 0, DateTimeKind.Local)
        };

        Assert.Equal(url, item.Url);
        Assert.Equal(expectedPath, item.RequestPath);
        Assert.Equal(expectedHost, item.RequestHost);
        Assert.Equal(expectedHost.Length == 0 ? "14:30" : $"14:30 · {expectedHost}", item.RowMetadataText);
    }

    [Theory]
    [InlineData("生产", "发送时环境：生产")]
    [InlineData("", "发送时环境：未记录")]
    [InlineData("   ", "发送时环境：未记录")]
    public void HistoryItem_ApplyDetail_ShouldUpdateRequestSnapshotAndSentEnvironment(string environment, string expectedEnvironmentText)
    {
        var item = new RequestHistoryItemViewModel
        {
            Id = "history-1",
            Method = "POST",
            Url = "/orders",
            Timestamp = DateTime.UtcNow,
            RequestSnapshot = new RequestSnapshotDto { Method = "POST", Url = "/orders" }
        };

        Assert.Empty(item.SentEnvironmentText);
        var environmentChanges = new List<string>();
        item.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(RequestHistoryItemViewModel.SentEnvironmentText))
            {
                environmentChanges.Add(item.SentEnvironmentText);
            }
        };

        item.ApplyDetail(new RequestHistoryItemDto
        {
            Id = item.Id,
            Timestamp = item.Timestamp,
            RequestSnapshot = new RequestSnapshotDto
            {
                Method = "POST",
                Url = "/orders",
                EnvironmentName = environment,
                BodyMode = BodyModes.RawJson,
                BodyContent = "{\"amount\":1}",
                Headers = [new RequestKeyValueDto { Name = "Content-Type", Value = "application/json" }]
            }
        });

        Assert.True(item.HasRequestBody);
        Assert.True(item.HasRequestHeaders);
        Assert.Equal("{\"amount\":1}", item.RequestSnapshot.BodyContent);
        Assert.Equal(expectedEnvironmentText, item.SentEnvironmentText);
        Assert.Equal(expectedEnvironmentText, Assert.Single(environmentChanges));
    }

    private static (RequestHistoryPanelViewModel Panel, ViewModelSharedTestDoubles.FakeRequestHistoryService Service) CreatePanel(bool yesterdayOnly = false)
    {
        var service = new ViewModelSharedTestDoubles.FakeRequestHistoryService();
        if (yesterdayOnly)
        {
            service.Items.Add(CreateDto("y-1", DateTime.UtcNow.AddDays(-1)));
            service.Items.Add(CreateDto("y-2", DateTime.UtcNow.AddDays(-1)));
        }
        else
        {
            service.Items.Add(CreateDto("t-1", DateTime.UtcNow));
            service.Items.Add(CreateDto("t-2", DateTime.UtcNow));
            service.Items.Add(CreateDto("y-1", DateTime.UtcNow.AddDays(-1)));
            service.Items.Add(CreateDto("y-2", DateTime.UtcNow.AddDays(-1)));
        }

        return (new RequestHistoryPanelViewModel(service), service);
    }

    private static RequestHistoryItemDto CreateDto(string id, DateTime timestamp)
    {
        return new RequestHistoryItemDto
        {
            Id = id,
            Timestamp = timestamp,
            HasResponse = true,
            StatusCode = 200,
            DurationMs = 12,
            SizeBytes = 256,
            RequestSnapshot = new RequestSnapshotDto { Method = "GET", Url = $"https://api.test/{id}" }
        };
    }

    private static string GroupTitle(object displayItem)
    {
        return Assert.IsType<HistoryDateGroupHeaderViewModel>(displayItem).Title;
    }

    private static int GroupCount(object displayItem)
    {
        return Assert.IsType<HistoryDateGroupHeaderViewModel>(displayItem).Count;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = Environment.TickCount64 + 2000;
        while (!condition() && Environment.TickCount64 < deadline)
        {
            await Task.Delay(10);
        }

        Assert.True(condition(), "条件未在限定时间内成立。");
    }

    [Fact]
    public async Task LoadHistory_WhenServiceThrows_ShouldShowErrorStateInsteadOfEmptyText()
    {
        var service = new ViewModelSharedTestDoubles.FakeRequestHistoryService
        {
            ShouldThrowHistoryError = true
        };
        var viewModel = new RequestHistoryPanelViewModel(service);
        viewModel.SetProjectContext("proj-1");

        await viewModel.LoadHistoryAsync();

        // 加载失败必须与“还没有发送记录”空态区分：错误态开启且文案带原因
        Assert.True(viewModel.HasHistoryLoadError);
        Assert.Contains("请求历史加载失败", viewModel.HistoryLoadErrorText);
        Assert.Contains("数据库暂时不可用", viewModel.HistoryLoadErrorText);
        Assert.False(viewModel.HasHistory);
        // 空态文案随之隐藏，错误块独占列表区
        Assert.False(viewModel.ShowHistoryEmptyText);
    }

    [Fact]
    public async Task LoadHistoryCommand_AfterFailure_ShouldRetryAndClearErrorState()
    {
        var service = new ViewModelSharedTestDoubles.FakeRequestHistoryService
        {
            ShouldThrowHistoryError = true
        };
        service.Items.Add(CreateDto("hist-1", DateTime.UtcNow));
        var viewModel = new RequestHistoryPanelViewModel(service);
        viewModel.SetProjectContext("proj-1");
        await viewModel.LoadHistoryAsync();
        Assert.True(viewModel.HasHistoryLoadError);

        // 重试入口存在且恢复后错误态清除、列表正常展示
        service.ShouldThrowHistoryError = false;
        await viewModel.LoadHistoryCommand.ExecuteAsync(null);

        Assert.False(viewModel.HasHistoryLoadError);
        Assert.Equal(string.Empty, viewModel.HistoryLoadErrorText);
        Assert.Single(viewModel.HistoryItems);
        Assert.True(viewModel.HasHistory);
    }
}
