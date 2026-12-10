using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using pote.Config.DbModel;

namespace pote.Config.Admin.Api.Mcp;

/// <summary>
/// The reference scan (spec: Computing the affected set, step 2), shared by <c>find_references</c> and the
/// affected-set computation. Pure: it walks the <b>parsed</b> JSON of every non-deleted section of every
/// non-deleted header (section JSON already decrypted by the caller; JSON escapes are decoded by the parse) and
/// matches the string values of <b>properties</b> with the parser's own two patterns. Strings inside arrays are
/// not references (the parser resolves property values only); <c>$refs:</c> secret references never match.
/// Header names match ordinal-ignore-case, as the SQL resolution query does. The result only picks
/// candidates; it is never returned for encrypted sections.
/// <para>
/// Computed names: <see cref="CollectNames"/> reads names as written, so it cannot tell which header a computed
/// reference name names (<c>"$ref:($ref:X#name)#"</c>: the target is the value of <c>X#name</c>). Such a reference
/// records <c>X</c> (written as is) and marks its header in <see cref="ReferenceScan.UnresolvedReferenceHeaderIds"/>;
/// the computed name itself is not recorded. The affected-set computation makes every such header a candidate in
/// every preview (conservative), so its diffs and new problems are always seen.
/// </para>
/// </summary>
public static class ReferenceScanner
{
    // The parser's patterns (Config.Parser.Parser): parentheses form first, then the whole-value form.
    private static readonly Regex RefPatternParentheses = new("\\(\\$ref:(?<ref>[^#]*)#(?<field>[^\\)]*)\\)", RegexOptions.Compiled);
    private static readonly Regex RefPatternQuotes = new("\\$ref:(?<ref>[^#]*)#(?<field>[^\"]*)", RegexOptions.Compiled);

    public static ReferenceScan Scan(IEnumerable<ConfigurationHeader> headers)
    {
        var references = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        var unresolved = new HashSet<string>(StringComparer.Ordinal);

        foreach (var header in headers.Where(h => !h.Deleted))
        {
            names[header.Id] = header.Name;
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            references[header.Id] = found;

            foreach (var section in header.Configurations.Where(c => !c.Deleted))
            {
                JToken root;
                try
                {
                    root = JToken.Parse(section.Json);
                }
                catch (JsonException ex)
                {
                    errors[header.Id] = $"section {section.Id} is not valid JSON: {ex.Message}";
                    continue;
                }

                if (root is not JContainer container)
                    continue;
                foreach (var property in container.Descendants().OfType<JProperty>())
                    if (property.Value.Type == JTokenType.String && !CollectNames(property.Value.Value<string>() ?? "", found))
                        unresolved.Add(header.Id);
            }
        }

        return new ReferenceScan(references, names, errors, unresolved);
    }

    /// <summary>
    /// Mirrors the parser's loop over one string value: every parentheses-form match (the parser replaces each
    /// and looks again), then one whole-value match on what is left. Over-approximates where the parser would
    /// stop early (an unresolved reference), which is safe for picking candidates.
    /// </summary>
    /// <returns>
    /// <c>false</c> when a reference name cannot be determined by the scan: it holds the marker of a replaced
    /// parentheses reference (its text comes from another reference's value) or itself contains <c>$ref:</c>. That
    /// name is not recorded.
    /// </returns>
    private static bool CollectNames(string value, HashSet<string> found)
    {
        var determined = true;
        var rest = value;
        while (true)
        {
            var match = RefPatternParentheses.Match(rest);
            if (!match.Success)
                break;
            determined &= Add(match.Groups["ref"].Value, found);
            // A neutral marker keeps the surrounding text apart, as the resolved value would.
            rest = rest.Replace(match.Value, Marker);
        }

        var quotes = RefPatternQuotes.Match(rest);
        if (quotes.Success)
            determined &= Add(quotes.Groups["ref"].Value, found);
        return determined;
    }

    private const string Marker = "\u0000";

    private static bool Add(string name, HashSet<string> found)
    {
        if (name.Contains(Marker, StringComparison.Ordinal) || name.Contains("$ref:", StringComparison.Ordinal))
            return false;
        found.Add(name);
        return true;
    }
}

/// <summary>The result of <see cref="ReferenceScanner.Scan"/>. Names match ordinal-ignore-case; ids match ordinally.</summary>
public sealed class ReferenceScan
{
    private static readonly IReadOnlySet<string> Empty = new HashSet<string>();

    private readonly Dictionary<string, HashSet<string>> _references;
    private readonly Dictionary<string, string> _names;
    private readonly Dictionary<string, HashSet<string>> _referencedBy = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HashSet<string>> _idsByName = new(StringComparer.OrdinalIgnoreCase);

    internal ReferenceScan(Dictionary<string, HashSet<string>> references, Dictionary<string, string> names, Dictionary<string, string> errors,
        HashSet<string> unresolvedReferenceHeaderIds)
    {
        _references = references;
        _names = names;
        Errors = errors;
        UnresolvedReferenceHeaderIds = unresolvedReferenceHeaderIds;

        foreach (var (headerId, referenced) in references)
            foreach (var name in referenced)
                GetOrAdd(_referencedBy, name).Add(headerId);
        foreach (var (headerId, name) in names)
            GetOrAdd(_idsByName, name).Add(headerId);
    }

    /// <summary>Header id → why (part of) it could not be scanned (a section that is not valid JSON).</summary>
    public IReadOnlyDictionary<string, string> Errors { get; }

    /// <summary>
    /// Ids of the headers with a reference whose target name the scan cannot determine (a computed name, e.g.
    /// <c>"$ref:($ref:X#name)#"</c>). Such a header can reference any header.
    /// </summary>
    public IReadOnlySet<string> UnresolvedReferenceHeaderIds { get; }

    /// <summary>The names the header references (as first written; dangling names included; computed names left out).</summary>
    public IReadOnlySet<string> References(string headerId) =>
        _references.TryGetValue(headerId, out var set) ? set : Empty;

    /// <summary>Ids of the headers that reference <paramref name="name"/> directly.</summary>
    public IReadOnlySet<string> ReferencedBy(string name) =>
        _referencedBy.TryGetValue(name, out var set) ? set : Empty;

    /// <summary>Ids of the headers that reference the header's name directly.</summary>
    public IReadOnlySet<string> ReferencedByHeader(string headerId) =>
        _names.TryGetValue(headerId, out var name) ? ReferencedBy(name) : Empty;

    /// <summary>Ids of the scanned headers named <paramref name="name"/> (ignore case).</summary>
    public IReadOnlyCollection<string> HeaderIdsNamed(string name) =>
        _idsByName.TryGetValue(name, out var set) ? set : Empty;

    /// <summary>
    /// Ids of the headers that reference <paramref name="name"/> directly or transitively. A reference to a name
    /// counts for every header with that name. Terminates on cycles; a header reached through a cycle is included.
    /// </summary>
    public IReadOnlySet<string> TransitiveReferencedBy(string name) => Closure(new[] { name });

    /// <summary><see cref="TransitiveReferencedBy"/> for the header's name.</summary>
    public IReadOnlySet<string> TransitiveReferencedByHeader(string headerId) =>
        _names.TryGetValue(headerId, out var name) ? Closure(new[] { name }) : Empty;

    private HashSet<string> Closure(IEnumerable<string> startNames)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        var visitedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>(startNames);
        while (queue.Count > 0)
        {
            var name = queue.Dequeue();
            if (!visitedNames.Add(name))
                continue;
            foreach (var id in ReferencedBy(name))
                if (result.Add(id) && _names.TryGetValue(id, out var referencingName))
                    queue.Enqueue(referencingName);
        }

        return result;
    }

    private static HashSet<string> GetOrAdd(Dictionary<string, HashSet<string>> map, string key)
    {
        if (!map.TryGetValue(key, out var set))
            map[key] = set = new HashSet<string>(StringComparer.Ordinal);
        return set;
    }
}
