using System.Security.Claims;
using ModelContextProtocol;
using pote.Config.Admin.Api.Auth;
using pote.Config.DbModel;

namespace pote.Config.Admin.Api.Mcp;

/// <summary>
/// The agent behind the current <c>/mcp</c> request (scoped): the Personal Access Token principal and the
/// caller IP, read through <see cref="IHttpContextAccessor"/>. Only valid on a request that passed the
/// <see cref="AuthPolicies.Agent"/> policy; a missing claim throws.
/// </summary>
public class AgentContext
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public AgentContext(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    private HttpContext HttpContext => _httpContextAccessor.HttpContext
        ?? throw new InvalidOperationException("AgentContext used outside an HTTP request.");

    private ClaimsPrincipal User => HttpContext.User;

    public Guid UserId => Guid.Parse(Claim(AuthPolicies.UserIdClaim));
    public string Username => Claim(ClaimTypes.Name);
    public Guid TokenId => Guid.Parse(Claim(AuthPolicies.TokenIdClaim));
    public string TokenName => Claim(AuthPolicies.TokenNameClaim);
    /// <summary><see cref="TokenScopes.Read"/> or <see cref="TokenScopes.ReadWrite"/>.</summary>
    public string TokenScope => Claim(AuthPolicies.TokenScopeClaim);
    /// <summary>The token's credential generation; changes on Regenerate (owner of Proposed Changes).</summary>
    public string TokenGeneration => Claim(AuthPolicies.TokenGenerationClaim);
    public string CallerIp => HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    /// <summary>
    /// Throws an MCP tool error (<see cref="McpException"/>, returned to the agent as a tool result with
    /// <c>isError</c>) when the token's scope does not cover <paramref name="scope"/>. <c>read+write</c> covers <c>read</c>.
    /// </summary>
    public void RequireScope(string scope)
    {
        if (!TokenScopes.IsValid(scope))
            throw new ArgumentException($"Unknown scope '{scope}'.", nameof(scope));

        var tokenScope = TokenScope;
        if (tokenScope == TokenScopes.ReadWrite || tokenScope == scope)
            return;

        throw new McpException($"this token has scope {tokenScope}; create a {TokenScopes.ReadWrite} token to make changes");
    }

    private string Claim(string type) => User.FindFirstValue(type)
        ?? throw new InvalidOperationException($"The current principal has no '{type}' claim; /mcp requires the Agent policy.");
}
