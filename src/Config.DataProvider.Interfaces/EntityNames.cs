namespace pote.Config.DataProvider.Interfaces;

/// <summary>
/// The name rule of applications, environments and API keys. A client can send a name in place of an id, and the parser takes the
/// first match, so a new or changed name must not be empty or equal to the name of another row. The comparison is that of
/// the parser (invariant culture, no case), on trimmed names. API keys have the same rule, so that two names always look different.
/// </summary>
public static class EntityNames
{
    public static string CheckApplication(string? storedId, string? name, IReadOnlyCollection<(string Id, string? Name)> stored) =>
        Check("An application", storedId, name, stored);

    public static string CheckEnvironment(string? storedId, string? name, IReadOnlyCollection<(string Id, string? Name)> stored) =>
        Check("An environment", storedId, name, stored);

    /// <summary>The length of <c>ApiKeys.Name</c>.</summary>
    private const int MaxApiKeyNameLength = 200;

    /// <summary>As the two others. The name is the key of the table, so <paramref name="storedName"/> is also the id of the row.</summary>
    public static string CheckApiKey(string? storedName, string? name, IEnumerable<string> storedNames)
    {
        var result = Check("An API key", storedName, name, storedNames.Select(n => (n, (string?)n)).ToList());
        if (result.Length > MaxApiKeyNameLength && result != storedName)
            throw new EntityNameException(EntityNameErrorKind.TooLong, $"The name is too long (at most {MaxApiKeyNameLength} characters).");
        return result;
    }

    /// <summary>The name to store. Throws <see cref="EntityNameException"/> when a new or changed name is empty or taken.</summary>
    /// <param name="entity">The start of the message, for example "An application".</param>
    /// <param name="storedId">The stored id of the row, or null for a new row.</param>
    /// <param name="name">The name to save.</param>
    /// <param name="stored">All rows, the row itself included.</param>
    private static string Check(string entity, string? storedId, string? name, IReadOnlyCollection<(string Id, string? Name)> stored)
    {
        name ??= "";

        // A name that does not change is not checked and not trimmed: a client can save all its rows at once, and one old
        // duplicate or empty name must not block the others.
        if (storedId != null && stored.Any(s => s.Id == storedId && (s.Name ?? "") == name))
            return name;

        var trimmed = name.Trim();
        // Without its white space: the comparison ignores characters such as U+200B, which Trim() keeps.
        if (Same(string.Concat(trimmed.Where(c => !char.IsWhiteSpace(c))), ""))
            throw new EntityNameException(EntityNameErrorKind.Empty, "The name must not be empty.");

        var other = stored.FirstOrDefault(s => s.Id != storedId && Same((s.Name ?? "").Trim(), trimmed));
        if (other.Id != null)
            throw Taken(entity, other.Name);

        return trimmed;
    }

    /// <summary>For a name that only the database finds equal to <paramref name="storedName"/>.</summary>
    public static EntityNameException ApiKeyNameTaken(string storedName) => Taken("An API key", storedName);

    private static EntityNameException Taken(string entity, string? storedName) =>
        new(EntityNameErrorKind.Taken, $"{entity} named \"{storedName}\" already exists.");

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.InvariantCultureIgnoreCase);
}
