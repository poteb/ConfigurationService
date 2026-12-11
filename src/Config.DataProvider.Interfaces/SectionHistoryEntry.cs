using pote.Config.DbModel;

namespace pote.Config.DataProvider.Interfaces;

/// <summary>
/// One section in one header history snapshot (<c>ConfigurationHeaderHistory</c>), with the author of that
/// snapshot state.
/// </summary>
public class SectionHistoryEntry
{
    /// <summary>The section state, with decrypted JSON.</summary>
    public Configuration Section { get; set; } = new();

    /// <summary>The author of the header state that holds this section state; <c>null</c> when none is stored.</summary>
    public string? UpdatedBy { get; set; }

    /// <summary>The token name of an agent save; <c>null</c> for a human save.</summary>
    public string? UpdatedByToken { get; set; }

    /// <summary>The change note of the save that wrote that state; <c>null</c> when none.</summary>
    public string? ChangeNote { get; set; }
}
