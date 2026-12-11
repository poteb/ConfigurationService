using Newtonsoft.Json.Linq;
using pote.Config.DataProvider.Interfaces;

namespace pote.Config.Admin.Api.Changes;

/// <summary>
/// The result of <see cref="AffectedSetCalculator.Calculate"/> (spec: Computing the affected set, New-problem rule).
/// In <see cref="CalculatorMode.Agent"/> it holds no decrypted content: outputs, diffs and problems use the display
/// placeholder <c>&lt;encrypted: Header#path&gt;</c>, and encrypted candidates have no outputs at all.
/// </summary>
public sealed class AffectedSetResult
{
    public AffectedSetResult(CalculatorMode mode, string changedHeaderId, IReadOnlyList<AffectedCandidate> candidates,
        IReadOnlyList<AffectedPair> pairs, IReadOnlyList<AffectedEnvironment> affectedEnvironments, bool storedOnly,
        string fingerprint, DatabaseStamp stamp)
    {
        Mode = mode;
        ChangedHeaderId = changedHeaderId;
        Candidates = candidates;
        Pairs = pairs;
        AffectedEnvironments = affectedEnvironments;
        StoredOnly = storedOnly;
        Fingerprint = fingerprint;
        Stamp = stamp;
    }

    public CalculatorMode Mode { get; }

    /// <summary>The id of the changed header (the proposed header's id).</summary>
    public string ChangedHeaderId { get; }

    /// <summary>The changed header and every live header that references its old or new name (transitively), sorted by id.</summary>
    public IReadOnlyList<AffectedCandidate> Candidates { get; }

    /// <summary>Every (header, name, application, environment) pair of the candidates, sorted by header id, application id, environment id, name.</summary>
    public IReadOnlyList<AffectedPair> Pairs { get; }

    /// <summary>The environments of the affected pairs, by id (names are not unique), sorted by name, then id.</summary>
    public IReadOnlyList<AffectedEnvironment> AffectedEnvironments { get; }

    public IReadOnlyList<string> AffectedEnvironmentIds => AffectedEnvironments.Select(e => e.Id).ToList();

    /// <summary>No pair is affected, but the proposal differs from the current header ("stored change, no resolved output changes").</summary>
    public bool StoredOnly { get; }

    /// <summary>
    /// Agent mode: the names of the encrypted candidates, other than the changed header, that reference the changed
    /// header's old name directly. They are not resolved, so a rename or a removed pair of the changed header could
    /// break them unseen (spec: New-problem rule, referencing headers are never exempt).
    /// </summary>
    public IReadOnlyList<string> EncryptedReferencers =>
        Candidates.Where(c => c.Encrypted && !c.IsChangedHeader && c.ReferencesChangedDirectly).Select(c => c.Name).ToList();

    /// <summary>The change renames the changed header (ordinal ignore-case).</summary>
    public bool RenamesChangedHeader =>
        Candidates.Any(c => c.IsChangedHeader && c.NameBefore != null && !string.Equals(c.NameBefore, c.NameAfter, StringComparison.OrdinalIgnoreCase));

    /// <summary>The change removes a pair of the changed header (a pair that exists only before).</summary>
    public bool RemovesChangedHeaderPair =>
        Pairs.Any(p => string.Equals(p.HeaderId, ChangedHeaderId, StringComparison.Ordinal) && p.InBefore && !p.InAfter);

    /// <summary>A pair has a problem after the change that it did not have before (the change must be refused).</summary>
    public bool HasNewProblems => Pairs.Any(p => p.NewProblems.Count > 0);

    /// <summary>SHA-256 (lower-case hex) over the canonical evaluation and the <see cref="Stamp"/>; no nonce, ids of changes or times.</summary>
    public string Fingerprint { get; }

    /// <summary>The database stamp of the snapshot the evaluation ran on.</summary>
    public DatabaseStamp Stamp { get; }
}

/// <summary>
/// A candidate header. <see cref="NameBefore"/> is <c>null</c> for a create. <see cref="ReferencesChangedDirectly"/>:
/// before the change, the header references the changed header's old name directly.
/// </summary>
public sealed record AffectedCandidate(string HeaderId, string? NameBefore, string NameAfter, bool IsChangedHeader, bool Encrypted,
    bool ReferencesChangedDirectly)
{
    /// <summary>The name to show: the name after the change.</summary>
    public string Name => NameAfter;
}

/// <summary>An environment with an affected pair.</summary>
public sealed record AffectedEnvironment(string Id, string Name, bool AgentsMayWrite);

/// <summary>
/// One (header, name, application, environment) pair, resolved before and after the change. A pair that exists only
/// before (removed coverage, the old name of a rename) has <see cref="InAfter"/> <c>false</c> and one <c>removed</c>
/// diff entry for <c>$</c>; a pair that exists only after has one <c>added</c> entry.
/// </summary>
public sealed class AffectedPair
{
    public required string HeaderId { get; init; }

    /// <summary>The header name of the pair (the old name for a pair that exists only before).</summary>
    public required string HeaderName { get; init; }

    public required string ApplicationId { get; init; }
    public required string ApplicationName { get; init; }
    public required string EnvironmentId { get; init; }
    public required string EnvironmentName { get; init; }

    /// <summary>The header has an active section for the pair before the change.</summary>
    public required bool InBefore { get; init; }

    /// <summary>The header has an active section for the pair after the change.</summary>
    public required bool InAfter { get; init; }

    /// <summary>Agent mode: the header is encrypted; not resolved, always affected, no outputs, no diff.</summary>
    public required bool Encrypted { get; init; }

    /// <summary>The pair's environment is affected by the change.</summary>
    public required bool Affected { get; init; }

    /// <summary>The compared output before the change (display form; <c>null</c> when the pair does not exist before, is encrypted, or did not resolve).</summary>
    public JObject? Before { get; init; }

    /// <summary>The compared output after the change (as <see cref="Before"/>).</summary>
    public JObject? After { get; init; }

    public required IReadOnlyList<string> BeforeProblems { get; init; }
    public required IReadOnlyList<string> AfterProblems { get; init; }

    /// <summary>After-problems minus before-problems (multiset), less the removed-pair exemption of the changed header.</summary>
    public required IReadOnlyList<string> NewProblems { get; init; }

    public required IReadOnlyList<JsonPathDiffEntry> Diff { get; init; }
}
