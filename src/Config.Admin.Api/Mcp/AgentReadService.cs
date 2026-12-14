using System.Text.Json;
using ModelContextProtocol;
using Newtonsoft.Json.Linq;
using pote.Config.Admin.Api.Changes;
using pote.Config.Admin.Api.Mcp.Dtos;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;
using pote.Config.Shared;

namespace pote.Config.Admin.Api.Mcp;

/// <summary>
/// The read side of the MCP tools (scoped) and the only place that turns decrypted data into read-tool output
/// (spec: Encrypted headers, MCP tools → Read tools). The provider reads decrypt eagerly; the rules here make sure
/// no decrypted content leaves: soft-deleted headers and sections are dropped from every result and count; an
/// encrypted header (header flag or any non-deleted section flag) has no section JSON and is not resolved; history
/// applies the same rule per entry, and when the current header is encrypted every entry is metadata only (older
/// plaintext entries usually hold the same values); resolution is redacted with the display placeholder. Errors are
/// <see cref="McpException"/> (tool errors with a plain message).
/// </summary>
public class AgentReadService
{
    public const int MaxHistoryPageSize = 50;
    public const string TimestampProperty = "generated_timestamp_utc";

    private readonly IAdminDataProvider _data;
    private readonly ISecretDataAccess _secrets;
    private readonly IParser _parser;
    private readonly ILogger _logger;

    public AgentReadService(IAdminDataProvider data, ISecretDataAccess secrets, IParser parser, ILogger<AgentReadService>? logger = null)
    {
        _data = data;
        _secrets = secrets;
        _parser = parser;
        _logger = (ILogger?)logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
    }

    /// <summary>
    /// An application or environment by exact id, else by name (ordinal-ignore-case). Names are not unique: a name
    /// that matches several is an error that lists the ids.
    /// </summary>
    private static T FindByIdOrName<T>(IEnumerable<T> items, string? value, Func<T, string> id, Func<T, string> name, string kind)
        where T : class
    {
        var all = items.ToList();
        var byId = all.FirstOrDefault(i => id(i) == value);
        if (byId != null)
            return byId;

        var matches = all.Where(i => HeaderLookup.NameEquals(name(i), value ?? "")).ToList();
        return matches.Count switch
        {
            0 => throw new McpException($"{kind} '{value}' not found; call list_{kind}s"),
            1 => matches[0],
            _ => throw new McpException($"{kind} name '{value}' matches several {kind}s: {string.Join(", ", matches.Select(id))}; call again with the id")
        };
    }

    /// <summary>The display form of a placeholder for encrypted content: <c>&lt;encrypted: Header#path&gt;</c>.</summary>
    public static string DisplayPlaceholder(string headerName, string field) => $"<encrypted: {headerName}#{field}>";

    /// <summary>Encrypted for agents: the header flag or any non-deleted section flag.</summary>
    public static bool IsEncrypted(ConfigurationHeader header) =>
        header.IsJsonEncrypted || header.Configurations.Any(c => !c.Deleted && c.IsJsonEncrypted);

    /// <summary><c>"&lt;user&gt; (token: &lt;name&gt;)"</c> for an agent change, <c>"unknown"</c> without an author.</summary>
    public static string UpdatedByDisplay(string? updatedBy, string? updatedByToken)
    {
        if (updatedBy == null)
            return "unknown";
        return string.IsNullOrEmpty(updatedByToken) ? updatedBy : $"{updatedBy} (token: {updatedByToken})";
    }

    public async Task<List<ConfigurationSummaryDto>> ListConfigurations(string? filter, CancellationToken ct)
    {
        var headers = await LiveHeaders(ct);
        var names = await LoadNames(ct);
        return headers
            .Where(h => string.IsNullOrEmpty(filter) || h.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .OrderBy(h => h.Name, StringComparer.OrdinalIgnoreCase)
            .Select(h =>
            {
                var sections = LiveSections(h).ToList();
                var active = sections.Where(s => s.IsActive).ToList();
                return new ConfigurationSummaryDto(h.Id, h.Name, h.IsActive, IsEncrypted(h), sections.Count,
                    names.Applications(active.SelectMany(s => s.Applications)),
                    names.Environments(active.SelectMany(s => s.Environments)),
                    h.Version, h.UpdateUtc, UpdatedByDisplay(h.UpdatedBy, h.UpdatedByToken));
            })
            .ToList();
    }

    public async Task<List<ApplicationDto>> ListApplications(CancellationToken ct) =>
        (await _data.GetApplications(ct))
            .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .Select(a => new ApplicationDto(a.Id, a.Name))
            .ToList();

    public async Task<List<EnvironmentDto>> ListEnvironments(CancellationToken ct) =>
        (await _data.GetEnvironments(ct))
            .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .Select(e => new EnvironmentDto(e.Id, e.Name, e.AgentsMayWrite))
            .ToList();

    public async Task<ConfigurationDto> GetConfiguration(string? name, string? id, CancellationToken ct)
    {
        var header = HeaderLookup.Find(await LiveHeaders(ct), name, id);
        return ToDto(header, await LoadNames(ct));
    }

    public async Task<ResolveResultDto> ResolveConfiguration(string? name, string? id, string application, string environment, CancellationToken ct)
    {
        var headers = await LiveHeaders(ct);
        var header = HeaderLookup.Find(headers, name, id);

        var app = FindByIdOrName(await _data.GetApplications(ct), application, a => a.Id, a => a.Name, "application");
        var env = FindByIdOrName(await _data.GetEnvironments(ct), environment, e => e.Id, e => e.Name, "environment");

        // Resolution goes by name: with a shared name the parser could pick another header than the selected one.
        var sameName = HeaderLookup.Named(headers, header.Name);
        if (sameName.Count > 1)
            throw new McpException($"name '{header.Name}' is shared by several configurations: {string.Join(", ", sameName.Select(h => h.Id))}; " +
                                   "a resolution by name is ambiguous, so it is refused until the names are unique");

        if (IsEncrypted(header))
            return new ResolveResultDto(null, true, Array.Empty<string>());

        var input = new JObject(new JProperty("Base", $"$ref:{header.Name}#")).ToString();
        var problems = new List<string>();
        string resolved;
        try
        {
            // Redaction on: encrypted content is never decrypted, so no encryption key is passed.
            resolved = await _parser.Parse(input, app.Id, env.Id, problems.Add, ct, string.Empty, header.Id, DisplayPlaceholder);
        }
        catch (Exception ex) when (ex is not McpException and not OperationCanceledException)
        {
            // The exception message can quote configuration content: a fixed text to the agent, the details in the log.
            _logger.LogWarning(ex, "resolve_configuration failed for header {HeaderId}", header.Id);
            throw new McpException($"the configuration could not be resolved ({ex.GetType().Name})");
        }

        if (string.IsNullOrWhiteSpace(resolved))
            return new ResolveResultDto(null, null, problems);

        var output = JObject.Parse(resolved);
        output.Remove(TimestampProperty);
        using var document = JsonDocument.Parse(output.ToString(Newtonsoft.Json.Formatting.None));
        return new ResolveResultDto(document.RootElement.Clone(), null, problems);
    }

    public async Task<ReferencesDto> FindReferences(string? name, string? id, CancellationToken ct)
    {
        var headers = await LiveHeaders(ct);
        var header = HeaderLookup.Find(headers, name, id);

        // References read from encrypted content are never returned: encrypted headers are left out of this scan.
        var scan = ReferenceScanner.Scan(headers.Where(h => !IsEncrypted(h)));
        var nameById = headers.ToDictionary(h => h.Id, h => h.Name);

        // Inbound references by the selected header's name, so a readable header that references an encrypted target is
        // listed too. An encrypted header's own references stay empty: it is not in the scan.
        return new ReferencesDto(
            SortedNames(scan.ReferencedBy(header.Name).Select(i => nameById[i])),
            SortedNames(scan.TransitiveReferencedBy(header.Name).Select(i => nameById[i])),
            SortedNames(scan.References(header.Id).Select(n => HeaderLookup.Named(headers, n).FirstOrDefault()?.Name ?? n)));
    }

    public async Task<List<string>> ListSecretNames(CancellationToken ct) => await _secrets.GetSecretNames(ct);

    public async Task<HistoryDto> GetConfigurationHistory(string? name, string? id, int page, int pageSize, CancellationToken ct)
    {
        if (page < 1)
            throw new McpException("page must be 1 or more");
        if (pageSize < 1 || pageSize > MaxHistoryPageSize)
            throw new McpException($"pageSize must be between 1 and {MaxHistoryPageSize}");

        var header = HeaderLookup.Find(await LiveHeaders(ct), name, id);
        var names = await LoadNames(ct);
        var current = await _data.GetConfiguration(header.Id, ct, includeHistory: false);
        var entries = await _data.GetHeaderHistory(header.Id, page, pageSize, ct);

        // Once the current header is encrypted, older plaintext entries usually hold the same values: metadata only.
        var currentEncrypted = IsEncrypted(current);
        return new HistoryDto(ToDto(current, names), entries.Select(e => ToEntryDto(e, names, currentEncrypted)).ToList());
    }

    private async Task<List<ConfigurationHeader>> LiveHeaders(CancellationToken ct) =>
        (await _data.GetAllConfigurationHeaders(ct)).Where(h => !h.Deleted).ToList();

    private static IEnumerable<Configuration> LiveSections(ConfigurationHeader header) =>
        header.Configurations.Where(c => !c.Deleted);

    private static ConfigurationDto ToDto(ConfigurationHeader header, Names names)
    {
        var encrypted = IsEncrypted(header);
        return new ConfigurationDto(header.Id, header.Name, header.IsActive, encrypted, header.Version, header.UpdateUtc,
            UpdatedByDisplay(header.UpdatedBy, header.UpdatedByToken), header.ChangeNote,
            Sections(header, encrypted, names));
    }

    private static HistoryEntryDto ToEntryDto(HeaderHistoryEntry entry, Names names, bool currentEncrypted)
    {
        var state = entry.Header;
        var updatedBy = UpdatedByDisplay(state.UpdatedBy, state.UpdatedByToken);
        var replaced = RevertBuilder.AsUtc(entry.CreatedUtc);
        return currentEncrypted || IsEncrypted(state)
            ? new HistoryEntryDto(entry.Id, entry.SavedUtc, replaced, updatedBy, state.ChangeNote, null, true, null)
            : new HistoryEntryDto(entry.Id, entry.SavedUtc, replaced, updatedBy, state.ChangeNote, state.IsActive, false,
                Sections(state, false, names));
    }

    private static List<SectionDto> Sections(ConfigurationHeader header, bool headerEncrypted, Names names) =>
        LiveSections(header)
            .Select(s => new SectionDto(s.Id, s.IsActive, s.IsJsonEncrypted,
                names.Applications(s.Applications), names.Environments(s.Environments),
                headerEncrypted ? null : s.Json))
            .ToList();

    private static List<string> SortedNames(IEnumerable<string> names) =>
        names.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

    private async Task<Names> LoadNames(CancellationToken ct) =>
        new((await _data.GetApplications(ct)).ToDictionary(a => a.Id, a => a.Name, StringComparer.OrdinalIgnoreCase),
            (await _data.GetEnvironments(ct)).ToDictionary(e => e.Id, e => e.Name, StringComparer.OrdinalIgnoreCase));

    /// <summary>Application and environment id → name; an unknown id is shown as the id.</summary>
    private sealed record Names(Dictionary<string, string> ApplicationNames, Dictionary<string, string> EnvironmentNames)
    {
        public List<string> Applications(IEnumerable<string> ids) => Map(ids, ApplicationNames);
        public List<string> Environments(IEnumerable<string> ids) => Map(ids, EnvironmentNames);

        private static List<string> Map(IEnumerable<string> ids, Dictionary<string, string> map) =>
            SortedNames(ids.Select(i => map.TryGetValue(i, out var n) ? n : i));
    }
}
