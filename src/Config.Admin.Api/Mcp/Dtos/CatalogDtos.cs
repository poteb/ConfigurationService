namespace pote.Config.Admin.Api.Mcp.Dtos;

/// <summary>One row of <c>list_applications</c>.</summary>
public sealed record ApplicationDto(string Id, string Name);

/// <summary>One row of <c>list_environments</c>; <see cref="AgentsMayWrite"/> tells an agent where it may write.</summary>
public sealed record EnvironmentDto(string Id, string Name, bool AgentsMayWrite);
