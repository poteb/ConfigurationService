# Task 04 — Token store, service and endpoints

Jira DARK-47. Spec: `docs/plans/2026-12-09-mcp-server-agents-design.md`, sections *Personal
Access Tokens* (*Lifecycle*, *Format and storage*, *REST endpoints*), *Architecture* (MCP is on
only with `Mcp:Enabled` and the Local provider; `Origin` check), *Middleware order*
(`UseMcpGate`), *Rollout switch and rate limit* (404 when off), *Audit* (token events).
ADR-0006. Depends on: task 01 (table, model), task 03 (`AuditLogToken`). Next: task 05.

## Goal

Real Users can create, list, regenerate and revoke Personal Access Tokens through REST
(Session auth), Admins can list all tokens and revoke any. Tokens are stored hashed. User
soft delete and reset redemption delete tokens. A gate middleware returns 404 for `/mcp` and
`api/tokens*` when MCP is off, and 403 for a disallowed `Origin` on `/mcp`. Validation of
tokens on `/mcp` (the auth scheme) is task 05.

## Background (code facts)

- `IUserDataAccess` / `UserDataAccess` (SqlServer) hold users, invites, resets, sessions.
  `SoftDeleteUser` runs in a transaction with the `ConfigService.AdminRail` applock and deletes
  `Sessions` and `PasswordResets` rows. Hard delete cascades by FK. `CleanupExpired` uses
  bounded `DELETE TOP`.
- `AuthService.RedeemReset` calls `DeleteSessionsForUser`; `ChangePassword` calls
  `DeleteOtherSessionsForUser`.
- `TokenGenerator` (Auth/) makes random url-safe tokens for sessions and invites.
- `UsernameRules` shows the validation style; `UsersController` shows the controller,
  audit and policy style; tests in `src/Config.UnitTests/Auth/` and `Controllers/`.
- `AuthController.GetProvider` returns `IAuthProviderSetup.ProviderMetadata` (anonymous).
- `Program.cs` binds `AuthSettings` from `Auth`.

## Files

Create:
- `src/Config.Admin.Api/Mcp/McpOptions.cs` (`Enabled`, `AllowedOrigins: string[]`,
  `IsOn(AuthSettings)` → `Enabled && Provider == "Local"`)
- `src/Config.Admin.Api/Mcp/McpGateMiddleware.cs`
- `src/Config.Admin.Api/Auth/TokenService.cs`, `TokenNameRules.cs`, `TokenFormat.cs`
- `src/Config.Admin.Api/Controllers/TokensController.cs`
- request/response models in `src/Config.Admin.Api.Model/` (follow existing `RequestResponse`)
- tests: `src/Config.UnitTests/Auth/TokenServiceTests.cs`, `TokenNameRulesTests.cs`,
  `TokenFormatTests.cs`, `src/Config.UnitTests/Controllers/TokensControllerTests.cs`,
  `src/Config.UnitTests/Mcp/McpGateMiddlewareTests.cs`,
  `src/Config.UnitTests/SqlServer/SqlServerTokenDataAccessTests.cs` +
  `SqliteUserDataAccess.cs` (test subclass)

Change:
- `src/Config.DataProvider.Interfaces/IUserDataAccess.cs` (token methods, `TokenUser` result)
- `src/Config.DataProvider.SqlServer/UserDataAccess.cs`, `src/Config.DataProvider.File/UserDataAccess.cs`
- `src/Config.Admin.Api/Auth/AuthService.cs` (reset deletes tokens)
- `src/Config.Admin.Api/Auth/LocalAuthProviderSetup.cs` (register `TokenService`; metadata gets
  `mcpEnabled`)
- `src/Config.Admin.Api/Program.cs` (bind `McpOptions` from `Mcp`, `app.UseMiddleware<McpGateMiddleware>()`
  as the first middleware after Swagger, before `UseCors`)
- `src/Config.Admin.Api/appsettings.json` (`"Mcp": { "Enabled": false, "AllowedOrigins": [] }`)

## Steps

1. Token format (`TokenFormat`), tests first: `Create()` → `cpat_` + base64url of 32 random
   bytes (`RandomNumberGenerator`); `Hash(string value)` → SHA-256 over the UTF-8 bytes;
   `LooksLikeToken(value)` → starts with `cpat_`. Test: prefix, length, uniqueness, stable hash.
2. Name rules (`TokenNameRules.Validate(name)` → error or null): trimmed, 1–50 chars, letters,
   digits, `. - _`. Tests for edges.
3. Data access (`IUserDataAccess`), SQL in `UserDataAccess`:
   - `InsertToken(PersonalAccessToken t, int maxPerUser, ct)` → enum `Created | UserNotLive |
     LimitReached | NameTaken`. One transaction: `protected virtual` lock-and-check statement
     `SELECT [Id] FROM [Users] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = @UserId AND [Deleted] = 0
     AND [IsGuest] = 0` (no row → `UserNotLive`), count of the user's tokens (≥ max →
     `LimitReached`), insert (unique violation on (`UserId`, `Name`) → `NameTaken`).
   - `RegenerateToken(Guid tokenId, Guid ownerId, byte[] newHash, DateTime expiresUtc, ct)` →
     `bool`: same lock-and-check of the owner, then `UPDATE … SET TokenHash, ExpiresUtc,
     LastUsedUtc = NULL WHERE Id = @tokenId AND UserId = @ownerId`.
   - `GetTokenUser(byte[] hash, DateTime now, ct)` → `TokenUser?` (`TokenId`, `TokenName`,
     `Scope`, `UserId`, `Username`, `Role`, `ExpiresUtc`): join `Users` with `Deleted = 0 AND
     IsGuest = 0 AND ExpiresUtc > @now`.
   - `GetTokensForUser(Guid userId, ct)`, `GetAllTokens(ct)` (with owner username),
     `GetToken(Guid id, ct)`, `DeleteToken(Guid id, ct)` → `bool`,
     `DeleteTokensForUser(Guid userId, ct)`,
     `TouchTokenLastUsed(Guid id, DateTime now, ct)` (guarded update: `WHERE Id = @id AND
     (LastUsedUtc IS NULL OR LastUsedUtc < @cutoff)`, cutoff = now − 1 minute),
     `CleanupExpiredTokens(DateTime cutoff, ct)` (SQL Server only, `DELETE TOP (1000) … WHERE
     ExpiresUtc < @cutoff`, cutoff = now − 30 days).
   - `SoftDeleteUser`: add `DELETE FROM [PersonalAccessTokens] WHERE [UserId] = @id` in its
     transaction (next to Sessions and PasswordResets).
   - SQLite tests via `SqliteUserDataAccess` (overrides the lock-and-check SQL without hints):
     insert/get by hash, expired token not returned, user soft-deleted → not returned and
     `InsertToken` → `UserNotLive`, limit, duplicate name (case-insensitive), regenerate keeps
     `Id` and old hash no longer matches, touch throttle, soft delete removes tokens.
   - File provider: `NotSupportedException` for all token methods.
4. `TokenService` (scoped; tests with NSubstitute `IUserDataAccess` and `IAuditLogHandler`):
   - `Create(userId, username, name, scope, expiresInDays)` → validates name, scope (`read` |
     `read+write`), days (1–90, default 30); generates value; stores hash; returns value once;
     audit `TokenCreated` (content: name, scope, expiry; never the value). Also runs
     `CleanupExpiredTokens` best-effort.
   - `Regenerate(tokenId, ownerId, expiresInDays)` → new value; audit `TokenRegenerated`; raises
     a `TokenInvalidated(tokenId)` event (an `ITokenEvents` singleton with a C# event or a list of
     subscribers; task 08's `ProposedChangeStore` subscribes to drop pending changes).
   - `Revoke(tokenId, actingUserId, isAdmin)` → owner or Admin; audit `TokenRevoked` with
     content `by owner` or `by admin <name>`; raises `TokenInvalidated`.
   - `ListOwn(userId)` (with `expired` flag), `ListAll()` (name, owner, last used only).
5. `AuthService.RedeemReset`: call `DeleteTokensForUser` next to `DeleteSessionsForUser`.
   `ChangePassword`: unchanged (tokens are kept). Tests in `AuthServiceTests` for both.
6. `TokensController` (`[Route("api/tokens")]`, `RealUser` policy; responses with token values
   set `Cache-Control: no-store`):
   - `GET` own list; `POST` create `{name, scope, expiresInDays?}` → 200 with value, 400 on
     rule errors, 409 on `NameTaken`, 400 on `LimitReached`;
   - `POST {id}/regenerate {expiresInDays?}` → owner only (404 otherwise);
   - `DELETE {id}` → owner or Admin (404 otherwise);
   - `GET all` with `AdminOnly`.
   Controller tests as in `UsersControllerTests` (principal with claims, NSubstitute service or
   data access).
7. `McpGateMiddleware` (tests with `DefaultHttpContext`):
   - when `!McpOptions.IsOn`: path `/mcp` (and below) or `/api/tokens` (and below) → 404, no
     further middleware runs;
   - when on and path is `/mcp`: an `Origin` header not in `AllowedOrigins` (exact,
     case-insensitive) → 403; no `Origin` → pass.
8. Provider metadata: `LocalAuthProviderSetup.ProviderMetadata` becomes
   `{ type = "local", mcpEnabled = <McpOptions.IsOn> }` (pass the options into the setup, or
   build the anonymous object in `AuthController.GetProvider`; keep `IAuthProviderSetup` as is
   if possible).

## Acceptance checks

- All tests green.
- Only hashes are stored; the value appears only in the create/regenerate responses.
- With `Mcp:Enabled=false` (default), `GET api/tokens` without credentials → 404.
- A token row cannot outlive its user's soft delete (lock-and-check test), and reset redemption
  deletes tokens; own password change keeps them.
- Audit rows for create, regenerate, revoke never contain the value.
