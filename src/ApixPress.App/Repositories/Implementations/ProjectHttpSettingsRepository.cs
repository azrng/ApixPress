using ApixPress.App.Data.Ado;
using ApixPress.App.Data.Context;
using ApixPress.App.Models.Entities;
using ApixPress.App.Repositories.Interfaces;
using Azrng.Core.DependencyInjection;

namespace ApixPress.App.Repositories.Implementations;

public sealed class ProjectHttpSettingsRepository : IProjectHttpSettingsRepository, ITransientDependency
{
    private readonly IDbConnectionFactory _connectionFactory;

    public ProjectHttpSettingsRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<ProjectHttpAuthSettingsEntity?> GetAuthSettingsAsync(string projectId, CancellationToken cancellationToken)
    {
        const string sql = """
                           select
                               project_id ProjectId,
                               auth_mode AuthMode,
                               bearer_token BearerToken,
                               basic_username BasicUsername,
                               basic_password BasicPassword,
                               updated_at UpdatedAt
                           from project_http_settings
                           where project_id = @ProjectId
                           limit 1
                           """;

        using var connection = _connectionFactory.CreateConnection();
        return await Task.Run(async () => await connection.QuerySingleOrDefaultAsync(
            sql,
            static reader => new ProjectHttpAuthSettingsEntity
            {
                ProjectId = reader.GetText("ProjectId") ?? string.Empty,
                AuthMode = reader.GetText("AuthMode") ?? string.Empty,
                BearerToken = reader.GetText("BearerToken") ?? string.Empty,
                BasicUsername = reader.GetText("BasicUsername") ?? string.Empty,
                BasicPassword = reader.GetText("BasicPassword") ?? string.Empty,
                UpdatedAt = reader.GetTime("UpdatedAt"),
            },
            new SqlParams().Add("@ProjectId", projectId),
            cancellationToken: cancellationToken));
    }

    public async Task UpsertAuthSettingsAsync(ProjectHttpAuthSettingsEntity entity, CancellationToken cancellationToken)
    {
        const string sql = """
                           insert into project_http_settings (
                               project_id, auth_mode, bearer_token, basic_username, basic_password, updated_at
                           ) values (
                               @ProjectId, @AuthMode, @BearerToken, @BasicUsername, @BasicPassword, @UpdatedAt
                           )
                           on conflict(project_id) do update set
                               auth_mode = excluded.auth_mode,
                               bearer_token = excluded.bearer_token,
                               basic_username = excluded.basic_username,
                               basic_password = excluded.basic_password,
                               updated_at = excluded.updated_at
                           """;

        using var connection = _connectionFactory.CreateConnection();
        await Task.Run(() => connection.ExecuteAsync(
            sql,
            new SqlParams()
                .Add("@ProjectId", entity.ProjectId)
                .Add("@AuthMode", entity.AuthMode)
                .Add("@BearerToken", entity.BearerToken)
                .Add("@BasicUsername", entity.BasicUsername)
                .Add("@BasicPassword", entity.BasicPassword)
                .Add("@UpdatedAt", entity.UpdatedAt),
            cancellationToken: cancellationToken));
    }
}
