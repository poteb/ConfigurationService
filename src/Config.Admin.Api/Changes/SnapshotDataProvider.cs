using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;
using Environment = pote.Config.DbModel.Environment;

namespace pote.Config.Admin.Api.Changes;

/// <summary>
/// An <see cref="IDataProvider"/> over a <see cref="ConfigurationSnapshot"/> for the parser (spec: Computing the
/// affected set, step 6). Optionally one header is replaced by (or, for a create, added as) a proposed header, which
/// gives the "after" state. <see cref="GetConfiguration"/> uses the selection rule of the SQL resolution query
/// (<c>DataProvider.GetConfiguration</c>): header not deleted (the header <c>IsActive</c> flag is not filtered), name
/// ordinal-ignore-case, section not deleted and active, its application <b>and</b> environment lists contain the
/// pair; newest <b>section</b> <c>CreatedUtc</c> first, as the SQL query orders (<c>c.CreatedUtc DESC</c>). A save gives
/// every section its header's <c>CreatedUtc</c>, but legacy data can hold sections with other times, so the section
/// time decides. The proposed header models the save: its sections get the header's <c>CreatedUtc</c>, so the "after"
/// state is what SQL will see once it is saved. When more than one section shares the top <c>CreatedUtc</c> the SQL
/// query picks one arbitrarily: the tie is reported through the callback and the first by section id (ordinal) is
/// returned, so the result is deterministic.
/// <para>
/// The snapshot holds section JSON already decrypted, so the JSON is returned as it is and the parser must never
/// decrypt it. <see cref="CalculatorMode.Agent"/> keeps <c>IsJsonEncrypted</c> as the "encrypted content" marker
/// the parser redacts on (section flag or header flag); <see cref="CalculatorMode.Human"/> returns it as
/// <c>false</c>, so the parser does not try to decrypt plain text.
/// </para>
/// </summary>
public sealed class SnapshotDataProvider : IDataProvider
{
    private readonly ConfigurationSnapshot _snapshot;
    private readonly List<ConfigurationHeader> _headers;
    private readonly CalculatorMode _mode;
    private readonly Action<string>? _onTie;

    /// <param name="replacement">
    /// The proposed header: replaces the snapshot header with the same id, or is added when there is none (a
    /// create). Its deleted sections are ignored; its live sections are copied with the header's <c>CreatedUtc</c>, as
    /// the save writes them. <c>null</c>: the snapshot as it is.
    /// </param>
    /// <param name="onTie">Called with the asked name when more than one section shares the top <c>CreatedUtc</c>.</param>
    public SnapshotDataProvider(ConfigurationSnapshot snapshot, ConfigurationHeader? replacement, CalculatorMode mode, Action<string>? onTie = null)
    {
        _snapshot = snapshot;
        _mode = mode;
        _onTie = onTie;
        _headers = snapshot.Headers.ToList();
        if (replacement != null)
        {
            var index = _headers.FindIndex(h => string.Equals(h.Id, replacement.Id, StringComparison.OrdinalIgnoreCase));
            var live = ConfigurationSnapshot.LiveCopy(replacement);
            live.Configurations = live.Configurations.Select(section => AsSaved(section, live.CreatedUtc)).ToList();
            if (index >= 0)
                _headers[index] = live;
            else
                _headers.Add(live);
        }
    }

    /// <summary>The headers of this state (live, with non-deleted sections).</summary>
    public IReadOnlyList<ConfigurationHeader> Headers => _headers;

    public Task<Configuration> GetConfiguration(string name, string applicationId, string environment, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var matches = (
                from header in _headers
                where !header.Deleted && string.Equals(header.Name, name, StringComparison.OrdinalIgnoreCase)
                from section in header.Configurations
                where !section.Deleted && section.IsActive
                      && section.Applications.Contains(applicationId, StringComparer.OrdinalIgnoreCase)
                      && section.Environments.Contains(environment, StringComparer.OrdinalIgnoreCase)
                select (Header: header, Section: section))
            .ToList();

        if (matches.Count == 0)
            return Task.FromResult(new Configuration { Id = string.Empty });

        var newest = matches.Max(m => m.Section.CreatedUtc);
        var top = matches.Where(m => m.Section.CreatedUtc == newest)
            .OrderBy(m => m.Section.Id, StringComparer.Ordinal)
            .ToList();
        if (top.Count > 1)
            _onTie?.Invoke(name);

        var (chosenHeader, chosen) = top[0];
        return Task.FromResult(new Configuration
        {
            Id = chosen.Id,
            HeaderId = chosenHeader.Id,
            Json = chosen.Json,
            CreatedUtc = chosen.CreatedUtc,
            IsActive = chosen.IsActive,
            Deleted = false,
            Applications = chosen.Applications.ToList(),
            Environments = chosen.Environments.ToList(),
            IsJsonEncrypted = _mode == CalculatorMode.Agent && (chosen.IsJsonEncrypted || chosenHeader.IsJsonEncrypted)
        });
    }

    public Task<List<Application>> GetApplications(CancellationToken cancellationToken) =>
        Task.FromResult(_snapshot.Applications.ToList());

    public Task<Application> GetApplication(string idOrName, CancellationToken cancellationToken) =>
        Task.FromResult(_snapshot.Applications.FirstOrDefault(a => IdOrName(a.Id, a.Name, idOrName))
                        ?? throw new KeyNotFoundException($"Application not found: {idOrName}"));

    public Task<List<Environment>> GetEnvironments(CancellationToken cancellationToken) =>
        Task.FromResult(_snapshot.Environments.ToList());

    public Task<Environment> GetEnvironment(string idOrName, CancellationToken cancellationToken) =>
        Task.FromResult(_snapshot.Environments.FirstOrDefault(e => IdOrName(e.Id, e.Name, idOrName))
                        ?? throw new KeyNotFoundException($"Environment not found: {idOrName}"));

    public Task<ApiKeys> GetApiKeys(CancellationToken cancellationToken) =>
        throw new NotSupportedException("A configuration snapshot has no API keys.");

    public Task<string> GetSecretValue(string name, string applicationId, string environmentId, CancellationToken cancellationToken) =>
        throw new NotSupportedException("A configuration snapshot has no secrets.");

    /// <summary>A copy of the section with the time the save gives it (the header's <c>CreatedUtc</c>); the original is not changed.</summary>
    private static Configuration AsSaved(Configuration section, DateTime headerCreatedUtc) => new()
    {
        HeaderId = section.HeaderId,
        Id = section.Id,
        Json = section.Json,
        CreatedUtc = headerCreatedUtc,
        IsActive = section.IsActive,
        Applications = section.Applications,
        Environments = section.Environments,
        Deleted = section.Deleted,
        IsJsonEncrypted = section.IsJsonEncrypted
    };

    private static bool IdOrName(string id, string name, string idOrName) =>
        string.Equals(id, idOrName, StringComparison.OrdinalIgnoreCase) || string.Equals(name, idOrName, StringComparison.OrdinalIgnoreCase);
}
