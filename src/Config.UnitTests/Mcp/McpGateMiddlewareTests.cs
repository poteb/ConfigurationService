using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using NUnit.Framework;
using pote.Config.Admin.Api.Auth;
using pote.Config.Admin.Api.Mcp;

namespace pote.Config.UnitTests.Mcp;

[TestFixture]
public class McpGateMiddlewareTests
{
    private bool _nextCalled;

    private McpGateMiddleware Gate(bool enabled, string provider = "Local", params string[] allowedOrigins)
    {
        _nextCalled = false;
        return new McpGateMiddleware(
            _ => { _nextCalled = true; return Task.CompletedTask; },
            new McpOptions { Enabled = enabled, AllowedOrigins = allowedOrigins },
            new AuthSettings { Provider = provider });
    }

    private static DefaultHttpContext Request(string path, string? origin = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        if (origin != null)
            context.Request.Headers.Origin = origin;
        return context;
    }

    [Test]
    public void IsOn_NeedsEnabledAndLocalProvider()
    {
        Assert.IsTrue(new McpOptions { Enabled = true }.IsOn(new AuthSettings { Provider = "Local" }));
        Assert.IsFalse(new McpOptions { Enabled = false }.IsOn(new AuthSettings { Provider = "Local" }));
        Assert.IsFalse(new McpOptions { Enabled = true }.IsOn(new AuthSettings { Provider = "Oidc" }));
    }

    [Test]
    public void Defaults_OffNoOrigins60PerMinute()
    {
        var options = new McpOptions();
        Assert.IsFalse(options.Enabled);
        Assert.IsEmpty(options.AllowedOrigins);
        Assert.AreEqual(60, options.RequestsPerMinute);
    }

    [TestCase("/mcp")]
    [TestCase("/MCP")]
    [TestCase("/mcp/sub")]
    [TestCase("/api/tokens")]
    [TestCase("/api/tokens/all")]
    [TestCase("/API/Tokens/123/regenerate")]
    public async Task Off_McpAndTokenPaths_Return404_AndStop(string path)
    {
        var context = Request(path);

        await Gate(enabled: false).InvokeAsync(context);

        Assert.AreEqual(StatusCodes.Status404NotFound, context.Response.StatusCode);
        Assert.IsFalse(_nextCalled);
    }

    [Test]
    public async Task Off_ProviderNotLocal_Returns404()
    {
        var context = Request("/api/tokens");

        await Gate(enabled: true, provider: "Oidc").InvokeAsync(context);

        Assert.AreEqual(StatusCodes.Status404NotFound, context.Response.StatusCode);
        Assert.IsFalse(_nextCalled);
    }

    [TestCase("/mcp-other")]
    [TestCase("/api/tokensx")]
    [TestCase("/api/users")]
    [TestCase("/api/auth/provider")]
    [TestCase("/")]
    public async Task Off_OtherPaths_Pass(string path)
    {
        var context = Request(path);

        await Gate(enabled: false).InvokeAsync(context);

        Assert.IsTrue(_nextCalled);
        Assert.AreEqual(StatusCodes.Status200OK, context.Response.StatusCode);
    }

    [TestCase("/mcp")]
    [TestCase("/api/tokens")]
    public async Task On_NoOrigin_Passes(string path)
    {
        var context = Request(path);

        await Gate(enabled: true).InvokeAsync(context);

        Assert.IsTrue(_nextCalled);
    }

    [Test]
    public async Task On_Mcp_OriginNotAllowed_Returns403()
    {
        var context = Request("/mcp", "https://evil.example");

        await Gate(true, "Local", "https://ok.example").InvokeAsync(context);

        Assert.AreEqual(StatusCodes.Status403Forbidden, context.Response.StatusCode);
        Assert.IsFalse(_nextCalled);
    }

    [Test]
    public async Task On_Mcp_AnyOriginWithEmptyAllowList_Returns403()
    {
        var context = Request("/mcp", "null");

        await Gate(enabled: true).InvokeAsync(context);

        Assert.AreEqual(StatusCodes.Status403Forbidden, context.Response.StatusCode);
    }

    [Test]
    public async Task On_Mcp_AllowedOrigin_CaseInsensitive_Passes()
    {
        var context = Request("/mcp", "HTTPS://OK.example");

        await Gate(true, "Local", "https://ok.example").InvokeAsync(context);

        Assert.IsTrue(_nextCalled);
    }

    [Test]
    public async Task On_Mcp_OriginPrefixOfAllowed_Returns403()
    {
        var context = Request("/mcp", "https://ok.example.evil");

        await Gate(true, "Local", "https://ok.example").InvokeAsync(context);

        Assert.AreEqual(StatusCodes.Status403Forbidden, context.Response.StatusCode);
    }

    [Test]
    public async Task On_TokenEndpoints_OriginNotCheckedByTheGate()
    {
        // The REST endpoints keep their CORS behaviour; the Origin rule is for /mcp only.
        var context = Request("/api/tokens", "http://localhost:5071");

        await Gate(enabled: true).InvokeAsync(context);

        Assert.IsTrue(_nextCalled);
    }
}
