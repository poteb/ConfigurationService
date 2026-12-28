using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace pote.Config.Admin.Api.Services;

/// <summary>
/// Finds the names of the secrets that a section refers to. It follows the code that resolves a secret at runtime,
/// <c>SecretResolver</c> in Config.Middleware.Net: the first <c>$refs:</c> of a string value, up to <c>#</c> or the end
/// of the string. Names compare as in the SQL lookup: case and spaces at the end do not count.
/// </summary>
public static class SecretReferences
{
    private static readonly Regex RefsPattern = new("\\$refs:(?<ref>[^#]*)", RegexOptions.Compiled);

    public static readonly StringComparer NameComparer = StringComparer.OrdinalIgnoreCase;

    /// <summary>The form of a secret name to compare with <see cref="NameComparer"/>.</summary>
    public static string NameKey(string name) => name.TrimEnd(' ');

    /// <summary>The names (as <see cref="NameKey"/>) in the section JSON, or <c>null</c> when it is not valid JSON.</summary>
    public static IReadOnlySet<string>? NamesIn(string json)
    {
        JToken root;
        try
        {
            root = JToken.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }

        var names = new HashSet<string>(NameComparer);
        // A section can be one string: a value without descendants.
        var tokens = root is JContainer container ? container.Descendants() : new[] { root };
        foreach (var value in tokens.OfType<JValue>())
        {
            if (value.Value is not string text) continue;
            var match = RefsPattern.Match(text);
            if (match.Success)
                names.Add(NameKey(match.Groups["ref"].Value));
        }

        return names;
    }
}
