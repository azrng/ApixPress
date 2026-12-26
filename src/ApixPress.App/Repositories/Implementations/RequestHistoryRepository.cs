using ApixPress.App.Data.Ado;
using ApixPress.App.Data.Context;
using ApixPress.App.Models.Entities;
using ApixPress.App.Repositories.Interfaces;
using Azrng.Core.DependencyInjection;
using Microsoft.Data.Sqlite;

namespace ApixPress.App.Repositories.Implementations;

public sealed class RequestHistoryRepository : IRequestHistoryRepository, ITransientDependency
{
    private readonly IDbConnectionFactory _connectionFactory;

    public RequestHistoryRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public Task<IReadOnlyList<RequestHistoryEntity>> GetHistoryAsync(string projectId, int limit, CancellationToken cancellationToken)
    {
        return GetHistoryPageAsync(projectId, null, null, limit, cancellationToken);
    }

    public async Task<IReadOnlyList<RequestHistoryEntity>> GetHistoryPageAsync(
        string projectId,
        DateTime? beforeTimestamp,
        string? beforeId,
        int limit,
        CancellationToken cancellationToken,
        string? searchText = null)
    {
        const string sql = """
                           -- 列表是摘要投影：不取 response_snapshot_json 原文（单条可达 MB 级），
                           -- 只用 JSON 函数算出 HasResponse/StatusCode/DurationMs/SizeBytes；详情走单条查询
                           select
                               id Id,
                               project_id ProjectId,
                               timestamp Timestamp,
                               coalesce(
                                   json_extract(request_snapshot_json, '$.name'),
                                   json_extract(request_snapshot_json, '$.Name'),
                                   ''
                               ) RequestName,
                               coalesce(
                                   json_extract(request_snapshot_json, '$.method'),
                                   json_extract(request_snapshot_json, '$.Method'),
                                   ''
                               ) RequestMethod,
                               coalesce(
                                   json_extract(request_snapshot_json, '$.url'),
                                   json_extract(request_snapshot_json, '$.Url'),
                                   ''
                               ) RequestUrl,
                               case
                                   when trim(coalesce(response_snapshot_json, '')) = '' then 0
                                   when json_valid(response_snapshot_json) = 0 then 1
                                   when json_type(response_snapshot_json, '$') = 'object' and trim(response_snapshot_json) = '{}' then 0
                                   when json_type(response_snapshot_json, '$') = 'object' then 1
                                   else 0
                               end HasResponse,
                               case
                                   when json_valid(response_snapshot_json) = 1 and json_type(response_snapshot_json, '$') = 'object'
                                       then cast(coalesce(
                                           json_extract(response_snapshot_json, '$.statusCode'),
                                           json_extract(response_snapshot_json, '$.StatusCode')) as integer)
                                   else null
                               end StatusCode,
                               case
                                   when json_valid(response_snapshot_json) = 1 and json_type(response_snapshot_json, '$') = 'object'
                                       then cast(coalesce(
                                           json_extract(response_snapshot_json, '$.durationMs'),
                                           json_extract(response_snapshot_json, '$.DurationMs'),
                                           0) as integer)
                                   else 0
                               end DurationMs,
                               case
                                   when json_valid(response_snapshot_json) = 1 and json_type(response_snapshot_json, '$') = 'object'
                                       then cast(coalesce(
                                           json_extract(response_snapshot_json, '$.sizeBytes'),
                                           json_extract(response_snapshot_json, '$.SizeBytes'),
                                           0) as integer)
                                   else 0
                               end SizeBytes
                           from request_history
                           where project_id = @ProjectId
                             and (@BeforeTimestamp is null
                                  or timestamp < @BeforeTimestamp
                                  or (timestamp = @BeforeTimestamp and id < @BeforeId))
                             and (@Keyword = ''
                                  or history_contains(RequestMethod, @Keyword)
                                  or history_contains(RequestUrl, @Keyword)
                                  -- 仅搜索时读取已保存的实际地址，不将响应正文投影到列表。
                                  or history_contains(case when json_valid(response_snapshot_json)
                                      then coalesce(json_extract(response_snapshot_json, '$.actualRequest.url'),
                                                    json_extract(response_snapshot_json, '$.ActualRequest.Url'), '')
                                      else '' end, @Keyword)
                                  or instr(coalesce(cast(StatusCode as text), '-'), @Keyword) > 0
                                  or instr(strftime('%m-%d %H:%M', timestamp, 'localtime'), @Keyword) > 0)
                           order by timestamp desc, id desc
                           limit @Limit
                           """;

        using var connection = (SqliteConnection)_connectionFactory.CreateConnection();
        // SQLite 内置 lower 只折叠 ASCII，URL 使用与工作台相同的 Unicode 字面匹配。
        connection.CreateFunction("history_contains", (string value, string term) =>
            value.Contains(term, StringComparison.OrdinalIgnoreCase), isDeterministic: true);
        var items = await Task.Run(async () => await connection.QueryAsync(
            sql,
            static reader => new HistorySummaryRow
            {
                Id = reader.GetText("Id") ?? string.Empty,
                ProjectId = reader.GetText("ProjectId") ?? string.Empty,
                Timestamp = reader.GetTime("Timestamp"),
                RequestName = reader.GetText("RequestName") ?? string.Empty,
                RequestMethod = reader.GetText("RequestMethod") ?? string.Empty,
                RequestUrl = reader.GetText("RequestUrl") ?? string.Empty,
                HasResponse = reader.GetBool("HasResponse"),
                StatusCode = reader.IsDBNull(reader.GetOrdinal("StatusCode")) ? null : reader.GetLong("StatusCode"),
                DurationMs = reader.GetLong("DurationMs"),
                SizeBytes = reader.GetLong("SizeBytes"),
            },
            new SqlParams()
                .Add("@ProjectId", projectId)
                .Add("@BeforeTimestamp", beforeTimestamp)
                .Add("@BeforeId", beforeId)
                .Add("@Keyword", searchText?.Trim() ?? string.Empty)
                .Add("@Limit", limit),
            cancellationToken: cancellationToken));
        return items.Select(row => new RequestHistoryEntity
        {
            Id = row.Id,
            ProjectId = row.ProjectId,
            Timestamp = row.Timestamp,
            RequestName = row.RequestName,
            RequestMethod = row.RequestMethod,
            RequestUrl = row.RequestUrl,
            HasResponse = row.HasResponse,
            StatusCode = row.StatusCode is { } code ? checked((int)code) : null,
            DurationMs = row.DurationMs,
            SizeBytes = row.SizeBytes
        }).ToList();
    }

    // SQLite INTEGER 实际返回 Int64。首行状态为空时无法推断后续值的 Int32 转换，
    // 投影先按数据库整数类型读取，再显式转为领域状态码，避免依赖行顺序与映射缓存。
    private sealed class HistorySummaryRow
    {
        public string Id { get; set; } = string.Empty;
        public string ProjectId { get; set; } = string.Empty;
        public DateTime Timestamp { get; set; }
        public string RequestName { get; set; } = string.Empty;
        public string RequestMethod { get; set; } = string.Empty;
        public string RequestUrl { get; set; } = string.Empty;
        public bool HasResponse { get; set; }
        public long? StatusCode { get; set; }
        public long DurationMs { get; set; }
        public long SizeBytes { get; set; }
    }

    public async Task<IReadOnlyList<RequestHistoryEntity>> GetAllAsync(string projectId, CancellationToken cancellationToken)
    {
        const string sql = """
                           select id Id, project_id ProjectId, timestamp Timestamp,
                                  request_snapshot_json RequestSnapshotJson, response_snapshot_json ResponseSnapshotJson
                           from request_history where project_id = @ProjectId order by timestamp desc
                           """;
        using var connection = _connectionFactory.CreateConnection();
        var items = await Task.Run(async () =>
        {
            var size = await connection.ExecuteScalarAsync<long>("""
                select coalesce(sum(length(cast(request_snapshot_json as blob)) +
                                    length(cast(response_snapshot_json as blob))), 0)
                from request_history where project_id = @ProjectId
                """, new SqlParams().Add("@ProjectId", projectId), cancellationToken: cancellationToken);
            if (size > 20 * 1024 * 1024)
            {
                throw new InvalidOperationException("请求历史超过 20MB 数据包上限，请减少导出范围。");
            }
            return await connection.QueryAsync(
                sql,
                static reader => new RequestHistoryEntity
                {
                    Id = reader.GetText("Id") ?? string.Empty,
                    ProjectId = reader.GetText("ProjectId") ?? string.Empty,
                    Timestamp = reader.GetTime("Timestamp"),
                    RequestSnapshotJson = reader.GetText("RequestSnapshotJson") ?? string.Empty,
                    ResponseSnapshotJson = reader.GetText("ResponseSnapshotJson") ?? string.Empty,
                },
                new SqlParams().Add("@ProjectId", projectId),
                cancellationToken: cancellationToken);
        });
        return items;
    }

    public async Task<RequestHistoryEntity?> GetByIdAsync(string projectId, string id, CancellationToken cancellationToken)
    {
        const string sql = """
                           select
                               id Id,
                               project_id ProjectId,
                               timestamp Timestamp,
                               request_snapshot_json RequestSnapshotJson,
                               response_snapshot_json ResponseSnapshotJson
                           from request_history
                           where project_id = @ProjectId and id = @Id
                           limit 1
                           """;

        using var connection = _connectionFactory.CreateConnection();
        return await Task.Run(async () => await connection.QueryFirstOrDefaultAsync(
            sql,
            static reader => new RequestHistoryEntity
            {
                Id = reader.GetText("Id") ?? string.Empty,
                ProjectId = reader.GetText("ProjectId") ?? string.Empty,
                Timestamp = reader.GetTime("Timestamp"),
                RequestSnapshotJson = reader.GetText("RequestSnapshotJson") ?? string.Empty,
                ResponseSnapshotJson = reader.GetText("ResponseSnapshotJson") ?? string.Empty,
            },
            new SqlParams().Add("@ProjectId", projectId).Add("@Id", id),
            cancellationToken: cancellationToken));
    }

    public async Task UpsertAsync(RequestHistoryEntity entity, CancellationToken cancellationToken)
    {
        const string sql = """
                           insert into request_history (
                               id, project_id, timestamp, request_snapshot_json, response_snapshot_json
                           ) values (
                               @Id, @ProjectId, @Timestamp, @RequestSnapshotJson, @ResponseSnapshotJson
                           )
                           """;

        using var connection = _connectionFactory.CreateConnection();
        await Task.Run(async () => await connection.ExecuteAsync(sql, new SqlParams()
            .Add("@Id", entity.Id)
            .Add("@ProjectId", entity.ProjectId)
            .Add("@Timestamp", entity.Timestamp)
            .Add("@RequestSnapshotJson", entity.RequestSnapshotJson)
            .Add("@ResponseSnapshotJson", entity.ResponseSnapshotJson), cancellationToken: cancellationToken));
    }

    public async Task DeleteAsync(string projectId, string id, CancellationToken cancellationToken)
    {
        using var connection = _connectionFactory.CreateConnection();
        await Task.Run(async () => await connection.ExecuteAsync(
            "delete from request_history where project_id = @ProjectId and id = @Id",
            new SqlParams().Add("@ProjectId", projectId).Add("@Id", id),
            cancellationToken: cancellationToken));
    }

    public async Task ClearAsync(string projectId, CancellationToken cancellationToken)
    {
        using var connection = _connectionFactory.CreateConnection();
        await Task.Run(async () => await connection.ExecuteAsync(
            "delete from request_history where project_id = @ProjectId",
            new SqlParams().Add("@ProjectId", projectId),
            cancellationToken: cancellationToken));
    }

    public async Task ClearAllAsync(CancellationToken cancellationToken)
    {
        using var connection = _connectionFactory.CreateConnection();
        await Task.Run(async () => await connection.ExecuteAsync(
            "delete from request_history",
            cancellationToken: cancellationToken));
    }

    public async Task<int> DeleteOlderThanAsync(DateTime cutoff, CancellationToken cancellationToken)
    {
        using var connection = _connectionFactory.CreateConnection();
        // timestamp 以 UTC ISO-8601 TEXT 存储，按字典序比较与时间序一致
        return await Task.Run(async () => await connection.ExecuteAsync(
            "delete from request_history where timestamp < @Cutoff",
            new SqlParams().Add("@Cutoff", cutoff),
            cancellationToken: cancellationToken));
    }
}
