using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using NUnit.Framework;
using pote.Config.Admin.Api.Mcp;
using pote.Config.DbModel;

namespace pote.Config.UnitTests.Mcp;

/// <summary>
/// Authentication, rate limit, Origin, CORS and rollout switch on <c>/mcp</c> and the REST routes
/// (spec: Middleware order, Authentication on /mcp, Rollout switch and rate limit).
/// </summary>
[TestFixture]
public class McpAuthTests
{
    private AdminApiFactory _factory = null!;

    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        _factory = new AdminApiFactory(mcpEnabled: true);
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        _factory.Dispose();
    }

    private FakeUserDataAccess Users => _factory.Users;

    private static string UniqueName(string prefix) => prefix + Guid.NewGuid().ToString("N")[..8];

    private User NewUser(string role = UserRoles.User) => Users.AddUser(UniqueName("user"), role);

    private async Task<HttpStatusCode> McpStatus(string? bearer, string? origin = null)
    {
        using var http = _factory.CreateClient(bearer);
        using var response = await McpTestClient.RawPost(http, origin);
        return response.StatusCode;
    }

    // ---- /mcp with a valid token ---------------------------------------------------------------

    [Test]
    public async Task ValidToken_InitializeAndPingSucceed()
    {
        var token = Users.AddToken(NewUser());
        await using var client = new McpTestClient(_factory, token);

        await client.Initialize();
        await client.Ping();
    }

    [Test]
    public async Task ValidToken_LatestProtocolRevision_Connects()
    {
        // 2026-07-28 has no initialize handshake and no ping; the client connects with server/discover.
        var token = Users.AddToken(NewUser());
        await using var client = new McpTestClient(_factory, token);

        await client.Initialize(protocolVersion: null);
    }

    [Test]
    public async Task ValidToken_UpdatesLastUsed()
    {
        var (row, value) = Users.AddTokenRow(NewUser());

        await McpStatus(value);

        Assert.IsNotNull(Users.FindToken(row.Id)!.LastUsedUtc);
    }

    // ---- /mcp refuses everything else ----------------------------------------------------------

    [Test]
    public async Task NoToken_401()
    {
        Assert.AreEqual(HttpStatusCode.Unauthorized, await McpStatus(null));
    }

    [Test]
    public async Task SessionToken_401()
    {
        var session = Users.AddSession(NewUser(UserRoles.Admin));

        Assert.AreEqual(HttpStatusCode.Unauthorized, await McpStatus(session));
    }

    [Test]
    public async Task UnknownToken_401()
    {
        Assert.AreEqual(HttpStatusCode.Unauthorized, await McpStatus("cpat_unknownvalue0123456789"));
    }

    [Test]
    public async Task ExpiredToken_401()
    {
        var token = Users.AddToken(NewUser(), expiresUtc: DateTime.UtcNow.AddMinutes(-1));

        Assert.AreEqual(HttpStatusCode.Unauthorized, await McpStatus(token));
    }

    [Test]
    public async Task RevokedToken_401()
    {
        var (row, value) = Users.AddTokenRow(NewUser());
        Assert.AreEqual(HttpStatusCode.OK, await McpStatus(value));

        await Users.DeleteToken(row.Id, default);

        Assert.AreEqual(HttpStatusCode.Unauthorized, await McpStatus(value));
    }

    [Test]
    public async Task RegeneratedAwayToken_401_NewValueWorks()
    {
        var (row, oldValue) = Users.AddTokenRow(NewUser());

        var newValue = Users.Regenerate(row.Id);

        Assert.AreEqual(HttpStatusCode.Unauthorized, await McpStatus(oldValue));
        await using var client = new McpTestClient(_factory, newValue);
        await client.Initialize();
        await client.Ping();
    }

    [Test]
    public async Task TokenOfSoftDeletedUser_401()
    {
        var user = NewUser();
        var token = Users.AddToken(user);

        Users.SoftDelete(user);

        Assert.AreEqual(HttpStatusCode.Unauthorized, await McpStatus(token));
    }

    [Test]
    public async Task GuestToken_401()
    {
        var guest = Users.AddUser(UniqueName("guest"), UserRoles.Admin, guest: true);
        var token = Users.AddToken(guest);

        Assert.AreEqual(HttpStatusCode.Unauthorized, await McpStatus(token));
    }

    // ---- A token never establishes a REST identity ---------------------------------------------

    [Test]
    public async Task TokenOnProtectedRestEndpoint_401()
    {
        var token = Users.AddToken(NewUser(UserRoles.Admin));
        using var http = _factory.CreateClient(token);

        using var response = await http.GetAsync("/Configurations");

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Test]
    public async Task TokenOnAdminOnlyRestEndpoint_401()
    {
        var token = Users.AddToken(NewUser(UserRoles.Admin));
        using var http = _factory.CreateClient(token);

        using var response = await http.GetAsync("/api/users");

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Test]
    public async Task TokenOnLogout_401()
    {
        var token = Users.AddToken(NewUser());
        using var http = _factory.CreateClient(token);

        using var response = await http.PostAsync("/api/auth/logout", null);

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Test]
    public async Task TokenOnAnonymousEndpoint_AnonymousAndNoTokenLookup()
    {
        var (row, value) = Users.AddTokenRow(NewUser());
        using var http = _factory.CreateClient(value);
        var lookupsBefore = Users.GetTokenUserCalls;

        using var response = await http.GetAsync("/api/auth/provider");

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        StringAssert.Contains("\"type\":\"local\"", await response.Content.ReadAsStringAsync());
        Assert.AreEqual(lookupsBefore, Users.GetTokenUserCalls);
        Assert.IsNull(Users.FindToken(row.Id)!.LastUsedUtc);
    }

    // ---- Sessions on REST (regression) ---------------------------------------------------------

    [Test]
    public async Task SessionOnRest_StillWorks()
    {
        var session = Users.AddSession(NewUser());
        using var http = _factory.CreateClient(session);

        using var response = await http.GetAsync("/Configurations");

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
    }

    [Test]
    public async Task SessionLogout_StillWorks()
    {
        var session = Users.AddSession(NewUser());
        using var http = _factory.CreateClient(session);

        using var logout = await http.PostAsync("/api/auth/logout", null);
        using var after = await http.GetAsync("/Configurations");

        Assert.AreEqual(HttpStatusCode.OK, logout.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, after.StatusCode);
    }

    // ---- Origin and CORS -----------------------------------------------------------------------

    [Test]
    public async Task ForeignOrigin_403()
    {
        var token = Users.AddToken(NewUser());

        Assert.AreEqual(HttpStatusCode.Forbidden, await McpStatus(token, origin: "https://evil.example"));
    }

    [Test]
    public async Task NoOrigin_Passes()
    {
        var token = Users.AddToken(NewUser());

        Assert.AreEqual(HttpStatusCode.OK, await McpStatus(token));
    }

    [Test]
    public async Task RestCorsPreflight_StillWorks()
    {
        using var http = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/Configurations");
        request.Headers.Add("Origin", "http://localhost:5071");
        request.Headers.Add("Access-Control-Request-Method", "GET");
        request.Headers.Add("Access-Control-Request-Headers", "authorization");

        using var response = await http.SendAsync(request);

        Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);
        Assert.AreEqual("http://localhost:5071", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }

    [Test]
    public async Task Mcp_GetsNoCorsHeaders()
    {
        var token = Users.AddToken(NewUser());
        using var http = _factory.CreateClient(token);

        using var response = await McpTestClient.RawPost(http);

        Assert.IsFalse(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    // ---- Rate limit ----------------------------------------------------------------------------

    [Test]
    public async Task RateLimit_PerToken_61stRequestIs429()
    {
        using var factory = new AdminApiFactory(mcpEnabled: true, requestsPerMinute: 60);
        var token = factory.Users.AddToken(factory.Users.AddUser("ratelimited"));
        using var http = factory.CreateClient(token);

        for (var i = 1; i <= 60; i++)
        {
            using var ok = await McpTestClient.RawPost(http);
            Assert.AreEqual(HttpStatusCode.OK, ok.StatusCode, $"request {i}");
        }
        using var limited = await McpTestClient.RawPost(http);

        Assert.AreEqual(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    [Test]
    public async Task RateLimit_PerIpWithoutToken_61stRequestIs429()
    {
        using var factory = new AdminApiFactory(mcpEnabled: true, requestsPerMinute: 60);
        using var http = factory.CreateClient();

        for (var i = 1; i <= 60; i++)
        {
            using var refused = await McpTestClient.RawPost(http);
            Assert.AreEqual(HttpStatusCode.Unauthorized, refused.StatusCode, $"request {i}");
        }
        using var limited = await McpTestClient.RawPost(http);

        Assert.AreEqual(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    // ---- Rollout switch ------------------------------------------------------------------------

    [Test]
    public async Task McpOn_ProviderReportsMcpEnabled()
    {
        using var http = _factory.CreateClient();

        var body = await http.GetStringAsync("/api/auth/provider");

        StringAssert.Contains("\"mcpEnabled\":true", body);
    }

    [Test]
    public async Task McpOff_Mcp404WithAndWithoutToken()
    {
        using var factory = new AdminApiFactory(mcpEnabled: false);
        var token = factory.Users.AddToken(factory.Users.AddUser("offuser"));
        using var anonymous = factory.CreateClient();
        using var withToken = factory.CreateClient(token);

        using var anonymousResponse = await McpTestClient.RawPost(anonymous);
        using var tokenResponse = await McpTestClient.RawPost(withToken);
        var provider = await anonymous.GetStringAsync("/api/auth/provider");

        Assert.AreEqual(HttpStatusCode.NotFound, anonymousResponse.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, tokenResponse.StatusCode);
        StringAssert.Contains("\"mcpEnabled\":false", provider);
    }

    [Test]
    public void McpOn_FileDataProvider_StartupFails()
    {
        using var factory = new AdminApiFactory(mcpEnabled: true, dataProvider: "File");

        var ex = Assert.Catch<Exception>(() => factory.CreateClient());

        StringAssert.Contains(McpServerSetup.DataProviderError, ex!.ToString());
    }
}
