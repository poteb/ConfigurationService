namespace pote.Config.Admin.Api.Model;

/// <summary>The color groups an environment can have. Display only: the group never affects resolution.</summary>
public static class EnvironmentColorGroups
{
    public const string None = "None";
    public const string Development = "Development";
    public const string Test = "Test";
    public const string Staging = "Staging";
    public const string Production = "Production";

    public static readonly IReadOnlyList<string> All = [None, Development, Test, Staging, Production];

    /// <summary>Exact match, case included.</summary>
    public static bool IsValid(string? value) => value != null && All.Contains(value);
}
