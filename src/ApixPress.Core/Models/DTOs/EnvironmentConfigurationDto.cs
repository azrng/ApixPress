namespace ApixPress.App.Models.DTOs;

public sealed class EnvironmentConfigurationDto
{
    public required ProjectEnvironmentDto Environment { get; init; }

    public required IReadOnlyList<EnvironmentVariableDto> Variables { get; init; }
}
