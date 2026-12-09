namespace pote.Config.Admin.Api.Auth;

public static class TokenNameRules
{
    public const int MaxLength = 50;

    /// <summary>
    /// Null (with the trimmed name in the out parameter) when valid, otherwise a human-readable
    /// reason. Allowed characters: letters, digits, . - _ — the name is shown on the page and
    /// in the audit log, so it must be short and safe to display.
    /// </summary>
    public static string? Validate(string? raw, out string trimmed)
    {
        trimmed = (raw ?? string.Empty).Trim();
        if (trimmed.Length == 0)
            return "Token name is required.";
        if (trimmed.Length > MaxLength)
            return $"Token name must be at most {MaxLength} characters.";
        if (!trimmed.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_'))
            return "Token name may only contain letters, digits, and . - _";
        return null;
    }
}
