using ApixPress.App.Data.Ado;
using ApixPress.App.Data.Context;
using ApixPress.App.Models.Entities;
using ApixPress.App.Repositories.Interfaces;
using Azrng.Core.DependencyInjection;

namespace ApixPress.App.Repositories.Implementations;

public sealed class ProjectWorkspaceRepository : IProjectWorkspaceRepository, ITransientDependency
{
    private readonly IDbConnectionFactory _connectionFactory;

    public ProjectWorkspaceRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<IReadOnlyList<ProjectWorkspaceEntity>> GetProjectsAsync(CancellationToken cancellationToken)
    {
        const string sql = """
                           select
                               id Id,
                               name Name,
                               description Description,
                               is_default IsDefault,
                               sort_order SortOrder,
                               created_at CreatedAt,
                               updated_at UpdatedAt
                           from projects
                           order by sort_order, is_default desc, name
                           """;

        using var connection = _connectionFactory.CreateConnection();
        var items = await Task.Run(async () => await connection.QueryAsync(
            sql,
            static reader => new ProjectWorkspaceEntity
            {
                Id = reader.GetText("Id") ?? string.Empty,
                Name = reader.GetText("Name") ?? string.Empty,
                Description = reader.GetText("Description") ?? string.Empty,
                IsDefault = reader.GetBool("IsDefault"),
                SortOrder = reader.GetInt("SortOrder"),
                CreatedAt = reader.GetTime("CreatedAt"),
                UpdatedAt = reader.GetTime("UpdatedAt"),
            },
            cancellationToken: cancellationToken));
        return items;
    }

    public async Task<ProjectWorkspaceEntity?> GetByIdAsync(string id, CancellationToken cancellationToken)
    {
        const string sql = """
                           select
                               id Id,
                               name Name,
                               description Description,
                               is_default IsDefault,
                               sort_order SortOrder,
                               created_at CreatedAt,
                               updated_at UpdatedAt
                           from projects
                           where id = @Id
                           limit 1
                           """;

        using var connection = _connectionFactory.CreateConnection();
        return await Task.Run(async () => await connection.QuerySingleOrDefaultAsync(
            sql,
            static reader => new ProjectWorkspaceEntity
            {
                Id = reader.GetText("Id") ?? string.Empty,
                Name = reader.GetText("Name") ?? string.Empty,
                Description = reader.GetText("Description") ?? string.Empty,
                IsDefault = reader.GetBool("IsDefault"),
                SortOrder = reader.GetInt("SortOrder"),
                CreatedAt = reader.GetTime("CreatedAt"),
                UpdatedAt = reader.GetTime("UpdatedAt"),
            },
            new SqlParams().Add("@Id", id),
            cancellationToken: cancellationToken));
    }

    public async Task<ProjectWorkspaceEntity?> GetByNameAsync(string name, CancellationToken cancellationToken)
    {
        const string sql = """
                           select
                               id Id,
                               name Name,
                               description Description,
                               is_default IsDefault,
                               sort_order SortOrder,
                               created_at CreatedAt,
                               updated_at UpdatedAt
                           from projects
                           where name = @Name
                           limit 1
                           """;

        using var connection = _connectionFactory.CreateConnection();
        return await Task.Run(async () => await connection.QuerySingleOrDefaultAsync(
            sql,
            static reader => new ProjectWorkspaceEntity
            {
                Id = reader.GetText("Id") ?? string.Empty,
                Name = reader.GetText("Name") ?? string.Empty,
                Description = reader.GetText("Description") ?? string.Empty,
                IsDefault = reader.GetBool("IsDefault"),
                SortOrder = reader.GetInt("SortOrder"),
                CreatedAt = reader.GetTime("CreatedAt"),
                UpdatedAt = reader.GetTime("UpdatedAt"),
            },
            new SqlParams().Add("@Name", name),
            cancellationToken: cancellationToken));
    }

    public async Task UpsertAsync(ProjectWorkspaceEntity entity, CancellationToken cancellationToken)
    {
        const string sql = """
                           insert into projects (
                               id, name, description, is_default, sort_order, created_at, updated_at
                           ) values (
                               @Id, @Name, @Description, @IsDefault, @SortOrder, @CreatedAt, @UpdatedAt
                           )
                           on conflict(id) do update set
                               name = excluded.name,
                               description = excluded.description,
                               is_default = excluded.is_default,
                               updated_at = excluded.updated_at
                           """;

        using var connection = _connectionFactory.CreateConnection();
        await Task.Run(async () => await connection.ExecuteAsync(
            sql,
            new SqlParams()
                .Add("@Id", entity.Id)
                .Add("@Name", entity.Name)
                .Add("@Description", entity.Description)
                .Add("@IsDefault", entity.IsDefault)
                .Add("@SortOrder", entity.SortOrder)
                .Add("@CreatedAt", entity.CreatedAt)
                .Add("@UpdatedAt", entity.UpdatedAt),
            cancellationToken: cancellationToken));
    }

    public async Task SetProjectOrderAsync(IReadOnlyList<string> projectIds, CancellationToken cancellationToken)
    {
        await Task.Run(async () =>
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Open();
            using var transaction = connection.BeginTransaction();

            var currentIds = (await connection.QueryAsync(
                "select id from projects",
                static reader => reader.GetText("id") ?? string.Empty,
                transaction: transaction,
                cancellationToken: cancellationToken)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var requestedIds = projectIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (requestedIds.Count != projectIds.Count || !currentIds.SetEquals(requestedIds))
            {
                throw new InvalidOperationException("项目列表已变化，无法保存当前排序。");
            }

            for (var index = 0; index < projectIds.Count; index++)
            {
                await connection.ExecuteAsync(
                    "update projects set sort_order = @SortOrder where id = @Id",
                    new SqlParams()
                        .Add("@Id", projectIds[index])
                        .Add("@SortOrder", index + 1),
                    transaction,
                    cancellationToken: cancellationToken);
            }

            transaction.Commit();
        }, cancellationToken);
    }

    public async Task SetDefaultAsync(string id, CancellationToken cancellationToken)
    {
        // 连接打开、事务与提交整体放入线程池：Commit 不阻塞 UI 线程
        await Task.Run(async () =>
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Open();
            using var transaction = connection.BeginTransaction();

            await connection.ExecuteAsync(
                "update projects set is_default = 0 where is_default = 1",
                transaction: transaction,
                cancellationToken: cancellationToken);
            await connection.ExecuteAsync(
                "update projects set is_default = 1, updated_at = @UpdatedAt where id = @Id",
                new SqlParams()
                    .Add("@Id", id)
                    .Add("@UpdatedAt", DateTime.UtcNow),
                transaction,
                cancellationToken: cancellationToken);

            transaction.Commit();
        });
    }

    public async Task DeleteAsync(string id, CancellationToken cancellationToken)
    {
        using var connection = _connectionFactory.CreateConnection();
        await Task.Run(async () => await connection.ExecuteAsync(
            "delete from projects where id = @Id",
            new SqlParams().Add("@Id", id),
            cancellationToken: cancellationToken));
    }
}
