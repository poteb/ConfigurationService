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

    public void ConfigureAuthentication(AuthenticationBuilder builder)
    {
        builder.AddScheme<AuthenticationSchemeOptions, SessionAuthenticationHandler>(AuthPolicies.SchemeName, null);
    }

    public object ProviderMetadata => new { type = "local", mcpEnabled = _mcpEnabled };
}
