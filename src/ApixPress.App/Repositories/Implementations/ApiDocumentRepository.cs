using ApixPress.App.Data.Ado;
using Azrng.Core.DependencyInjection;
using ApixPress.App.Data.Context;
using ApixPress.App.Models.Entities;
using ApixPress.App.Repositories.Interfaces;
using System.Data;

namespace ApixPress.App.Repositories.Implementations;

public sealed class ApiDocumentRepository : IApiDocumentRepository, ITransientDependency
{
    private readonly IDbConnectionFactory _connectionFactory;

    public ApiDocumentRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<IReadOnlyList<ApiDocumentEntity>> GetDocumentsAsync(string projectId, CancellationToken cancellationToken)
    {
        const string sql = """
                           -- 列表场景不取 raw_json（导入原文可达 MB 级，DTO 不使用），详情走 GetByIdAsync
                           select
                               id Id,
                               project_id ProjectId,
                               name Name,
                               source_type SourceType,
                               source_value SourceValue,
                               base_url BaseUrl,
                               imported_at ImportedAt
                           from api_documents
                           where project_id = @ProjectId
                           order by imported_at desc
                           """;

        using var connection = _connectionFactory.CreateConnection();
        var items = await Task.Run(async () => await connection.QueryAsync(
            sql,
            static reader => new ApiDocumentEntity
            {
                Id = reader.GetText("Id") ?? string.Empty,
                ProjectId = reader.GetText("ProjectId") ?? string.Empty,
                Name = reader.GetText("Name") ?? string.Empty,
                SourceType = reader.GetText("SourceType") ?? string.Empty,
                SourceValue = reader.GetText("SourceValue") ?? string.Empty,
                BaseUrl = reader.GetText("BaseUrl") ?? string.Empty,
                ImportedAt = reader.GetTime("ImportedAt"),
            },
            new SqlParams().Add("@ProjectId", projectId),
            cancellationToken: cancellationToken));
        return items;
    }

    public async Task<ApiDocumentEntity?> GetByIdAsync(string projectId, string documentId, CancellationToken cancellationToken)
    {
        const string sql = """
                           select
                               id Id,
                               project_id ProjectId,
                               name Name,
                               source_type SourceType,
                               source_value SourceValue,
                               base_url BaseUrl,
                               raw_json RawJson,
                               imported_at ImportedAt
                           from api_documents
                           where project_id = @ProjectId and id = @DocumentId
                           limit 1
                           """;

        using var connection = _connectionFactory.CreateConnection();
        return await Task.Run(async () => await connection.QuerySingleOrDefaultAsync(
            sql,
            static reader => new ApiDocumentEntity
            {
                Id = reader.GetText("Id") ?? string.Empty,
                ProjectId = reader.GetText("ProjectId") ?? string.Empty,
                Name = reader.GetText("Name") ?? string.Empty,
                SourceType = reader.GetText("SourceType") ?? string.Empty,
                SourceValue = reader.GetText("SourceValue") ?? string.Empty,
                BaseUrl = reader.GetText("BaseUrl") ?? string.Empty,
                RawJson = reader.GetText("RawJson") ?? string.Empty,
                ImportedAt = reader.GetTime("ImportedAt"),
            },
            new SqlParams().Add("@ProjectId", projectId).Add("@DocumentId", documentId),
            cancellationToken: cancellationToken));
    }

    public async Task<IReadOnlyList<ApiEndpointEntity>> GetEndpointsByDocumentIdAsync(string documentId, CancellationToken cancellationToken)
    {
        const string sql = """
                           select
                               id Id,
                               document_id DocumentId,
                               group_name GroupName,
                               name Name,
                               method Method,
                               path Path,
                               description Description,
                               request_body_mode RequestBodyMode,
                               request_body_template RequestBodyTemplate
                           from api_endpoints
                           where document_id = @DocumentId
                           order by group_name, method, path
                           """;

        using var connection = _connectionFactory.CreateConnection();
        var items = await Task.Run(async () => await connection.QueryAsync(
            sql,
            static reader => new ApiEndpointEntity
            {
                Id = reader.GetText("Id") ?? string.Empty,
                DocumentId = reader.GetText("DocumentId") ?? string.Empty,
                GroupName = reader.GetText("GroupName") ?? string.Empty,
                Name = reader.GetText("Name") ?? string.Empty,
                Method = reader.GetText("Method") ?? string.Empty,
                Path = reader.GetText("Path") ?? string.Empty,
                Description = reader.GetText("Description") ?? string.Empty,
                RequestBodyMode = reader.GetText("RequestBodyMode") ?? string.Empty,
                RequestBodyTemplate = reader.GetText("RequestBodyTemplate") ?? string.Empty,
            },
            new SqlParams().Add("@DocumentId", documentId),
            cancellationToken: cancellationToken));
        return items;
    }

    public async Task<IReadOnlyList<ApiProjectEndpointEntity>> GetEndpointsByProjectIdAsync(string projectId, CancellationToken cancellationToken)
    {
        const string sql = """
                           select
                               ep.id Id,
                               ep.document_id DocumentId,
                               ad.name DocumentName,
                               ep.group_name GroupName,
                               ep.name Name,
                               ep.method Method,
                               ep.path Path,
                               ep.description Description
                           from api_endpoints ep
                           inner join api_documents ad on ad.id = ep.document_id
                           where ad.project_id = @ProjectId
                           order by ad.imported_at desc, ep.group_name, ep.name
                           """;

        using var connection = _connectionFactory.CreateConnection();
        var items = await Task.Run(async () => await connection.QueryAsync(
            sql,
            static reader => new ApiProjectEndpointEntity
            {
                Id = reader.GetText("Id") ?? string.Empty,
                DocumentId = reader.GetText("DocumentId") ?? string.Empty,
                DocumentName = reader.GetText("DocumentName") ?? string.Empty,
                GroupName = reader.GetText("GroupName") ?? string.Empty,
                Name = reader.GetText("Name") ?? string.Empty,
                Method = reader.GetText("Method") ?? string.Empty,
                Path = reader.GetText("Path") ?? string.Empty,
                Description = reader.GetText("Description") ?? string.Empty,
            },
            new SqlParams().Add("@ProjectId", projectId),
            cancellationToken: cancellationToken));
        return items;
    }

    public async Task<IReadOnlyList<ApiEndpointEntity>> GetEndpointDetailsByProjectIdAsync(string projectId, CancellationToken cancellationToken)
    {
        const string sql = """
                           select
                               ep.id Id,
                               ep.document_id DocumentId,
                               ep.group_name GroupName,
                               ep.name Name,
                               ep.method Method,
                               ep.path Path,
                               ep.description Description,
                               ep.request_body_mode RequestBodyMode,
                               ep.request_body_template RequestBodyTemplate
                           from api_endpoints ep
                           inner join api_documents ad on ad.id = ep.document_id
                           where ad.project_id = @ProjectId
                           order by ad.imported_at desc, ep.group_name, ep.method, ep.path
                           """;

        using var connection = _connectionFactory.CreateConnection();
        var items = await Task.Run(async () => await connection.QueryAsync(
            sql,
            static reader => new ApiEndpointEntity
            {
                Id = reader.GetText("Id") ?? string.Empty,
                DocumentId = reader.GetText("DocumentId") ?? string.Empty,
                GroupName = reader.GetText("GroupName") ?? string.Empty,
                Name = reader.GetText("Name") ?? string.Empty,
                Method = reader.GetText("Method") ?? string.Empty,
                Path = reader.GetText("Path") ?? string.Empty,
                Description = reader.GetText("Description") ?? string.Empty,
                RequestBodyMode = reader.GetText("RequestBodyMode") ?? string.Empty,
                RequestBodyTemplate = reader.GetText("RequestBodyTemplate") ?? string.Empty,
            },
            new SqlParams().Add("@ProjectId", projectId),
            cancellationToken: cancellationToken));
        return items;
    }

    public async Task<IReadOnlyList<RequestParameterEntity>> GetParametersByEndpointIdsAsync(IEnumerable<string> endpointIds, CancellationToken cancellationToken)
    {
        var ids = endpointIds.ToArray();
        if (ids.Length == 0)
        {
            return [];
        }

        using var connection = _connectionFactory.CreateConnection();
        const int batchSize = 250;
        var items = await Task.Run(async () =>
        {
            var result = new List<RequestParameterEntity>();
            foreach (var batch in ids.Chunk(batchSize))
            {
                var placeholders = string.Join(", ", batch.Select((_, index) => $"@EndpointId{index}"));
                var sql = $"""
                           select
                               id Id,
                               endpoint_id EndpointId,
                               parameter_type ParameterType,
                               name Name,
                               default_value DefaultValue,
                               description Description,
                               required Required
                           from request_parameters
                           where endpoint_id in ({placeholders})
                           order by name
                           """;
                var parameters = new SqlParams();
                for (var index = 0; index < batch.Length; index++)
                {
                    parameters.Add($"@EndpointId{index}", batch[index]);
                }

                var batchItems = await connection.QueryAsync(
                    sql,
                    static reader => new RequestParameterEntity
                    {
                        Id = reader.GetText("Id") ?? string.Empty,
                        EndpointId = reader.GetText("EndpointId") ?? string.Empty,
                        ParameterType = reader.GetText("ParameterType") ?? string.Empty,
                        Name = reader.GetText("Name") ?? string.Empty,
                        DefaultValue = reader.GetText("DefaultValue") ?? string.Empty,
                        Description = reader.GetText("Description") ?? string.Empty,
                        Required = reader.GetBool("Required"),
                    },
                    parameters,
                    cancellationToken: cancellationToken);
                result.AddRange(batchItems);
            }

            return result;
        });
        return items
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task DeleteEndpointsByIdsAsync(IEnumerable<string> endpointIds, CancellationToken cancellationToken)
    {
        var ids = endpointIds
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (ids.Length == 0)
        {
            return;
        }

        // 连接打开、事务与提交整体放入线程池：Commit（WAL 下含 fsync）不再阻塞 UI 线程
        await Task.Run(async () =>
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Open();
            using var transaction = connection.BeginTransaction();

            foreach (var batch in ids.Chunk(250))
            {
                var placeholders = string.Join(", ", batch.Select((_, index) => $"@EndpointId{index}"));
                var deleteParametersSql = $"""
                                           delete from request_parameters
                                           where endpoint_id in ({placeholders})
                                           """;

                var deleteEndpointsSql = $"""
                                         delete from api_endpoints
                                         where id in ({placeholders})
                                         """;

                var parameters = new SqlParams();
                for (var index = 0; index < batch.Length; index++)
                {
                    parameters.Add($"@EndpointId{index}", batch[index]);
                }

                await connection.ExecuteAsync(
                    deleteParametersSql,
                    parameters,
                    transaction,
                    cancellationToken: cancellationToken);
                await connection.ExecuteAsync(
                    deleteEndpointsSql,
                    parameters,
                    transaction,
                    cancellationToken: cancellationToken);
            }

            transaction.Commit();
        });
    }

    public async Task SaveDocumentGraphAsync(
        ApiDocumentEntity document,
        IReadOnlyList<ApiEndpointEntity> endpoints,
        IReadOnlyList<RequestParameterEntity> parameters,
        CancellationToken cancellationToken,
        IReadOnlyList<RequestCaseEntity>? requestCases = null,
        bool requireNewEndpoints = false)
    {
        if (requestCases?.Any(item => item.ProjectId != document.ProjectId) == true)
        {
            throw new ArgumentException("备份中的接口和用例必须属于目标项目。", nameof(requestCases));
        }

        const string deleteEmptyDocumentsSql = """
                                               delete from api_documents
                                               where project_id = @ProjectId
                                                 and id not in (
                                                     select distinct document_id
                                                     from api_endpoints
                                                 )
                                               """;

        const string insertDocumentSql = """
                                         insert into api_documents (
                                             id, project_id, name, source_type, source_value, base_url, raw_json, imported_at
                                         ) values (
                                             @Id, @ProjectId, @Name, @SourceType, @SourceValue, @BaseUrl, @RawJson, @ImportedAt
                                         )
                                         """;

        const string insertEndpointSql = """
                                         insert into api_endpoints (
                                             id, document_id, group_name, name, method, path, description, request_body_mode, request_body_template
                                         ) values (
                                             @Id, @DocumentId, @GroupName, @Name, @Method, @Path, @Description, @RequestBodyMode, @RequestBodyTemplate
                                         )
                                         """;

        const string insertParameterSql = """
                                          insert into request_parameters (
                                              id, endpoint_id, parameter_type, name, default_value, description, required
                                          ) values (
                                              @Id, @EndpointId, @ParameterType, @Name, @DefaultValue, @Description, @Required
                                          )
                                          """;

        // 连接打开、冲突清理、写入与提交整体放入线程池：大批量导入时 Commit 不阻塞 UI 线程
        await Task.Run(async () =>
        {
            using var connection = _connectionFactory.CreateConnection();
            connection.Open();
            using var transaction = connection.BeginTransaction();

            var conflictingEndpointIds = await LoadConflictingEndpointIdsAsync(connection, transaction, document.ProjectId, endpoints, cancellationToken);
            // 跳过模式已在入库前过滤冲突。若此时其他操作又写入了同一路径，不能退回覆盖模式。
            if (requireNewEndpoints && conflictingEndpointIds.Count > 0)
            {
                throw new InvalidOperationException("目标项目的接口已变化，请重新预览后再导入。");
            }

            if (conflictingEndpointIds.Count > 0)
            {
                foreach (var batch in conflictingEndpointIds.Chunk(250))
                {
                    var placeholders = string.Join(", ", batch.Select((_, index) => $"@EndpointId{index}"));
                    var deleteEndpointParametersSql = $"""
                                                       delete from request_parameters
                                                       where endpoint_id in ({placeholders})
                                                       """;

                    var deleteEndpointsSql = $"""
                                              delete from api_endpoints
                                              where id in ({placeholders})
                                              """;

                    var deleteParameters = new SqlParams();
                    for (var index = 0; index < batch.Length; index++)
                    {
                        deleteParameters.Add($"@EndpointId{index}", batch[index]);
                    }

                    await connection.ExecuteAsync(
                        deleteEndpointParametersSql,
                        deleteParameters,
                        transaction,
                        cancellationToken: cancellationToken);
                    await connection.ExecuteAsync(
                        deleteEndpointsSql,
                        deleteParameters,
                        transaction,
                        cancellationToken: cancellationToken);
                }
                await connection.ExecuteAsync(
                    deleteEmptyDocumentsSql,
                    new SqlParams().Add("@ProjectId", document.ProjectId),
                    transaction,
                    cancellationToken: cancellationToken);
            }
            await connection.ExecuteAsync(
                insertDocumentSql,
                new SqlParams()
                    .Add("@Id", document.Id)
                    .Add("@ProjectId", document.ProjectId)
                    .Add("@Name", document.Name)
                    .Add("@SourceType", document.SourceType)
                    .Add("@SourceValue", document.SourceValue)
                    .Add("@BaseUrl", document.BaseUrl)
                    .Add("@RawJson", document.RawJson)
                    .Add("@ImportedAt", document.ImportedAt),
                transaction,
                cancellationToken: cancellationToken);
            await connection.ExecuteBatchAsync(
                insertEndpointSql,
                endpoints
                    .Select(endpoint => new SqlParams()
                        .Add("@Id", endpoint.Id)
                        .Add("@DocumentId", endpoint.DocumentId)
                        .Add("@GroupName", endpoint.GroupName)
                        .Add("@Name", endpoint.Name)
                        .Add("@Method", endpoint.Method)
                        .Add("@Path", endpoint.Path)
                        .Add("@Description", endpoint.Description)
                        .Add("@RequestBodyMode", endpoint.RequestBodyMode)
                        .Add("@RequestBodyTemplate", endpoint.RequestBodyTemplate))
                    .ToList(),
                transaction,
                cancellationToken: cancellationToken);
            await connection.ExecuteBatchAsync(
                insertParameterSql,
                parameters
                    .Select(parameter => new SqlParams()
                        .Add("@Id", parameter.Id)
                        .Add("@EndpointId", parameter.EndpointId)
                        .Add("@ParameterType", parameter.ParameterType)
                        .Add("@Name", parameter.Name)
                        .Add("@DefaultValue", parameter.DefaultValue)
                        .Add("@Description", parameter.Description)
                        .Add("@Required", parameter.Required))
                    .ToList(),
                transaction,
                cancellationToken: cancellationToken);

            if (requestCases is { Count: > 0 })
            {
                await RequestCaseRepository.UpsertRangeAsync(connection, transaction, requestCases, cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
        });
    }

    private static async Task<List<string>> LoadConflictingEndpointIdsAsync(
        IDbConnection connection,
        IDbTransaction transaction,
        string projectId,
        IReadOnlyList<ApiEndpointEntity> endpoints,
        CancellationToken cancellationToken)
    {
        if (endpoints.Count == 0)
        {
            return [];
        }

        var endpointKeys = endpoints
            .Select(endpoint => (Method: endpoint.Method.ToUpperInvariant(), endpoint.Path))
            .Distinct()
            .ToList();
        var conflictingIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        const int keyBatchSize = 250;

        // SQLite 的参数和 SQL 文本都有实际上限；分批 VALUES JOIN 保持单次查询稳定，
        // 同时避免为大文档生成数千个 OR 分支和重复查询计划。
        for (var offset = 0; offset < endpointKeys.Count; offset += keyBatchSize)
        {
            var batch = endpointKeys.Skip(offset).Take(keyBatchSize).ToList();
            var values = string.Join(", ", batch.Select((_, index) => $"(@Method{index}, @Path{index})"));
            var parameters = new SqlParams();
            parameters.Add("@ProjectId", projectId);
            for (var index = 0; index < batch.Count; index++)
            {
                parameters.Add($"@Method{index}", batch[index].Method);
                parameters.Add($"@Path{index}", batch[index].Path);
            }

            var sql = $"""
                       with incoming(method, path) as (values {values})
                       select ep.id
                       from api_endpoints ep
                       inner join api_documents ad on ad.id = ep.document_id
                       inner join incoming on incoming.method = ep.method and incoming.path = ep.path
                       where ad.project_id = @ProjectId
                       """;

            var ids = await connection.QueryAsync(
                sql,
                static reader => reader.GetText("id") ?? string.Empty,
                parameters,
                transaction,
                cancellationToken: cancellationToken);
            foreach (var id in ids)
            {
                conflictingIds.Add(id);
            }
        }

        return conflictingIds.ToList();
    }
}
