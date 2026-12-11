using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using pote.Config.DataProvider.Interfaces;

namespace pote.Config.Admin.Api.Auth;

/// <summary>
/// Validates Personal Access Tokens (<c>Authorization: Bearer cpat_…</c>) by the SHA-256 of the value,
/// joined to the live user row (spec: Authentication on <c>/mcp</c>). The Role is read live on each
/// request; a deleted or guest user, an expired or unknown token gets no identity. No <c>guest</c>
/// claim is ever issued. Never logs the value or its hash.
/// </summary>
public class PersonalAccessTokenAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    /// <summary>Hex characters of the stored hash that form the credential generation.</summary>
    public const int GenerationLength = 16;

    private readonly IUserDataAccess _users;

    public PersonalAccessTokenAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger, UrlEncoder encoder, IUserDataAccess users)
        : base(options, logger, encoder)
    {
        _users = users;
    }

    /// <summary>
    /// The credential generation of a token: the first <see cref="GenerationLength"/> hex characters of its
    /// stored hash. It changes on Regenerate, so state bound to it dies with the old value.
    /// </summary>
    public static string Generation(byte[] storedHash) => Convert.ToHexStringLower(storedHash)[..GenerationLength];

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var value = BearerToken.Read(Request);
        if (!TokenFormat.LooksLikeToken(value))
            return AuthenticateResult.NoResult();

        var now = TimeProvider.GetUtcNow().UtcDateTime;
        var tokenUser = await _users.GetTokenUser(TokenFormat.Hash(value!), now, Context.RequestAborted);
        if (tokenUser == null)
            return AuthenticateResult.Fail("Invalid or expired access token");

        try
        {
            await _users.TouchTokenLastUsed(tokenUser.TokenId, now, Context.RequestAborted);
        }
        catch (Exception ex) when (!(ex is OperationCanceledException && Context.RequestAborted.IsCancellationRequested))
        {
            // Best effort: "last used" is informational, so a failed write must not fail the authentication.
            Logger.LogWarning(ex, "Could not record the last use of access token {TokenId}", tokenUser.TokenId);
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.Name, tokenUser.Username),
            new(ClaimTypes.Role, tokenUser.Role),
            new(AuthPolicies.UserIdClaim, tokenUser.UserId.ToString()),
            new(AuthPolicies.TokenIdClaim, tokenUser.TokenId.ToString()),
            new(AuthPolicies.TokenNameClaim, tokenUser.TokenName),
            new(AuthPolicies.TokenScopeClaim, tokenUser.Scope),
            new(AuthPolicies.TokenGenerationClaim, Generation(tokenUser.TokenHash))
        };

        var identity = new ClaimsIdentity(claims, Scheme.Name, ClaimTypes.Name, ClaimTypes.Role);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }
}
