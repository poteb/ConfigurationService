# Task 05 — Auth pipeline, MCP host and integration test host

Jira DARK-47. Spec: `docs/plans/2026-12-09-mcp-server-agents-design.md`, sections
*Architecture* (MCP SDK wiring, stateless transport, JSON options, CORS, data provider
fail-fast), *Middleware order*, *Authentication on `/mcp`*, *Proposed Change → Store* (owner
includes the credential generation), *Rollout switch and rate limit* (rate limits, startup log
lines), *Testing* (integration test host). ADR-0002, ADR-0006.
Depends on: task 04 (token data access, `McpOptions`, `McpGate`). Next: task 06.

## Goal

- `/mcp` exists (no tools yet) when MCP is on, served by the official C# MCP SDK in stateless
  Streamable HTTP mode, and only a valid Personal Access Token gets in.
- A token never establishes a REST identity (and causes no token lookup on REST routes); a
  Session never gets into `/mcp`.
- Rate limits per token and per IP on `/mcp`; endpoint CORS for REST only.
- An integration test host (WebApplicationFactory + MCP client) that later tasks reuse.

## Background (code facts)

- `Program.cs`: `AddAuthentication(AuthPolicies.SchemeName)` where `SchemeName = "LocalSession"`;
  `LocalAuthProviderSetup.ConfigureAuthentication` adds `SessionAuthenticationHandler`.
  Policies `RealUser` (fallback), `AdminOnly`, `GuestOnly` are built in `Program.cs`.
  `AuthController.Logout` uses a bare `[Authorize]` (the **default** policy, not the fallback).
  Pipeline today: `UseSwagger`, `UseCors("allowall")`, `UseAuthentication`, `UseAuthorization`,
  `UseRateLimiter`, `MapControllers`. The `auth` rate-limit policy (10/min per IP) is applied to
  login/redeem by attribute.
- `Program.cs` reads `DataProvider`, `Auth` (and after task 04 `Mcp`) from
  `builder.Configuration` **before** `Build()`; startup then runs `EnsureGuestSeeded` through
  `AuthService` → `IUserDataAccess` (the File provider's user store throws
  `NotSupportedException`).
- `SessionAuthenticationHandler` reads `Authorization: Bearer <token>` and looks it up in
  `Sessions`. Claims: `ClaimTypes.Name`, `ClaimTypes.Role`, `userId`, `sessionToken`, `guest`.
- `Program.cs` sets `ReferenceHandler.Preserve` on `Microsoft.AspNetCore.Http.Json.JsonOptions`.
- The SqlServer `AuditLogHandler` runs on SQLite after task 03 (no `GETUTCDATE()`).

## Files

Create:
- `src/Config.Admin.Api/Auth/PersonalAccessTokenAuthenticationHandler.cs`
- `src/Config.Admin.Api/Mcp/McpServerSetup.cs` (extension methods `AddConfigMcp`, `MapConfigMcp`)
- `src/Config.Admin.Api/Mcp/AgentContext.cs` (scoped; reads the principal and the caller IP
  through `IHttpContextAccessor` — register `AddHttpContextAccessor()`; exposes `UserId`,
  `Username`, `TokenId`, `TokenName`, `TokenScope`, `TokenGeneration`, `CallerIp`;
  `RequireScope(string)` throws an MCP tool error)
- `src/Config.UnitTests/Mcp/AdminApiFactory.cs`, `FakeUserDataAccess.cs`, `McpTestClient.cs`,
  `McpAuthTests.cs`
- `src/Config.UnitTests/Auth/PersonalAccessTokenAuthenticationHandlerTests.cs`

Change:
- `src/Config.Admin.Api/Config.Admin.Api.csproj` (package `ModelContextProtocol.AspNetCore`,
  newest stable; pin the version)
- `src/Config.UnitTests/Config.UnitTests.csproj` (packages `Microsoft.AspNetCore.Mvc.Testing`
  matching the ASP.NET Core version, the `ModelContextProtocol` client package of the same
  version as the server)
- `src/Config.Admin.Api/Auth/AuthPolicies.cs`, `LocalAuthProviderSetup.cs`,
  `SessionAuthenticationHandler.cs`
- `src/Config.Admin.Api/Program.cs` (add `public partial class Program;` only if the test project
  cannot see `Program`; on net10.0 the Web SDK may already generate it — avoid analyzer warning
  ASP0027)

## Steps

1. Handler, tests first (`PersonalAccessTokenAuthenticationHandlerTests`, NSubstitute
   `IUserDataAccess`): no header → `NoResult`; value without `cpat_` → `NoResult`; unknown hash,
   expired, deleted or guest user (`GetTokenUser` returns `null`) → `Fail`; valid → claims
   `name`, `role` (live: change the substitute's role between two calls and assert the second
   principal has the new role), `userId`, `tokenId`, `tokenName`, `tokenScope`,
   `tokenGeneration` (first 16 hex characters of the stored hash; it changes on Regenerate), no
   `guest`; calls `TouchTokenLastUsed`. Never log the value.
2. Schemes (`AuthPolicies`: add `TokenSchemeName = "PersonalAccessToken"`, `ForwardSchemeName =
   "Bearer"`, policy `Agent`):
   - `LocalAuthProviderSetup.ConfigureAuthentication` adds the PAT scheme and a policy scheme
     (`AddPolicyScheme(ForwardSchemeName, …)` whose `ForwardDefaultSelector` returns
     `PersonalAccessToken` **only** when the path starts with the `/mcp` segment **and** the
     bearer value starts with `cpat_`; everything else → `LocalSession`).
   - `Program.cs`: `AddAuthentication(AuthPolicies.ForwardSchemeName)`.
   - `SessionAuthenticationHandler`: a `cpat_` value → `NoResult` without a DB lookup. So on REST
     routes, anonymous ones included, a token causes no lookup and no `LastUsedUtc` update.
3. Policies: `RealUser`, `AdminOnly`, `GuestOnly`, the fallback **and the default policy**
   (`options.DefaultPolicy`, used by bare `[Authorize]` such as `Logout`) get
   `.AddAuthenticationSchemes(AuthPolicies.SchemeName)`; the default policy otherwise keeps
   today's meaning (authenticated user). New `Agent` policy:
   `.AddAuthenticationSchemes(TokenSchemeName).RequireAuthenticatedUser()
   .RequireClaim("tokenId")`.
4. Rate limiting: policy `mcp` — partition key `token:<tokenId>` when the user has the `tokenId`
   claim, else `ip:<remote ip or "unknown">`; fixed window, `McpOptions.RequestsPerMinute`
   (default 60) per minute each; rejection 429. Move `app.UseRateLimiter()` to between
   `UseAuthentication()` and `UseAuthorization()`.
5. CORS: replace `app.UseCors("allowall")` with `app.UseCors()` and add
   `.RequireCors("allowall")` to `MapControllers()`. A REST CORS preflight still works (test).
6. MCP host (`McpServerSetup`), only when `McpOptions.IsOn`:
   - `services.AddMcpServer().WithHttpTransport(o => o.Stateless = true)`; later tasks add
     `WithTools<…>()`.
   - `app.MapMcp("/mcp").RequireAuthorization(AuthPolicies.Agent).RequireRateLimiting("mcp")`.
   - Fail fast **before** `EnsureGuestSeeded` (or before `Build()`): MCP on and `DataProvider`
     is not `SqlServer` → `Log.Fatal` + throw "MCP requires the SqlServer data provider".
   - Startup: log `MCP endpoint enabled at /mcp` when on; when on and no environment has
     `AgentsMayWrite`, log the warning "agents can only make changes that affect no
     environment".
   - The `ReferenceHandler.Preserve` check (no `$id` in tool results) is done in task 06 on a
     real tool result; an empty tool list cannot show it.
7. Integration test host (`AdminApiFactory : WebApplicationFactory<Program>`):
   - settings through `builder.UseSetting(key, value)` in `ConfigureWebHost` (they must be visible
     to the reads before `Build()`; `ConfigureAppConfiguration` is too late with minimal
     hosting): `Mcp:Enabled` (parameter), `Mcp:RequestsPerMinute` = 100000 (the 429 tests use a
     factory with 60), `Auth:Provider=Local`, `DataProvider=SqlServer`,
     `EncryptionSettings:JsonEncryptionKey` = a test key. The MCP-on and MCP-off tests prove both
     values arrive.
   - services (`ConfigureTestServices`): `IUserDataAccess` → `FakeUserDataAccess` (in-memory
     users, sessions, tokens; helpers `AddUser`, `AddSession`, `AddToken(user, scope, expires)`
     returning the raw value, `Regenerate`, `SoftDelete`). The configuration data and the audit
     handler use the real SqlServer classes on `InMemorySqlConnectionFactory`, with the SQLite
     test subclasses from tasks 02/03 (no write locks). This is the spec's "in-memory" data:
     in-memory SQLite, so the save path and audit SQL are exercised; SQL Server-only behavior is in
     task 12's checklist.
   - `McpTestClient`: an MCP client over Streamable HTTP using the factory's `HttpClient` and an
     `Authorization` header; helpers `Initialize()`, `Ping()`, `ListTools()`, `CallTool(name,
     args)` returning the raw JSON text and `isError`. Check the client API of the pinned SDK
     version (transport class name, the constructor that takes an `HttpClient`).
8. Integration tests (`McpAuthTests`):
   - MCP on: valid token → `initialize` and `ping` succeed.
   - no token → 401; Session token on `/mcp` → 401; expired / revoked / regenerated-away token,
     token of a soft-deleted user, guest token → 401.
   - token on a protected REST endpoint (`GET Configurations`) → 401; token on `POST
     api/auth/logout` → 401; token on `GET api/auth/provider` → 200 anonymous body and no
     `GetTokenUser` call on the fake.
   - Session still works on REST, including `api/auth/logout` (regression).
   - With `RequestsPerMinute = 60`: 61 requests with one token → the 61st is 429; 61 requests
     without a token → 429.
   - `Origin: https://evil.example` → 403; no `Origin` → passes.
   - MCP off: `/mcp` → 404 with and without a token.

## Acceptance checks

- All tests green, including every existing auth and controller test.
- No policy other than `Agent` (default and fallback included) accepts a token identity;
  `Agent` accepts nothing else.
