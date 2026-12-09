using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;

namespace pote.Config.Admin.Api.Changes;

/// <summary>Who may apply a <see cref="ProposedChange"/>.</summary>
public enum OwnerKind
{
    /// <summary>A Personal Access Token (MCP): id = token row id, generation = its credential generation.</summary>
    Token,

    /// <summary>A Session user (UI Revert): id = user id, no generation (any Session of the user).</summary>
    User
}

/// <summary>
/// The owner of a <see cref="ProposedChange"/> (spec: Proposed Change → Store). All three fields must match to apply:
/// a token regenerated after the preview has another <see cref="Generation"/>, so its new value cannot apply it.
/// </summary>
public sealed record ChangeOwner(OwnerKind Kind, string Id, string? Generation)
{
    public static ChangeOwner Token(Guid tokenId, string generation) => new(OwnerKind.Token, tokenId.ToString(), generation);

    public static ChangeOwner User(Guid userId) => new(OwnerKind.User, userId.ToString(), null);
}

/// <summary>What a <see cref="ProposedChange"/> does; picks the <see cref="IProposalRebuilder"/>.</summary>
public enum ProposedChangeKind
{
    /// <summary>A create or update from <c>preview_change</c> (<see cref="ProposalBuilder"/>).</summary>
    Change,

    /// <summary>A header back to one of its history entries (task 09).</summary>
    Revert
}

/// <summary>
/// A previewed change that can be applied once (spec: Proposed Change). Held in memory by
/// <see cref="ProposedChangeStore"/>. While a preview runs, <see cref="ProposedHeader"/> is <c>null</c>; once stored it
/// holds the proposal the fingerprint was computed on, whose header id, new section ids and creation time a rebuild
/// at apply reuses (so the evaluation, and with it the fingerprint, can be equal). <see cref="ProposedHeader"/> is
/// never passed to a save: the save encrypts the header object it gets, so apply saves a freshly rebuilt header.
/// </summary>
public sealed record ProposedChange
{
    /// <summary>Random 128-bit id (lower-case hex); set by <see cref="ProposedChangeStore.Add"/>.</summary>
    public string ChangeId { get; init; } = string.Empty;

    public required ChangeOwner Owner { get; init; }

    public required ProposedChangeKind Kind { get; init; }

    /// <summary>Revert only: the history entry (<c>ConfigurationHeaderHistory.Id</c>).</summary>
    public int? HistoryId { get; init; }

    /// <summary>
    /// The changed header's id: for a Revert set by the caller; for a Change set once the preview has built the
    /// proposal (for a create, the new header's id). <c>null</c> while a Change preview runs.
    /// </summary>
    public string? HeaderId { get; init; }

    /// <summary>Change only: the agent's input, rebuilt at apply against the current database.</summary>
    public ChangeInput? Input { get; init; }

    /// <summary>The proposal of the preview (see the class remarks); <c>null</c> while the preview runs.</summary>
    public ConfigurationHeader? ProposedHeader { get; init; }

    /// <summary>The version the header must still have; <c>null</c> for a create.</summary>
    public int? ExpectedVersion { get; init; }

    /// <summary><see cref="AffectedSetResult.Fingerprint"/> of the preview.</summary>
    public string Fingerprint { get; init; } = string.Empty;

    /// <summary>The database stamp the preview was computed on.</summary>
    public DatabaseStamp? Stamp { get; init; }

    public required CalculatorMode Mode { get; init; }

    /// <summary>Written to <c>ConfigurationHeaders.ChangeNote</c> and the audit content.</summary>
    public string? ChangeNote { get; init; }

    public DateTime CreatedUtc { get; init; }

    public DateTime ExpiresUtc { get; init; }
}
