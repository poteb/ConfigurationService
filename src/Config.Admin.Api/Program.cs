using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Df.ServiceControllerExtensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.OpenApi.Models;
using pote.Config.Admin.Api.Auth;
using pote.Config.Admin.Api.Mcp;
using pote.Config.Admin.Api.Services;
using pote.Config.DataProvider.File;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DataProvider.SqlServer;
using pote.Config.Parser;
using pote.Config.Shared;
using FileDataProvider = pote.Config.DataProvider.File.DataProvider;
using SqlServerDataProvider = pote.Config.DataProvider.SqlServer.DataProvider;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

Log.Logger = new LoggerConfiguration().WriteTo.Console().CreateBootstrapLogger();

builder.Host.UseSerilog((context ,services, configuration) => configuration
    .ReadFrom.Configuration(context.Configuration)
    .ReadFrom.Services(services).WriteTo.Console()
);

builder.Services.AddMemoryCache();
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Description = "Session token from POST api/auth/login. Authorization: Bearer <token>",
        In = ParameterLocation.Header,
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer"
    });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            new List<string>()
        }
    });
});

builder.Services.AddCors(p => p.AddPolicy("allowall", policy =>
{
    var origins = builder.Configuration.GetSection("WithOrigins").Get<string[]>();
    if (origins == null)
    {
        policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader();
        return;
    }
    policy.WithOrigins(origins).AllowAnyMethod().AllowAnyHeader();
}));

builder.Services.AddConfiguration<EncryptionSettings>(builder.Configuration);

var dataProviderType = builder.Configuration["DataProvider"] ?? "SqlServer";
if (dataProviderType.Equals("SqlServer", StringComparison.OrdinalIgnoreCase))
{
    var connStr = builder.Configuration["SqlServer:ConnectionString"];
    builder.Services.AddSingleton(new SqlConnectionFactory(connStr!));
    builder.Services.AddScoped<IApplicationDataAccess, pote.Config.DataProvider.SqlServer.ApplicationDataAccess>();
    builder.Services.AddScoped<IEnvironmentDataAccess, pote.Config.DataProvider.SqlServer.EnvironmentDataAccess>();
    builder.Services.AddScoped<ISecretDataAccess, pote.Config.DataProvider.SqlServer.SecretDataAccess>();
    builder.Services.AddScoped<IAdminDataProvider, pote.Config.DataProvider.SqlServer.AdminDataProvider>();
    builder.Services.AddScoped<IAuditLogHandler, pote.Config.DataProvider.SqlServer.AuditLogHandler>();
    builder.Services.AddScoped<IDataProvider, SqlServerDataProvider>();
    builder.Services.AddScoped<IUserDataAccess, pote.Config.DataProvider.SqlServer.UserDataAccess>();
}
else
{
    var fileDb = builder.Configuration.GetSection("FileDatabase").GetSection("Directory").Value;
    builder.Services.AddScoped<IFileHandler>(_ => new FileHandler(fileDb));
    builder.Services.AddScoped<IApplicationDataAccess, pote.Config.DataProvider.File.ApplicationDataAccess>();
    builder.Services.AddScoped<IEnvironmentDataAccess, pote.Config.DataProvider.File.EnvironmentDataAccess>();
    builder.Services.AddScoped<ISecretDataAccess, pote.Config.DataProvider.File.SecretDataAccess>();
    builder.Services.AddScoped<IAdminDataProvider, pote.Config.DataProvider.File.AdminDataProvider>();
    builder.Services.AddScoped<IAuditLogHandler, pote.Config.DataProvider.File.AuditLogHandler>();
    builder.Services.AddScoped<IDataProvider, FileDataProvider>();
    builder.Services.AddScoped<IUserDataAccess, pote.Config.DataProvider.File.UserDataAccess>();
}
builder.Services.AddScoped<IDependencyGraphService, DependencyGraphService>();
builder.Services.AddScoped<IParser, Parser>();

// Auth provider selection (ADR-0002): the app consumes claims; the provider
// decides how requests become claims. Only "Local" is implemented.
var authSettings = builder.Configuration.GetSection("Auth").Get<AuthSettings>() ?? new AuthSettings();
builder.Services.AddSingleton(authSettings);
// MCP rollout switch: on only with Mcp:Enabled and the Local provider (McpGateMiddleware returns 404 otherwise).
var mcpOptions = builder.Configuration.GetSection("Mcp").Get<McpOptions>() ?? new McpOptions();
builder.Services.AddSingleton(mcpOptions);
var mcpOn = mcpOptions.IsOn(authSettings);
// Fail fast before Build(): tokens need user storage, which only the SqlServer provider has, and the MCP rate limit
// needs Mcp:RequestsPerMinute >= 1.
McpServerSetup.EnsureSupportedDataProvider(mcpOn, dataProviderType);
McpServerSetup.EnsureValidOptions(mcpOn, mcpOptions);
IAuthProviderSetup authProvider = authSettings.Provider.Equals("Local", StringComparison.OrdinalIgnoreCase)
    ? new LocalAuthProviderSetup(mcpOn)
    : throw new InvalidOperationException($"Unknown Auth:Provider '{authSettings.Provider}'. Only 'Local' is supported.");
builder.Services.AddSingleton(authProvider);
authProvider.ConfigureServices(builder.Services, builder.Configuration);
// Default = policy scheme: "Bearer cpat_…" on /mcp → PersonalAccessToken, everything else → LocalSession.
authProvider.ConfigureAuthentication(builder.Services.AddAuthentication(AuthPolicies.ForwardSchemeName));

builder.Services.AddAuthorization(options =>
{
    // Every REST policy (default and fallback included) authenticates with the Session scheme only,
    // so a token identity never satisfies a REST endpoint. Agent accepts only a token identity.
    options.AddPolicy(AuthPolicies.RealUser, p => p.AddAuthenticationSchemes(AuthPolicies.SchemeName)
        .RequireAuthenticatedUser()
        .RequireAssertion(ctx => !ctx.User.HasClaim(c => c.Type == AuthPolicies.GuestClaim)));
    options.AddPolicy(AuthPolicies.AdminOnly, p => p.AddAuthenticationSchemes(AuthPolicies.SchemeName)
        .RequireAuthenticatedUser()
        .RequireRole(pote.Config.DbModel.UserRoles.Admin)
        .RequireAssertion(ctx => !ctx.User.HasClaim(c => c.Type == AuthPolicies.GuestClaim)));
    options.AddPolicy(AuthPolicies.GuestOnly, p => p.AddAuthenticationSchemes(AuthPolicies.SchemeName)
        .RequireAuthenticatedUser()
        .RequireClaim(AuthPolicies.GuestClaim));
    options.AddPolicy(AuthPolicies.Agent, p => p.AddAuthenticationSchemes(AuthPolicies.TokenSchemeName)
        .RequireAuthenticatedUser()
        .RequireClaim(AuthPolicies.TokenIdClaim));
    // Bare [Authorize] (e.g. logout): any authenticated Session user, as before.
    options.DefaultPolicy = new AuthorizationPolicyBuilder(AuthPolicies.SchemeName)
        .RequireAuthenticatedUser()
        .Build();
    // Endpoints without an explicit attribute require a real (non-guest) user.
    options.FallbackPolicy = options.GetPolicy(AuthPolicies.RealUser);
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // Brute-force and resource-exhaustion mitigation on the anonymous auth endpoints.
    options.AddPolicy("auth", httpContext => RateLimitPartition.GetFixedWindowLimiter(
        httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
    // /mcp: per token, or per client IP without a valid token.
    options.AddPolicy(McpServerSetup.RateLimitPolicy,
        httpContext => McpServerSetup.RateLimitPartitionFor(httpContext, mcpOptions.RequestsPerMinute));
});

// Preview and apply of changes: the UI Revert needs them with MCP off too.
builder.Services.AddConfigurationChanges();
builder.Services.AddConfigMcp(mcpOn);

builder.Services.Configure<JsonOptions>(options =>
{
    options.SerializerOptions.ReferenceHandler = ReferenceHandler.Preserve;
});

var app = builder.Build();

// Fail fast when the Local provider has no user storage (ADR-0005), then seed
// the guest bootstrap user if the store is empty.
using (var scope = app.Services.CreateScope())
{
    try
    {
        var authService = scope.ServiceProvider.GetRequiredService<pote.Config.Admin.Api.Auth.AuthService>();
        await authService.EnsureGuestSeeded(CancellationToken.None);
    }
    catch (NotSupportedException ex)
    {
        Log.Fatal(ex, "Startup aborted: {Message}", ex.Message);
        throw;
    }
}

app.UseSwagger();
app.UseSwaggerUI();

// 404 for /mcp and api/tokens* when MCP is off (before CORS and authentication, so also for
// anonymous requests); 403 for a disallowed Origin on /mcp.
app.UseMiddleware<McpGateMiddleware>();

// Endpoint CORS: the REST controllers keep the "allowall" policy; /mcp gets no CORS headers.
app.UseCors();

app.UseAuthentication();
// After authentication (the mcp policy partitions by token id), before authorization.
app.UseRateLimiter();
app.UseAuthorization();

app.MapControllers().RequireCors("allowall");
await app.MapConfigMcp(mcpOn);

app.Run();