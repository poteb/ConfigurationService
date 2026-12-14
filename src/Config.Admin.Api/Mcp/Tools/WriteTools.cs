using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using pote.Config.DbModel;
using pote.Config.DataProvider.Interfaces;
using pote.Config.Admin.Api.Changes;
using pote.Config.Admin.Api.Mcp.Dtos;

namespace pote.Config.Admin.Api.Mcp.Tools;

/// <summary>
/// The write tools (spec: MCP tools → Write tools): scope <c>read+write</c>. <c>preview_change</c> and
/// <c>preview_revert</c> change no data (<c>readOnlyHint</c>); they only hold a Proposed Change in memory. <c>apply_change</c> saves it
/// (<c>destructiveHint</c>; the client's permission prompt is the human gate). The owner of a change is the token
/// (id and credential generation); the actor is the token's user, the token name and the caller IP; mode Agent.
/// A preview refusal is a normal result with <c>canApply: false</c>; input that cannot be read, a missing scope and
/// a refused apply are tool errors. <c>apply_change</c> logs the result (header id, version, user and token name on
/// success; refusal codes on refusal), never a token value or configuration content.
/// </summary>
[McpServerToolType]
public class WriteTools
{
    public const string ApplyDescriptionStart = "Show the diff to the user before you call this.";

    private readonly AgentContext _agent;
    private readonly ConfigurationChangeService _changes;
    private readonly IConfigurationRevertService _revert;
    private readonly IAdminDataProvider _data;
    private readonly ILogger<WriteTools> _logger;

    public WriteTools(AgentContext agent, ConfigurationChangeService changes, IConfigurationRevertService revert, IAdminDataProvider data,
        ILogger<WriteTools> logger)
    {
        _agent = agent;
        _changes = changes;
        _revert = revert;
        _data = data;
        _logger = logger;
    }

    [McpServerTool(Name = "preview_change", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("Previews a create or an update of one configuration and returns {changeId?, expiresUtc?, canApply, refusals, " +
                 "affectedEnvironments, storedOnly, changes, truncated, omittedChanges}. Create: omit name and id, give newName. " +
                 "Update: give name or id and expectedVersion (the version from get_configuration); newName renames. sections is " +
                 "the complete new section list: a section with id keeps that existing section, a section without id is new, and " +
                 "an existing section left out is deleted. Each section needs isActive, at least one application and one " +
                 "environment, and json (a JSON object). The change is refused (canApply false, with reasons) when an affected " +
                 "environment does not have agentsMayWrite, when it adds a problem to any configuration that resolves through it, " +
                 "when the configuration is encrypted, or when the version is not the current one. changes lists the resolved " +
                 "output differences per configuration (pairs with identical diffs grouped). When canApply is true, show the diff " +
                 "to the user and call apply_change with changeId within 15 minutes. " + ReadTools.ParserContract)]
    public Task<PreviewResult> PreviewChange(
        [Description("Configuration name (case-insensitive) to update; omit name and id for a create.")] string? name = null,
        [Description("Configuration id to update; omit name and id for a create.")] string? id = null,
        [Description("Update: the configuration's current version (from get_configuration). Omit for a create.")] int? expectedVersion = null,
        [Description("Create: the name of the new configuration. Update: optional new name (rename).")] string? newName = null,
        [Description("The complete new list of sections.")] List<SectionArgument>? sections = null,
        [Description("Optional note on why the change is made (at most 200 characters); shown in the history.")] string? changeNote = null,
        CancellationToken cancellationToken = default)
    {
        _agent.RequireScope(TokenScopes.ReadWrite);

        var input = new ChangeInput(name, id, newName, expectedVersion, ToSectionInputs(sections));
        return _changes.Preview(Owner(), ProposalRequest.Change(input), CalculatorMode.Agent, changeNote, cancellationToken);
    }

    [McpServerTool(Name = "preview_revert", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("Previews a revert of one whole configuration to one of its history entries and returns the same result as " +
                 "preview_change. The revert restores the entry's name and sections (JSON, applications, environments, active " +
                 "flags, with the entry's section ids); sections added since are deleted; applications and environments that no " +
                 "longer exist are dropped. Take historyId from get_configuration_history and expectedVersion from " +
                 "get_configuration. A revert is a new change with the note 'Revert to <historyId> (<savedUtc>)'; history is never " +
                 "changed. It is refused like preview_change (environments without agentsMayWrite, new problems, version) and " +
                 "when the configuration or the history entry is encrypted. When canApply is true, show the diff to the user " +
                 "and call apply_change with changeId within 15 minutes.")]
    public async Task<PreviewResult> PreviewRevert(
        [Description("The history entry to revert to (historyId from get_configuration_history).")] int historyId,
        [Description("The configuration's current version (from get_configuration).")] int expectedVersion,
        [Description("Configuration name (case-insensitive); give name or id.")] string? name = null,
        [Description("Configuration id; give name or id.")] string? id = null,
        CancellationToken cancellationToken = default)
    {
        _agent.RequireScope(TokenScopes.ReadWrite);

        var header = HeaderLookup.Find(await _data.GetAllConfigurationHeaders(cancellationToken), name, id);
        return await _revert.Preview(Owner(), header.Id, historyId, expectedVersion, CalculatorMode.Agent, cancellationToken);
    }

    [McpServerTool(Name = "apply_change",ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
    [Description(ApplyDescriptionStart + " Applies a change previewed with preview_change (or preview_revert) and returns " +
                 "{id, name, version, updatedUtc}. Every check of the preview runs again; when the configurations changed " +
                 "since the preview the apply is refused and you preview again. A change id can be used once and expires " +
                 "15 minutes after the preview.")]
    public async Task<AppliedChange> ApplyChange(
        [Description("The changeId from the preview.")] string changeId,
        CancellationToken cancellationToken = default)
    {
        _agent.RequireScope(TokenScopes.ReadWrite);

        var actor = new ChangeActor(_agent.Username, _agent.TokenName, _agent.CallerIp, CalculatorMode.Agent);
        var result = await _changes.Apply(Owner(), changeId, actor, cancellationToken);
        if (!result.Succeeded)
        {
            _logger.LogWarning("apply_change refused for {Username} (token {TokenName}): {RefusalCodes}",
                actor.Username, actor.TokenName, string.Join(", ", result.Refusals.Select(r => r.Code)));
            throw new McpException(string.Join("; ", result.Refusals.Select(r => r.Message)));
        }

        var applied = result.Applied!;
        _logger.LogInformation("apply_change saved header {HeaderId} version {Version} for {Username} (token {TokenName})",
            applied.Id, applied.Version, actor.Username, actor.TokenName);
        return applied;
    }

    private ChangeOwner Owner() => ChangeOwner.Token(_agent.TokenId, _agent.TokenGeneration);

    /// <summary>Reads the sections argument; anything that is not a readable section is a tool error.</summary>
    private static List<SectionInput> ToSectionInputs(List<SectionArgument>? sections)
    {
        if (sections == null)
            throw new McpException("sections is required: give the complete new list of sections");

        var inputs = new List<SectionInput>(sections.Count);
        for (var i = 0; i < sections.Count; i++)
        {
            var section = sections[i] ?? throw new McpException($"sections[{i}] must be an object");
            if (section.IsActive == null)
                throw new McpException($"sections[{i}].isActive is required");
            var json = section.Json switch
            {
                { ValueKind: JsonValueKind.String } s => s.GetString()!,
                { ValueKind: JsonValueKind.Object } o => o.GetRawText(),
                null or { ValueKind: JsonValueKind.Undefined or JsonValueKind.Null } => throw new McpException($"sections[{i}].json is required"),
                _ => throw new McpException($"sections[{i}].json must be a JSON object (or a string that holds one)")
            };
            inputs.Add(new SectionInput(section.Id, section.IsActive.Value,
                section.Applications ?? new List<string>(), section.Environments ?? new List<string>(), json));
        }

        return inputs;
    }
}
