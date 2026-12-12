using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;
using Azrng.Core.Results;

namespace ApixPress.App.Views.Preview;

internal sealed class FakePreviewRequestHistoryService : IRequestHistoryService
{
    private const int PageSize = 4;
    private readonly List<RequestHistoryItemDto> _items;

    public FakePreviewRequestHistoryService(IAppearancePreviewData data)
    {
        var now = DateTime.UtcNow;
        _items =
        [
            CreateItem("1", "查询用户", "GET", data.RequestUrl, 200, now.AddMinutes(-1)),
            CreateItem("2", "检查服务", "GET", "https://api.example.test/health", 200, now.AddMinutes(-8)),
            CreateItem("3", "创建用户", "POST", data.RequestUrl, 201, now.AddHours(-2)),
            CreateItem("4", "读取不存在的用户", "GET", $"{data.RequestUrl}/42", 404, now.AddDays(-1)),
            CreateItem("5", "查询用户", "GET", data.RequestUrl, 200, now.AddDays(-2))
        ];
    }

    public Task<IReadOnlyList<RequestHistoryItemDto>> GetHistoryAsync(string projectId, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<RequestHistoryItemDto>>(_items.Take(PageSize).ToArray());

    public Task<RequestHistoryPageDto> GetHistoryPageAsync(
        string projectId, DateTime? beforeTimestamp, string? beforeId, CancellationToken cancellationToken,
        string? searchText = null)
    {
        var remaining = _items.Where(item => beforeTimestamp is null || item.Timestamp < beforeTimestamp)
            .Where(item => string.IsNullOrWhiteSpace(searchText)
                || item.RequestSnapshot.Url.Contains(searchText, StringComparison.OrdinalIgnoreCase)
                || item.RequestSnapshot.Method.Contains(searchText, StringComparison.OrdinalIgnoreCase)
                || item.StatusCode?.ToString() == searchText)
            .Take(PageSize + 1).ToArray();
        return Task.FromResult(new RequestHistoryPageDto(remaining.Take(PageSize).ToArray(), remaining.Length > PageSize));
    }

    public Task<IReadOnlyList<RequestHistoryItemDto>> GetAllHistoryAsync(string projectId, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<RequestHistoryItemDto>>(_items.ToArray());

    public Task<RequestHistoryItemDto?> GetDetailAsync(string projectId, string id, CancellationToken cancellationToken)
        => Task.FromResult(_items.Find(item => item.Id == id));

    public Task<IResultModel<RequestHistoryItemDto>> AddAsync(
        string projectId, RequestSnapshotDto request, ResponseSnapshotDto? response, CancellationToken cancellationToken)
        => throw new NotSupportedException("外观预览使用模拟历史记录。");

    public Task<IResultModel<bool>> ClearAsync(string projectId, CancellationToken cancellationToken)
        => ClearAllAsync(cancellationToken);

    public Task<IResultModel<bool>> ClearAllAsync(CancellationToken cancellationToken)
    {
        _items.Clear();
        return Task.FromResult<IResultModel<bool>>(ResultModel<bool>.Success(true));
    }

    public Task<IResultModel<bool>> DeleteAsync(string projectId, string id, CancellationToken cancellationToken)
        => Task.FromResult<IResultModel<bool>>(ResultModel<bool>.Success(_items.RemoveAll(item => item.Id == id) > 0));

    public Task<int> CleanupOlderThanAsync(TimeSpan retention, CancellationToken cancellationToken)
        => Task.FromResult(0);

    private static RequestHistoryItemDto CreateItem(
        string id, string name, string method, string url, int status, DateTime timestamp)
    {
        var body = status >= 400
            ? """
              {
                "message": "User not found"
              }
              """
            : """
              {
                "id": 1,
                "name": "Ada"
              }
              """;
        return new RequestHistoryItemDto
        {
            Id = id,
            Timestamp = timestamp,
            HasResponse = true,
            StatusCode = status,
            DurationMs = 128,
            SizeBytes = body.Length,
            RequestSnapshot = new RequestSnapshotDto { Name = name, Method = method, Url = url, EnvironmentName = "本地预览" },
            ResponseSnapshot = new ResponseSnapshotDto
            {
                StatusCode = status,
                DurationMs = 128,
                SizeBytes = body.Length,
                CapturedSizeBytes = body.Length,
                Content = body
            }
        };
    }
}
