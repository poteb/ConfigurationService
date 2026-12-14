using pote.Config.Admin.Api.Mcp;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;

namespace pote.Config.Admin.Api.Changes;

/// <summary>
/// Builds the proposed header of a Revert: a whole header back to one of its history entries (spec: Revert, Encrypted
/// headers → Writes). Pure: it changes nothing in the snapshot or the entry.
/// <list type="bullet">
/// <item>The header must be live and the entry must be one of its entries, else <see cref="ChangeRefusalCode.NotFound"/>.</item>
/// <item>Agent mode: an encrypted current header or entry (header flag or a non-deleted section flag) and
/// <c>EncryptAllJson</c> are refused. Human mode allows both.</item>
/// <item>A restored name that differs from the current name (case-insensitive) must not be the name of another live
/// header.</item>
/// </list>
/// The proposal: the entry's name and its non-deleted sections (JSON, applications, environments, active flags) with
/// the entry's section ids, then every section that is live now but not in the entry with <c>Deleted = true</c>. The
/// header's id, active flag, creation time and version are the current ones. Encryption flags: human mode never lowers
/// encryption (header = current OR entry; a section = that header flag OR the entry's section flag OR the current flag
/// of the section with the same id), agent mode never sets them. Applications and environments that no longer exist are dropped; a
/// section left without any is kept (it matches nothing). <see cref="ProposalBuilder"/>'s input rules (JSON object, at
/// least one application and environment, live section ids) do not apply: a restored state was valid when it was saved.
/// </summary>
public sealed class RevertBuilder
{
    public const string EntryNotFoundMessage = "history entry not found for this configuration";

    /// <summary>
    /// The change note of a Revert: <c>Revert to &lt;historyId&gt; (&lt;savedUtc:u&gt;)</c>, the time the entry's state was
    /// saved (<see cref="HeaderHistoryEntry.SavedUtc"/>). A state with no known save time:
    /// <c>Revert to &lt;historyId&gt; (before &lt;replacedUtc:u&gt;)</c>.
    /// </summary>
    public static string ChangeNote(HeaderHistoryEntry entry) => entry.SavedUtc is { } saved
        ? $"Revert to {entry.Id} ({saved:u})"
        : $"Revert to {entry.Id} (before {AsUtc(entry.CreatedUtc):u})";

    /// <summary>The provider returns times without a kind; they are UTC.</summary>
    public static DateTime AsUtc(DateTime value) => value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    /// <param name="snapshot">The current state; the current header is its live header <paramref name="headerId"/>.</param>
    /// <param name="headerId">The header to revert.</param>
    /// <param name="entry">The history entry (<c>null</c>: not found, or not an entry of this header).</param>
    /// <param name="mode">Agent or human rules.</param>
    public RebuildResult Build(ConfigurationSnapshot snapshot, string headerId, HeaderHistoryEntry? entry, CalculatorMode mode)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var current = snapshot.FindHeader(headerId);
        if (current == null)
            return RebuildResult.Refused(new ChangeRefusal(ChangeRefusalCode.NotFound, ChangeRefusal.ConfigurationNotFoundMessage));
        if (entry == null || !string.Equals(entry.Header.Id, current.Id, StringComparison.OrdinalIgnoreCase))
            return RebuildResult.Refused(new ChangeRefusal(ChangeRefusalCode.NotFound, EntryNotFoundMessage));

        var state = entry.Header;
        var refusals = new List<ChangeRefusal>();
        if (mode == CalculatorMode.Agent)
        {
            if (AgentReadService.IsEncrypted(current))
                refusals.Add(ChangeRefusal.Encrypted(current.Name));
            if (AgentReadService.IsEncrypted(state))
                refusals.Add(new ChangeRefusal(ChangeRefusalCode.Encrypted,
                    $"history entry {entry.Id} of '{current.Name}' is encrypted; agents cannot restore encrypted content, use the admin UI"));
            if (snapshot.EncryptAllJson)
                refusals.Add(ChangeRefusal.EncryptAllJson());
        }

        // Only a restored name that differs from the current one is a rename and needs a free name (as the save checks).
        if (!string.Equals(state.Name, current.Name, StringComparison.OrdinalIgnoreCase)
            && snapshot.Headers.Any(h => HeaderLookup.NameEquals(h.Name, state.Name) && !string.Equals(h.Id, current.Id, StringComparison.OrdinalIgnoreCase)))
            refusals.Add(ChangeRefusal.NameTaken(state.Name));

        if (refusals.Count > 0)
            return RebuildResult.Refused(refusals);

        // Human mode never lowers encryption (the restored content does not include encryption flags): header flag =
        // current OR entry; section flag = resulting header flag OR entry section OR current section with the same id.
        // Agent mode never sets them (encrypted current headers and entries are refused above).
        var keepFlags = mode == CalculatorMode.Human;
        var headerEncrypted = keepFlags && (current.IsJsonEncrypted || state.IsJsonEncrypted);
        var currentSectionEncrypted = current.Configurations.Where(c => c.IsJsonEncrypted).Select(c => c.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var header = new ConfigurationHeader
        {
            Id = current.Id,
            Name = state.Name,
            CreatedUtc = current.CreatedUtc,
            UpdateUtc = current.UpdateUtc,
            Deleted = false,
            IsActive = current.IsActive,
            IsJsonEncrypted = headerEncrypted,
            Version = current.Version,
            UpdatedBy = current.UpdatedBy,
            UpdatedByToken = current.UpdatedByToken,
            ChangeNote = current.ChangeNote
        };

        var applicationIds = snapshot.Applications.Select(a => a.Id).ToList();
        var environmentIds = snapshot.Environments.Select(e => e.Id).ToList();
        foreach (var section in state.Configurations.Where(c => !c.Deleted))
            header.Configurations.Add(new Configuration
            {
                Id = section.Id,
                HeaderId = header.Id,
                Json = section.Json,
                CreatedUtc = header.CreatedUtc,
                IsActive = section.IsActive,
                Applications = Existing(section.Applications, applicationIds),
                Environments = Existing(section.Environments, environmentIds),
                Deleted = false,
                IsJsonEncrypted = keepFlags && (headerEncrypted || section.IsJsonEncrypted || currentSectionEncrypted.Contains(section.Id))
            });

        var restored = header.Configurations.Select(c => c.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var section in current.Configurations.Where(c => !c.Deleted && !restored.Contains(c.Id)))
            header.Configurations.Add(new Configuration
            {
                Id = section.Id,
                HeaderId = header.Id,
                Json = section.Json,
                CreatedUtc = header.CreatedUtc,
                IsActive = section.IsActive,
                Applications = section.Applications.ToList(),
                Environments = section.Environments.ToList(),
                Deleted = true,
                IsJsonEncrypted = section.IsJsonEncrypted
            });

        return RebuildResult.Success(current, header);
    }

    /// <summary>The ids that still exist (as the snapshot spells them), distinct, in the entry's order.</summary>
    private static List<string> Existing(IEnumerable<string> ids, List<string> known)
    {
        var result = new List<string>();
        foreach (var id in ids)
        {
            var match = known.FirstOrDefault(k => string.Equals(k, id, StringComparison.OrdinalIgnoreCase));
            if (match != null && !result.Contains(match, StringComparer.OrdinalIgnoreCase))
                result.Add(match);
        }
        return result;
    }
}

/// <summary>
/// The <see cref="ProposedChangeKind.Revert"/> rebuilder: loads the history entry by the change's header id and
/// <see cref="ProposedChange.HistoryId"/> (at the preview and again at apply) and runs <see cref="RevertBuilder"/>. A
/// revert makes no new ids, so the rebuild at apply needs nothing from the preview's proposal.
/// </summary>
public sealed class RevertProposalRebuilder : IProposalRebuilder
{
    private readonly IAdminDataProvider _data;
    private readonly RevertBuilder _builder = new();

    public RevertProposalRebuilder(IAdminDataProvider data)
    {
        _data = data;
    }

    public ProposedChangeKind Kind => ProposedChangeKind.Revert;

    public async Task<RebuildResult> Rebuild(ProposedChange change, ConfigurationSnapshot snapshot, CalculatorMode mode, CancellationToken cancellationToken)
    {
        if (change.Kind != ProposedChangeKind.Revert || string.IsNullOrWhiteSpace(change.HeaderId) || change.HistoryId == null)
            throw new ArgumentException("A Revert rebuild needs a Revert with its header id and history id.", nameof(change));

        var entry = await _data.GetHeaderHistoryEntry(change.HeaderId, change.HistoryId.Value, cancellationToken);
        return _builder.Build(snapshot, change.HeaderId, entry, mode);
    }
}
