namespace pote.Config.Admin.Api.Model;

public class Environment : IIdentity
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    /// <summary>"Agents may write". Read-only here: the upsert ignores it; only <c>PUT Environments/{id}/agents-may-write</c> (Admin) changes it.</summary>
    public bool AgentsMayWrite { get; set; }
    /// <summary>Display color group, one of <see cref="EnvironmentColorGroups.All"/>. Read-only here: the upsert ignores it; <c>PUT Environments/{id}/color-group</c> changes it.</summary>
    public string ColorGroup { get; set; } = EnvironmentColorGroups.None;
}