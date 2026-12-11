# Task 03 — Environment flag, audit, scope writes and secret names

Jira DARK-47. Spec: `docs/plans/2026-12-09-mcp-server-agents-design.md`, sections *"Agents may
write"*, *Audit*, *MCP tools* (`list_secret_names` bullet), *Version and write serialization*
(the write lock covers configuration, application, environment, "Agents may write" and
settings writes).
Depends on: task 01 (columns), task 02 (write lock members). Next: task 04.

## Goal

- Environments carry the "Agents may write" flag (read everywhere environments are read, set
  only by an Admin through a dedicated endpoint, audited in the same transaction, under the write
  lock).
- Application and environment upserts and deletes, and the settings save, take the write lock;
  the deletes become one transaction each.
- `IAuditLogHandler` can write the token name, can write inside a given transaction, has an
  entry for token events, and its SQL runs on SQLite too.
- A names-only secret query exists.

## Background (code facts)

- `EnvironmentDataAccess` (SqlServer) and `AdminDataProvider.UpsertEnvironment` select/update
  `Id`, `Name` only. `DeleteEnvironment` / `DeleteApplication` delete junction rows and the entity
  in separate statements without a transaction. `EnvironmentsController` is
  `[Route("[controller]")]` (so the path is `Environments/…`) with the `RealUser` policy.
- `AuditLogHandler` (SqlServer) has one method per `EntityType` (`Configuration`,
  `Environment`, …, `User`); `InsertAuditLog` uses `GETUTCDATE()` (not valid on SQLite). The
  File provider has its own `AuditLogHandler`.
- `AuditLogger.AuditLog(this ControllerBase c, string id, string action,
  Func<string,string,string?,string,string,Task> func, …)` is the best-effort helper; controllers
  pass handler methods as **method groups** (for example `_auditLogHandler.AuditLogConfiguration`),
  so those methods must keep exactly five parameters.
- `AdminDataProvider.SaveSettings` saves `EncryptAllJson` without a transaction.
- The `$refs:` editor autocomplete gets secret names from `GET Secrets` (`GetAllSecretHeaders`,
  which decrypts values).

## Files

Change:
- `src/Config.DataProvider.Interfaces/IAdminDataProvider.cs`, `IAuditLogHandler.cs`,
  `ISecretDataAccess.cs`
- `src/Config.DataProvider.SqlServer/EnvironmentDataAccess.cs`, `AdminDataProvider.cs`,
  `AuditLogHandler.cs`, `SecretDataAccess.cs`
- `src/Config.DataProvider.File/` counterparts (stubs or simple implementations)
- `src/Config.UnitTests/TestDataProvider.cs` (new `IAdminDataProvider` members)
- `src/Config.Admin.Api/Controllers/EnvironmentsController.cs`
- `src/Config.Admin.Api.Model/` environment API model and `src/Config.Admin.Api/Mappers/EnvironmentMapper.cs`
- tests in `src/Config.UnitTests/SqlServer/` and `src/Config.UnitTests/Controllers/`

Create:
- `src/Config.UnitTests/Controllers/EnvironmentsControllerTests.cs` (if none exists)

## Steps

1. Tests first:
   - SQLite: `GetEnvironments` returns `AgentsMayWrite`; `UpsertEnvironment` with a changed name
     keeps the flag; `SetAgentsMayWrite(id, true, audit)` sets it and returns `false` for an
     unknown id; when the audit callback throws, the flag is unchanged.
   - SQLite: `DeleteEnvironment` / `DeleteApplication` run in one transaction (a failure in the
     last statement leaves the junction rows in place).
   - SQLite: the real `AuditLogHandler` writes rows (it no longer uses `GETUTCDATE()`); the
     6-parameter `AuditLogConfiguration` overload stores `TokenName`; the transactional variant
     writes on the given transaction and rolls back with it.
   - SQLite: `GetSecretNames` returns live secret header names only (no soft-deleted), sorted,
     and decrypts nothing (store a non-decryptable value; the call must not fail).
   - Controller: `PUT Environments/{id}/agents-may-write` with `User` role → 403 (policy through
     the attribute, as `UsersControllerTests` does); with `Admin` → 200 and an audit
     `Environment` / `AgentsMayWriteChanged` / `on`|`off` written in the same transaction; 404 for
     an unknown id.
   - Controller: `POST Environments` (upsert) does not touch the flag.
2. Audit handler:
   - Keep the five-parameter `AuditLogConfiguration(id, callerIp, username, action, content)` as
     it is (method-group call sites stay valid) and add an overload with a sixth `string?
     tokenName` parameter.
   - Add `AuditLogToken(string tokenId, string callerIp, string? username, string action, string
     content)` with `EntityType` `PersonalAccessToken`.
   - Add `Task AuditLogInTransaction(DbConnection conn, DbTransaction tx, string entityType,
     string entityId, string callerIp, string? username, string? tokenName, string action,
     string content)` that throws on failure (the caller's transaction must roll back).
   - `InsertAuditLog` and the transactional variant use a `@createdUtc` parameter
     (`DateTime.UtcNow`) instead of `GETUTCDATE()`, so the real handler runs on SQLite and the
     integration host (task 05) can use it.
   - File provider: `tokenName` ignored; `AuditLogToken` writes like the others; the
     transactional variant throws `NotSupportedException`.
   - The `AuditLogger` controller helper keeps its best-effort behavior.
3. Environment flag:
   - `EnvironmentDataAccess.GetEnvironments` / `GetEnvironment` select `AgentsMayWrite`.
   - `IAdminDataProvider.SetAgentsMayWrite(string id, bool value, Func<DbConnection,
     DbTransaction, CancellationToken, Task> audit, CancellationToken ct)` → `Task<bool>`: one
     transaction: write lock (task 02) → `UPDATE … WHERE Id` → `audit(conn, tx, ct)` → commit.
     File provider: `NotSupportedException`.
   - API model `Environment` gets `agentsMayWrite` (ignored by the mapper on the way in).
   - `EnvironmentsController`: `[HttpPut("{id}/agents-may-write")] [Authorize(Policy =
     AuthPolicies.AdminOnly)]` with body `{ value: bool }`; the audit callback calls
     `AuditLogInTransaction(…, "Environment", id, callerIp, user, null, "AgentsMayWriteChanged",
     value ? "on" : "off")`; 404 when the id is unknown.
4. Scope writes and settings under the lock:
   - `UpsertEnvironment`, `DeleteEnvironment`, `UpsertApplication`, `DeleteApplication` and
     `SaveSettings` each run in one transaction whose first statement is the write lock. The
     deletes keep their statements, now inside that transaction. Behavior for REST callers is
     unchanged. Reason (spec *Version and write serialization*): the agent apply re-checks
     application ids, environment flags and `EncryptAllJson` under the lock, so every writer of
     those must take it.
5. Secret names: `ISecretDataAccess.GetSecretNames(CancellationToken)` →
   `SELECT [Name] FROM [SecretHeaders] WHERE [Deleted] = 0 ORDER BY [Name]`. File provider: read
   names from its secret files without decrypting values.

## Acceptance checks

- All tests green; existing environment endpoints return the flag but cannot change it.
- Only an Admin can change the flag; each change and its audit row commit together.
- Application/environment/settings writes take the write lock; their deletes are atomic.
- The in-transaction audit insert rolls back with its transaction; existing method-group call
  sites compile unchanged.
- `GetSecretNames` decrypts nothing.
