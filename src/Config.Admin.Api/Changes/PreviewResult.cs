using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Newtonsoft.Json.Linq;

namespace pote.Config.Admin.Api.Changes;

/// <summary>
/// The result of a preview (spec: Write tools → Preview result). JSON names (camelCase) are a contract: task 11's UI
/// and the MCP tools read them. <see cref="ChangeId"/> and <see cref="ExpiresUtc"/> are present only when
/// <see cref="CanApply"/>. <see cref="Refusals"/> and <see cref="AffectedEnvironments"/> are never cut;
/// <see cref="Changes"/> is capped at <see cref="MaxChangesBytes"/> of serialized JSON.
/// </summary>
public sealed class PreviewResult
{
    public const int MaxChangesBytes = 100 * 1024;

    /// <summary>The serializer options the size cap is measured with (camelCase, as the MCP and REST output).</summary>
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ChangeId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? ExpiresUtc { get; init; }

    public bool CanApply { get; init; }

    /// <summary>The refusal messages; empty when <see cref="CanApply"/>.</summary>
    public IReadOnlyList<string> Refusals => RefusalDetails.Select(r => r.Message).ToList();

    /// <summary>The names of the affected environments (empty when refused before the evaluation).</summary>
    public IReadOnlyList<string> AffectedEnvironments { get; init; } = Array.Empty<string>();

    /// <summary>The save changes stored data but no resolved output.</summary>
    public bool StoredOnly { get; init; }

    public IReadOnlyList<PreviewChange> Changes { get; init; } = Array.Empty<PreviewChange>();

    /// <summary><see cref="Changes"/> did not fit <see cref="MaxChangesBytes"/>.</summary>
    public bool Truncated { get; init; }

    /// <summary>How many <see cref="Changes"/> entries were left out (0 when not truncated).</summary>
    public int OmittedChanges { get; init; }

    /// <summary>The refusals with their codes (not serialized; REST callers map the code to a status).</summary>
    [JsonIgnore]
    public IReadOnlyList<ChangeRefusal> RefusalDetails { get; init; } = Array.Empty<ChangeRefusal>();

    /// <summary>A result refused before (or without) an evaluation.</summary>
    public static PreviewResult Refused(IEnumerable<ChangeRefusal> refusals) => new() { RefusalDetails = refusals.ToList() };
}

/// <summary>
/// One entry of <see cref="PreviewResult.Changes"/>: one configuration and the pairs whose diff and new problems are
/// identical. <see cref="Encrypted"/> (agent mode): content hidden, no diff.
/// </summary>
public sealed record PreviewChange(
    string Configuration,
    bool Encrypted,
    IReadOnlyList<PreviewPair> Pairs,
    IReadOnlyList<PreviewDiffEntry> Diff,
    IReadOnlyList<string> NewProblems);

/// <summary>An application × environment pair (names).</summary>
public sealed record PreviewPair(string Application, string Environment);

/// <summary>A JSON-path diff entry; <c>op</c> is <c>added</c>, <c>removed</c> or <c>changed</c>.</summary>
public sealed record PreviewDiffEntry(
    string Path,
    string Op,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JsonElement? Before,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JsonElement? After);

/// <summary>Maps an <see cref="AffectedSetResult"/> to the <see cref="PreviewResult.Changes"/> list (grouping and size cap).</summary>
public static class PreviewChanges
{
    /// <summary>
    /// Every pair that is affected, has a diff or has new problems, grouped per configuration (header id and the
    /// pair's header name) by identical diff, new problems and encrypted flag. The changed header comes first, then
    /// the others by name. Entries are kept in that order until the next one would pass <paramref name="maxBytes"/>;
    /// the rest are omitted.
    /// </summary>
    public static (List<PreviewChange> Changes, bool Truncated, int Omitted) From(AffectedSetResult result, int maxBytes = PreviewResult.MaxChangesBytes)
    {
        var groups = new List<(string HeaderId, PreviewChange Change, List<PreviewPair> Pairs)>();
        var byKey = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var pair in result.Pairs.Where(p => p.Affected || p.Diff.Count > 0 || p.NewProblems.Count > 0))
        {
            var diff = pair.Diff.Select(d => new PreviewDiffEntry(d.Path, d.Op, ToElement(d.Before), ToElement(d.After))).ToList();
            var key = GroupKey(pair, diff);
            if (!byKey.TryGetValue(key, out var index))
            {
                index = groups.Count;
                byKey[key] = index;
                var pairs = new List<PreviewPair>();
                groups.Add((pair.HeaderId, new PreviewChange(pair.HeaderName, pair.Encrypted, pairs, diff, pair.NewProblems.ToList()), pairs));
            }
            groups[index].Pairs.Add(new PreviewPair(pair.ApplicationName, pair.EnvironmentName));
        }

        var ordered = groups
            .Select((g, index) => (g, index))
            .OrderBy(x => string.Equals(x.g.HeaderId, result.ChangedHeaderId, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(x => x.g.Change.Configuration, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.index)
            .Select(x => x.g.Change)
            .ToList();

        var kept = new List<PreviewChange>();
        var size = 2; // "[]"
        foreach (var change in ordered)
        {
            var entrySize = JsonSerializer.SerializeToUtf8Bytes(change, PreviewResult.JsonOptions).Length + (kept.Count > 0 ? 1 : 0);
            if (size + entrySize > maxBytes)
                break;
            size += entrySize;
            kept.Add(change);
        }

        var omitted = ordered.Count - kept.Count;
        return (kept, omitted > 0, omitted);
    }

    private static string GroupKey(AffectedPair pair, List<PreviewDiffEntry> diff)
    {
        var sb = new StringBuilder();
        sb.Append(pair.HeaderId).Append('\n').Append(pair.HeaderName).Append('\n').Append(pair.Encrypted ? '1' : '0').Append('\n');
        sb.Append(JsonSerializer.Serialize(diff, PreviewResult.JsonOptions)).Append('\n');
        sb.Append(JsonSerializer.Serialize(pair.NewProblems, PreviewResult.JsonOptions));
        return sb.ToString();
    }

    private static JsonElement? ToElement(JToken? token)
    {
        if (token == null)
            return null;
        using var document = JsonDocument.Parse(token.ToString(Newtonsoft.Json.Formatting.None));
        return document.RootElement.Clone();
    }
}
