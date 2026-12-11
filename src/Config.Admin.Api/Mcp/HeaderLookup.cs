using ModelContextProtocol;
using pote.Config.DbModel;

namespace pote.Config.Admin.Api.Mcp;

/// <summary>
/// Header lookup for the MCP tools (spec: MCP tools → Header lookup): a header is given by <c>name</c> or
/// <c>id</c> among the live headers. Names match ordinal-ignore-case and are not unique in the database, so a
/// name that matches several live headers is an error that lists the ids. Errors are <see cref="McpException"/>
/// (tool errors with a plain message).
/// </summary>
public static class HeaderLookup
{
    public const string NotFound = "configuration not found";

    /// <summary>
    /// Finds the header. With <paramref name="id"/> the id decides (ordinal-ignore-case, as SQL Server compares);
    /// a <paramref name="name"/> given as well must be that header's name.
    /// </summary>
    public static ConfigurationHeader Find(IEnumerable<ConfigurationHeader> headers, string? name, string? id)
    {
        var live = headers.Where(h => !h.Deleted).ToList();
        var hasName = !string.IsNullOrWhiteSpace(name);
        var hasId = !string.IsNullOrWhiteSpace(id);

        if (!hasName && !hasId)
            throw new McpException("give the configuration's name or id");

        if (hasId)
        {
            var byId = live.FirstOrDefault(h => string.Equals(h.Id, id, StringComparison.OrdinalIgnoreCase))
                       ?? throw new McpException(NotFound);
            if (hasName && !NameEquals(byId.Name, name!))
                throw new McpException($"name '{name}' and id '{id}' refer to different configurations; call again with only the id");
            return byId;
        }

        var matches = Named(live, name!);
        return matches.Count switch
        {
            0 => throw new McpException(NotFound),
            1 => matches[0],
            _ => throw new McpException(SeveralMatch(name!, matches))
        };
    }

    /// <summary>The live headers named <paramref name="name"/> (ordinal-ignore-case).</summary>
    public static List<ConfigurationHeader> Named(IEnumerable<ConfigurationHeader> headers, string name) =>
        headers.Where(h => !h.Deleted && NameEquals(h.Name, name)).ToList();

    /// <summary>"name 'X' matches several configurations: id1, id2; call again with id".</summary>
    public static string SeveralMatch(string name, IEnumerable<ConfigurationHeader> matches) =>
        $"name '{name}' matches several configurations: {string.Join(", ", matches.Select(h => h.Id))}; call again with id";

    public static bool NameEquals(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
