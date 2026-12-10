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
/// Known limit: <see cref="CollectNames"/> reads names as written, so a computed reference name is not seen
/// (<c>"$ref:($ref:X#name)#"</c> records only <c>X</c>, not the header that <c>X#name</c> names). A header that reaches
/// the changed header only through a computed name is then not a candidate, and its own diffs and new problems are not
/// shown. The environment limit still holds: such a header resolves the changed header for the same pair, so its output
/// can change for a pair only when the changed header's own output changes for that pair, and a changed pair of the
/// changed header is always counted itself.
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
                    if (property.Value.Type == JTokenType.String)
                        CollectNames(property.Value.Value<string>() ?? "", found);
            }
        }

        return new ReferenceScan(references, names, errors);
    }

    /// <summary>
    /// Mirrors the parser's loop over one string value: every parentheses-form match (the parser replaces each
    /// and looks again), then one whole-value match on what is left. Over-approximates where the parser would
    /// stop early (an unresolved reference), which is safe for picking candidates.
    /// </summary>
    private static void CollectNames(string value, HashSet<string> found)
    {
        var rest = value;
        while (true)
        {
            var match = RefPatternParentheses.Match(rest);
            if (!match.Success)
                break;
            found.Add(match.Groups["ref"].Value);
            // A neutral marker keeps the surrounding text apart, as the resolved value would.
            rest = rest.Replace(match.Value, "\u0000");
        }

        var quotes = RefPatternQuotes.Match(rest);
        if (quotes.Success)
            found.Add(quotes.Groups["ref"].Value);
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

    internal ReferenceScan(Dictionary<string, HashSet<string>> references, Dictionary<string, string> names, Dictionary<string, string> errors)
    {
        _references = references;
        _names = names;
        Errors = errors;

        foreach (var (headerId, referenced) in references)
            foreach (var name in referenced)
                GetOrAdd(_referencedBy, name).Add(headerId);
        foreach (var (headerId, name) in names)
            GetOrAdd(_idsByName, name).Add(headerId);
    }

    /// <summary>Header id → why (part of) it could not be scanned (a section that is not valid JSON).</summary>
    public IReadOnlyDictionary<string, string> Errors { get; }

    /// <summary>The names the header references (as first written; dangling names included).</summary>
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
