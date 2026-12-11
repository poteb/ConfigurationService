using Microsoft.Extensions.Caching.Memory;
using pote.Config.Admin.Api.Services;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;

namespace pote.Config.Admin.Api.Changes;

/// <summary>What to preview: the kind, its input and the version the header must have (<c>null</c> for a create).</summary>
/// <param name="HeaderId">Revert: the header (resolved by the caller). Change: <c>null</c> (the input names the target).</param>
/// <param name="HistoryId">Revert only.</param>
public sealed record ProposalRequest(ProposedChangeKind Kind, ChangeInput? Input, string? HeaderId, int? HistoryId, int? ExpectedVersion)
{
    public static ProposalRequest Change(ChangeInput input) => new(ProposedChangeKind.Change, input, null, null, input.ExpectedVersion);
}

/// <summary>
/// Who applies a change: written to the header's author columns and the audit row. MCP: the token's user and name and
/// the caller IP from <c>AgentContext</c>, mode Agent. UI: the Session user, no token, the remote IP, mode Human.
/// </summary>
public sealed record ChangeActor(string Username, string? TokenName, string CallerIp, CalculatorMode Mode);

/// <summary>The header after a successful apply (read after the save).</summary>
public sealed record AppliedChange(string Id, string Name, int Version, DateTime UpdatedUtc);

/// <summary>The result of <see cref="ConfigurationChangeService.Apply"/>: <see cref="Applied"/> or refusals.</summary>
public sealed class ApplyResult
{
    private ApplyResult(AppliedChange? applied, IReadOnlyList<ChangeRefusal> refusals)
    {
        Applied = applied;
        Refusals = refusals;
    }

    public AppliedChange? Applied { get; }

    public IReadOnlyList<ChangeRefusal> Refusals { get; }

    public bool Succeeded => Applied != null;

    public static ApplyResult Success(AppliedChange applied) => new(applied, Array.Empty<ChangeRefusal>());

    public static ApplyResult Refused(IEnumerable<ChangeRefusal> refusals) => new(null, refusals.ToList());

    public static ApplyResult Refused(ChangeRefusal refusal) => Refused(new[] { refusal });
}

/// <summary>
/// Preview and apply of configuration changes (spec: Proposed Change, Affected-environment rule, New-problem rule,
/// Encrypted headers → Writes, Version and write serialization, Audit). Used by the MCP write tools and
/// by the UI Revert. Agent mode enforces every rule; human mode skips the environment limit, the encryption rules
/// and the truncation rule (version, fingerprint and new-problem rules apply to both).
/// <para>
/// Preview: load a snapshot, build the proposal with the kind's <see cref="IProposalRebuilder"/>, check the
/// version, run the <see cref="AffectedSetCalculator"/>, apply the environment limit and the new-problem rule, map
/// the result (grouped, capped) and, when it can be applied, store a <see cref="ProposedChange"/>.
/// </para>
/// <para>
/// Apply: consume the change, check the version, recompute everything against a fresh snapshot (the fingerprint
/// must be equal), check the rules again, then save in one transaction: under the write lock the database stamp is
/// read again before any write and must equal the snapshot's; the audit row is written in the same transaction.
/// </para>
/// </summary>
public sealed class ConfigurationChangeService
{
    public const int MaxChangeNoteLength = 200;
    public const string AuditEntityType = "Configuration";

    private readonly IAdminDataProvider _data;
    private readonly IAuditLogHandler _audit;
    private readonly ProposedChangeStore _store;
    private readonly IReadOnlyList<IProposalRebuilder> _rebuilders;
    private readonly IMemoryCache _cache;
    private readonly TimeProvider _time;
    private readonly AffectedSetCalculator _calculator = new();

    public ConfigurationChangeService(IAdminDataProvider data, IAuditLogHandler audit, ProposedChangeStore store,
        IEnumerable<IProposalRebuilder> rebuilders, IMemoryCache cache, TimeProvider time)
    {
        _data = data;
        _audit = audit;
        _store = store;
        _rebuilders = rebuilders.ToList();
        _cache = cache;
        _time = time;
    }

    /// <summary>
    /// Evaluates the request and returns the preview. Refusals are part of the result (never thrown). When it can be
    /// applied (no refusals; agent mode: not truncated) the change is stored for <paramref name="owner"/> and the
    /// result carries its id and expiry.
    /// </summary>
    public async Task<PreviewResult> Preview(ChangeOwner owner, ProposalRequest request, CalculatorMode mode, string? changeNote, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(request);

        changeNote = string.IsNullOrWhiteSpace(changeNote) ? null : changeNote.Trim();
        if (changeNote is { Length: > MaxChangeNoteLength })
            return PreviewResult.Refused(new[] { ChangeRefusal.Invalid($"changeNote must be at most {MaxChangeNoteLength} characters") });

        ConfigurationSnapshot snapshot;
        try
        {
            snapshot = await new SnapshotLoader(_data).Load(cancellationToken);
        }
        catch (SnapshotException ex)
        {
            return PreviewResult.Refused(new[] { new ChangeRefusal(ChangeRefusalCode.Unavailable, ex.Message) });
        }

        var change = new ProposedChange
        {
            Owner = owner, Kind = request.Kind, HistoryId = request.HistoryId, HeaderId = request.HeaderId, Input = request.Input,
            ExpectedVersion = request.ExpectedVersion, Mode = mode, ChangeNote = changeNote
        };

        var evaluation = await Evaluate(change, snapshot, cancellationToken);
        if (evaluation.Result == null)
            return PreviewResult.Refused(evaluation.Refusals);

        var result = evaluation.Result;
        var (changes, truncated, omitted) = PreviewChanges.From(result);
        var refusals = evaluation.Refusals.ToList();
        if (truncated && mode == CalculatorMode.Agent)
            refusals.Add(ChangeRefusal.Truncated());

        var preview = new PreviewResult
        {
            CanApply = refusals.Count == 0,
            RefusalDetails = refusals,
            AffectedEnvironments = result.AffectedEnvironments.Select(e => e.Name).ToList(),
            StoredOnly = result.StoredOnly,
            Changes = changes,
            Truncated = truncated,
            OmittedChanges = omitted
        };
        if (!preview.CanApply)
            return preview;

        var proposed = evaluation.Rebuild!.Proposed!;
        var stored = _store.Add(change with
        {
            HeaderId = proposed.Id, ProposedHeader = proposed, Fingerprint = result.Fingerprint, Stamp = result.Stamp
        });
        return new PreviewResult
        {
            ChangeId = stored.ChangeId,
            ExpiresUtc = stored.ExpiresUtc,
            CanApply = true,
            AffectedEnvironments = preview.AffectedEnvironments,
            StoredOnly = preview.StoredOnly,
            Changes = preview.Changes,
            Truncated = preview.Truncated,
            OmittedChanges = preview.OmittedChanges
        };
    }

    /// <summary>
    /// Applies a stored change (spec: Proposed Change → Apply). The change is consumed first, so it is gone whatever
    /// the outcome. The caller checks the token scope (MCP) before calling.
    /// </summary>
    public async Task<ApplyResult> Apply(ChangeOwner owner, string changeId, ChangeActor actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(actor);

        // 1. Consume.
        var change = _store.TryConsume(changeId, owner, _time.GetUtcNow().UtcDateTime);
        if (change == null || change.Mode != actor.Mode || change.HeaderId == null)
            return ApplyResult.Refused(ChangeRefusal.NotFound());

        // 3. Fast version check (step 2, the token scope, is the caller's).
        if (change.ExpectedVersion != null)
        {
            var refusal = await FastVersionCheck(change.HeaderId, change.ExpectedVersion.Value, cancellationToken);
            if (refusal != null)
                return ApplyResult.Refused(refusal);
        }

        // 4. Recompute against a fresh snapshot.
        ConfigurationSnapshot snapshot;
        try
        {
            snapshot = await new SnapshotLoader(_data).Load(cancellationToken);
        }
        catch (SnapshotException ex)
        {
            return ApplyResult.Refused(new ChangeRefusal(ChangeRefusalCode.Unavailable, ex.Message));
        }

        var evaluation = await Evaluate(change, snapshot, cancellationToken);
        if (evaluation.Result == null)
            return ApplyResult.Refused(evaluation.Refusals);
        var result = evaluation.Result;
        if (!string.Equals(result.Fingerprint, change.Fingerprint, StringComparison.Ordinal))
            return ApplyResult.Refused(ChangeRefusal.Stale());
        if (evaluation.Refusals.Count > 0)
            return ApplyResult.Refused(evaluation.Refusals);

        // 5. Save: stamp check before any write, audit row in the same transaction.
        var proposed = evaluation.Rebuild!.Proposed!;
        proposed.Configurations.ForEach(c => c.HeaderId = proposed.Id);
        var isCreate = evaluation.Rebuild.Current == null;
        var action = change.Kind == ProposedChangeKind.Revert ? "Revert" : "Insert";
        var options = new SaveOptions
        {
            Mode = isCreate ? SaveMode.ConditionalCreate : SaveMode.ConditionalUpdate,
            ExpectedVersion = change.ExpectedVersion,
            UpdatedBy = actor.Username,
            UpdatedByToken = actor.TokenName,
            ChangeNote = change.ChangeNote,
            BeforeWrite = async (connection, transaction, ct) =>
            {
                var stamp = await _data.ReadStamp(connection, transaction, ct);
                if (!stamp.Equals(result.Stamp))
                    throw new ConfigurationSaveException(ConfigurationSaveErrorKind.StampChanged);
            },
            AfterWrite = (connection, transaction, _) => _audit.AuditLogInTransaction(connection, transaction, AuditEntityType, proposed.Id,
                actor.CallerIp, actor.Username, actor.TokenName, action, change.ChangeNote ?? string.Empty)
        };

        int version;
        try
        {
            version = await _data.InsertConfiguration(proposed, cancellationToken, options);
        }
        catch (ConfigurationSaveException ex)
        {
            return ApplyResult.Refused(await SaveRefusal(ex, proposed, cancellationToken));
        }

        // 6. The dependency graph is cached by the admin UI.
        _cache.Remove(DependencyGraphService.CacheName);

        // 7. The result is what this save wrote (no read after the lock: a later writer must not show up here). The
        // conditional save set UpdateUtc to the server time it stored.
        return ApplyResult.Success(new AppliedChange(proposed.Id, proposed.Name, version, proposed.UpdateUtc));
    }

    /// <summary>
    /// Build, version check, calculator, environment limit, new problems. <see cref="Evaluation.Result"/> is
    /// <c>null</c> when it stopped before the calculator ran.
    /// </summary>
    private async Task<Evaluation> Evaluate(ProposedChange change, ConfigurationSnapshot snapshot, CancellationToken cancellationToken)
    {
        var rebuilder = _rebuilders.FirstOrDefault(r => r.Kind == change.Kind)
                        ?? throw new InvalidOperationException($"No proposal rebuilder is registered for {change.Kind}.");
        var rebuild = await rebuilder.Rebuild(change, snapshot, change.Mode, cancellationToken);
        if (rebuild.IsRefused)
            return new Evaluation(null, null, rebuild.Refusals);

        var current = rebuild.Current;
        if (current != null && change.ExpectedVersion != current.Version)
            return new Evaluation(rebuild, null, new[] { ChangeRefusal.VersionConflict(current) });

        AffectedSetResult result;
        try
        {
            result = await _calculator.Calculate(snapshot, current, rebuild.Proposed!, change.Mode, cancellationToken);
        }
        catch (ChangeTooLargeException ex)
        {
            return new Evaluation(rebuild, null, new[] { new ChangeRefusal(ChangeRefusalCode.TooLarge, ex.Message) });
        }

        var refusals = new List<ChangeRefusal>();
        if (change.Mode == CalculatorMode.Agent)
            refusals.AddRange(result.AffectedEnvironments.Where(e => !e.AgentsMayWrite).Select(e => ChangeRefusal.EnvironmentLimit(e.Name)));
        refusals.AddRange(NewProblemRefusals(result));
        return new Evaluation(rebuild, result, refusals);
    }

    /// <summary>
    /// One refusal per configuration and problem, listing its pairs: "new problem in 'X' for Billing × test: …".
    /// Agent mode, in addition: an encrypted header is not resolved, so its problems are unknown; when it references
    /// the changed header directly, a rename or a removed pair of the changed header is refused (one refusal per
    /// encrypted header, without content).
    /// </summary>
    private static IEnumerable<ChangeRefusal> NewProblemRefusals(AffectedSetResult result)
    {
        var refusals = result.Pairs
            .SelectMany(p => p.NewProblems.Distinct(StringComparer.Ordinal).Select(problem => (p.HeaderName, Problem: problem, Pair: $"{p.ApplicationName} × {p.EnvironmentName}")))
            .GroupBy(x => (x.HeaderName, x.Problem))
            .Select(g => new ChangeRefusal(ChangeRefusalCode.NewProblem,
                $"new problem in '{g.Key.HeaderName}' for {string.Join(", ", g.Select(x => x.Pair))}: {g.Key.Problem}"))
            .ToList();

        if (result.Mode == CalculatorMode.Agent && (result.RenamesChangedHeader || result.RemovesChangedHeaderPair))
            refusals.AddRange(result.EncryptedReferencers.Select(name => new ChangeRefusal(ChangeRefusalCode.NewProblem,
                $"encrypted configuration '{name}' references this configuration; a rename or a removed scope could break it, and agents cannot check encrypted content; use the admin UI")));

        return refusals;
    }

    private async Task<ChangeRefusal?> FastVersionCheck(string headerId, int expectedVersion, CancellationToken cancellationToken)
    {
        var stamp = await _data.ReadStamp(cancellationToken);
        var version = stamp.Headers.Where(h => string.Equals(h.HeaderId, headerId, StringComparison.OrdinalIgnoreCase)).Select(h => (int?)h.Version).FirstOrDefault();
        if (version == null)
            return ChangeRefusal.Invalid(ChangeRefusal.ConfigurationNotFoundMessage);
        if (version == expectedVersion)
            return null;
        return await VersionConflict(headerId, cancellationToken);
    }

    private async Task<ChangeRefusal> VersionConflict(string headerId, CancellationToken cancellationToken)
    {
        try
        {
            return ChangeRefusal.VersionConflict(await _data.GetConfiguration(headerId, cancellationToken, includeHistory: false));
        }
        catch (KeyNotFoundException)
        {
            return ChangeRefusal.Invalid(ChangeRefusal.ConfigurationNotFoundMessage);
        }
    }

    private async Task<ChangeRefusal> SaveRefusal(ConfigurationSaveException ex, ConfigurationHeader proposed, CancellationToken cancellationToken) => ex.Kind switch
    {
        ConfigurationSaveErrorKind.VersionConflict => await VersionConflict(proposed.Id, cancellationToken),
        ConfigurationSaveErrorKind.NameTaken => ChangeRefusal.NameTaken(proposed.Name),
        ConfigurationSaveErrorKind.SectionNotInHeader => ChangeRefusal.Invalid("a section id belongs to another configuration; preview again"),
        ConfigurationSaveErrorKind.HeaderNotFound => ChangeRefusal.Invalid(ChangeRefusal.ConfigurationNotFoundMessage),
        ConfigurationSaveErrorKind.StampChanged => ChangeRefusal.Stale(),
        _ => ChangeRefusal.Stale()
    };

    private sealed record Evaluation(RebuildResult? Rebuild, AffectedSetResult? Result, IReadOnlyList<ChangeRefusal> Refusals);
}
