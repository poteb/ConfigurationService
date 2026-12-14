namespace pote.Config.Admin.Api.Model;

/// <summary>A section history entry: the section state plus the author of the header state that holds it.</summary>
public class ConfigurationHistoryEntry : Configuration
{
    /// <summary>Display form: <c>user</c>, <c>user (token: name)</c> for an agent save, or <c>unknown</c> when no author is stored.</summary>
    public string UpdatedBy { get; set; } = string.Empty;

    /// <summary>The change note of the save that wrote this state; <c>null</c> when none.</summary>
    public string? ChangeNote { get; set; }
}
