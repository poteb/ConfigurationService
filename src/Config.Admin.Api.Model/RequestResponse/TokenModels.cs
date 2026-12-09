namespace pote.Config.Admin.Api.Model.RequestResponse;

/// <summary>An own Personal Access Token in <c>GET api/tokens</c>. The client derives "Expired" from <see cref="ExpiresUtc"/>.</summary>
public class TokenInfo
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Scope { get; set; } = string.Empty;
    public DateTime CreatedUtc { get; set; }
    public DateTime ExpiresUtc { get; set; }
    public DateTime? LastUsedUtc { get; set; }
}

/// <summary>A token in the Admin <c>GET api/tokens/all</c> list: name, owner and last use only.</summary>
public class TokenOwnerInfo
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Owner { get; set; } = string.Empty;
    public DateTime? LastUsedUtc { get; set; }
}

public class CreateTokenRequest
{
    public string Name { get; set; } = string.Empty;
    public string Scope { get; set; } = string.Empty;
    /// <summary>1–90; default 30.</summary>
    public int? ExpiresInDays { get; set; }
}

/// <summary>The token value is in this response only; it is never shown again.</summary>
public class CreateTokenResponse
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Scope { get; set; } = string.Empty;
    public DateTime ExpiresUtc { get; set; }
    public string Token { get; set; } = string.Empty;
}

public class RegenerateTokenRequest
{
    /// <summary>1–90; default 30.</summary>
    public int? ExpiresInDays { get; set; }
}
