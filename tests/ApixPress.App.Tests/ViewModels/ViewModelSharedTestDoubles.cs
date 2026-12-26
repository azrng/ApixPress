using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;
using Azrng.Core.Results;
using Ursa.Controls;

namespace ApixPress.App.Tests.ViewModels;

public static class ViewModelSharedTestDoubles
{
    public sealed class FakeEnvironmentVariableService : IEnvironmentVariableService
    {
        public bool ShouldFailEnvironmentSave { get; set; }

        public string EnvironmentSaveFailureMessage { get; set; } = "环境写入被拒绝（模拟）";

        public string? LastActivatedEnvironmentId { get; private set; }
        public Task<IResultModel<ProjectEnvironmentDto>>? PendingActivationResult { get; set; }

        /// <summary>种子环境列表，默认与原硬编码一致（单个激活的 env-1）；用例可追加环境验证多环境选择。</summary>
        public List<ProjectEnvironmentDto> SeededEnvironments { get; } =
        [
            new ProjectEnvironmentDto
            {
                Id = "env-1",
                Name = "开发",
                BaseUrl = "https://api.demo.local",
                IsActive = true,
                SortOrder = 1
            }
        ];

        public Task<IReadOnlyList<ProjectEnvironmentDto>> GetEnvironmentsAsync(string projectId, CancellationToken cancellationToken)
        {
            // ProjectId 不入种子，按调用方项目回填，保持原硬编码行为
            IReadOnlyList<ProjectEnvironmentDto> environments = SeededEnvironments
                .Select(environment => new ProjectEnvironmentDto
                {
                    Id = environment.Id,
                    ProjectId = projectId,
                    Name = environment.Name,
                    BaseUrl = environment.BaseUrl,
                    IsActive = environment.IsActive,
                    SortOrder = environment.SortOrder
                })
                .ToList();
            return Task.FromResult(environments);
        }

        public Task<IResultModel<ProjectEnvironmentDto>> SaveEnvironmentAsync(ProjectEnvironmentDto environment, CancellationToken cancellationToken)
        {
            if (ShouldFailEnvironmentSave)
            {
                return Task.FromResult<IResultModel<ProjectEnvironmentDto>>(
                    ResultModel<ProjectEnvironmentDto>.Failure(EnvironmentSaveFailureMessage, "environment_save_failed"));
            }

            if (string.IsNullOrWhiteSpace(environment.Id))
            {
                environment = new ProjectEnvironmentDto
                {
                    Id = Guid.NewGuid().ToString("N"),
                    ProjectId = environment.ProjectId,
                    Name = environment.Name,
                    BaseUrl = environment.BaseUrl,
                    IsActive = environment.IsActive,
                    SortOrder = environment.SortOrder
                };
            }

            return Task.FromResult<IResultModel<ProjectEnvironmentDto>>(ResultModel<ProjectEnvironmentDto>.Success(environment));
        }

        public Task<IResultModel<ProjectEnvironmentDto>> SetActiveEnvironmentAsync(string projectId, string environmentId, CancellationToken cancellationToken)
        {
            LastActivatedEnvironmentId = environmentId;
            if (PendingActivationResult is { } pending)
                return pending.WaitAsync(cancellationToken);

            return Task.FromResult<IResultModel<ProjectEnvironmentDto>>(ResultModel<ProjectEnvironmentDto>.Success(new ProjectEnvironmentDto
            {
                Id = environmentId,
                ProjectId = projectId,
                Name = "开发",
                BaseUrl = "https://api.demo.local",
                IsActive = true,
                SortOrder = 1
            }));
        }

        public Task<IResultModel<EnvironmentConfigurationDto>> SaveConfigurationAsync(ProjectEnvironmentDto environment, IReadOnlyList<EnvironmentVariableDto> variables, CancellationToken cancellationToken)
        {
            if (ShouldFailEnvironmentSave)
            {
                return Task.FromResult<IResultModel<EnvironmentConfigurationDto>>(ResultModel<EnvironmentConfigurationDto>.Failure(EnvironmentSaveFailureMessage, "environment_save_failed"));
            }
            return Task.FromResult<IResultModel<EnvironmentConfigurationDto>>(ResultModel<EnvironmentConfigurationDto>.Success(new EnvironmentConfigurationDto
            {
                Environment = environment,
                Variables = variables.ToList()
            }));
        }

        // 默认模拟真实规则：环境已有 BaseUrl 时导入不同步；置为 true 可模拟空环境被填充
        public bool ApplyImportedBaseUrlEnabled { get; set; }

        public List<(string ProjectId, string BaseUrl)> AppliedImportedBaseUrls { get; } = [];

        public Task<ProjectEnvironmentDto?> ApplyImportedBaseUrlAsync(string projectId, string baseUrl, CancellationToken cancellationToken)
        {
            AppliedImportedBaseUrls.Add((projectId, baseUrl));
            if (!ApplyImportedBaseUrlEnabled)
            {
                return Task.FromResult<ProjectEnvironmentDto?>(null);
            }

            ProjectEnvironmentDto applied = new()
            {
                Id = "env-1",
                ProjectId = projectId,
                Name = "开发",
                BaseUrl = baseUrl,
                IsActive = true,
                SortOrder = 1
            };
            return Task.FromResult<ProjectEnvironmentDto?>(applied);
        }

        public Task<IResultModel<bool>> DeleteEnvironmentAsync(string projectId, string environmentId, CancellationToken cancellationToken)
        {
            return Task.FromResult<IResultModel<bool>>(ResultModel<bool>.Success(true));
        }

        public Task<IReadOnlyList<EnvironmentVariableDto>> GetVariablesAsync(string environmentId, CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyList<EnvironmentVariableDto>>([]);
        }

        public Task<IReadOnlyDictionary<string, IReadOnlyList<EnvironmentVariableDto>>> GetVariablesByEnvironmentIdsAsync(
            IEnumerable<string> environmentIds,
            CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<EnvironmentVariableDto>>>(
                new Dictionary<string, IReadOnlyList<EnvironmentVariableDto>>(StringComparer.OrdinalIgnoreCase));
        }

        public Task<IResultModel<EnvironmentVariableDto>> SaveVariableAsync(EnvironmentVariableDto variable, CancellationToken cancellationToken)
        {
            return Task.FromResult<IResultModel<EnvironmentVariableDto>>(ResultModel<EnvironmentVariableDto>.Success(variable));
        }

        public Task<IResultModel<IReadOnlyList<EnvironmentVariableDto>>> SaveVariablesAsync(
            ProjectEnvironmentDto environment,
            IReadOnlyList<EnvironmentVariableDto> variables,
            CancellationToken cancellationToken)
        {
            return Task.FromResult<IResultModel<IReadOnlyList<EnvironmentVariableDto>>>(
                ResultModel<IReadOnlyList<EnvironmentVariableDto>>.Success(variables));
        }

        public Task<IResultModel<bool>> DeleteVariableAsync(string id, CancellationToken cancellationToken)
        {
            return Task.FromResult<IResultModel<bool>>(ResultModel<bool>.Success(true));
        }

        public Task<IReadOnlyDictionary<string, string>> GetActiveDictionaryAsync(string environmentId, CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());
        }
    }

    public sealed class FakeRequestCaseService : IRequestCaseService
    {
        private const string ImportedEndpointKeyPrefix = "swagger-import:";

        public List<RequestCaseDto> Cases { get; } = [];
        public TaskCompletionSource<bool>? DetailLoadGate { get; set; }
        public CancellationToken LastDetailCancellationToken { get; private set; }
        public int GetCasesCallCount { get; private set; }
        public int GetDetailCallCount { get; private set; }
        public bool ShouldFailSave { get; set; }

        public string SaveFailureMessage { get; set; } = "用例写入被拒绝（模拟）";

        public Task<IReadOnlyList<RequestCaseDto>> GetCasesAsync(string projectId, CancellationToken cancellationToken)
        {
            GetCasesCallCount++;
            return Task.FromResult<IReadOnlyList<RequestCaseDto>>(Cases
                .Where(item => string.Equals(item.ProjectId, projectId, StringComparison.OrdinalIgnoreCase))
                .OrderBy(item => item.EntryType, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.FolderPath, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .Select(item => new RequestCaseDto
                {
                    Id = item.Id,
                    ProjectId = item.ProjectId,
                    EntryType = item.EntryType,
                    Name = item.Name,
                    GroupName = item.GroupName,
                    FolderPath = item.FolderPath,
                    ParentId = item.ParentId,
                    Tags = item.Tags.ToList(),
                    Description = item.Description,
                    RequestSnapshot = new RequestSnapshotDto
                    {
                        EndpointId = item.RequestSnapshot.EndpointId,
                        Method = item.RequestSnapshot.Method,
                        Url = item.RequestSnapshot.Url
                    },
                    HasLoadedDetail = false,
                    UpdatedAt = item.UpdatedAt
                })
                .ToList());
        }

        public Task<IReadOnlyList<RequestCaseDto>> GetCaseDetailsAsync(string projectId, CancellationToken cancellationToken)
        {
            IReadOnlyList<RequestCaseDto> cases = Cases
                .Where(item => string.Equals(item.ProjectId, projectId, StringComparison.OrdinalIgnoreCase))
                .Select(CloneCase)
                .ToList();
            return Task.FromResult(cases);
        }

        public async Task<RequestCaseDto?> GetDetailAsync(string projectId, string id, CancellationToken cancellationToken)
        {
            LastDetailCancellationToken = cancellationToken;
            GetDetailCallCount++;
            if (DetailLoadGate is not null)
            {
                await DetailLoadGate.Task.WaitAsync(cancellationToken);
            }

            return Cases.FirstOrDefault(item =>
                string.Equals(item.ProjectId, projectId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
        }

        public Task<IResultModel<RequestCaseDto>> SaveAsync(RequestCaseDto requestCase, CancellationToken cancellationToken)
        {
            if (ShouldFailSave)
            {
                return Task.FromResult<IResultModel<RequestCaseDto>>(
                    ResultModel<RequestCaseDto>.Failure(SaveFailureMessage, "case_save_failed"));
            }

            var id = string.IsNullOrWhiteSpace(requestCase.Id) ? Guid.NewGuid().ToString("N") : requestCase.Id;
            var saved = CloneFullCase(requestCase);
            saved = new RequestCaseDto
            {
                Id = id,
                ProjectId = saved.ProjectId,
                EntryType = saved.EntryType,
                Name = saved.Name,
                GroupName = saved.GroupName,
                FolderPath = saved.FolderPath,
                ParentId = saved.ParentId,
                Tags = saved.Tags,
                Description = saved.Description,
                RequestSnapshot = saved.RequestSnapshot,
                HasLoadedDetail = true,
                UpdatedAt = saved.UpdatedAt
            };

            Cases.RemoveAll(item => string.Equals(item.Id, saved.Id, StringComparison.OrdinalIgnoreCase));
            Cases.Add(saved);
            return Task.FromResult<IResultModel<RequestCaseDto>>(ResultModel<RequestCaseDto>.Success(saved));
        }

        public Task<IResultModel<bool>> MoveInterfaceAsync(string projectId, string interfaceId, string targetFolderPath, string? targetInterfaceId, bool insertAfter, CancellationToken cancellationToken)
        {
            var moving = Cases.FirstOrDefault(item => item.Id == interfaceId && item.EntryType == "http-interface");
            if (moving is null)
            {
                return Task.FromResult<IResultModel<bool>>(ResultModel<bool>.Failure("未找到待移动的接口。", "request_case_move_invalid_target"));
            }

            // RequestCaseDto 为 init-only：原地替换列表项模拟移动
            Cases[Cases.IndexOf(moving)] = new RequestCaseDto
            {
                Id = moving.Id,
                ProjectId = moving.ProjectId,
                EntryType = moving.EntryType,
                Name = moving.Name,
                GroupName = moving.GroupName,
                FolderPath = targetFolderPath ?? string.Empty,
                ParentId = moving.ParentId,
                Tags = moving.Tags.ToList(),
                Description = moving.Description,
                RequestSnapshot = moving.RequestSnapshot,
                SortOrder = moving.SortOrder,
                UpdatedAt = moving.UpdatedAt
            };
            return Task.FromResult<IResultModel<bool>>(ResultModel<bool>.Success(true));
        }

        public Task<IResultModel<bool>> MoveFolderAsync(string projectId, string folderId, string targetParentPath, string? targetSiblingFolderId, bool insertAfter, CancellationToken cancellationToken)
        {
            var moving = Cases.FirstOrDefault(item => item.Id == folderId && item.EntryType == "folder");
            if (moving is null)
            {
                return Task.FromResult<IResultModel<bool>>(ResultModel<bool>.Failure("未找到待移动的目录。", "request_case_move_invalid_target"));
            }

            var oldPath = string.IsNullOrWhiteSpace(moving.FolderPath) ? moving.Name : $"{moving.FolderPath}/{moving.Name}";
            var newPath = string.IsNullOrWhiteSpace(targetParentPath) ? moving.Name : $"{targetParentPath}/{moving.Name}";
            for (var index = 0; index < Cases.Count; index++)
            {
                var item = Cases[index];
                if (string.Equals(item.Id, moving.Id, StringComparison.OrdinalIgnoreCase))
                {
                    Cases[index] = CloneWithFolderPath(item, targetParentPath);
                }
                else if (item.FolderPath == oldPath || item.FolderPath.StartsWith(oldPath + "/", StringComparison.OrdinalIgnoreCase))
                {
                    Cases[index] = CloneWithFolderPath(item, newPath + item.FolderPath[oldPath.Length..]);
                }
            }

            return Task.FromResult<IResultModel<bool>>(ResultModel<bool>.Success(true));
        }

        private static RequestCaseDto CloneWithFolderPath(RequestCaseDto item, string folderPath) => new()
        {
            Id = item.Id,
            ProjectId = item.ProjectId,
            EntryType = item.EntryType,
            Name = item.Name,
            GroupName = item.GroupName,
            FolderPath = folderPath,
            ParentId = item.ParentId,
            Tags = item.Tags.ToList(),
            Description = item.Description,
            RequestSnapshot = item.RequestSnapshot,
            SourceProjectId = item.SourceProjectId,
            SourceId = item.SourceId,
            HasLoadedDetail = item.HasLoadedDetail,
            SortOrder = item.SortOrder,
            UpdatedAt = item.UpdatedAt
        };

        public Task<IResultModel<RequestCaseDto>> CreateFolderAsync(string projectId, string parentFolderPath, string name, CancellationToken cancellationToken)
        {
            var folderName = name.Trim();
            if (string.IsNullOrWhiteSpace(projectId) || string.IsNullOrWhiteSpace(folderName))
            {
                return Task.FromResult(ResultModel<RequestCaseDto>.Failure("目录名称不能为空。", "request_case_folder_name_required"));
            }

            return SaveAsync(new RequestCaseDto
            {
                ProjectId = projectId,
                EntryType = "folder",
                Name = folderName,
                GroupName = "目录",
                FolderPath = parentFolderPath,
                UpdatedAt = DateTime.UtcNow
            }, cancellationToken);
        }

        public async Task<IResultModel<int>> SaveRangeAsync(IEnumerable<RequestCaseDto> requestCases, CancellationToken cancellationToken)
        {
            var count = 0;
            foreach (var requestCase in requestCases)
            {
                await SaveAsync(requestCase, cancellationToken);
                count++;
            }
            return ResultModel<int>.Success(count);
        }

        public async Task<ImportedHttpInterfaceSyncResultDto> SyncImportedHttpInterfacesAsync(
            string projectId,
            IReadOnlyList<ApiEndpointDto> endpoints,
            CancellationToken cancellationToken,
            IReadOnlySet<string>? preservedEndpointIds = null)
        {
            var existingImported = Cases
                .Where(item => string.Equals(item.ProjectId, projectId, StringComparison.OrdinalIgnoreCase))
                .Where(item => string.Equals(item.EntryType, "http-interface", StringComparison.OrdinalIgnoreCase))
                .Where(item => item.RequestSnapshot.EndpointId.StartsWith(ImportedEndpointKeyPrefix, StringComparison.OrdinalIgnoreCase))
                .ToDictionary(item => item.RequestSnapshot.EndpointId, StringComparer.OrdinalIgnoreCase);
            var targetKeys = endpoints
                .Select(BuildImportedEndpointKey)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var explicitlyPreservedEndpointIds = preservedEndpointIds
                ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var deletedIds = Cases
                .Where(item =>
                string.Equals(item.ProjectId, projectId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(item.EntryType, "http-interface", StringComparison.OrdinalIgnoreCase)
                && item.RequestSnapshot.EndpointId.StartsWith(ImportedEndpointKeyPrefix, StringComparison.OrdinalIgnoreCase)
                && !explicitlyPreservedEndpointIds.Contains(item.RequestSnapshot.EndpointId)
                && !targetKeys.Contains(item.RequestSnapshot.EndpointId))
                .Select(item => item.Id)
                .ToList();
            var deletedIdLookup = deletedIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
            Cases.RemoveAll(item => deletedIdLookup.Contains(item.Id));

            var upsertedCases = new List<RequestCaseDto>();

            foreach (var endpoint in endpoints)
            {
                var key = BuildImportedEndpointKey(endpoint);
                existingImported.TryGetValue(key, out var existing);
                var saveResult = await SaveAsync(new RequestCaseDto
                {
                    Id = existing?.Id ?? string.Empty,
                    ProjectId = projectId,
                    EntryType = "http-interface",
                    Name = endpoint.Name,
                    GroupName = "接口",
                    FolderPath = endpoint.GroupName,
                    Description = endpoint.Description,
                    RequestSnapshot = new RequestSnapshotDto
                    {
                        EndpointId = key,
                        Name = endpoint.Name,
                        Method = endpoint.Method,
                        Url = endpoint.Path,
                        Description = endpoint.Description
                    },
                    UpdatedAt = DateTime.UtcNow
                }, cancellationToken);

                if (saveResult.Data is not null)
                {
                    upsertedCases.Add(saveResult.Data);
                }
            }

            return new ImportedHttpInterfaceSyncResultDto
            {
                UpsertedCases = upsertedCases,
                DeletedCaseIds = deletedIds
            };
        }

        public Task<IResultModel<RequestCaseDto>> DuplicateAsync(string projectId, string id, CancellationToken cancellationToken)
        {
            var source = Cases.FirstOrDefault(item =>
                string.Equals(item.ProjectId, projectId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
            if (source is null)
            {
                return Task.FromResult<IResultModel<RequestCaseDto>>(
                    ResultModel<RequestCaseDto>.Failure("未找到待复制的用例。"));
            }

            var sourceClone = CloneFullCase(source);
            var duplicate = new RequestCaseDto
            {
                Id = Guid.NewGuid().ToString("N"),
                ProjectId = sourceClone.ProjectId,
                EntryType = sourceClone.EntryType,
                Name = $"{source.Name}_copy",
                GroupName = sourceClone.GroupName,
                FolderPath = sourceClone.FolderPath,
                ParentId = sourceClone.ParentId,
                Tags = sourceClone.Tags,
                Description = sourceClone.Description,
                RequestSnapshot = sourceClone.RequestSnapshot,
                HasLoadedDetail = true,
                UpdatedAt = DateTime.UtcNow
            };
            Cases.Add(duplicate);
            return Task.FromResult<IResultModel<RequestCaseDto>>(ResultModel<RequestCaseDto>.Success(duplicate));
        }

        public Task<IResultModel<bool>> DeleteAsync(string projectId, string id, CancellationToken cancellationToken)
        {
            Cases.RemoveAll(item => string.Equals(item.ProjectId, projectId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
            return Task.FromResult<IResultModel<bool>>(ResultModel<bool>.Success(true));
        }

        public Task DeleteRangeAsync(string projectId, IReadOnlyList<string> ids, CancellationToken cancellationToken)
        {
            var targetIds = ids.ToHashSet(StringComparer.OrdinalIgnoreCase);
            Cases.RemoveAll(item =>
                string.Equals(item.ProjectId, projectId, StringComparison.OrdinalIgnoreCase)
                && targetIds.Contains(item.Id));
            return Task.CompletedTask;
        }

        private static RequestCaseDto CloneFullCase(RequestCaseDto requestCase)
        {
            return new RequestCaseDto
            {
                Id = requestCase.Id,
                ProjectId = requestCase.ProjectId,
                EntryType = requestCase.EntryType,
                Name = requestCase.Name,
                GroupName = requestCase.GroupName,
                FolderPath = requestCase.FolderPath,
                ParentId = requestCase.ParentId,
                Tags = requestCase.Tags.ToList(),
                Description = requestCase.Description,
                RequestSnapshot = new RequestSnapshotDto
                {
                    EndpointId = requestCase.RequestSnapshot.EndpointId,
                    Name = requestCase.RequestSnapshot.Name,
                    Method = requestCase.RequestSnapshot.Method,
                    Url = requestCase.RequestSnapshot.Url,
                    Description = requestCase.RequestSnapshot.Description,
                    BodyMode = requestCase.RequestSnapshot.BodyMode,
                    BodyContent = requestCase.RequestSnapshot.BodyContent,
                    IgnoreSslErrors = requestCase.RequestSnapshot.IgnoreSslErrors,
                    Auth = requestCase.RequestSnapshot.Auth,
                    QueryParameters = requestCase.RequestSnapshot.QueryParameters.ToList(),
                    PathParameters = requestCase.RequestSnapshot.PathParameters.ToList(),
                    Headers = requestCase.RequestSnapshot.Headers.ToList()
                },
                HasLoadedDetail = true,
                UpdatedAt = requestCase.UpdatedAt
            };
        }

        private static string BuildImportedEndpointKey(ApiEndpointDto endpoint)
        {
            return $"{ImportedEndpointKeyPrefix}{endpoint.Method.ToUpperInvariant()} {endpoint.Path}";
        }

        private static RequestCaseDto CloneCase(RequestCaseDto requestCase)
        {
            return new RequestCaseDto
            {
                Id = requestCase.Id,
                ProjectId = requestCase.ProjectId,
                EntryType = requestCase.EntryType,
                Name = requestCase.Name,
                GroupName = requestCase.GroupName,
                FolderPath = requestCase.FolderPath,
                ParentId = requestCase.ParentId,
                Tags = requestCase.Tags.ToList(),
                Description = requestCase.Description,
                RequestSnapshot = new RequestSnapshotDto
                {
                    EndpointId = requestCase.RequestSnapshot.EndpointId,
                    Name = requestCase.RequestSnapshot.Name,
                    Method = requestCase.RequestSnapshot.Method,
                    Url = requestCase.RequestSnapshot.Url,
                    Description = requestCase.RequestSnapshot.Description,
                    BodyMode = requestCase.RequestSnapshot.BodyMode,
                    BodyContent = requestCase.RequestSnapshot.BodyContent,
                    IgnoreSslErrors = requestCase.RequestSnapshot.IgnoreSslErrors,
                    QueryParameters = requestCase.RequestSnapshot.QueryParameters
                        .Select(item => new RequestKeyValueDto
                        {
                            Name = item.Name,
                            Value = item.Value,
                            IsEnabled = item.IsEnabled
                        })
                        .ToList(),
                    PathParameters = requestCase.RequestSnapshot.PathParameters
                        .Select(item => new RequestKeyValueDto
                        {
                            Name = item.Name,
                            Value = item.Value,
                            IsEnabled = item.IsEnabled
                        })
                        .ToList(),
                    Headers = requestCase.RequestSnapshot.Headers
                        .Select(item => new RequestKeyValueDto
                        {
                            Name = item.Name,
                            Value = item.Value,
                            IsEnabled = item.IsEnabled
                        })
                        .ToList()
                },
                HasLoadedDetail = requestCase.HasLoadedDetail,
                UpdatedAt = requestCase.UpdatedAt
            };
        }
    }

    public sealed class FakeRequestExecutionService : IRequestExecutionService
    {
        public int SendCallCount { get; private set; }

        public RequestSnapshotDto? LastRequest { get; private set; }
        public RequestAuthExecutionContext? LastAuthentication { get; private set; }

        public TaskCompletionSource<IResultModel<ResponseSnapshotDto>>? PendingSendResult { get; set; }

        public Task<IResultModel<ResponseSnapshotDto>> SendAsync(RequestSnapshotDto request, ProjectEnvironmentDto environment,
            RequestAuthExecutionContext authentication, Func<ResponseSnapshotDto, Task>? onHeadersReceived, CancellationToken cancellationToken)
        {
            LastAuthentication = authentication;
            return SendAsync(request, environment, cancellationToken);
        }

        public Task<IResultModel<ResponseSnapshotDto>> SendAsync(RequestSnapshotDto request, ProjectEnvironmentDto environment, CancellationToken cancellationToken)
        {
            SendCallCount++;
            LastRequest = request;
            if (PendingSendResult is not null)
            {
                return PendingSendResult.Task.WaitAsync(cancellationToken);
            }

            return Task.FromResult<IResultModel<ResponseSnapshotDto>>(ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto()));
        }
    }

    public class FakeRequestHistoryService : IRequestHistoryService
    {
        public List<RequestHistoryItemDto> Items { get; } = [];
        public int GetHistoryCallCount { get; private set; }
        public int GetDetailCallCount { get; private set; }

        /// <summary>打开后 GetHistoryAsync 抛异常，用于验证列表加载失败的错误态与重试。</summary>
        public bool ShouldThrowHistoryError { get; set; }

        public Task<IReadOnlyList<RequestHistoryItemDto>> GetAllHistoryAsync(string projectId, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<RequestHistoryItemDto>>(Items);

        public Task<RequestHistoryPageDto> GetHistoryPageAsync(
            string projectId,
            DateTime? beforeTimestamp,
            string? beforeId,
            CancellationToken cancellationToken,
            string? searchText = null)
        {
            GetHistoryCallCount++;
            cancellationToken.ThrowIfCancellationRequested();
            if (ShouldThrowHistoryError)
            {
                throw new InvalidOperationException("数据库暂时不可用");
            }

            const int pageSize = 50;
            var query = Items.AsEnumerable();
            if (!string.IsNullOrWhiteSpace(searchText))
            {
                query = query.Where(item => item.RequestSnapshot.Url.Contains(searchText, StringComparison.OrdinalIgnoreCase)
                    || item.RequestSnapshot.Method.Contains(searchText, StringComparison.OrdinalIgnoreCase)
                    || (item.StatusCode?.ToString() ?? "-").Contains(searchText, StringComparison.OrdinalIgnoreCase)
                    || item.Timestamp.ToLocalTime().ToString("MM-dd HH:mm").Contains(searchText, StringComparison.OrdinalIgnoreCase));
            }
            if (beforeTimestamp is not null)
            {
                query = query.Where(item => item.Timestamp < beforeTimestamp.Value
                    || (item.Timestamp == beforeTimestamp.Value
                        && string.CompareOrdinal(item.Id, beforeId) < 0));
            }

            var page = query
                .OrderByDescending(item => item.Timestamp)
                .ThenByDescending(item => item.Id, StringComparer.Ordinal)
                .Take(pageSize + 1)
                .ToList();
            var hasMore = page.Count > pageSize;
            return Task.FromResult(new RequestHistoryPageDto(
                page.Take(pageSize).Select(item => new RequestHistoryItemDto
                {
                    Id = item.Id,
                    Timestamp = item.Timestamp,
                    HasResponse = item.HasResponse,
                    StatusCode = item.StatusCode,
                    DurationMs = item.DurationMs,
                    SizeBytes = item.SizeBytes,
                    RequestSnapshot = item.RequestSnapshot,
                    ResponseSnapshot = null
                }).ToList(),
                hasMore));
        }

        public Task<IReadOnlyList<RequestHistoryItemDto>> GetHistoryAsync(string projectId, CancellationToken cancellationToken)
        {
            GetHistoryCallCount++;
            if (ShouldThrowHistoryError)
            {
                throw new InvalidOperationException("数据库暂时不可用");
            }

            return Task.FromResult<IReadOnlyList<RequestHistoryItemDto>>(Items.Select(item => new RequestHistoryItemDto
            {
                Id = item.Id,
                Timestamp = item.Timestamp,
                HasResponse = item.HasResponse,
                StatusCode = item.StatusCode,
                DurationMs = item.DurationMs,
                SizeBytes = item.SizeBytes,
                RequestSnapshot = item.RequestSnapshot,
                ResponseSnapshot = null
            }).ToList());
        }

        public Task<RequestHistoryItemDto?> GetDetailAsync(string projectId, string id, CancellationToken cancellationToken)
        {
            GetDetailCallCount++;
            return Task.FromResult<RequestHistoryItemDto?>(Items.FirstOrDefault(item =>
                string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase)));
        }

        public Task<IResultModel<RequestHistoryItemDto>> AddAsync(string projectId, RequestSnapshotDto request, ResponseSnapshotDto? response, CancellationToken cancellationToken)
        {
            var item = new RequestHistoryItemDto
            {
                Id = Guid.NewGuid().ToString("N"),
                Timestamp = DateTime.UtcNow,
                HasResponse = response is not null,
                StatusCode = response?.StatusCode,
                DurationMs = response?.DurationMs ?? 0,
                SizeBytes = response?.SizeBytes ?? 0,
                RequestSnapshot = request,
                ResponseSnapshot = response
            };
            Items.Insert(0, item);
            return Task.FromResult<IResultModel<RequestHistoryItemDto>>(ResultModel<RequestHistoryItemDto>.Success(item));
        }

        public Task<IResultModel<bool>> ClearAsync(string projectId, CancellationToken cancellationToken)
        {
            Items.Clear();
            return Task.FromResult<IResultModel<bool>>(ResultModel<bool>.Success(true));
        }

        public Task<IResultModel<bool>> ClearAllAsync(CancellationToken cancellationToken)
        {
            Items.Clear();
            return Task.FromResult<IResultModel<bool>>(ResultModel<bool>.Success(true));
        }

        public Task<IResultModel<bool>> DeleteAsync(string projectId, string id, CancellationToken cancellationToken)
        {
            return Task.FromResult<IResultModel<bool>>(ResultModel<bool>.Success(true));
        }

        public List<TimeSpan> CleanupRetentions { get; } = [];

        public virtual Task<int> CleanupOlderThanAsync(TimeSpan retention, CancellationToken cancellationToken)
        {
            CleanupRetentions.Add(retention);
            return Task.FromResult(0);
        }
    }

    public sealed class FakeSystemDataService : ISystemDataService
    {
        public int ClearAllCallCount { get; private set; }

        public int ClearProjectCallCount { get; private set; }

        public string LastClearedProjectId { get; private set; } = string.Empty;

        public bool ShouldSucceed { get; set; } = true;

        public Task<IResultModel<bool>> ClearProjectAsync(string projectId, CancellationToken cancellationToken)
        {
            ClearProjectCallCount++;
            LastClearedProjectId = projectId;
            return Task.FromResult<IResultModel<bool>>(ShouldSucceed
                ? ResultModel<bool>.Success(true)
                : ResultModel<bool>.Failure("清空失败"));
        }

        public Task<IResultModel<bool>> ClearAllAsync(CancellationToken cancellationToken)
        {
            ClearAllCallCount++;
            return Task.FromResult<IResultModel<bool>>(ShouldSucceed
                ? ResultModel<bool>.Success(true)
                : ResultModel<bool>.Failure("清空失败"));
        }
    }

    public sealed class FakeProjectWorkspaceService : IProjectWorkspaceService
    {
        public int DeleteCallCount { get; private set; }

        public string LastDeletedProjectId { get; private set; } = string.Empty;

        public bool DeleteShouldSucceed { get; set; } = true;

        /// <summary>GetProjectsAsync 返回的项目列表；SaveShouldFail 时 SaveAsync 回写失败结果。</summary>
        public List<ProjectWorkspaceDto> ProjectsResult { get; set; } = [];

        public ProjectWorkspaceDto? LastSavedProject { get; private set; }

        public bool SaveShouldFail { get; set; }

        public Task<IReadOnlyList<ProjectWorkspaceDto>> GetProjectsAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyList<ProjectWorkspaceDto>>(ProjectsResult);
        }

        public Task<ProjectWorkspaceDto?> GetStartupProjectAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult<ProjectWorkspaceDto?>(null);
        }

        public Task<IResultModel<ProjectWorkspaceDto>> SaveAsync(ProjectWorkspaceDto project, CancellationToken cancellationToken)
        {
            LastSavedProject = project;
            return Task.FromResult<IResultModel<ProjectWorkspaceDto>>(SaveShouldFail
                ? ResultModel<ProjectWorkspaceDto>.Failure("项目名称不能为空。", "project_name_required")
                : ResultModel<ProjectWorkspaceDto>.Success(project));
        }

        public Task<IResultModel<ProjectWorkspaceDto>> SetDefaultAsync(string projectId, CancellationToken cancellationToken)
        {
            return Task.FromResult<IResultModel<ProjectWorkspaceDto>>(ResultModel<ProjectWorkspaceDto>.Failure("未实现"));
        }

        public Task<IResultModel<bool>> SetProjectOrderAsync(IReadOnlyList<string> projectIds, CancellationToken cancellationToken)
        {
            return Task.FromResult<IResultModel<bool>>(ResultModel<bool>.Success(true));
        }

        public Task<IResultModel<bool>> DeleteAsync(string projectId, CancellationToken cancellationToken)
        {
            DeleteCallCount++;
            LastDeletedProjectId = projectId;
            return Task.FromResult<IResultModel<bool>>(DeleteShouldSucceed
                ? ResultModel<bool>.Success(true)
                : ResultModel<bool>.Failure("删除失败"));
        }
    }

    public sealed class FakeApplicationRestartService : IApplicationRestartService
    {
        public int RestartCallCount { get; private set; }

        public bool ShouldSucceed { get; set; } = true;

        public Task<IResultModel<bool>> RestartAsync(CancellationToken cancellationToken)
        {
            RestartCallCount++;
            return Task.FromResult<IResultModel<bool>>(ShouldSucceed
                ? ResultModel<bool>.Success(true)
                : ResultModel<bool>.Failure("重启失败"));
        }
    }

    public sealed class FakeFilePickerService : IFilePickerService
    {
        public string? ResponseSavePath { get; set; }
        public Task<string?> PickResponseSavePathAsync(string suggestedFileName, CancellationToken cancellationToken) =>
            Task.FromResult(ResponseSavePath);

        public string? PickProjectDataPackageFileResult { get; set; }
        public string? SaveProjectDataExportFileResult { get; set; }
        public string? SaveHtmlDocumentFileResult { get; set; }
        public string? PickStorageDirectoryResult { get; set; }
        public string? PickRequestCaseDeliveryFileResult { get; set; }
        public string? SaveRequestCaseDeliveryFileResult { get; set; }
        public string? SaveFeedbackReportFileResult { get; set; }
        public IReadOnlyList<FormFieldFileDto>? PickOpenFilesResult { get; set; }

        public Task<string?> PickSwaggerJsonFileAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult<string?>(null);
        }

        public Task<string?> PickProjectDataPackageFileAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult(PickProjectDataPackageFileResult);
        }

        public Task<string?> SaveProjectDataExportFileAsync(string suggestedFileName, CancellationToken cancellationToken)
        {
            return Task.FromResult(SaveProjectDataExportFileResult);
        }

        public Task<string?> SaveHtmlDocumentFileAsync(string suggestedFileName, CancellationToken cancellationToken)
        {
            return Task.FromResult(SaveHtmlDocumentFileResult);
        }

        public Task<string?> PickRequestCaseDeliveryFileAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult(PickRequestCaseDeliveryFileResult);
        }

        public Task<string?> SaveRequestCaseDeliveryFileAsync(string suggestedFileName, CancellationToken cancellationToken)
        {
            return Task.FromResult(SaveRequestCaseDeliveryFileResult);
        }

        public string? LastFeedbackReportSuggestedFileName { get; private set; }

        public Task<string?> SaveFeedbackReportFileAsync(string suggestedFileName, CancellationToken cancellationToken)
        {
            LastFeedbackReportSuggestedFileName = suggestedFileName;
            return Task.FromResult(SaveFeedbackReportFileResult);
        }

        public Task<string?> PickStorageDirectoryAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult(PickStorageDirectoryResult);
        }

        public Task<IReadOnlyList<FormFieldFileDto>?> PickOpenFilesAsync(string title, bool allowMultiple, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(PickOpenFilesResult);
        }
    }

    public sealed class FakeFeedbackReportService : IFeedbackReportService
    {
        public string IssuesUrl { get; set; } = "https://github.com/azrng/ApixPress/issues/new";
        public string LogDirectory { get; set; } = @"C:\logs";
        public FeedbackReportOptionsDto? LastOptions { get; private set; }
        public string LastVersion { get; private set; } = string.Empty;
        public int BuildCallCount { get; private set; }
        public string Markdown { get; set; } = "## 环境\n- 固定报告";
        public string SuggestedFileName { get; set; } = "apixpress-feedback-test.md";
        public string? SavedFilePath { get; private set; }
        public string? SavedMarkdown { get; private set; }
        public TaskCompletionSource? BuildGate { get; set; }

        public void Reset()
        {
            LastOptions = null;
            LastVersion = string.Empty;
            BuildCallCount = 0;
            SavedFilePath = null;
            SavedMarkdown = null;
        }

        public async Task<IResultModel<FeedbackReportDto>> BuildReportAsync(
            string currentAppVersion,
            FeedbackReportOptionsDto options,
            CancellationToken cancellationToken)
        {
            LastVersion = currentAppVersion;
            LastOptions = options;
            BuildCallCount++;
            var report = new FeedbackReportDto
            {
                Markdown = Markdown,
                SuggestedFileName = SuggestedFileName,
                LogDirectory = LogDirectory
            };
            if (BuildGate is { } gate)
                await gate.Task;
            return ResultModel<FeedbackReportDto>.Success(report);
        }

        public Task<IResultModel<bool>> SaveReportAsync(string filePath, string markdown, CancellationToken cancellationToken)
        {
            SavedFilePath = filePath;
            SavedMarkdown = markdown;
            return Task.FromResult<IResultModel<bool>>(ResultModel<bool>.Success(true));
        }

        public IResultModel<bool> OpenIssuesPage() => ResultModel<bool>.Success(true);

        public IResultModel<bool> OpenLogDirectory() => ResultModel<bool>.Success(true);
    }

    public sealed class FakeClipboardService : IClipboardService
    {
        public List<string> CopiedTexts { get; } = [];

        public bool ShouldSucceed { get; set; } = true;

        public Task<bool> CopyTextAsync(string text, CancellationToken cancellationToken = default)
        {
            CopiedTexts.Add(text);
            return Task.FromResult(ShouldSucceed);
        }
    }

    public sealed class FakeProjectDataExportService : IProjectDataExportService
    {
        public ProjectDataExportRequestDto? LastRequest { get; private set; }
        public RequestCaseDeliveryRequestDto? LastRequestCaseDeliveryRequest { get; private set; }
        public RequestCaseDeliveryOptionsDto DeliveryOptions { get; set; } = new();
        public List<RequestCaseDeliveryPreviewItemDto> DeliveryPreviewItems { get; set; } = [];
        public ProjectDataExportSettingsDto? LoadSettingsResult { get; set; }
        public List<(string ProjectId, ProjectDataExportSettingsDto Settings)> SavedSettings { get; } = [];

        public IResultModel<ProjectDataExportResultDto> Result { get; set; } = ResultModel<ProjectDataExportResultDto>.Success(new ProjectDataExportResultDto
        {
            OutputPath = @"C:\temp\project-data.apixpkg.json",
            Format = ProjectDataExportFormat.Backup,
            InterfaceCount = 0,
            TestCaseCount = 0,
            FileCount = 1
        });

        public Task<IResultModel<ProjectDataExportResultDto>> ExportAsync(ProjectDataExportRequestDto request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(Result);
        }

        public Task<IResultModel<ProjectDataExportSettingsDto>> LoadExportSettingsAsync(string projectId, CancellationToken cancellationToken)
        {
            return Task.FromResult(ResultModel<ProjectDataExportSettingsDto>.Success(
                LoadSettingsResult ?? new ProjectDataExportSettingsDto()));
        }

        public Task<IResultModel<bool>> SaveExportSettingsAsync(string projectId, ProjectDataExportSettingsDto settings, CancellationToken cancellationToken)
        {
            SavedSettings.Add((projectId, settings));
            return Task.FromResult(ResultModel<bool>.Success(true));
        }

        public Task<IResultModel<RequestCaseDeliveryOptionsDto>> GetRequestCaseDeliveryOptionsAsync(string projectId, CancellationToken cancellationToken)
        {
            return Task.FromResult<IResultModel<RequestCaseDeliveryOptionsDto>>(ResultModel<RequestCaseDeliveryOptionsDto>.Success(DeliveryOptions));
        }

        public Task<IResultModel<RequestCaseDeliveryResultDto>> ExportRequestCaseDeliveryAsync(RequestCaseDeliveryRequestDto request, CancellationToken cancellationToken)
        {
            LastRequestCaseDeliveryRequest = request;
            return Task.FromResult<IResultModel<RequestCaseDeliveryResultDto>>(ResultModel<RequestCaseDeliveryResultDto>.Success(new RequestCaseDeliveryResultDto
            {
                FilePath = request.OutputFilePath
            }));
        }

        public Task<IResultModel<RequestCaseDeliveryPreviewDto>> PreviewRequestCaseDeliveryAsync(string projectId, string filePath, CancellationToken cancellationToken)
        {
            return Task.FromResult<IResultModel<RequestCaseDeliveryPreviewDto>>(ResultModel<RequestCaseDeliveryPreviewDto>.Success(new RequestCaseDeliveryPreviewDto
            {
                Items = DeliveryPreviewItems,
                FilePath = filePath
            }));
        }

        public Task<IResultModel<RequestCaseDeliveryResultDto>> ImportRequestCaseDeliveryAsync(
            string projectId,
            string filePath,
            IReadOnlyList<RequestCaseDeliveryDecisionDto> decisions,
            CancellationToken cancellationToken)
        {
            return Task.FromResult<IResultModel<RequestCaseDeliveryResultDto>>(ResultModel<RequestCaseDeliveryResultDto>.Success(new RequestCaseDeliveryResultDto
            {
                FilePath = filePath
            }));
        }

        public IResultModel<ApiImportPreviewDto> PreviewImportResult { get; set; } = ResultModel<ApiImportPreviewDto>.Success(new ApiImportPreviewDto
        {
            DocumentName = "导入项目",
            SourceType = "APIXPKG",
            SourceValue = @"C:\temp\project-data.apixpkg.json",
            TotalEndpointCount = 1,
            NewEndpointCount = 1,
            ConflictCount = 0
        });

        public IResultModel<ApiDocumentDto> ImportResult { get; set; } = ResultModel<ApiDocumentDto>.Success(new ApiDocumentDto
        {
            Id = "doc-1",
            ProjectId = "project-1",
            Name = "导入项目",
            SourceType = "APIXPKG",
            SourceValue = @"C:\temp\project-data.apixpkg.json",
            ImportedAt = DateTime.UtcNow
        });

        public string? LastImportProjectId { get; private set; }

        public string? LastImportFilePath { get; private set; }

        public Task<IResultModel<ApiImportPreviewDto>> PreviewImportPackageAsync(string projectId, string filePath, CancellationToken cancellationToken)
        {
            LastImportProjectId = projectId;
            LastImportFilePath = filePath;
            return Task.FromResult(PreviewImportResult);
        }

        public Task<IResultModel<ApiDocumentDto>> ImportPackageAsync(string projectId, string filePath,
            CancellationToken cancellationToken, bool skipExisting = false)
        {
            LastImportProjectId = projectId;
            LastImportFilePath = filePath;
            return Task.FromResult(ImportResult);
        }
    }

    public sealed class FakeProjectHttpSettingsService : IProjectHttpSettingsService
    {
        public ProjectHttpAuthSettingsDto CurrentSettings { get; set; } = new();

        public int SaveCallCount { get; private set; }

        public Task<ProjectHttpAuthSettingsDto>? PendingAuthRead { get; set; }

        public Task<ProjectHttpAuthSettingsDto> GetAuthSettingsAsync(string projectId, CancellationToken cancellationToken)
        {
            return PendingAuthRead ?? Task.FromResult(new ProjectHttpAuthSettingsDto
            {
                ProjectId = string.IsNullOrWhiteSpace(CurrentSettings.ProjectId) ? projectId : CurrentSettings.ProjectId,
                AuthMode = CurrentSettings.AuthMode,
                BearerToken = CurrentSettings.BearerToken,
                BasicUsername = CurrentSettings.BasicUsername,
                BasicPassword = CurrentSettings.BasicPassword,
                UpdatedAt = CurrentSettings.UpdatedAt
            });
        }

        public Task<IResultModel<ProjectHttpAuthSettingsDto>> SaveAuthSettingsAsync(ProjectHttpAuthSettingsDto settings, CancellationToken cancellationToken)
        {
            SaveCallCount++;
            CurrentSettings = new ProjectHttpAuthSettingsDto
            {
                ProjectId = settings.ProjectId,
                AuthMode = settings.AuthMode,
                BearerToken = settings.BearerToken,
                BasicUsername = settings.BasicUsername,
                BasicPassword = settings.BasicPassword,
                UpdatedAt = settings.UpdatedAt
            };
            return Task.FromResult<IResultModel<ProjectHttpAuthSettingsDto>>(ResultModel<ProjectHttpAuthSettingsDto>.Success(CurrentSettings));
        }
    }

    public sealed class FakeAppNotificationService : IAppNotificationService
    {
        public List<(string Title, string Content, NotificationType Type)> Notifications { get; } = [];

        public void Show(string title, string content, NotificationType type = NotificationType.Information, TimeSpan? expiration = null)
        {
            Notifications.Add((title, content, type));
        }

        public void ShowSuccess(string title, string content, TimeSpan? expiration = null)
        {
            Show(title, content, NotificationType.Success, expiration);
        }

        public void ShowError(string title, string content, TimeSpan? expiration = null)
        {
            Show(title, content, NotificationType.Error, expiration);
        }
    }

    /// <summary>
    /// 可编程弹层替身：记录弹窗请求（视图类型 / DataContext / 标题），并按脚本返回结果，
    /// 默认返回 OK 以模拟用户点击确认。
    /// </summary>
    public sealed class FakeDialogService : IDialogService
    {
        public DialogResult NextResult { get; set; } = DialogResult.OK;

        /// <summary>弹窗展示时刻的检查钩子（此时弹窗内容仍处于打开态，可断言中间状态）。</summary>
        public Action<DialogRequest>? OnShow { get; set; }

        public List<DialogRequest> Requests { get; } = [];

        public Task<DialogResult> ShowDialogAsync<TView>(
            object dataContext,
            string? title = null,
            bool canResize = false,
            bool showCloseButton = true)
            where TView : Control, new()
        {
            var request = new DialogRequest(typeof(TView), dataContext, title, showCloseButton);
            Requests.Add(request);
            OnShow?.Invoke(request);
            return Task.FromResult(NextResult);
        }

        public sealed record DialogRequest(
            Type ViewType,
            object DataContext,
            string? Title,
            bool ShowCloseButton);
    }

    /// <summary>强调色服务替身：只记录 Apply 调用，不触碰 Avalonia 全局资源（测试进程无 UI 线程资源）。</summary>
    public sealed class FakeAccentPaletteService : IAccentPaletteService
    {
        public List<string> AppliedThemes { get; } = [];

        public void Apply(string accentTheme)
        {
            AppliedThemes.Add(accentTheme);
        }
    }

    /// <summary>云同步服务替身：默认全部成功；用例可设置失败码断言 VM 状态展示。</summary>
    public sealed class FakeSyncService : ISyncService
    {
        public SyncRequestDto? LastRequest { get; private set; }
        public TaskCompletionSource? ListGate { get; set; }
        public bool FailDelete { get; set; }

        /// <summary>非空时 UploadAsync 返回该失败（消息, 错误码）。</summary>
        public (string Message, string Code)? UploadFailure { get; set; }

        public Task<IResultModel<bool>> TestConnectionAsync(SyncRequestDto request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(ResultModel<bool>.Success(true));
        }

        public Task<IResultModel<SyncSnapshotDto>> UploadAsync(SyncRequestDto request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            if (UploadFailure is { } failure)
            {
                return Task.FromResult<IResultModel<SyncSnapshotDto>>(ResultModel<SyncSnapshotDto>.Failure(failure.Message, failure.Code));
            }

            var now = DateTime.Now;
            return Task.FromResult<IResultModel<SyncSnapshotDto>>(ResultModel<SyncSnapshotDto>.Success(new SyncSnapshotDto
            {
                Name = $"apixpress-{now:yyyyMMdd-HHmmss}.ape",
                UploadedAt = now,
                SizeBytes = 123_456
            }));
        }

        public async Task<IResultModel<IReadOnlyList<SyncSnapshotDto>>> ListAsync(SyncRequestDto request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            IReadOnlyList<SyncSnapshotDto> snapshots =
            [
                new SyncSnapshotDto { Name = "apixpress-20261210-213000.ape", UploadedAt = new DateTime(2026, 12, 10, 21, 30, 0), SizeBytes = 1_842_177 }
            ];
            if (ListGate is { } gate)
                await gate.Task;
            return ResultModel<IReadOnlyList<SyncSnapshotDto>>.Success(snapshots);
        }

        public Task<IResultModel<SyncRestoreResultDto>> PullAsync(SyncRequestDto request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult<IResultModel<SyncRestoreResultDto>>(ResultModel<SyncRestoreResultDto>.Success(new SyncRestoreResultDto
            {
                RequiresRestart = true,
                LocalFallbackPath = @"C:\temp\ApixPress.pre-restore.db",
                RollbackSnapshotName = "apixpress-20261211-120000.ape"
            }));
        }

        public Task<IResultModel<bool>> DeleteAsync(SyncRequestDto request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            if (FailDelete)
                return Task.FromResult(ResultModel<bool>.Failure("没有权限", "denied"));
            return Task.FromResult(ResultModel<bool>.Success(true));
        }
    }
}
