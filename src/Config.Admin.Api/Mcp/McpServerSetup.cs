using System.Threading.RateLimiting;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ModelContextProtocol;
using pote.Config.Admin.Api.Auth;
using pote.Config.Admin.Api.Changes;
using pote.Config.Admin.Api.Mcp.Tools;
using pote.Config.DataProvider.Interfaces;

namespace pote.Config.Admin.Api.Mcp;

/// <summary>
/// The MCP host (spec: Architecture, Rollout switch and rate limit): the official C# MCP SDK in stateless
/// Streamable HTTP mode at <c>/mcp</c>, only when MCP is on, behind the <see cref="AuthPolicies.Agent"/>
/// policy and the <see cref="RateLimitPolicy"/> rate limit.
/// </summary>
public static class McpServerSetup
{
    public const string Path = "/mcp";
    public const string RateLimitPolicy = "mcp";
    public const string DataProviderError = "MCP requires the SqlServer data provider";

    /// <summary>
    /// Fail fast before the app is built: tokens need user storage, which only the SqlServer provider has (ADR-0005).
    /// </summary>
    public static void EnsureSupportedDataProvider(bool mcpOn, string dataProviderType)
    {
        if (!mcpOn || dataProviderType.Equals("SqlServer", StringComparison.OrdinalIgnoreCase))
            return;
        var ex = new InvalidOperationException(DataProviderError);
        Serilog.Log.Fatal(ex, "Startup aborted: {Message}", ex.Message);
        throw ex;
    }

    /// <summary>
    /// Fail fast before the app is built: with MCP on, <c>Mcp:RequestsPerMinute</c> must be 1 or more (the fixed-window
    /// rate limiter needs a positive permit limit).
    /// </summary>
    public static void EnsureValidOptions(bool mcpOn, McpOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!mcpOn || options.RequestsPerMinute >= 1)
            return;
        var ex = new InvalidOperationException(
            $"Mcp:RequestsPerMinute must be 1 or more when MCP is enabled (configured: {options.RequestsPerMinute})");
        Serilog.Log.Fatal(ex, "Startup aborted: {Message}", ex.Message);
        throw ex;
    }

    /// <summary>
    /// Registers the change services (spec: Proposed Change, Revert): the <see cref="ProposedChangeStore"/> singleton,
    /// the <see cref="ConfigurationChangeService"/>, the <see cref="ProposedChangeKind.Change"/> and
    /// <see cref="ProposedChangeKind.Revert"/> rebuilders, the <see cref="IConfigurationRevertService"/> and the clock.
    /// Safe to call more than once; <c>Program.cs</c> calls it whether MCP is on or off (the UI Revert needs it).
    /// </summary>
    public static IServiceCollection AddConfigurationChanges(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ProposedChangeStore>();
        services.TryAddScoped<ConfigurationChangeService>();
        services.TryAddScoped<IConfigurationRevertService, ConfigurationRevertService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IProposalRebuilder, ChangeProposalRebuilder>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IProposalRebuilder, RevertProposalRebuilder>());
        return services;
    }

    /// <summary>Registers the MCP server and <see cref="AgentContext"/> when MCP is on; nothing otherwise.</summary>
    public static IServiceCollection AddConfigMcp(this IServiceCollection services, bool mcpOn)
    {
        if (!mcpOn)
            return services;

        services.AddHttpContextAccessor();
        services.AddScoped<AgentContext>();
        services.AddScoped<AgentReadService>();
        services.AddConfigurationChanges();
        // Stateless: no tool needs server-to-client requests or MCP sessions, and Proposed Changes carry
        // their own id, so an app-pool recycle never strands a session.
        // Tool results use the SDK's own serializer options (McpJsonUtilities.DefaultOptions), never the
        // ReferenceHandler.Preserve options that Program.cs sets for minimal APIs.
        services.AddMcpServer()
            .WithHttpTransport(o => o.Stateless = true)
            .WithTools<ReadTools>(McpJsonUtilities.DefaultOptions)
            .WithTools<WriteTools>(McpJsonUtilities.DefaultOptions);
        return services;
    }

    /// <summary>
    /// Fixed window per minute: partition <c>token:&lt;tokenId&gt;</c> for a request authenticated with a
    /// token, else <c>ip:&lt;remote ip&gt;</c> (so bad or missing tokens are limited too).
    /// </summary>
    public static RateLimitPartition<string> RateLimitPartitionFor(HttpContext httpContext, int requestsPerMinute)
    {
        var tokenId = httpContext.User.FindFirst(AuthPolicies.TokenIdClaim)?.Value;
        var key = tokenId != null
            ? "token:" + tokenId
            : "ip:" + (httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown");
        return RateLimitPartition.GetFixedWindowLimiter(key,
            _ => new FixedWindowRateLimiterOptions { PermitLimit = requestsPerMinute, Window = TimeSpan.FromMinutes(1) });
    }

    /// <summary>Maps <c>/mcp</c> when MCP is on and writes the startup log lines.</summary>
    public static async Task MapConfigMcp(this WebApplication app, bool mcpOn)
    {
        if (!mcpOn)
            return;

        app.MapMcp(Path)
            .RequireAuthorization(AuthPolicies.Agent)
            .RequireRateLimiting(RateLimitPolicy);

        app.Logger.LogInformation("MCP endpoint enabled at /mcp");
        await WarnWhenNoEnvironmentAllowsAgents(app);
    }

    private static async Task WarnWhenNoEnvironmentAllowsAgents(WebApplication app)
    {
        try
        {
            using var scope = app.Services.CreateScope();
            var environments = await scope.ServiceProvider.GetRequiredService<IEnvironmentDataAccess>()
                .GetEnvironments(CancellationToken.None);
            if (!environments.Any(e => e.AgentsMayWrite))
                app.Logger.LogWarning("No environment has \"Agents may write\" on: agents can only make changes that affect no environment");
        }
        catch (Exception ex)
        {
            // A startup log line must not stop the app.
            app.Logger.LogWarning(ex, "Could not check which environments allow agents to write");
        }
    }
}
