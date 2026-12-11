namespace pote.Config.Admin.Api.Auth;

/// <summary>
/// The provider-agnostic claims contract: authorization is built exclusively on
/// name, role, and the guest claim (which only the Local provider ever issues).
/// Personal Access Tokens add the token claims; only the <see cref="Agent"/> policy accepts them.
/// </summary>
public static class AuthPolicies
{
    /// <summary>The Session scheme. Every REST policy (default and fallback included) authenticates with this scheme only.</summary>
    public const string SchemeName = "LocalSession";
    /// <summary>The Personal Access Token scheme. Only the <see cref="Agent"/> policy authenticates with it.</summary>
    public const string TokenSchemeName = "PersonalAccessToken";
    /// <summary>
    /// The default (policy) scheme: forwards a <c>cpat_</c> bearer on <c>/mcp</c> to <see cref="TokenSchemeName"/>,
    /// everything else to <see cref="SchemeName"/>.
    /// </summary>
    public const string ForwardSchemeName = "Bearer";

    /// <summary>Authenticated, not guest. The fallback policy for all endpoints.</summary>
    public const string RealUser = "RealUser";
    /// <summary>Role claim == Admin (user management).</summary>
    public const string AdminOnly = "AdminOnly";
    /// <summary>Guest claim present (only the create-first-user endpoint).</summary>
    public const string GuestOnly = "GuestOnly";
    /// <summary>A Personal Access Token identity (scheme <see cref="TokenSchemeName"/> only). Required by <c>/mcp</c>.</summary>
    public const string Agent = "Agent";

    public const string GuestClaim = "guest";
    public const string UserIdClaim = "userId";
    /// <summary>The Session token of a Session-authenticated request. Never logged or returned.</summary>
    public const string SessionTokenClaim = "sessionToken";

    public const string TokenIdClaim = "tokenId";
    public const string TokenNameClaim = "tokenName";
    public const string TokenScopeClaim = "tokenScope";
    /// <summary>First 16 hex characters of the stored token hash; changes on Regenerate.</summary>
    public const string TokenGenerationClaim = "tokenGeneration";
}
