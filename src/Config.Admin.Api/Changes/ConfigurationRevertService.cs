using pote.Config.Admin.Api.Mcp;
using pote.Config.Admin.Api.Model.RequestResponse;
using pote.Config.DataProvider.Interfaces;

namespace pote.Config.Admin.Api.Changes;

/// <summary>
/// Revert of a whole header to one of its history entries (spec: Revert): the revision list of the admin UI and the
/// preview and apply that the UI endpoints (human mode, owner = the Session user) and <c>preview_revert</c> (agent
/// mode, owner = the token) share. A Revert is a forward change: it is previewed and applied through
/// <see cref="ConfigurationChangeService"/> like any other change and never rewrites history.
/// </summary>
public interface IConfigurationRevertService
{
    /// <summary>The current state and one page of history entries (newest first); <c>null</c> when no live header has the id.</summary>
    Task<ConfigurationRevisionsResponse?> GetRevisions(string headerId, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>
    /// Previews the revert of <paramref name="headerId"/> to history entry <paramref name="historyId"/>, with the change
    /// note of <see cref="RevertBuilder.ChangeNote"/> (<c>Revert to &lt;historyId&gt; (&lt;savedUtc&gt;)</c>). Refusals are
    /// part of the result; a missing header or entry is a <see cref="ChangeRefusalCode.NotFound"/> refusal.
    /// </summary>
    Task<PreviewResult> Preview(ChangeOwner owner, string headerId, int historyId, int expectedVersion, CalculatorMode mode, CancellationToken cancellationToken);

    /// <summary>Applies a previewed revert (<see cref="ConfigurationChangeService.Apply"/>).</summary>
    Task<ApplyResult> Apply(ChangeOwner owner, string changeId, ChangeActor actor, CancellationToken cancellationToken);
}

/// <inheritdoc />
public sealed class ConfigurationRevertService : IConfigurationRevertService
{
    private readonly IAdminDataProvider _data;
    private readonly ConfigurationChangeService _changes;

    public ConfigurationRevertService(IAdminDataProvider data, ConfigurationChangeService changes)
    {
        _data = data;
        _changes = changes;
    }

    public async Task<ConfigurationRevisionsResponse?> GetRevisions(string headerId, int page, int pageSize, CancellationToken cancellationToken)
    {
        DbModel.ConfigurationHeader current;
        try
        {
            current = await _data.GetConfiguration(headerId, cancellationToken, includeHistory: false);
        }
        catch (KeyNotFoundException)
        {
            return null;
        }
        if (current.Deleted)
            return null;

        var entries = await _data.GetHeaderHistory(current.Id, page, pageSize, cancellationToken);
        return new ConfigurationRevisionsResponse
        {
            Current = new RevisionCurrent
            {
                Version = current.Version,
                UpdatedUtc = RevertBuilder.AsUtc(current.UpdateUtc),
                UpdatedBy = AgentReadService.UpdatedByDisplay(current.UpdatedBy, current.UpdatedByToken),
                ChangeNote = current.ChangeNote
            },
            Entries = entries.Select(e => new RevisionEntry
            {
                HistoryId = e.Id,
                SavedUtc = e.SavedUtc,
                ReplacedUtc = RevertBuilder.AsUtc(e.CreatedUtc),
                UpdatedBy = AgentReadService.UpdatedByDisplay(e.Header.UpdatedBy, e.Header.UpdatedByToken),
                ChangeNote = e.Header.ChangeNote
            }).ToList()
        };
    }

    public async Task<PreviewResult> Preview(ChangeOwner owner, string headerId, int historyId, int expectedVersion, CalculatorMode mode,
        CancellationToken cancellationToken)
    {
        // The note needs the entry's time; a missing entry is refused by the Revert rebuilder (it loads the entry itself,
        // again at apply).
        var entry = await _data.GetHeaderHistoryEntry(headerId, historyId, cancellationToken);
        var note = entry == null ? null : RevertBuilder.ChangeNote(entry);
        var request = new ProposalRequest(ProposedChangeKind.Revert, Input: null, HeaderId: headerId, HistoryId: historyId, ExpectedVersion: expectedVersion);
        return await _changes.Preview(owner, request, mode, note, cancellationToken);
    }

    public Task<ApplyResult> Apply(ChangeOwner owner, string changeId, ChangeActor actor, CancellationToken cancellationToken) =>
        _changes.Apply(owner, changeId, actor, cancellationToken);
}
