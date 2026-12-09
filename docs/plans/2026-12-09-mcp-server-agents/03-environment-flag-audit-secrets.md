# Task 03 — Environment flag, audit and secret names

Jira DARK-47. Spec: `docs/plans/2026-12-09-mcp-server-agents-design.md`, sections *"Agents may
write"*, *Audit*, *MCP tools* (`list_secret_names` bullet), *Version and write serialization*
(the write lock also covers the "Agents may write" and settings saves).
Depends on: task 01 (columns), task 02 (write lock method, `SaveOptions.InTransaction`).
Next: task 04.

## Goal

- Environments carry the "Agents may write" flag (read everywhere environments are read, set only
  by an Admin through a dedicated endpoint, audited, under the write lock).
- `IAuditLogHandler` can write the token name and can write inside a given transaction; it has an
  entry for token events.
- A names-only secret query exists.

## Background (code facts)

- `EnvironmentDataAccess` (SqlServer) and `AdminDataProvider.UpsertEnvironment` select/update
  `Id`, `Name` only; `UpsertEnvironment` updates `Name` only. `EnvironmentsController` is open to
  both Roles (`RealUser`).
- `AuditLogHandler` (SqlServer) has one method per `EntityType` (`Configuration`,
  `Environment`, …, `User`) and inserts with `GETUTCDATE()`. The File provider has its own
  `AuditLogHandler`.
- `AuthPolicies.AdminOnly` exists; `AuditLogger.AuditLog(this ControllerBase …)` is the
  best-effort helper used by controllers.
- `AdminDataProvider.SaveSettings` saves `EncryptAllJson`.
- The `$refs:` editor autocomplete gets secret names from `GET Secrets` (`GetAllSecretHeaders`,
  which decrypts values).

## Files

Change:
- `src/Config.DataProvider.Interfaces/IAdminDataProvider.cs`, `IAuditLogHandler.cs`,
  `ISecretDataAccess.cs`
- `src/Config.DataProvider.SqlServer/EnvironmentDataAccess.cs`, `AdminDataProvider.cs`,
  `AuditLogHandler.cs`, `SecretDataAccess.cs`
- `src/Config.DataProvider.File/` counterparts (stubs or simple implementations)
- `src/Config.Admin.Api/Controllers/EnvironmentsController.cs`
- `src/Config.Admin.Api.Model/` environment API model and `src/Config.Admin.Api/Mappers/EnvironmentMapper.cs`
- tests in `src/Config.UnitTests/SqlServer/` and `src/Config.UnitTests/Controllers/`

Create:
- `src/Config.UnitTests/Controllers/EnvironmentsControllerTests.cs` (if none exists)

## Steps

1. Tests first:
   - SQLite: `GetEnvironments` returns `AgentsMayWrite`; `UpsertEnvironment` with a changed name
     keeps the flag; `SetAgentsMayWrite(id, true)` sets it and returns `false` for an unknown id.
   - SQLite: `AuditLogConfiguration(..., tokenName: "laptop")` stores `TokenName`; the
     transactional variant writes on the given transaction and rolls back with it.
   - SQLite: `GetSecretNames` returns live secret header names only (no soft-deleted), sorted,
     and never calls decryption (assert by storing a non-decryptable value).
   - Controller: `PUT environments/{id}/agents-may-write` with `User` role → 403 (policy test
     through the attribute, as `UsersControllerTests` does); with `Admin` → 200, calls
     `SetAgentsMayWrite`, writes audit `Environment` / `AgentsMayWriteChanged` / `on`|`off`.
   - Controller: `POST environments` (upsert) does not touch the flag.
2. Environment flag:
   - `EnvironmentDataAccess.GetEnvironments` / `GetEnvironment` select `AgentsMayWrite`.
   - `IAdminDataProvider.SetAgentsMayWrite(string id, bool value, CancellationToken)` →
     `Task<bool>`; SqlServer runs it in a transaction that takes the configuration write lock
     (task 02's `AcquireConfigurationWriteLock`). File provider: `NotSupportedException`.
   - `SaveSettings` takes the write lock too (spec: settings saves are serialized with
     configuration writes, because apply re-checks `EncryptAllJson`).
   - API model `Environment` gets `agentsMayWrite` (read-only in the upsert request: the mapper
     ignores it on the way in).
   - `EnvironmentsController`: new action `[HttpPut("{id}/agents-may-write")]
     [Authorize(Policy = AuthPolicies.AdminOnly)]` with body `{ value: bool }`; 404 when the id
     is unknown; audit via `this.AuditLog(id, "AgentsMayWriteChanged", …AuditLogEnvironment,
     value ? "on" : "off")`.
3. Audit handler:
   - Add an optional `string? tokenName = null` parameter to `AuditLogConfiguration` (keep other
     methods as they are; call sites compile unchanged).
   - Add `AuditLogToken(string tokenId, string callerIp, string? username, string action, string
     content)` with `EntityType` `PersonalAccessToken`.
   - Add `Task AuditLogConfigurationInTransaction(DbConnection conn, DbTransaction tx, string id,
     string callerIp, string username, string? tokenName, string action, string content)` that
     throws on failure (no try/catch: the caller's save must roll back). Use a `CreatedUtc`
     parameter (`DateTime.UtcNow`) instead of `GETUTCDATE()` so the statement also runs on
     SQLite.
   - File provider: `tokenName` ignored; `AuditLogToken` writes like the others; the
     transactional variant throws `NotSupportedException`.
   - The `AuditLogger` controller helper keeps its best-effort behavior.
4. Secret names: `ISecretDataAccess.GetSecretNames(CancellationToken)` →
   `SELECT [Name] FROM [SecretHeaders] WHERE [Deleted] = 0 ORDER BY [Name]`. File provider:
   read names from its secret files without decrypting values.

## Acceptance checks

- All tests green; existing environment endpoints return the flag but cannot change it.
- Only an Admin can change the flag; each change has an audit row.
- The in-transaction audit insert rolls back with its transaction.
- `GetSecretNames` decrypts nothing.
