using ApixPress.App.Data.Ado;
using ApixPress.App.Data.Context;
using ApixPress.App.Models.Entities;
using ApixPress.App.Repositories.Interfaces;
using Azrng.Core.DependencyInjection;

namespace ApixPress.App.Repositories.Implementations;

public sealed class ProjectEnvironmentRepository : IProjectEnvironmentRepository, ITransientDependency
{
    private readonly IDbConnectionFactory _connectionFactory;

    public ProjectEnvironmentRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<IReadOnlyList<ProjectEnvironmentEntity>> GetByProjectAsync(string projectId, CancellationToken cancellationToken)
    {
        const string sql = """
                           select
                               id Id,
                               project_id ProjectId,
                               name Name,
                               base_url BaseUrl,
                               is_active IsActive,
                               sort_order SortOrder,
                               source_project_id SourceProjectId,
                               source_id SourceId,
                               created_at CreatedAt,
                               updated_at UpdatedAt
                           from project_environments
                           where project_id = @ProjectId
                           order by is_active desc, sort_order, name
                           """;

        using var connection = _connectionFactory.CreateConnection();
        var items = await Task.Run(async () => await connection.QueryAsync(
            sql,
            static reader => new ProjectEnvironmentEntity
            {
                Id = reader.GetText("Id") ?? string.Empty,
                ProjectId = reader.GetText("ProjectId") ?? string.Empty,
                Name = reader.GetText("Name") ?? string.Empty,
                BaseUrl = reader.GetText("BaseUrl") ?? string.Empty,
                IsActive = reader.GetBool("IsActive"),
                SortOrder = reader.GetInt("SortOrder"),
                SourceProjectId = reader.GetText("SourceProjectId") ?? string.Empty,
                SourceId = reader.GetText("SourceId") ?? string.Empty,
                CreatedAt = reader.GetTime("CreatedAt"),
                UpdatedAt = reader.GetTime("UpdatedAt"),
            },
            new SqlParams().Add("@ProjectId", projectId),
            cancellationToken: cancellationToken));
        return items.ToList();
    }

    public async Task<ProjectEnvironmentEntity?> GetByIdAsync(string id, CancellationToken cancellationToken)
    {
        const string sql = """
                           select
                               id Id,
                               project_id ProjectId,
                               name Name,
                               base_url BaseUrl,
                               is_active IsActive,
                               sort_order SortOrder,
                               source_project_id SourceProjectId,
                               source_id SourceId,
                               created_at CreatedAt,
                               updated_at UpdatedAt
                           from project_environments
                           where id = @Id
                           limit 1
                           """;

        using var connection = _connectionFactory.CreateConnection();
        return await Task.Run(async () => await connection.QuerySingleOrDefaultAsync(
            sql,
            static reader => new ProjectEnvironmentEntity
            {
                Id = reader.GetText("Id") ?? string.Empty,
                ProjectId = reader.GetText("ProjectId") ?? string.Empty,
                Name = reader.GetText("Name") ?? string.Empty,
                BaseUrl = reader.GetText("BaseUrl") ?? string.Empty,
                IsActive = reader.GetBool("IsActive"),
                SortOrder = reader.GetInt("SortOrder"),
                SourceProjectId = reader.GetText("SourceProjectId") ?? string.Empty,
                SourceId = reader.GetText("SourceId") ?? string.Empty,
                CreatedAt = reader.GetTime("CreatedAt"),
                UpdatedAt = reader.GetTime("UpdatedAt"),
            },
            new SqlParams().Add("@Id", id),
            cancellationToken: cancellationToken));
    }

    public async Task<ProjectEnvironmentEntity?> GetByNameAsync(string projectId, string name, CancellationToken cancellationToken)
    {
        const string sql = """
                           select
                               id Id,
                               project_id ProjectId,
                               name Name,
                               base_url BaseUrl,
                               is_active IsActive,
                               sort_order SortOrder,
                               source_project_id SourceProjectId,
                               source_id SourceId,
                               created_at CreatedAt,
                               updated_at UpdatedAt
                           from project_environments
                           where project_id = @ProjectId and name = @Name
                           limit 1
                           """;

        using var connection = _connectionFactory.CreateConnection();
        return await Task.Run(async () => await connection.QuerySingleOrDefaultAsync(
            sql,
            static reader => new ProjectEnvironmentEntity
            {
                Id = reader.GetText("Id") ?? string.Empty,
                ProjectId = reader.GetText("ProjectId") ?? string.Empty,
                Name = reader.GetText("Name") ?? string.Empty,
                BaseUrl = reader.GetText("BaseUrl") ?? string.Empty,
                IsActive = reader.GetBool("IsActive"),
                SortOrder = reader.GetInt("SortOrder"),
                SourceProjectId = reader.GetText("SourceProjectId") ?? string.Empty,
                SourceId = reader.GetText("SourceId") ?? string.Empty,
                CreatedAt = reader.GetTime("CreatedAt"),
                UpdatedAt = reader.GetTime("UpdatedAt"),
            },
            new SqlParams().Add("@ProjectId", projectId).Add("@Name", name),
            cancellationToken: cancellationToken));
    }

    public async Task UpsertAsync(ProjectEnvironmentEntity entity, CancellationToken cancellationToken)
    {
        const string sql = """
                           insert into project_environments (
                               id, project_id, name, base_url, is_active, sort_order, source_project_id, source_id, created_at, updated_at
                           ) values (
                               @Id, @ProjectId, @Name, @BaseUrl, @IsActive, @SortOrder, @SourceProjectId, @SourceId, @CreatedAt, @UpdatedAt
                           )
                           on conflict(id) do update set
                               name = excluded.name,
                               base_url = excluded.base_url,
                               is_active = excluded.is_active,
                               sort_order = excluded.sort_order,
                               source_project_id = excluded.source_project_id,
                               source_id = excluded.source_id,
                               updated_at = excluded.updated_at
                           """;

        // 连接打开、事务与提交整体放入线程池：Commit 不阻塞 UI 线程
        await Task.Run(async () =>
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Open();
            using var transaction = connection.BeginTransaction();

            if (entity.IsActive)
            {
                await connection.ExecuteAsync(
                    "update project_environments set is_active = 0 where project_id = @ProjectId and id <> @EnvironmentId and is_active = 1",
                    new SqlParams().Add("@ProjectId", entity.ProjectId).Add("@EnvironmentId", entity.Id),
                    transaction,
                    cancellationToken);
            }

            await connection.ExecuteAsync(sql, EntityParams(entity), transaction, cancellationToken);
            transaction.Commit();
        });
    }

    public async Task UpsertConfigurationAsync(ProjectEnvironmentEntity entity, IReadOnlyList<EnvironmentVariableEntity> variables, CancellationToken cancellationToken)
    {
        const string environmentSql = """
            insert into project_environments (id, project_id, name, base_url, is_active, sort_order, source_project_id, source_id, created_at, updated_at)
            values (@Id, @ProjectId, @Name, @BaseUrl, @IsActive, @SortOrder, @SourceProjectId, @SourceId, @CreatedAt, @UpdatedAt)
            on conflict(id) do update set name = excluded.name, base_url = excluded.base_url,
                is_active = excluded.is_active, sort_order = excluded.sort_order, updated_at = excluded.updated_at
            """;
        const string variableSql = """
            insert into environment_variables (id, environment_id, environment_name, key, value, is_enabled)
            values (@Id, @EnvironmentId, @EnvironmentName, @Key, @Value, @IsEnabled)
            """;

        await Task.Run(async () =>
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Open();
            using var transaction = connection.BeginTransaction();
            if (entity.IsActive)
            {
                await connection.ExecuteAsync(
                    "update project_environments set is_active = 0 where project_id = @ProjectId and id <> @Id",
                    new SqlParams().Add("@ProjectId", entity.ProjectId).Add("@Id", entity.Id),
                    transaction,
                    cancellationToken);
            }

            await connection.ExecuteAsync(environmentSql, EntityParams(entity), transaction, cancellationToken);
            await connection.ExecuteAsync(
                "delete from environment_variables where environment_id = @Id",
                new SqlParams().Add("@Id", entity.Id),
                transaction,
                cancellationToken);
            if (variables.Count > 0)
            {
                var rows = new List<SqlParams>(variables.Count);
                foreach (var variable in variables)
                {
                    rows.Add(new SqlParams()
                        .Add("@Id", variable.Id)
                        .Add("@EnvironmentId", variable.EnvironmentId)
                        .Add("@EnvironmentName", variable.EnvironmentName)
                        .Add("@Key", variable.Key)
                        .Add("@Value", variable.Value)
                        .Add("@IsEnabled", variable.IsEnabled));
                }

                await connection.ExecuteBatchAsync(variableSql, rows, transaction, cancellationToken);
            }
            transaction.Commit();
        });
    }

    public async Task SetActiveAsync(string projectId, string environmentId, CancellationToken cancellationToken)
    {
        // 连接打开、事务与提交整体放入线程池：Commit 不阻塞 UI 线程
        await Task.Run(async () =>
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Open();
            using var transaction = connection.BeginTransaction();

            await connection.ExecuteAsync(
                "update project_environments set is_active = 0 where project_id = @ProjectId",
                new SqlParams().Add("@ProjectId", projectId),
                transaction,
                cancellationToken);
            await connection.ExecuteAsync(
                "update project_environments set is_active = 1, updated_at = @UpdatedAt where project_id = @ProjectId and id = @EnvironmentId",
                new SqlParams().Add("@ProjectId", projectId).Add("@EnvironmentId", environmentId).Add("@UpdatedAt", DateTime.UtcNow),
                transaction,
                cancellationToken);

            transaction.Commit();
        });
    }

    public async Task DeleteAsync(string id, CancellationToken cancellationToken)
    {
        using var connection = _connectionFactory.CreateConnection();
        await Task.Run(async () => await connection.ExecuteAsync(
            "delete from project_environments where id = @Id",
            new SqlParams().Add("@Id", id),
            cancellationToken: cancellationToken));
    }

    private static SqlParams EntityParams(ProjectEnvironmentEntity entity) => new SqlParams()
        .Add("@Id", entity.Id)
        .Add("@ProjectId", entity.ProjectId)
        .Add("@Name", entity.Name)
        .Add("@BaseUrl", entity.BaseUrl)
        .Add("@IsActive", entity.IsActive)
        .Add("@SortOrder", entity.SortOrder)
        .Add("@SourceProjectId", entity.SourceProjectId)
        .Add("@SourceId", entity.SourceId)
        .Add("@CreatedAt", entity.CreatedAt)
        .Add("@UpdatedAt", entity.UpdatedAt);
}
