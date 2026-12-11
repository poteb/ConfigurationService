using System.Text.Json;
using System.Text.Json.Serialization;

namespace pote.Config.Admin.Api.Mcp.Dtos;

// Read-tool output shapes (spec: MCP tools → Read tools). Serialized by the MCP SDK (camelCase); soft-deleted
// headers and sections never appear. "updatedBy" is the display form "<user>", "<user> (token: <name>)" or "unknown".

/// <summary>One row of <c>list_configurations</c>; applications/environments = names covered by active sections.</summary>
public sealed record ConfigurationSummaryDto(
    string Id,
    string Name,
    bool IsActive,
    bool IsEncrypted,
    int SectionCount,
    IReadOnlyList<string> Applications,
    IReadOnlyList<string> Environments,
    int Version,
    DateTime UpdatedUtc,
    string UpdatedBy);

/// <summary><c>get_configuration</c>, and <c>current</c> of <c>get_configuration_history</c>.</summary>
public sealed record ConfigurationDto(
    string Id,
    string Name,
    bool IsActive,
    bool IsEncrypted,
    int Version,
    DateTime UpdatedUtc,
    string UpdatedBy,
    string? ChangeNote,
    IReadOnlyList<SectionDto> Sections);

/// <summary>A section; <see cref="Json"/> is omitted for an encrypted header (and an encrypted history entry).</summary>
public sealed record SectionDto(
    string Id,
    bool IsActive,
    bool IsEncrypted,
    IReadOnlyList<string> Applications,
    IReadOnlyList<string> Environments,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Json);

/// <summary>
/// <c>resolve_configuration</c>: <c>{output, problems}</c> (redacted), or <c>{encrypted: true, problems: []}</c> for
/// an encrypted header.
/// </summary>
public sealed record ResolveResultDto(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JsonElement? Output,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Encrypted,
    IReadOnlyList<string> Problems);

/// <summary><c>find_references</c> (header names).</summary>
public sealed record ReferencesDto(
    IReadOnlyList<string> ReferencedBy,
    IReadOnlyList<string> ReferencedByTransitive,
    IReadOnlyList<string> References);

/// <summary><c>get_configuration_history</c>: the current state and one page of entries, newest first.</summary>
public sealed record HistoryDto(ConfigurationDto Current, IReadOnlyList<HistoryEntryDto> Entries);

/// <summary>
/// A history entry: a state of the header, saved at <see cref="SavedUtc"/> by <see cref="UpdatedBy"/> with
/// <see cref="ChangeNote"/> and replaced by the next save at <see cref="ReplacedUtc"/>. <see cref="SavedUtc"/> is
/// <c>null</c> for a state saved before saves recorded the author. An encrypted entry carries metadata only
/// (<see cref="IsActive"/> and <see cref="Sections"/> omitted).
/// </summary>
public sealed record HistoryEntryDto(
    int HistoryId,
    DateTime? SavedUtc,
    DateTime ReplacedUtc,
    string UpdatedBy,
    string? ChangeNote,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? IsActive,
    bool Encrypted,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<SectionDto>? Sections);
