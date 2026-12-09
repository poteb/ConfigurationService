namespace pote.Config.DbModel;

public class PersonalAccessToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public string Name { get; set; } = string.Empty;
    public byte[] TokenHash { get; set; } = [];
    public string Scope { get; set; } = TokenScopes.Read;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresUtc { get; set; }
    public DateTime? LastUsedUtc { get; set; }
}

public static class TokenScopes
{
    public const string Read = "read";
    public const string ReadWrite = "read+write";

    public static bool IsValid(string scope) => scope is Read or ReadWrite;
}
