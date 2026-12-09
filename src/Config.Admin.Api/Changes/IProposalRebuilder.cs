using pote.Config.DbModel;

namespace pote.Config.Admin.Api.Changes;

/// <summary>
/// Builds the proposed header of a <see cref="ProposedChange"/> against a snapshot and runs the database-dependent
/// checks of its <see cref="Kind"/> (spec: Proposed Change → Apply, step 4). <see cref="ConfigurationChangeService"/>
/// calls it for the preview (<see cref="ProposedChange.ProposedHeader"/> is <c>null</c>) and again at apply against a
/// fresh snapshot (it is set: reuse its ids, so an unchanged database gives the same evaluation). One implementation
/// per kind: <see cref="ChangeProposalRebuilder"/> (this task), the Revert rebuilder (task 09).
/// </summary>
public interface IProposalRebuilder
{
    ProposedChangeKind Kind { get; }

    Task<RebuildResult> Rebuild(ProposedChange change, ConfigurationSnapshot snapshot, CalculatorMode mode, CancellationToken cancellationToken);
}

/// <summary>
/// The outcome of a build: either refusals, or the current header (a live header of the snapshot; <c>null</c> for a
/// create) and the proposed header (new objects, safe to save: a save encrypts them in place).
/// </summary>
public sealed class RebuildResult
{
    private RebuildResult(ConfigurationHeader? current, ConfigurationHeader? proposed, IReadOnlyList<ChangeRefusal> refusals)
    {
        Current = current;
        Proposed = proposed;
        Refusals = refusals;
    }

    public ConfigurationHeader? Current { get; }

    public ConfigurationHeader? Proposed { get; }

    public IReadOnlyList<ChangeRefusal> Refusals { get; }

    public bool IsRefused => Refusals.Count > 0;

    public static RebuildResult Success(ConfigurationHeader? current, ConfigurationHeader proposed) =>
        new(current, proposed, Array.Empty<ChangeRefusal>());

    public static RebuildResult Refused(IEnumerable<ChangeRefusal> refusals)
    {
        var list = refusals.ToList();
        if (list.Count == 0)
            throw new ArgumentException("A refused build needs at least one refusal.", nameof(refusals));
        return new RebuildResult(null, null, list);
    }

    public static RebuildResult Refused(ChangeRefusal refusal) => Refused(new[] { refusal });
}

/// <summary>The <see cref="ProposedChangeKind.Change"/> rebuilder: <see cref="ProposalBuilder"/> over the change's input.</summary>
public sealed class ChangeProposalRebuilder : IProposalRebuilder
{
    private readonly ProposalBuilder _builder;
    private readonly TimeProvider _time;

    public ChangeProposalRebuilder(TimeProvider time)
    {
        _builder = new ProposalBuilder();
        _time = time;
    }

    public ProposedChangeKind Kind => ProposedChangeKind.Change;

    public Task<RebuildResult> Rebuild(ProposedChange change, ConfigurationSnapshot snapshot, CalculatorMode mode, CancellationToken cancellationToken)
    {
        if (change.Kind != ProposedChangeKind.Change || change.Input == null)
            throw new ArgumentException("A Change rebuild needs a Change with its input.", nameof(change));

        var ids = change.ProposedHeader == null ? null : ProposalIds.From(change.Input, change.ProposedHeader);
        return Task.FromResult(_builder.Build(change.Input, snapshot, mode, ids, _time.GetUtcNow().UtcDateTime));
    }
}
