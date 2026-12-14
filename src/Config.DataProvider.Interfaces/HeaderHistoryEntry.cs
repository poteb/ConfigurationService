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

    /// <summary>
    /// When this state was saved (UTC): the state's own <see cref="ConfigurationHeader.UpdateUtc"/>, so the time, the
    /// author and the change note of the state describe one save. <c>null</c> when the state has no recorded author: it
    /// was saved before saves recorded the author and stamped <c>UpdateUtc</c> with server time, so its
    /// <c>UpdateUtc</c> is whatever the client sent and is not the save time.
    /// </summary>
    public DateTime? SavedUtc => string.IsNullOrEmpty(Header.UpdatedBy)
        ? null
        : Header.UpdateUtc.Kind == DateTimeKind.Utc ? Header.UpdateUtc : DateTime.SpecifyKind(Header.UpdateUtc, DateTimeKind.Utc);
}
