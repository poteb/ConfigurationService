using pote.Config.Admin.Api.Auth;

namespace pote.Config.Admin.Api.Mcp;

/// <summary>
/// First middleware after Swagger (before CORS and authentication):
/// when MCP is off, <c>/mcp</c> and <c>/api/tokens*</c> answer 404 (also for anonymous requests);
/// when MCP is on, a request to <c>/mcp</c> with an <c>Origin</c> header that is not in
/// <see cref="McpOptions.AllowedOrigins"/> answers 403. A request without <c>Origin</c> passes.
/// </summary>
public class McpGateMiddleware
{
    private static readonly PathString McpPath = new("/mcp");
    private static readonly PathString TokensPath = new("/api/tokens");

    private readonly RequestDelegate _next;
    private readonly McpOptions _options;
    private readonly bool _isOn;

    public McpGateMiddleware(RequestDelegate next, McpOptions options, AuthSettings authSettings)
    {
        _next = next;
        _options = options;
        _isOn = options.IsOn(authSettings);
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
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            }
        }

        return _next(context);
    }
}
