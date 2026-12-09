namespace pote.Config.Admin.Api.Auth;

/// <summary>Reads the value of an <c>Authorization: Bearer &lt;value&gt;</c> header. Never log the value.</summary>
public static class BearerToken
{
    private const string Prefix = "Bearer ";

    /// <summary>The trimmed bearer value, or null when the header is missing, not Bearer, or empty.</summary>
    public static string? Read(HttpRequest request)
    {
        var header = request.Headers.Authorization.ToString();
        if (string.IsNullOrEmpty(header) || !header.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
            return null;

        var value = header[Prefix.Length..].Trim();
        return value.Length == 0 ? null : value;
    }
}
