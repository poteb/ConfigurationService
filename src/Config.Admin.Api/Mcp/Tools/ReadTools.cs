using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using pote.Config.Admin.Api.Mcp.Dtos;
using pote.Config.DbModel;

namespace pote.Config.Admin.Api.Mcp.Tools;

/// <summary>
/// The eight read tools (spec: MCP tools → Read tools): scope <c>read</c> or <c>read+write</c>, annotation
/// <c>readOnlyHint: true</c>. Every tool checks the scope first; the output comes from <see cref="AgentReadService"/>.
/// </summary>
[McpServerToolType]
public class ReadTools
{
    /// <summary>The parser contract, stated in the descriptions of the tools that show resolved or raw JSON.</summary>
    public const string ParserContract =
        "Parser contract: references are resolved in string property values only (\"$ref:Name#path\" as the whole value, " +
        "and the \"($ref:Name#path)\" form inside a string; an empty path takes the whole configuration); strings inside " +
        "arrays are not resolved; header names match case-insensitively; a property named Base/base is replaced by the " +
        "properties of its resolved value at the root only; \"$refs:\" secret references are never resolved and pass " +
        "through as text. Encrypted content is never shown: a reference to an encrypted configuration shows as " +
        "\"<encrypted: Name#path>\" (a root Base that resolves to one stays in place).";

    private const string HeaderArgs = "Give the configuration by name (case-insensitive) or id; when a name matches several configurations, use the id.";

    private readonly AgentContext _agent;
    private readonly AgentReadService _reads;

    public ReadTools(AgentContext agent, AgentReadService reads)
    {
        _agent = agent;
        _reads = reads;
    }

    [McpServerTool(Name = "list_configurations", ReadOnly = true, OpenWorld = false)]
    [Description("Lists the configurations (headers): id, name, isActive, isEncrypted, sectionCount, the application and " +
                 "environment names covered by active sections, version, updatedUtc, updatedBy. Soft-deleted configurations " +
                 "and sections are not included.")]
    public Task<List<ConfigurationSummaryDto>> ListConfigurations(
        [Description("Optional: only configurations whose name contains this text (case-insensitive).")] string? filter = null,
        CancellationToken cancellationToken = default)
    {
        RequireRead();
        return _reads.ListConfigurations(filter, cancellationToken);
    }

    [McpServerTool(Name = "list_applications", ReadOnly = true, OpenWorld = false)]
    [Description("Lists the applications: id and name.")]
    public Task<List<ApplicationDto>> ListApplications(CancellationToken cancellationToken = default)
    {
        RequireRead();
        return _reads.ListApplications(cancellationToken);
    }

    [McpServerTool(Name = "list_environments", ReadOnly = true, OpenWorld = false)]
    [Description("Lists the environments: id, name and agentsMayWrite. An agent change is allowed only when every " +
                 "environment whose resolved output it changes has agentsMayWrite on.")]
    public Task<List<EnvironmentDto>> ListEnvironments(CancellationToken cancellationToken = default)
    {
        RequireRead();
        return _reads.ListEnvironments(cancellationToken);
    }

    [McpServerTool(Name = "get_configuration", ReadOnly = true, OpenWorld = false)]
    [Description("Gets one configuration with its sections (id, isActive, isEncrypted, application and environment names, " +
                 "json as stored, references unresolved). For an encrypted configuration the section json is omitted. " +
                 HeaderArgs + " " + ParserContract)]
    public Task<ConfigurationDto> GetConfiguration(
        [Description("Configuration name (case-insensitive).")] string? name = null,
        [Description("Configuration id.")] string? id = null,
        CancellationToken cancellationToken = default)
    {
        RequireRead();
        return _reads.GetConfiguration(name, id, cancellationToken);
    }

    [McpServerTool(Name = "resolve_configuration", ReadOnly = true, OpenWorld = false)]
    [Description("Resolves a configuration for one application and environment, as a middleware client gets it for " +
                 "{\"Base\":\"$ref:<name>#\"}: returns {output, problems}. For an encrypted configuration returns " +
                 "{encrypted: true, problems: []}. Refused when another configuration has the same name (the resolution " +
                 "by name would be ambiguous). " + HeaderArgs + " " + ParserContract)]
    public Task<ResolveResultDto> ResolveConfiguration(
        [Description("Application name (case-insensitive) or id.")] string application,
        [Description("Environment name (case-insensitive) or id.")] string environment,
        [Description("Configuration name (case-insensitive).")] string? name = null,
        [Description("Configuration id.")] string? id = null,
        CancellationToken cancellationToken = default)
    {
        RequireRead();
        return _reads.ResolveConfiguration(name, id, application, environment, cancellationToken);
    }

    [McpServerTool(Name = "find_references", ReadOnly = true, OpenWorld = false)]
    [Description("Finds the $ref references of a configuration by scanning the stored JSON of all live configurations: " +
                 "referencedBy (configurations that reference it directly), referencedByTransitive (directly or through " +
                 "other configurations), references (names it references; a name with no configuration is kept). Names " +
                 "match case-insensitively. References inside encrypted configurations are not shown. " + HeaderArgs)]
    public Task<ReferencesDto> FindReferences(
        [Description("Configuration name (case-insensitive).")] string? name = null,
        [Description("Configuration id.")] string? id = null,
        CancellationToken cancellationToken = default)
    {
        RequireRead();
        return _reads.FindReferences(name, id, cancellationToken);
    }

    [McpServerTool(Name = "list_secret_names", ReadOnly = true, OpenWorld = false)]
    [Description("Lists the names of the secrets that \"$refs:Name#\" can refer to (names only; values are never shown).")]
    public async Task<string> ListSecretNames(CancellationToken cancellationToken = default)
    {
        RequireRead();
        // A string list would become one text block per name; the spec's output is one JSON array.
        return JsonSerializer.Serialize(await _reads.ListSecretNames(cancellationToken), McpJsonUtilities.DefaultOptions);
    }

    [McpServerTool(Name = "get_configuration_history", ReadOnly = true, OpenWorld = false)]
    [Description("Gets the change history of a configuration: current (its state now, with author and change note) and " +
                 "entries, newest first. An entry is a state before a later save: historyId, savedUtc, replacedUtc, updatedBy, " +
                 "changeNote, isActive, encrypted, sections. savedUtc, updatedBy and changeNote describe the save that made " +
                 "the state; replacedUtc is when the next save replaced it; savedUtc is null for a state saved before " +
                 "authors were recorded. An entry that was encrypted has metadata only. " + HeaderArgs)]
    public Task<HistoryDto> GetConfigurationHistory(
        [Description("Configuration name (case-insensitive).")] string? name = null,
        [Description("Configuration id.")] string? id = null,
        [Description("Page number, from 1.")] int page = 1,
        [Description("Entries per page, 1 to 50.")] int pageSize = 10,
        CancellationToken cancellationToken = default)
    {
        RequireRead();
        return _reads.GetConfigurationHistory(name, id, page, pageSize, cancellationToken);
    }

    private void RequireRead() => _agent.RequireScope(TokenScopes.Read);
}
