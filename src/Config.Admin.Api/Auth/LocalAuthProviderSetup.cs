using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using pote.Config.DbModel;

namespace pote.Config.Admin.Api.Auth;

/// <summary>
/// The Local (database users) auth provider: session-token authentication,
/// AuthService, guest bootstrap, Personal Access Tokens. A future Oidc provider would instead
/// register JwtBearer validation against an external authority and no local services.
/// </summary>
public class LocalAuthProviderSetup : IAuthProviderSetup
{
    private static readonly PathString McpPath = new("/mcp");

    private readonly bool _mcpEnabled;

    /// <param name="mcpEnabled">McpOptions.IsOn for this instance; served to the SPA so it can hide the Access tokens page.</param>
    public LocalAuthProviderSetup(bool mcpEnabled = false)
    {
        _mcpEnabled = mcpEnabled;
    }

    public string Type => "Local";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
        services.AddScoped<AuthService>();
        services.AddSingleton<ITokenEvents, TokenEvents>();
        services.AddScoped<TokenService>();
    }

    /// <summary>
    /// Registers the Session scheme, the Personal Access Token scheme and the default policy scheme
    /// (<see cref="AuthPolicies.ForwardSchemeName"/>) that picks between them per request.
    /// </summary>
    public void ConfigureAuthentication(AuthenticationBuilder builder)
    {
        builder.AddScheme<AuthenticationSchemeOptions, SessionAuthenticationHandler>(AuthPolicies.SchemeName, null);
        builder.AddScheme<AuthenticationSchemeOptions, PersonalAccessTokenAuthenticationHandler>(AuthPolicies.TokenSchemeName, null);
        builder.AddPolicyScheme(AuthPolicies.ForwardSchemeName, "Session or Personal Access Token",
            options => options.ForwardDefaultSelector = SelectScheme);
    }

    /// <summary>
    /// <see cref="AuthPolicies.TokenSchemeName"/> only for a <c>cpat_</c> bearer on the <c>/mcp</c> segment;
    /// everything else goes to <see cref="AuthPolicies.SchemeName"/>. So a token is known before the rate
    /// limiter runs on <c>/mcp</c>, and causes no token lookup on REST routes.
    /// </summary>
    public static string SelectScheme(HttpContext context) =>
        context.Request.Path.StartsWithSegments(McpPath) && TokenFormat.LooksLikeToken(BearerToken.Read(context.Request))
            ? AuthPolicies.TokenSchemeName
            : AuthPolicies.SchemeName;

    public object ProviderMetadata => new { type = "local", mcpEnabled = _mcpEnabled };
}
