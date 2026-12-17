using Azrng.Core.Json;
using ApixPress.App.Helpers;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Models.Entities;
using ApixPress.App.Repositories.Interfaces;
using ApixPress.App.Services.Interfaces;
using ApixPress.App.ViewModels;
using Azrng.Core;
using Azrng.Core.DependencyInjection;
using Azrng.Core.Results;
using Microsoft.Data.Sqlite;

namespace ApixPress.App.Services.Implementations;

public sealed class RequestCaseService : IRequestCaseService, ITransientDependency
{
    private const string ImportedEndpointKeyPrefix = "swagger-import:";
    private const string DeliveryEndpointKeyPrefix = "delivery-import:";
    private const string PreservedInterfaceParentIdPrefix = "preserved-interface:";

    private readonly IRequestCaseRepository _requestCaseRepository;
    private readonly IJsonSerializer _serializer;

    public RequestCaseService(IRequestCaseRepository requestCaseRepository, IJsonSerializer serializer)
    {
        _requestCaseRepository = requestCaseRepository;
        _serializer = serializer;
    }

    public async Task<IReadOnlyList<RequestCaseDto>> GetCasesAsync(string projectId, CancellationToken cancellationToken)
    {
        var cases = await _requestCaseRepository.GetCaseSummariesAsync(projectId, cancellationToken);
        return cases.Select(ToSummaryDto).ToList();
    }

    public Task<IReadOnlyList<RequestCaseDto>> GetCaseDetailsAsync(string projectId, CancellationToken cancellationToken)
    {
        return PerfLog.MeasureAsync<IReadOnlyList<RequestCaseDto>>("开项目·用例明细加载", async () =>
        {
            var cases = await _requestCaseRepository.GetCasesAsync(projectId, cancellationToken);
            // 全量完整快照反序列化是 CPU 密集操作，与 GetDetailAsync 同款处理
            return await Task.Run(() => cases.Select(ToDto).ToList(), cancellationToken);
        });
    }

    public async Task<RequestCaseDto?> GetDetailAsync(string projectId, string id, CancellationToken cancellationToken)
    {
        var entity = await _requestCaseRepository.GetByIdAsync(projectId, id, cancellationToken);
        if (entity is null)
        {
            return null;
        }

        return await Task.Run(() => ToDto(entity), cancellationToken);
    }

    public Task<IResultModel<RequestCaseDto>> SaveAsync(RequestCaseDto requestCase, CancellationToken cancellationToken)
    {
        return PerfLog.MeasureAsync("用例·保存", () => SaveCoreAsync(requestCase, cancellationToken));
    }

    private async Task<IResultModel<RequestCaseDto>> SaveCoreAsync(RequestCaseDto requestCase, CancellationToken cancellationToken)
    {
        var validationError = ValidateSaveRequest(requestCase);
        if (validationError is not null)
        {
            return ResultModel<RequestCaseDto>.Failure(validationError.Message, validationError.ErrorCode);
        }

        var entity = ToEntity(requestCase);
        if (string.IsNullOrWhiteSpace(entity.Id))
        {
            entity.Id = Guid.NewGuid().ToString("N");
        }

        if (entity.UpdatedAt == default)
        {
            entity.UpdatedAt = DateTime.UtcNow;
        }

        try
        {
            await _requestCaseRepository.UpsertAsync(entity, cancellationToken);
            return ResultModel<RequestCaseDto>.Success(ToDto(entity));
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode == 19)
        {
            return ResultModel<RequestCaseDto>.Failure("保存失败：当前目录下已存在同名接口、用例或目录，请调整名称后重试。", "request_case_unique_conflict");
        }
        catch (Exception exception)
        {
            return ResultModel<RequestCaseDto>.Failure($"保存失败：{exception.Message}", "request_case_save_failed");
        }
    }

    /// <summary>在指定父路径下新建目录；父路径为空表示根目录，目录层级最多两级。</summary>
    public async Task<IResultModel<RequestCaseDto>> CreateFolderAsync(string projectId, string parentFolderPath, string name, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(projectId))
        {
            return ResultModel<RequestCaseDto>.Failure("请先选择项目后再新建目录。", "request_case_project_required");
        }

        var folderName = name.Trim();
        if (string.IsNullOrWhiteSpace(folderName))
        {
            return ResultModel<RequestCaseDto>.Failure("请输入目录名称。", "request_case_folder_name_required");
        }

        var parentPath = NormalizeFolderPath(parentFolderPath);
        if (parentPath.Split('/', StringSplitOptions.RemoveEmptyEntries).Length >= ProjectWorkspaceTreeBuilder.MaxFolderDepth)
        {
            return ResultModel<RequestCaseDto>.Failure("目录最多支持两级，请在一级目录下新建子目录。", "request_case_folder_depth_exceeded");
        }

        return await SaveAsync(new RequestCaseDto
        {
            ProjectId = projectId,
            EntryType = ProjectTabRequestEntryTypes.Folder,
            Name = folderName,
            GroupName = "目录",
            FolderPath = parentPath,
            ParentId = string.Empty,
            RequestSnapshot = new RequestSnapshotDto(),
            UpdatedAt = DateTime.UtcNow
        }, cancellationToken);
    }
    /// <summary>
    /// 移动 HTTP 接口到目录或在同级内重排；接口下的用例随接口一起移动。
    /// 目标同级序列按现有树序（先已排序项、后未排序项、再名称序）重排为 1..n；
    /// 源目录其余接口保持相对次序不动，留空洞即可。
    /// </summary>
    public async Task<IResultModel<bool>> MoveInterfaceAsync(string projectId, string interfaceId, string targetFolderPath,
        string? targetInterfaceId, bool insertAfter, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(projectId))
        {
            return ResultModel<bool>.Failure("请先选择项目后再移动接口。", "request_case_project_required");
        }

        var targetFolder = NormalizeFolderPath(targetFolderPath);
        if (targetFolder.Split('/', StringSplitOptions.RemoveEmptyEntries).Length > ProjectWorkspaceTreeBuilder.MaxFolderDepth)
        {
            return ResultModel<bool>.Failure("目录最多支持两级，无法移动到更深层级。", "request_case_folder_depth_exceeded");
        }

        var entities = await _requestCaseRepository.GetCasesAsync(projectId, cancellationToken);
        var moving = entities.FirstOrDefault(entity =>
            entity.Id == interfaceId && entity.EntryType == ProjectTabRequestEntryTypes.HttpInterface);
        if (moving is null)
        {
            return ResultModel<bool>.Failure(string.IsNullOrWhiteSpace(interfaceId) ? "未找到待移动的接口。" : "只能移动 HTTP 接口。",
                "request_case_move_invalid_target");
        }

        // 同名冲突直接交给 upsert 的唯一索引（口径含 group_name/parent_id，预检会误拦导入接口）
        // 目标同级序列：已手工排序的在前按序号，其余按名称回退（与树构建器口径一致）
        var scope = entities
            .Where(entity => entity.EntryType == ProjectTabRequestEntryTypes.HttpInterface
                             && NormalizeVisibleFolderPath(entity.FolderPath) == targetFolder)
            .OrderBy(entity => entity.SortOrder == 0 ? 1 : 0)
            .ThenBy(entity => entity.SortOrder)
            .ThenBy(entity => entity.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        scope.Remove(moving);

        var insertIndex = scope.Count;
        if (!string.IsNullOrEmpty(targetInterfaceId))
        {
            var anchorIndex = scope.FindIndex(entity => entity.Id == targetInterfaceId);
            if (anchorIndex >= 0)
            {
                insertIndex = insertAfter ? anchorIndex + 1 : anchorIndex;
            }
        }

        scope.Insert(insertIndex, moving);
        for (var index = 0; index < scope.Count; index++)
        {
            scope[index].SortOrder = index + 1;
        }

        var now = DateTime.UtcNow;
        moving.FolderPath = targetFolder;
        moving.UpdatedAt = now;
        var updates = new List<RequestCaseEntity> { moving };
        foreach (var child in entities.Where(entity =>
                     entity.EntryType == ProjectTabRequestEntryTypes.HttpCase && entity.ParentId == moving.Id))
        {
            child.FolderPath = targetFolder;
            updates.Add(child);
        }

        updates.AddRange(scope);
        try
        {
            await _requestCaseRepository.UpsertRangeAsync(updates.DistinctBy(entity => entity.Id).ToList(), cancellationToken);
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode == 19)
        {
            return ResultModel<bool>.Failure("移动失败：目标目录下已存在同名接口、用例或目录。", "request_case_unique_conflict");
        }

        return ResultModel<bool>.Success(true);
    }


    public async Task<IResultModel<bool>> MoveFolderAsync(string projectId, string folderId, string targetParentPath,
        string? targetSiblingFolderId, bool insertAfter, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(projectId))
        {
            return ResultModel<bool>.Failure("请先选择项目后再移动目录。", "request_case_project_required");
        }

        var parentPath = NormalizeFolderPath(targetParentPath);
        var moving = await _requestCaseRepository.GetByIdAsync(projectId, folderId, cancellationToken);
        if (moving is not { EntryType: ProjectTabRequestEntryTypes.Folder })
        {
            return ResultModel<bool>.Failure("未找到待移动的目录。", "request_case_move_invalid_target");
        }

        var oldPath = ProjectWorkspaceTreeBuilder.NormalizeFolderPath(
            string.IsNullOrWhiteSpace(moving.FolderPath) ? moving.Name : $"{moving.FolderPath}/{moving.Name}");
        if (string.Equals(oldPath, parentPath, StringComparison.OrdinalIgnoreCase)
            || parentPath.StartsWith(oldPath + "/", StringComparison.OrdinalIgnoreCase))
        {
            return ResultModel<bool>.Failure("不能将目录移动到自身或其子目录中。", "request_case_folder_move_cycle");
        }

        var entities = await _requestCaseRepository.GetFolderMoveScopeAsync(
            projectId, moving.Id, oldPath, parentPath, cancellationToken);
        var movingInScope = entities.First(entity =>
            string.Equals(entity.Id, moving.Id, StringComparison.OrdinalIgnoreCase));
        var movingDepth = oldPath.Split('/', StringSplitOptions.RemoveEmptyEntries).Length;
        var descendantDepth = entities
            .Where(entity => entity.EntryType == ProjectTabRequestEntryTypes.Folder
                             && !string.Equals(entity.Id, moving.Id, StringComparison.OrdinalIgnoreCase))
            .Select(entity => NormalizeFolderPath(string.IsNullOrWhiteSpace(entity.FolderPath)
                ? entity.Name
                : $"{entity.FolderPath}/{entity.Name}"))
            .Where(path => path.StartsWith(oldPath + "/", StringComparison.OrdinalIgnoreCase))
            .Select(path => path.Split('/', StringSplitOptions.RemoveEmptyEntries).Length)
            .DefaultIfEmpty(movingDepth)
            .Max();
        var subtreeDepth = Math.Max(movingDepth, descendantDepth);
        var targetDepth = parentPath.Split('/', StringSplitOptions.RemoveEmptyEntries).Length;
        if (targetDepth + subtreeDepth - movingDepth > ProjectWorkspaceTreeBuilder.MaxFolderDepth)
        {
            return ResultModel<bool>.Failure("目录最多支持两级，无法移动到更深层级。", "request_case_folder_depth_exceeded");
        }

        var newPath = ProjectWorkspaceTreeBuilder.NormalizeFolderPath(
            string.IsNullOrWhiteSpace(parentPath) ? moving.Name : $"{parentPath}/{moving.Name}");
        var affected = entities.Where(entity =>
        {
            var entityPath = NormalizeFolderPath(entity.FolderPath);
            if (entity.EntryType == ProjectTabRequestEntryTypes.Folder)
            {
                var fullPath = string.IsNullOrWhiteSpace(entityPath) ? entity.Name : $"{entityPath}/{entity.Name}";
                return string.Equals(entity.Id, moving.Id, StringComparison.OrdinalIgnoreCase)
                       || fullPath.StartsWith(oldPath + "/", StringComparison.OrdinalIgnoreCase);
            }

            return (entity.EntryType == ProjectTabRequestEntryTypes.HttpInterface
                    || entity.EntryType == ProjectTabRequestEntryTypes.HttpCase)
                   && (string.Equals(entityPath, oldPath, StringComparison.OrdinalIgnoreCase)
                       || entityPath.StartsWith(oldPath + "/", StringComparison.OrdinalIgnoreCase));
        }).ToList();

        var siblings = entities.Where(entity => entity.EntryType == ProjectTabRequestEntryTypes.Folder
                                               && !string.Equals(entity.Id, moving.Id, StringComparison.OrdinalIgnoreCase)
                                               && NormalizeFolderPath(entity.FolderPath) == parentPath)
            .OrderBy(entity => entity.SortOrder == 0 ? 1 : 0)
            .ThenBy(entity => entity.SortOrder)
            .ThenBy(entity => entity.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var insertionIndex = siblings.Count;
        if (!string.IsNullOrWhiteSpace(targetSiblingFolderId))
        {
            var siblingIndex = siblings.FindIndex(entity => entity.Id == targetSiblingFolderId);
            if (siblingIndex >= 0) insertionIndex = insertAfter ? siblingIndex + 1 : siblingIndex;
        }
        siblings.Insert(insertionIndex, movingInScope);
        for (var index = 0; index < siblings.Count; index++) siblings[index].SortOrder = index + 1;

        foreach (var entity in affected)
        {
            var entityPath = NormalizeFolderPath(entity.FolderPath);
            if (entity.EntryType == ProjectTabRequestEntryTypes.Folder)
            {
                var oldParent = NormalizeFolderPath(entity.FolderPath);
                entity.FolderPath = string.Equals(entity.Id, moving.Id, StringComparison.OrdinalIgnoreCase)
                    ? parentPath
                    : newPath + oldParent[oldPath.Length..];
            }
            else if (string.Equals(entityPath, oldPath, StringComparison.OrdinalIgnoreCase))
            {
                entity.FolderPath = newPath;
            }
            else
            {
                entity.FolderPath = newPath + entityPath[oldPath.Length..];
            }
        }

        var updates = affected.Concat(siblings).DistinctBy(entity => entity.Id).ToList();
        try
        {
            await _requestCaseRepository.UpsertRangeAsync(updates, cancellationToken);
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode == 19)
        {
            return ResultModel<bool>.Failure("移动失败：目标目录下已存在同名目录、接口或用例。", "request_case_unique_conflict");
        }

        return ResultModel<bool>.Success(true);
    }

    public async Task<IResultModel<int>> SaveRangeAsync(IEnumerable<RequestCaseDto> requestCases, CancellationToken cancellationToken)
    {
        var caseList = requestCases.ToList();
        foreach (var requestCase in caseList)
        {
            var validationError = ValidateSaveRequest(requestCase);
            if (validationError is not null)
            {
                return ResultModel<int>.Failure(validationError.Message, validationError.ErrorCode);
            }
        }

        var entities = caseList
            .Select(dto =>
            {
                var entity = ToEntity(dto);
                if (string.IsNullOrWhiteSpace(entity.Id))
                {
                    entity.Id = Guid.NewGuid().ToString("N");
                }

                if (entity.UpdatedAt == default)
                {
                    entity.UpdatedAt = DateTime.UtcNow;
                }

                return entity;
            })
            .ToList();

        if (entities.Count == 0)
        {
            return ResultModel<int>.Success(0);
        }

        try
        {
            await _requestCaseRepository.UpsertRangeAsync(entities, cancellationToken);
            return ResultModel<int>.Success(entities.Count);
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode == 19)
        {
            return ResultModel<int>.Failure("批量保存失败：存在同名接口或用例冲突。", "request_case_batch_unique_conflict");
        }
        catch (Exception exception)
        {
            return ResultModel<int>.Failure($"批量保存失败：{exception.Message}", "request_case_batch_save_failed");
        }
    }

    private static RequestCaseValidationError? ValidateSaveRequest(RequestCaseDto requestCase)
    {
        if (string.IsNullOrWhiteSpace(requestCase.ProjectId))
        {
            return new RequestCaseValidationError("请先选择项目后再保存用例。", "request_case_project_required");
        }

        if (string.IsNullOrWhiteSpace(requestCase.Name))
        {
            return new RequestCaseValidationError("请输入用例名称。", "request_case_name_required");
        }

        return null;
    }

    public async Task<ImportedHttpInterfaceSyncResultDto> SyncImportedHttpInterfacesAsync(
        string projectId,
        IReadOnlyList<ApiEndpointDto> endpoints,
        CancellationToken cancellationToken,
        IReadOnlySet<string>? preservedEndpointIds = null)
    {
        if (string.IsNullOrWhiteSpace(projectId))
        {
            return new ImportedHttpInterfaceSyncResultDto();
        }

        var existingCases = await _requestCaseRepository.GetCasesAsync(projectId, cancellationToken);
        // 全量分组与逐条快照反序列化是 CPU 密集操作：大文档导入时移出 UI 线程执行
        var (deletedInterfaceIds, entitiesToUpsert) = await Task.Run(() =>
        {
            var deletedIds = new List<string>();
            var upserts = new List<RequestCaseEntity>();
            var importedInterfaces = existingCases
                .Where(item => string.Equals(item.EntryType, "http-interface", StringComparison.OrdinalIgnoreCase))
                .Select(item => new ImportedInterfaceRecord(item, DeserializeRequestSnapshot(item.RequestSnapshotJson)))
                // 交付包按来源标识更新，不参与按方法与路径执行的文档同步。
                .Where(item => item.Snapshot.EndpointId.StartsWith(ImportedEndpointKeyPrefix, StringComparison.OrdinalIgnoreCase))
                .ToDictionary(item => item.Snapshot.EndpointId, StringComparer.OrdinalIgnoreCase);
            var importedInterfaceIds = importedInterfaces.Values
                .Select(item => item.Id)
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var importedCasesByInterfaceId = existingCases
                .Where(item => string.Equals(item.EntryType, "http-case", StringComparison.OrdinalIgnoreCase))
                .Where(item => importedInterfaceIds.Contains(item.ParentId))
                .GroupBy(item => item.ParentId, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.OrdinalIgnoreCase);
            var normalizedEndpoints = endpoints
                .GroupBy(BuildImportedEndpointKey, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.Last())
                .ToList();
            var targetKeys = normalizedEndpoints
                .Select(BuildImportedEndpointKey)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var explicitlyPreservedEndpointIds = preservedEndpointIds
                ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var removedInterface in importedInterfaces.Values.Where(item => !targetKeys.Contains(item.Snapshot.EndpointId)))
            {
                if (explicitlyPreservedEndpointIds.Contains(removedInterface.Snapshot.EndpointId))
                {
                    continue;
                }

                if (importedCasesByInterfaceId.ContainsKey(removedInterface.Id))
                {
                    upserts.Add(BuildPreservedImportedInterfaceEntity(removedInterface));
                    continue;
                }

                deletedIds.Add(removedInterface.Id);
            }

            foreach (var endpoint in normalizedEndpoints)
            {
                var endpointKey = BuildImportedEndpointKey(endpoint);
                importedInterfaces.TryGetValue(endpointKey, out var existingInterface);

                upserts.Add(BuildImportedInterfaceEntity(projectId, endpoint, endpointKey, existingInterface));
            }

            return (deletedIds, upserts);
        });

        try
        {
            // 删除与写入在单一事务内完成，中途失败不会留下"删了旧的、新的没写入"的半同步状态
            await _requestCaseRepository.SyncImportedRangeAsync(projectId, deletedInterfaceIds, entitiesToUpsert, cancellationToken);

            return new ImportedHttpInterfaceSyncResultDto
            {
                UpsertedCases = entitiesToUpsert.Select(ToDto).ToList(),
                DeletedCaseIds = deletedInterfaceIds
            };
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode == 19)
        {
            throw new InvalidOperationException("导入接口同步失败：当前目录下已存在同名接口或用例，请调整名称后重试。", exception);
        }
    }

    public async Task<IResultModel<RequestCaseDto>> DuplicateAsync(string projectId, string id, CancellationToken cancellationToken)
    {
        var source = await _requestCaseRepository.GetByIdAsync(projectId, id, cancellationToken);
        if (source is null)
        {
            return ResultModel<RequestCaseDto>.Failure("未找到待复制的用例。", "request_case_not_found");
        }

        var duplicate = ToDto(source);
        // 导入接口的副本是独立草稿，不能与原接口共用下次同步的标识。
        var detach = duplicate.EntryType == "http-interface" && IsImportedInterface(duplicate.RequestSnapshot);
        var duplicateEntity = ToEntity(new RequestCaseDto
        {
            Id = Guid.NewGuid().ToString("N"),
            ProjectId = duplicate.ProjectId,
            EntryType = duplicate.EntryType,
            Name = $"{duplicate.Name}_copy",
            GroupName = duplicate.GroupName,
            FolderPath = duplicate.FolderPath,
            ParentId = detach ? string.Empty : duplicate.ParentId,
            Tags = duplicate.Tags,
            Description = duplicate.Description,
            RequestSnapshot = detach ? BuildDetachedSnapshot(duplicate.RequestSnapshot) : duplicate.RequestSnapshot,
            UpdatedAt = DateTime.UtcNow
        });

        await _requestCaseRepository.UpsertAsync(duplicateEntity, cancellationToken);
        return ResultModel<RequestCaseDto>.Success(ToDto(duplicateEntity));
    }

    public async Task<IResultModel<bool>> DeleteAsync(string projectId, string id, CancellationToken cancellationToken)
    {
        await _requestCaseRepository.DeleteAsync(projectId, id, cancellationToken);
        return ResultModel<bool>.Success(true);
    }

    public async Task DeleteRangeAsync(string projectId, IReadOnlyList<string> ids, CancellationToken cancellationToken)
    {
        await _requestCaseRepository.DeleteRangeAsync(projectId, ids, cancellationToken);
    }

    private static bool IsImportedInterface(RequestSnapshotDto requestSnapshot)
    {
        return requestSnapshot.EndpointId.StartsWith(ImportedEndpointKeyPrefix, StringComparison.OrdinalIgnoreCase)
               || requestSnapshot.EndpointId.StartsWith(DeliveryEndpointKeyPrefix, StringComparison.OrdinalIgnoreCase);
    }

    private static string BuildImportedEndpointKey(ApiEndpointDto endpoint)
    {
        var method = string.IsNullOrWhiteSpace(endpoint.Method) ? "GET" : endpoint.Method.Trim().ToUpperInvariant();
        var path = string.IsNullOrWhiteSpace(endpoint.Path) ? "/" : endpoint.Path.Trim();
        return $"{ImportedEndpointKeyPrefix}{method} {path}";
    }

    private RequestCaseEntity BuildPreservedImportedInterfaceEntity(ImportedInterfaceRecord requestCase)
    {
        return new RequestCaseEntity
        {
            Id = requestCase.Id,
            ProjectId = requestCase.ProjectId,
            EntryType = requestCase.EntryType,
            Name = requestCase.Name,
            GroupName = requestCase.GroupName,
            FolderPath = requestCase.FolderPath,
            SortOrder = requestCase.SortOrder,
            ParentId = BuildPreservedInterfaceParentId(requestCase.Id),
            TagsJson = requestCase.TagsJson,
            Description = requestCase.Description,
            RequestSnapshotJson = _serializer.ToJson(BuildDetachedSnapshot(requestCase.Snapshot)),
            UpdatedAt = DateTime.UtcNow
        };
    }

    private static string BuildPreservedInterfaceParentId(string requestCaseId)
    {
        return $"{PreservedInterfaceParentIdPrefix}{requestCaseId}";
    }

    private static RequestSnapshotDto BuildDetachedSnapshot(RequestSnapshotDto snapshot)
    {
        return new RequestSnapshotDto
        {
            EndpointId = string.Empty,
            Name = snapshot.Name,
            Method = snapshot.Method,
            Url = snapshot.Url,
            Description = snapshot.Description,
            BodyMode = snapshot.BodyMode,
            BodyContent = snapshot.BodyContent,
            IgnoreSslErrors = snapshot.IgnoreSslErrors,
            QueryParameters = [.. snapshot.QueryParameters],
            PathParameters = [.. snapshot.PathParameters],
            Headers = [.. snapshot.Headers],
            FormFields = [.. snapshot.FormFields],
            Auth = snapshot.Auth
        };
    }

    private static RequestSnapshotDto BuildImportedSnapshot(ApiEndpointDto endpoint, string endpointKey,
        RequestSnapshotDto? previous)
    {
        return new RequestSnapshotDto
        {
            EndpointId = endpointKey,
            Name = endpoint.Name,
            Method = string.IsNullOrWhiteSpace(endpoint.Method) ? "GET" : endpoint.Method.Trim().ToUpperInvariant(),
            Url = endpoint.Path,
            Description = endpoint.Description,
            BodyMode = ResolveImportedBodyMode(endpoint),
            BodyContent = endpoint.RequestBodyTemplate,
            Headers = ImportParameters(endpoint, RequestParameterKind.Header, previous?.Headers),
            QueryParameters = ImportParameters(endpoint, RequestParameterKind.Query, previous?.QueryParameters),
            PathParameters = ImportParameters(endpoint, RequestParameterKind.Path, previous?.PathParameters)
        };
    }

    private static List<RequestKeyValueDto> ImportParameters(ApiEndpointDto endpoint, RequestParameterKind kind,
        List<RequestKeyValueDto>? previous)
    {
        // 不同位置的同名参数互不影响。重复行按原顺序一一匹配，Header 名忽略大小写。
        var comparer = kind == RequestParameterKind.Header ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var byName = previous?.Where(item => !string.IsNullOrEmpty(item.Name)).GroupBy(item => item.Name, comparer)
            .ToDictionary(group => group.Key, group => new Queue<RequestKeyValueDto>(group), comparer);
        var result = new List<RequestKeyValueDto>();
        foreach (var parameter in endpoint.Parameters.Where(item => item.ParameterType == kind))
        {
            RequestKeyValueDto? old = null;
            if (byName != null && byName.TryGetValue(parameter.Name, out var rows))
                rows.TryDequeue(out old);

            var incoming = parameter.Description ?? string.Empty;
            var keep = old != null && (string.IsNullOrWhiteSpace(incoming)
                || !string.Equals(old.Description ?? "", old.ImportedDescription ?? "", StringComparison.Ordinal));
            result.Add(new RequestKeyValueDto
            {
                Name = parameter.Name,
                Value = parameter.DefaultValue,
                Description = keep ? old!.Description ?? string.Empty : incoming,
                ImportedDescription = keep ? old!.ImportedDescription : incoming
            });
        }
        return result;
    }

    private static string ResolveImportedBodyMode(ApiEndpointDto endpoint)
    {
        if (!string.IsNullOrWhiteSpace(endpoint.RequestBodyMode) && endpoint.RequestBodyMode != BodyModes.None)
        {
            return endpoint.RequestBodyMode;
        }

        return string.IsNullOrWhiteSpace(endpoint.RequestBodyTemplate)
            ? BodyModes.None
            : BodyModes.RawJson;
    }

    private RequestCaseEntity BuildImportedInterfaceEntity(string projectId, ApiEndpointDto endpoint, string endpointKey,
        ImportedInterfaceRecord? previous)
    {
        return new RequestCaseEntity
        {
            Id = previous?.Id ?? Guid.NewGuid().ToString("N"),
            ProjectId = projectId,
            EntryType = "http-interface",
            Name = endpoint.Name,
            GroupName = "接口",
            // 同步导入保留用户手工移动到目标目录的结果，不再按 swagger 分组重算目录（T168）
            FolderPath = previous?.Entity.FolderPath ?? NormalizeFolderPath(endpoint.GroupName),
            SortOrder = previous?.SortOrder ?? 0,
            ParentId = endpointKey,
            TagsJson = "[]",
            Description = endpoint.Description,
            RequestSnapshotJson = _serializer.ToJson(BuildImportedSnapshot(endpoint, endpointKey, previous?.Snapshot)),
            UpdatedAt = DateTime.UtcNow
        };
    }

    private static string NormalizeVisibleFolderPath(string folderPath)
    {
        var normalized = NormalizeFolderPath(folderPath);
        return string.Join('/', normalized
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Take(ProjectWorkspaceTreeBuilder.MaxFolderDepth));
    }

    private static string NormalizeFolderPath(string folderPath)
    {
        // 未分组接口直接落在接口树根目录，不再生成"默认模块"虚拟目录
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return string.Empty;
        }

        return string.Join('/',
            folderPath.Replace('\\', '/')
                .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    private RequestCaseDto ToDto(RequestCaseEntity entity)
    {
        return new RequestCaseDto
        {
            Id = entity.Id,
            ProjectId = entity.ProjectId,
            EntryType = entity.EntryType,
            Name = entity.Name,
            GroupName = entity.GroupName,
            FolderPath = entity.FolderPath,
            ParentId = entity.ParentId,
            Tags = _serializer.ToObject<List<string>>(entity.TagsJson) ?? [],
            Description = entity.Description,
            RequestSnapshot = _serializer.ToObject<RequestSnapshotDto>(entity.RequestSnapshotJson) ?? new RequestSnapshotDto(),
            SourceProjectId = entity.SourceProjectId,
            SourceId = entity.SourceId,
            HasLoadedDetail = true,
            SortOrder = entity.SortOrder,
            UpdatedAt = entity.UpdatedAt
        };
    }

    private RequestCaseDto ToSummaryDto(RequestCaseEntity entity)
    {
        return new RequestCaseDto
        {
            Id = entity.Id,
            ProjectId = entity.ProjectId,
            EntryType = entity.EntryType,
            Name = entity.Name,
            GroupName = entity.GroupName,
            FolderPath = entity.FolderPath,
            ParentId = entity.ParentId,
            Tags = _serializer.ToObject<List<string>>(entity.TagsJson) ?? [],
            Description = entity.Description,
            SourceProjectId = entity.SourceProjectId,
            SourceId = entity.SourceId,
            RequestSnapshot = new RequestSnapshotDto
            {
                EndpointId = entity.EndpointId,
                Method = entity.Method,
                Url = entity.Url
            },
            HasLoadedDetail = false,
            SortOrder = entity.SortOrder,
            UpdatedAt = entity.UpdatedAt
        };
    }

    private RequestCaseEntity ToEntity(RequestCaseDto dto)
    {
        return new RequestCaseEntity
        {
            Id = dto.Id,
            ProjectId = dto.ProjectId,
            EntryType = dto.EntryType,
            Name = dto.Name,
            GroupName = dto.GroupName,
            FolderPath = dto.FolderPath,
            ParentId = dto.ParentId,
            TagsJson = _serializer.ToJson(dto.Tags),
            Description = dto.Description,
            RequestSnapshotJson = _serializer.ToJson(dto.RequestSnapshot),
            SourceProjectId = dto.SourceProjectId,
            SourceId = dto.SourceId,
            SortOrder = dto.SortOrder,
            UpdatedAt = dto.UpdatedAt
        };
    }

    private RequestSnapshotDto DeserializeRequestSnapshot(string requestSnapshotJson)
    {
        return _serializer.ToObject<RequestSnapshotDto>(requestSnapshotJson) ?? new RequestSnapshotDto();
    }

    private sealed class ImportedInterfaceRecord
    {
        public ImportedInterfaceRecord(RequestCaseEntity entity, RequestSnapshotDto snapshot)
        {
            Entity = entity;
            Snapshot = snapshot;
        }

        public RequestCaseEntity Entity { get; }

        public RequestSnapshotDto Snapshot { get; }

        public string Id => Entity.Id;

        public string ProjectId => Entity.ProjectId;

        public string EntryType => Entity.EntryType;

        public string Name => Entity.Name;

        public string GroupName => Entity.GroupName;

        public string FolderPath => Entity.FolderPath;

        public int SortOrder => Entity.SortOrder;

        public string TagsJson => Entity.TagsJson;

        public string Description => Entity.Description;
    }

    private sealed record RequestCaseValidationError(string Message, string ErrorCode);
}
