using pote.Config.DbModel;

namespace pote.Config.DataProvider.Interfaces;

/// <summary>
/// One row of <c>ConfigurationHeaderHistory</c>: the state of a header before a save.
/// </summary>
public class HeaderHistoryEntry
{
    /// <summary>The history row id (<c>ConfigurationHeaderHistory.Id</c>); 0 where the provider has no row id.</summary>
    public int Id { get; set; }

    /// <summary>When this state was replaced (the time of the save that wrote the snapshot).</summary>
    public DateTime CreatedUtc { get; set; }

    /// <summary>The header state, with decrypted sections.</summary>
    public ConfigurationHeader Header { get; set; } = new();
}
