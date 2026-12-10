using ApixPress.App.Models.DTOs;
using Azrng.Core.Results;

namespace ApixPress.App.Services.Interfaces;

public interface IEnvironmentVariableService
{
    Task<IReadOnlyList<ProjectEnvironmentDto>> GetEnvironmentsAsync(string projectId, CancellationToken cancellationToken);

    Task<IResultModel<ProjectEnvironmentDto>> SaveEnvironmentAsync(ProjectEnvironmentDto environment, CancellationToken cancellationToken);

    /// <summary>将环境与其全部变量作为一个整体保存。</summary>
    Task<IResultModel<EnvironmentConfigurationDto>> SaveConfigurationAsync(ProjectEnvironmentDto environment, IReadOnlyList<EnvironmentVariableDto> variables, CancellationToken cancellationToken);

    Task<IResultModel<ProjectEnvironmentDto>> SetActiveEnvironmentAsync(string projectId, string environmentId, CancellationToken cancellationToken);

    Task<ProjectEnvironmentDto?> ApplyImportedBaseUrlAsync(string projectId, string baseUrl, CancellationToken cancellationToken);

    Task<IResultModel<bool>> DeleteEnvironmentAsync(string projectId, string environmentId, CancellationToken cancellationToken);

    Task<IReadOnlyList<EnvironmentVariableDto>> GetVariablesAsync(string environmentId, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<string, IReadOnlyList<EnvironmentVariableDto>>> GetVariablesByEnvironmentIdsAsync(
        IEnumerable<string> environmentIds,
        CancellationToken cancellationToken);

    Task<IResultModel<EnvironmentVariableDto>> SaveVariableAsync(EnvironmentVariableDto variable, CancellationToken cancellationToken);

    Task<IResultModel<IReadOnlyList<EnvironmentVariableDto>>> SaveVariablesAsync(
        ProjectEnvironmentDto environment,
        IReadOnlyList<EnvironmentVariableDto> variables,
        CancellationToken cancellationToken);

    Task<IResultModel<bool>> DeleteVariableAsync(string id, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<string, string>> GetActiveDictionaryAsync(string environmentId, CancellationToken cancellationToken);
}
