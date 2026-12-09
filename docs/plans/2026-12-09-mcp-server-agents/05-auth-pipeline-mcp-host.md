# Task 05 — Auth pipeline, MCP host and integration test host

Jira DARK-47. Spec: `docs/plans/2026-12-09-mcp-server-agents-design.md`, sections
*Architecture* (MCP SDK wiring, stateless transport, JSON options, CORS, data provider
fail-fast), *Middleware order*, *Authentication on `/mcp`*, *Rollout switch and rate limit*
(rate limits, startup log lines), *Testing* (integration test host). ADR-0002, ADR-0006.
Depends on: task 04 (token data access, `McpOptions`, `McpGate`). Next: task 06.

## Goal

- `/mcp` exists (no tools yet) when MCP is on, served by the official C# MCP SDK in stateless
  Streamable HTTP mode, and only a valid Personal Access Token gets in.
- A token never establishes a REST identity; a Session never gets into `/mcp`.
- Rate limits per token and per IP on `/mcp`; endpoint CORS for REST only.
- An integration test host (WebApplicationFactory + MCP client) that later tasks reuse.

## Background (code facts)

- `Program.cs`: `AddAuthentication(AuthPolicies.SchemeName)` where `SchemeName = "LocalSession"`;
  `LocalAuthProviderSetup.ConfigureAuthentication` adds `SessionAuthenticationHandler`.
  Policies `RealUser` (fallback), `AdminOnly`, `GuestOnly` are built in `Program.cs`.
  Pipeline today: `UseSwagger`, `UseCors("allowall")`, `UseAuthentication`, `UseAuthorization`,
  `UseRateLimiter`, `MapControllers`. The `auth` rate-limit policy (10/min per IP) is applied to
  login/redeem by attribute.
- `SessionAuthenticationHandler` reads `Authorization: Bearer <token>` and looks it up in
  `Sessions`. Claims: `ClaimTypes.Name`, `ClaimTypes.Role`, `userId`, `sessionToken`, `guest`.
- `Program.cs` sets `ReferenceHandler.Preserve` on `Microsoft.AspNetCore.Http.Json.JsonOptions`.
- Program uses top-level statements (no `Program` class to reference from tests yet).
- `EnsureGuestSeeded` runs at startup through `AuthService` → `IUserDataAccess`.

## Files

Create:
- `src/Config.Admin.Api/Auth/PersonalAccessTokenAuthenticationHandler.cs`
- `src/Config.Admin.Api/Mcp/McpServerSetup.cs` (extension methods `AddConfigMcp`, `MapConfigMcp`)
- `src/Config.Admin.Api/Mcp/AgentContext.cs` (reads `tokenId`, `tokenName`, `tokenScope`,
  `name`, `userId` from the principal; `RequireScope(string)` throws an MCP tool error)
- `src/Config.UnitTests/Mcp/AdminApiFactory.cs` (WebApplicationFactory), `FakeUserDataAccess.cs`,
  `McpTestClient.cs`, `McpAuthTests.cs`
- `src/Config.UnitTests/Auth/PersonalAccessTokenAuthenticationHandlerTests.cs`

Change:
- `src/Config.Admin.Api/Config.Admin.Api.csproj` (package `ModelContextProtocol.AspNetCore`,
  newest stable; pin the version)
- `src/Config.UnitTests/Config.UnitTests.csproj` (packages `Microsoft.AspNetCore.Mvc.Testing`
  matching the ASP.NET Core version, `ModelContextProtocol` client, same version as the server)
- `src/Config.Admin.Api/Auth/AuthPolicies.cs`, `LocalAuthProviderSetup.cs`,
  `SessionAuthenticationHandler.cs`
- `src/Config.Admin.Api/Program.cs` (end with `public partial class Program;`)

## Steps

1. Handler, tests first (`PersonalAccessTokenAuthenticationHandlerTests`, NSubstitute
   `IUserDataAccess`): no header → `NoResult`; value without `cpat_` → `NoResult`; unknown hash,
   expired, deleted or guest user (data access returns `null`) → `Fail`; valid → claims `name`,
   `role` (live from `GetTokenUser` on every call: change the substitute's role between two calls
   and assert the second principal has the new role), `userId`, `tokenId`, `tokenName`,
   `tokenScope`, no `guest`; calls `TouchTokenLastUsed`. Never log the value.
2. Schemes (`AuthPolicies`: add `TokenSchemeName = "PersonalAccessToken"`, `ForwardSchemeName =
   "Bearer"`, policy `Agent`):
   - `LocalAuthProviderSetup.ConfigureAuthentication` adds the PAT scheme and a policy scheme
     (`AddPolicyScheme(ForwardSchemeName, …)` with `ForwardDefaultSelector`: bearer value
     starting with `cpat_` → `PersonalAccessToken`, else `LocalSession`).
   - `Program.cs`: `AddAuthentication(AuthPolicies.ForwardSchemeName)`.
   - `SessionAuthenticationHandler`: `cpat_` value → `NoResult` without a DB lookup (defensive).
3. Policies: `RealUser`, `AdminOnly`, `GuestOnly` and the fallback get
   `.AddAuthenticationSchemes(AuthPolicies.SchemeName)`; new `Agent` policy:
   `.AddAuthenticationSchemes(TokenSchemeName).RequireAuthenticatedUser()
   .RequireClaim("tokenId")`.
4. Rate limiting: register policy `mcp` — partition key `token:<tokenId>` when the user has the
   `tokenId` claim, else `ip:<remote ip>`; fixed window 60/min each; rejection 429. Move
   `app.UseRateLimiter()` to between `UseAuthentication()` and `UseAuthorization()`.
5. CORS: replace `app.UseCors("allowall")` with `app.UseCors()` and add
   `.RequireCors("allowall")` to `MapControllers()`. A REST CORS preflight still works (test).
6. MCP host (`McpServerSetup`), only when `McpOptions.IsOn`:
   - `services.AddMcpServer().WithHttpTransport(o => o.Stateless = true)` and the tool types
     (none yet; later tasks add `WithTools<…>()`).
   - `app.MapMcp("/mcp").RequireAuthorization(AuthPolicies.Agent).RequireRateLimiting("mcp")`.
   - Check the MCP JSON serializer is not affected by `ReferenceHandler.Preserve`: an integration
     test calls `tools/list` and asserts that the raw JSON has no `$id`. If it fails, pass the
     SDK's own serializer options explicitly.
   - Startup: log `MCP endpoint enabled at /mcp` when on; when on and no environment has
     `AgentsMayWrite`, log the warning "agents can only make changes that affect no
     environment".
   - Fail fast: MCP on and `DataProvider` is not `SqlServer` → `Log.Fatal` + throw at startup
     ("MCP requires the SqlServer data provider").
7. Integration test host (`AdminApiFactory : WebApplicationFactory<Program>`):
   - settings: `Mcp:Enabled=true` (parameterizable), `Auth:Provider=Local`,
     `DataProvider=SqlServer`, a test `EncryptionSettings:JsonEncryptionKey`.
   - services (`ConfigureTestServices`): `IUserDataAccess` → `FakeUserDataAccess` (in-memory
     users, sessions, tokens; exposes helpers `AddUser`, `AddSession`, `AddToken(user, scope,
     expires)` returning the raw value). The configuration data providers use the real SqlServer
     classes on `InMemorySqlConnectionFactory` with the test subclasses from tasks 02/04
     (`SqliteAdminDataProvider` — no write lock). This is the spec's "in-memory" data: in-memory
     SQLite, so the save-path SQL is exercised; SQL Server-only behavior stays in the task 12
     checklist. If the SqlServer `AuditLogHandler` does not run on SQLite, register a capturing
     fake for `IAuditLogHandler`.
   - `McpTestClient`: creates an MCP client over Streamable HTTP with the factory's `HttpClient`
     and an `Authorization` header; helper `CallTool(name, args)` returning the JSON result and
     `isError`. Check the client API of the pinned SDK version (transport class name and the
     constructor that takes an `HttpClient`).
8. Integration tests (`McpAuthTests`):
   - MCP on: valid token → `initialize` + `tools/list` succeed.
   - no token → 401; Session token on `/mcp` → 401; expired / revoked / regenerated-away token,
     token of a soft-deleted user, guest token → 401.
   - token on a protected REST endpoint (`GET Configurations`) → 401; token on
     `GET api/auth/provider` → 200 anonymous body.
   - Session still works on REST (regression).
   - 61 requests with one token in a minute → the 61st is 429; 61 requests without a token from
     one client → 429.
   - `Origin: https://evil.example` → 403; no `Origin` → passes.
   - MCP off (`Mcp:Enabled=false`): `/mcp` → 404 with and without a token.

## Acceptance checks

- All tests green, including every existing auth and controller test.
- No policy other than `Agent` accepts a token identity; `Agent` accepts nothing else.
- Raw MCP JSON has no `$id` properties.
