using System.Data;
using ApixPress.App.Data.Ado;
using ApixPress.App.Data.Context;
using ApixPress.App.Models.Entities;
using ApixPress.App.Repositories.Interfaces;
using Azrng.Core.DependencyInjection;

namespace ApixPress.App.Repositories.Implementations;

public sealed class RequestCaseRepository : IRequestCaseRepository, ITransientDependency
{
    private readonly IDbConnectionFactory _connectionFactory;

    public RequestCaseRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<IReadOnlyList<RequestCaseEntity>> GetCaseSummariesAsync(string projectId, CancellationToken cancellationToken)
    {
        const string sql = """
                           select
                               id Id,
                               project_id ProjectId,
                               entry_type EntryType,
                               name Name,
                               group_name GroupName,
                               folder_path FolderPath,
                               parent_id ParentId,
                               tags_json TagsJson,
                               description Description,
                               source_project_id SourceProjectId,
                               source_id SourceId,
                               coalesce(
                                   json_extract(request_snapshot_json, '$.endpointId'),
                                   json_extract(request_snapshot_json, '$.EndpointId'),
                                   ''
                               ) EndpointId,
                               coalesce(
                                   json_extract(request_snapshot_json, '$.method'),
                                   json_extract(request_snapshot_json, '$.Method'),
                                   ''
                               ) Method,
                               coalesce(
                                   json_extract(request_snapshot_json, '$.url'),
                                   json_extract(request_snapshot_json, '$.Url'),
                                   ''
                               ) Url,
                               sort_order SortOrder,
                               updated_at UpdatedAt
                           from request_cases
                           where project_id = @ProjectId
                           order by entry_type, folder_path, updated_at desc
                           """;

        using var connection = _connectionFactory.CreateConnection();
        var items = await Task.Run(async () => await connection.QueryAsync(
            sql,
            static reader => new RequestCaseEntity
            {
                Id = reader.GetText("Id") ?? string.Empty,
                ProjectId = reader.GetText("ProjectId") ?? string.Empty,
                EntryType = reader.GetText("EntryType") ?? "quick-request",
                Name = reader.GetText("Name") ?? string.Empty,
                GroupName = reader.GetText("GroupName") ?? string.Empty,
                FolderPath = reader.GetText("FolderPath") ?? string.Empty,
                ParentId = reader.GetText("ParentId") ?? string.Empty,
                TagsJson = reader.GetText("TagsJson") ?? string.Empty,
                Description = reader.GetText("Description") ?? string.Empty,
                SourceProjectId = reader.GetText("SourceProjectId") ?? string.Empty,
                SourceId = reader.GetText("SourceId") ?? string.Empty,
                EndpointId = reader.GetText("EndpointId") ?? string.Empty,
                Method = reader.GetText("Method") ?? string.Empty,
                Url = reader.GetText("Url") ?? string.Empty,
                SortOrder = reader.GetInt("SortOrder"),
                UpdatedAt = reader.GetTime("UpdatedAt"),
            },
            new SqlParams().Add("@ProjectId", projectId),
            cancellationToken: cancellationToken));
        return items.ToList();
    }

    public async Task<IReadOnlyList<RequestCaseEntity>> GetCasesAsync(string projectId, CancellationToken cancellationToken)
    {
        const string sql = """
                           select
                               id Id,
                               project_id ProjectId,
                               entry_type EntryType,
                               name Name,
                               group_name GroupName,
                               folder_path FolderPath,
                               parent_id ParentId,
                               tags_json TagsJson,
                               description Description,
                               request_snapshot_json RequestSnapshotJson,
                               source_project_id SourceProjectId,
                               source_id SourceId,
                               coalesce(
                                   json_extract(request_snapshot_json, '$.endpointId'),
                                   json_extract(request_snapshot_json, '$.EndpointId'),
                                   ''
                               ) EndpointId,
                               coalesce(
                                   json_extract(request_snapshot_json, '$.method'),
                                   json_extract(request_snapshot_json, '$.Method'),
                                   ''
                               ) Method,
                               coalesce(
                                   json_extract(request_snapshot_json, '$.url'),
                                   json_extract(request_snapshot_json, '$.Url'),
                                   ''
                               ) Url,
                               sort_order SortOrder,
                               updated_at UpdatedAt
                           from request_cases
                           where project_id = @ProjectId
                           order by entry_type, folder_path, updated_at desc
                           """;

        using var connection = _connectionFactory.CreateConnection();
        var items = await Task.Run(async () => await connection.QueryAsync(
            sql,
            static reader => new RequestCaseEntity
            {
                Id = reader.GetText("Id") ?? string.Empty,
                ProjectId = reader.GetText("ProjectId") ?? string.Empty,
                EntryType = reader.GetText("EntryType") ?? "quick-request",
                Name = reader.GetText("Name") ?? string.Empty,
                GroupName = reader.GetText("GroupName") ?? string.Empty,
                FolderPath = reader.GetText("FolderPath") ?? string.Empty,
                ParentId = reader.GetText("ParentId") ?? string.Empty,
                TagsJson = reader.GetText("TagsJson") ?? string.Empty,
                Description = reader.GetText("Description") ?? string.Empty,
                RequestSnapshotJson = reader.GetText("RequestSnapshotJson") ?? string.Empty,
                SourceProjectId = reader.GetText("SourceProjectId") ?? string.Empty,
                SourceId = reader.GetText("SourceId") ?? string.Empty,
                EndpointId = reader.GetText("EndpointId") ?? string.Empty,
                Method = reader.GetText("Method") ?? string.Empty,
                Url = reader.GetText("Url") ?? string.Empty,
                SortOrder = reader.GetInt("SortOrder"),
                UpdatedAt = reader.GetTime("UpdatedAt"),
            },
            new SqlParams().Add("@ProjectId", projectId),
            cancellationToken: cancellationToken));
        return items.ToList();
    }

    public async Task<IReadOnlyList<RequestCaseEntity>> GetFolderMoveScopeAsync(
        string projectId,
        string sourceFolderId,
        string sourceFolderPath,
        string targetParentPath,
        CancellationToken cancellationToken)
    {
        const string sql = """
                           select
                               id Id,
                               project_id ProjectId,
                               entry_type EntryType,
                               name Name,
                               group_name GroupName,
                               folder_path FolderPath,
                               parent_id ParentId,
                               tags_json TagsJson,
                               description Description,
                               request_snapshot_json RequestSnapshotJson,
                               source_project_id SourceProjectId,
                               source_id SourceId,
                               sort_order SortOrder,
                               updated_at UpdatedAt
                           from request_cases
                           where project_id = @ProjectId
                             and (
                                 (entry_type = 'folder' and (
                                     id = @SourceFolderId
                                     or folder_path = @SourceFolderPath
                                     or folder_path like @SourceFolderPrefix escape '\'
                                     or folder_path = @TargetParentPath))
                                 or (entry_type in ('http-interface', 'http-case') and (
                                     folder_path = @SourceFolderPath
                                     or folder_path like @SourceFolderPrefix escape '\'))
                             )
                           """;
        var escapedSourcePath = sourceFolderPath.Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
        using var connection = _connectionFactory.CreateConnection();
        return await Task.Run(async () => await connection.QueryAsync(
            sql,
            static reader => new RequestCaseEntity
            {
                Id = reader.GetText("Id") ?? string.Empty,
                ProjectId = reader.GetText("ProjectId") ?? string.Empty,
                EntryType = reader.GetText("EntryType") ?? "quick-request",
                Name = reader.GetText("Name") ?? string.Empty,
                GroupName = reader.GetText("GroupName") ?? string.Empty,
                FolderPath = reader.GetText("FolderPath") ?? string.Empty,
                ParentId = reader.GetText("ParentId") ?? string.Empty,
                TagsJson = reader.GetText("TagsJson") ?? string.Empty,
                Description = reader.GetText("Description") ?? string.Empty,
                RequestSnapshotJson = reader.GetText("RequestSnapshotJson") ?? string.Empty,
                SourceProjectId = reader.GetText("SourceProjectId") ?? string.Empty,
                SourceId = reader.GetText("SourceId") ?? string.Empty,
                SortOrder = reader.GetInt("SortOrder"),
                UpdatedAt = reader.GetTime("UpdatedAt"),
            },
            new SqlParams()
                .Add("@ProjectId", projectId)
                .Add("@SourceFolderId", sourceFolderId)
                .Add("@SourceFolderPath", sourceFolderPath)
                .Add("@SourceFolderPrefix", $"{escapedSourcePath}/%")
                .Add("@TargetParentPath", targetParentPath),
            cancellationToken: cancellationToken));
    }

    public async Task<RequestCaseEntity?> GetByIdAsync(string projectId, string id, CancellationToken cancellationToken)
    {
        const string sql = """
                           select
                               id Id,
                               project_id ProjectId,
                               entry_type EntryType,
                               name Name,
                               group_name GroupName,
                               folder_path FolderPath,
                               parent_id ParentId,
                               tags_json TagsJson,
                               description Description,
                               request_snapshot_json RequestSnapshotJson,
                               source_project_id SourceProjectId,
                               source_id SourceId,
                               sort_order SortOrder,
                               updated_at UpdatedAt
                           from request_cases
                           where project_id = @ProjectId and id = @Id
                           limit 1
                           """;

        using var connection = _connectionFactory.CreateConnection();
        return await Task.Run(async () => await connection.QuerySingleOrDefaultAsync(
            sql,
            static reader => new RequestCaseEntity
            {
                Id = reader.GetText("Id") ?? string.Empty,
                ProjectId = reader.GetText("ProjectId") ?? string.Empty,
                EntryType = reader.GetText("EntryType") ?? "quick-request",
                Name = reader.GetText("Name") ?? string.Empty,
                GroupName = reader.GetText("GroupName") ?? string.Empty,
                FolderPath = reader.GetText("FolderPath") ?? string.Empty,
                ParentId = reader.GetText("ParentId") ?? string.Empty,
                TagsJson = reader.GetText("TagsJson") ?? string.Empty,
                Description = reader.GetText("Description") ?? string.Empty,
                RequestSnapshotJson = reader.GetText("RequestSnapshotJson") ?? string.Empty,
                SourceProjectId = reader.GetText("SourceProjectId") ?? string.Empty,
                SourceId = reader.GetText("SourceId") ?? string.Empty,
                SortOrder = reader.GetInt("SortOrder"),
                UpdatedAt = reader.GetTime("UpdatedAt"),
            },
            new SqlParams().Add("@ProjectId", projectId).Add("@Id", id),
            cancellationToken: cancellationToken));
    }

    private const string UpsertSql = """
                       insert into request_cases (
                           id, project_id, entry_type, name, group_name, folder_path, parent_id, tags_json, description, request_snapshot_json, source_project_id, source_id, sort_order, updated_at
                       ) values (
                           @Id, @ProjectId, @EntryType, @Name, @GroupName, @FolderPath, @ParentId, @TagsJson, @Description, @RequestSnapshotJson, @SourceProjectId, @SourceId, @SortOrder, @UpdatedAt
                       )
                       on conflict(id) do update set
                           entry_type = excluded.entry_type,
                           name = excluded.name,
                           group_name = excluded.group_name,
                           folder_path = excluded.folder_path,
                           parent_id = excluded.parent_id,
                           tags_json = excluded.tags_json,
                           description = excluded.description,
                           request_snapshot_json = excluded.request_snapshot_json,
                           source_project_id = excluded.source_project_id,
                           source_id = excluded.source_id,
                           sort_order = excluded.sort_order,
                           updated_at = excluded.updated_at
                       where request_cases.project_id = excluded.project_id
                       """;

    public async Task UpsertAsync(RequestCaseEntity entity, CancellationToken cancellationToken)
    {
        using var connection = _connectionFactory.CreateConnection();
        var affected = await Task.Run(() => connection.ExecuteAsync(UpsertSql, EntityParams(entity), cancellationToken: cancellationToken));
        if (affected != 1)
        {
            throw new InvalidOperationException("用例标识已被其他项目占用。");
        }
    }

    public async Task UpsertRangeAsync(IReadOnlyList<RequestCaseEntity> entities, CancellationToken cancellationToken)
    {
        if (entities.Count == 0)
        {
            return;
        }

        // 连接打开、事务与提交整体放入线程池：批量写入时 Commit 不阻塞 UI 线程
        await Task.Run(async () =>
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Open();
            using var transaction = connection.BeginTransaction();
            await UpsertRangeAsync(connection, transaction, entities, cancellationToken);
            transaction.Commit();
        });
    }

    internal static async Task UpsertRangeAsync(IDbConnection connection, IDbTransaction transaction,
        IReadOnlyList<RequestCaseEntity> entities, CancellationToken cancellationToken)
    {
        var affected = await connection.ExecuteBatchAsync(UpsertSql, [.. entities.Select(EntityParams)], transaction, cancellationToken);
        // 主键是全库唯一的。碰到其他项目的记录时拒绝整个批次，避免静默漏写。
        if (affected != entities.Count)
        {
            throw new InvalidOperationException("用例标识已被其他项目占用。");
        }
    }

    public async Task DeleteAsync(string projectId, string id, CancellationToken cancellationToken)
    {
        using var connection = _connectionFactory.CreateConnection();
        await Task.Run(async () => await connection.ExecuteAsync(
            "delete from request_cases where project_id = @ProjectId and id = @Id",
            new SqlParams().Add("@ProjectId", projectId).Add("@Id", id),
            cancellationToken: cancellationToken));
    }

    public async Task DeleteRangeAsync(string projectId, IEnumerable<string> ids, CancellationToken cancellationToken)
    {
        var targetIds = ids
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (targetIds.Length == 0)
        {
            return;
        }

        using var connection = _connectionFactory.CreateConnection();
        await Task.Run(async () =>
        {
            foreach (var batch in targetIds.Chunk(250))
            {
                var sql = $"delete from request_cases where project_id = @ProjectId and id in ({string.Join(", ", batch.Select((_, index) => $"@Id{index}"))})";
                var parameters = new SqlParams().Add("@ProjectId", projectId);
                for (var index = 0; index < batch.Length; index++)
                {
                    parameters.Add($"@Id{index}", batch[index]);
                }

                await connection.ExecuteAsync(sql, parameters, cancellationToken: cancellationToken);
            }
        });
    }

    public async Task SyncImportedRangeAsync(
        string projectId,
        IReadOnlyList<string> deletedIds,
        IReadOnlyList<RequestCaseEntity> upserts,
        CancellationToken cancellationToken)
    {
        var targetIds = deletedIds
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (targetIds.Length == 0 && upserts.Count == 0)
        {
            return;
        }

        // 删除与写入保持同一事务，整体放入线程池：导入同步的 Commit 不阻塞 UI 线程
        await Task.Run(async () =>
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Open();
            using var transaction = connection.BeginTransaction();
            if (targetIds.Length > 0)
            {
                foreach (var batch in targetIds.Chunk(250))
                {
                    var sql = $"delete from request_cases where project_id = @ProjectId and id in ({string.Join(", ", batch.Select((_, index) => $"@Id{index}"))})";
                    var parameters = new SqlParams().Add("@ProjectId", projectId);
                    for (var index = 0; index < batch.Length; index++)
                    {
                        parameters.Add($"@Id{index}", batch[index]);
                    }

                    await connection.ExecuteAsync(sql, parameters, transaction, cancellationToken);
                }
            }

            await UpsertRangeAsync(connection, transaction, upserts, cancellationToken);
            transaction.Commit();
        });
    }

    private static SqlParams EntityParams(RequestCaseEntity entity) => new SqlParams()
        .Add("@Id", entity.Id)
        .Add("@ProjectId", entity.ProjectId)
        .Add("@EntryType", entity.EntryType)
        .Add("@Name", entity.Name)
        .Add("@GroupName", entity.GroupName)
        .Add("@FolderPath", entity.FolderPath)
        .Add("@ParentId", entity.ParentId)
        .Add("@TagsJson", entity.TagsJson)
        .Add("@Description", entity.Description)
        .Add("@RequestSnapshotJson", entity.RequestSnapshotJson)
        .Add("@SourceProjectId", entity.SourceProjectId)
        .Add("@SourceId", entity.SourceId)
        .Add("@SortOrder", entity.SortOrder)
        .Add("@UpdatedAt", entity.UpdatedAt);
}
