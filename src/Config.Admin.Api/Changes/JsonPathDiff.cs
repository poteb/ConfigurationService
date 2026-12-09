using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace pote.Config.Admin.Api.Changes;

/// <summary>One entry of a <see cref="JsonPathDiff"/>: <see cref="Op"/> is <c>added</c>, <c>removed</c> or <c>changed</c>.</summary>
public sealed record JsonPathDiffEntry(string Path, string Op, JToken? Before, JToken? After);

/// <summary>
/// A JSON-path diff of two resolved outputs (spec: Preview result, <c>diff</c>). Objects are compared by property
/// name (before's order first, then the properties only in after), arrays by index; any other difference (value or
/// type) is one <c>changed</c> entry at that path. Paths look like <c>$.a.b[0]</c>; a name that is not a plain
/// identifier is written <c>$['a b']</c>.
/// </summary>
public static class JsonPathDiff
{
    public const string Added = "added";
    public const string Removed = "removed";
    public const string Changed = "changed";
    public const string Root = "$";

    private static readonly Regex Identifier = new("^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled);

    /// <summary>
    /// The differences from <paramref name="before"/> to <paramref name="after"/>; <c>null</c> is "no output" (a
    /// missing side gives one root entry). The comparison uses the tokens as given; <paramref name="render"/>
    /// (default: a copy) maps each entry value for display, so a placeholder can be compared in one form and shown
    /// in another.
    /// </summary>
    public static List<JsonPathDiffEntry> Compute(JToken? before, JToken? after, Func<JToken, JToken>? render = null)
    {
        render ??= t => t.DeepClone();
        var entries = new List<JsonPathDiffEntry>();
        Walk(Root, before, after, entries, render);
        return entries;
    }

    private static void Walk(string path, JToken? before, JToken? after, List<JsonPathDiffEntry> entries, Func<JToken, JToken> render)
    {
        if (before == null && after == null)
            return;
        if (before == null)
        {
            entries.Add(new JsonPathDiffEntry(path, Added, null, render(after!)));
            return;
        }
        if (after == null)
        {
            entries.Add(new JsonPathDiffEntry(path, Removed, render(before), null));
            return;
        }

        if (before is JObject beforeObject && after is JObject afterObject)
        {
            foreach (var property in beforeObject.Properties())
                Walk(Property(path, property.Name), property.Value, afterObject.Property(property.Name)?.Value, entries, render);
            foreach (var property in afterObject.Properties().Where(p => beforeObject.Property(p.Name) == null))
                Walk(Property(path, property.Name), null, property.Value, entries, render);
            return;
        }

        if (before is JArray beforeArray && after is JArray afterArray)
        {
            for (var i = 0; i < Math.Max(beforeArray.Count, afterArray.Count); i++)
                Walk($"{path}[{i}]", i < beforeArray.Count ? beforeArray[i] : null, i < afterArray.Count ? afterArray[i] : null, entries, render);
            return;
        }

        if (!JToken.DeepEquals(before, after))
            entries.Add(new JsonPathDiffEntry(path, Changed, render(before), render(after)));
    }

    /// <summary>The path of a property: <c>path.name</c>, or <c>path['name']</c> when the name is not an identifier.</summary>
    public static string Property(string path, string name)
    {
        if (Identifier.IsMatch(name))
            return $"{path}.{name}";

        var escaped = new StringBuilder(name.Length + 2);
        foreach (var c in name)
        {
            if (c is '\'' or '\\')
                escaped.Append('\\');
            escaped.Append(c);
        }

        return $"{path}['{escaped}']";
    }
}
