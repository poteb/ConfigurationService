using pote.Config.Admin.Api.Auth;

namespace pote.Config.Admin.Api.Mcp;

/// <summary>
/// First middleware after Swagger (before CORS and authentication):
/// when MCP is off, <c>/mcp</c> and <c>/api/tokens*</c> answer 404 (also for anonymous requests);
/// when MCP is on, a request to <c>/mcp</c> with an <c>Origin</c> header that is not in
/// <see cref="McpOptions.AllowedOrigins"/> answers 403 and logs a warning (the origin and the remote IP only). A
/// request without <c>Origin</c> passes.
/// </summary>
public class McpGateMiddleware
{
    private static readonly PathString McpPath = new("/mcp");
    private static readonly PathString TokensPath = new("/api/tokens");

    private readonly RequestDelegate _next;
    private readonly McpOptions _options;
    private readonly bool _isOn;
    private readonly ILogger<McpGateMiddleware> _logger;

    public McpGateMiddleware(RequestDelegate next, McpOptions options, AuthSettings authSettings, ILogger<McpGateMiddleware> logger)
    {
        _next = next;
        _options = options;
        _isOn = options.IsOn(authSettings);
        _logger = logger;
    }

    public Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path;
        // StartsWithSegments is case-insensitive and matches whole segments only (/mcp-other does not match).
        var isMcp = path.StartsWithSegments(McpPath);

        if (!_isOn && (isMcp || path.StartsWithSegments(TokensPath)))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        }

        if (_isOn && isMcp)
        {
            var origin = context.Request.Headers.Origin.ToString();
            if (origin.Length > 0 && !_options.AllowedOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase))
            {
                _logger.LogWarning("MCP request rejected: Origin {Origin} is not allowed (remote IP {RemoteIp})",
                    origin, context.Connection.RemoteIpAddress?.ToString() ?? "unknown");
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            }
        }

        return _next(context);
    }
}
