using pote.Config.Admin.Api.Auth;

namespace pote.Config.Admin.Api.Mcp;

/// <summary>The <c>Mcp</c> section of appsettings: the rollout switch for the MCP endpoint and Personal Access Tokens.</summary>
public class McpOptions
{
    /// <summary>Default false. MCP is on only when this is true and the Local auth provider is active.</summary>
    public bool Enabled { get; set; }

    /// <summary>Origins allowed to call <c>/mcp</c> (exact, case-insensitive). A request without an Origin header passes.</summary>
    public string[] AllowedOrigins { get; set; } = [];

    /// <summary>Fixed-window limit per minute on <c>/mcp</c>, per token and per client IP.</summary>
    public int RequestsPerMinute { get; set; } = 60;

    /// <summary>True when MCP is enabled and the Local auth provider (the only one with token storage) is active.</summary>
    public bool IsOn(AuthSettings authSettings) =>
        Enabled && string.Equals(authSettings.Provider, "Local", StringComparison.OrdinalIgnoreCase);
}
