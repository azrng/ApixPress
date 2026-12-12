using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;
using Azrng.Core.Results;

namespace ApixPress.App.Views.Preview;

internal sealed class FakeEnvironmentPreviewService : IEnvironmentVariableService
{
    internal const string ProjectId = "environment-preview";
    private readonly Dictionary<string, EnvironmentConfigurationDto> _configurations = [];
    private readonly Func<bool> _failSaving;

    internal FakeEnvironmentPreviewService(Func<bool> failSaving)
    {
        _failSaving = failSaving;
        Seed("dev", "开发", "https://dev.api.example.test", 0, true);
        Seed("qa", "测试", "https://qa.api.example.test", 1, false);
        Seed("prod", "生产", "https://api.example.test", 2, false);
    }

    public async Task<IReadOnlyList<ProjectEnvironmentDto>> GetEnvironmentsAsync(string projectId, CancellationToken cancellationToken)
    {
        await Task.Delay(240, cancellationToken);
        return _configurations.Values.Select(item => item.Environment).OrderBy(item => item.SortOrder).ToList();
    }

    public Task<IReadOnlyDictionary<string, IReadOnlyList<EnvironmentVariableDto>>> GetVariablesByEnvironmentIdsAsync(
        IEnumerable<string> environmentIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<EnvironmentVariableDto>>>(
            _configurations.ToDictionary(item => item.Key, item => item.Value.Variables));

    public async Task<IResultModel<EnvironmentConfigurationDto>> SaveConfigurationAsync(
        ProjectEnvironmentDto environment, IReadOnlyList<EnvironmentVariableDto> variables, CancellationToken cancellationToken)
    {
        await Task.Delay(280, cancellationToken);
        if (_failSaving())
            return ResultModel<EnvironmentConfigurationDto>.Failure("模拟保存失败。");

        var saved = new EnvironmentConfigurationDto
        {
            Environment = environment,
            Variables = variables.ToArray()
        };
        _configurations[environment.Id] = saved;
        return ResultModel<EnvironmentConfigurationDto>.Success(saved);
    }

    public Task<IResultModel<ProjectEnvironmentDto>> SetActiveEnvironmentAsync(
        string projectId, string environmentId, CancellationToken cancellationToken)
    {
        foreach (var (id, configuration) in _configurations.ToArray())
        {
            var existing = configuration.Environment;
            _configurations[id] = new EnvironmentConfigurationDto
            {
                Environment = CreateEnvironment(id, existing.Name, existing.BaseUrl, existing.SortOrder, id == environmentId),
                Variables = configuration.Variables
            };
        }
        return Task.FromResult<IResultModel<ProjectEnvironmentDto>>(
            ResultModel<ProjectEnvironmentDto>.Success(_configurations[environmentId].Environment));
    }

    private void Seed(string id, string name, string baseUrl, int sortOrder, bool isActive)
    {
        _configurations[id] = new EnvironmentConfigurationDto
        {
            Environment = CreateEnvironment(id, name, baseUrl, sortOrder, isActive),
            Variables =
            [
                new EnvironmentVariableDto { EnvironmentId = id, EnvironmentName = name, Key = "access_token", Value = $"demo-{id}-token" },
                new EnvironmentVariableDto { EnvironmentId = id, EnvironmentName = name, Key = "tenant_id", Value = $"demo-{id}" },
                new EnvironmentVariableDto { EnvironmentId = id, EnvironmentName = name, Key = "debug_trace", Value = "true", IsEnabled = false }
            ]
        };
    }

    private static ProjectEnvironmentDto CreateEnvironment(string id, string name, string baseUrl, int sortOrder, bool isActive) => new()
    {
        Id = id,
        ProjectId = ProjectId,
        Name = name,
        BaseUrl = baseUrl,
        SortOrder = sortOrder,
        IsActive = isActive
    };

    public Task<IResultModel<ProjectEnvironmentDto>> SaveEnvironmentAsync(ProjectEnvironmentDto environment, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<ProjectEnvironmentDto?> ApplyImportedBaseUrlAsync(string projectId, string baseUrl, CancellationToken cancellationToken) => throw new NotSupportedException();
    public async Task<IResultModel<bool>> DeleteEnvironmentAsync(string projectId, string environmentId, CancellationToken cancellationToken)
    {
        if (_configurations.Count <= 1 || !_configurations.Remove(environmentId, out var removed))
            return ResultModel<bool>.Failure("当前环境无法删除。");

        if (removed.Environment.IsActive)
        {
            var next = _configurations.Values.OrderBy(item => item.Environment.SortOrder).First();
            await SetActiveEnvironmentAsync(projectId, next.Environment.Id, cancellationToken);
        }

        return ResultModel<bool>.Success(true);
    }
    public Task<IReadOnlyList<EnvironmentVariableDto>> GetVariablesAsync(string environmentId, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<IResultModel<EnvironmentVariableDto>> SaveVariableAsync(EnvironmentVariableDto variable, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<IResultModel<IReadOnlyList<EnvironmentVariableDto>>> SaveVariablesAsync(ProjectEnvironmentDto environment, IReadOnlyList<EnvironmentVariableDto> variables, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<IResultModel<bool>> DeleteVariableAsync(string id, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<IReadOnlyDictionary<string, string>> GetActiveDictionaryAsync(string environmentId, CancellationToken cancellationToken) => throw new NotSupportedException();
}
