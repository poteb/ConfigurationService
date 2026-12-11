# Task 02 — Configuration save path

Jira DARK-47. Spec: `docs/plans/2026-12-09-mcp-server-agents-design.md`, sections *Version and
write serialization*, *Audit* (last bullet: author columns, query changes), *Update semantics
of `preview_change`* (section rows scoped to the header; name checks), *Revert* (history entry
must belong to the header), *MCP tools* (`historyId`), *Proposed Change → Apply* step 7 (the
database stamp re-check under the lock).
Depends on: task 01 (columns and models). Next: task 03.

## Goal

Make the configuration save path ready for agents, without changing what REST callers see:

- every save increments `ConfigurationHeaders.Version` in the statement that writes the header;
- `InsertConfiguration` gets save modes (legacy upsert, conditional update, conditional
  create), writes the author columns in the same statement, and offers two in-transaction
  hooks (before the write, after the write);
- section updates are scoped to the header; agent creates and renames check the name under
  the lock;
- every configuration write takes the configuration write lock;
- a `DatabaseStamp` can be read inside a transaction;
- the history query returns its row id, and a single history entry can be read for a header.

## Background (code facts)

- `AdminDataProvider.InsertConfiguration` (SqlServer): reads `Settings` (for `EncryptAllJson`)
  **before** opening the transaction, sets every section's `CreatedUtc` to `header.CreatedUtc`,
  sets `IsJsonEncrypted` from the header flag or `EncryptAllJson`, encrypts, opens a
  transaction, calls `SnapshotToHistory` (state **before** the save), upserts the header row
  (`UPDATE … WHERE Id` or `INSERT`; `UpdateUtc` as sent by the caller), then upserts each
  section by `Id` only and rewrites its junction rows.
- `DeleteConfiguration` is **synchronous** (`CreateOpenConnectionSync`, sync Dapper,
  `SnapshotToHistorySync`), then soft- or hard-deletes.
- `SnapshotToHistory` / `SnapshotToHistorySync` select an explicit header column list and
  serialize the header with Newtonsoft `JsonConvert.SerializeObject`.
- `GetHeaderHistory` selects only `[Content]`; `GetConfiguration(id)` and
  `GetAllConfigurationHeaders` select explicit column lists.
- `UserDataAccess` uses `sp_getapplock` with `@LockOwner = 'Transaction'` (resource
  `ConfigService.AdminRail`); follow that pattern.
- `ConfigurationsController.Insert` validates JSON, calls `InsertConfiguration`, clears the
  dependency-graph cache, writes a best-effort audit row.
- `IAdminDataProvider` is implemented by the SqlServer provider, the File provider **and**
  `src/Config.UnitTests/TestDataProvider.cs`. Tests: `src/Config.UnitTests/ConfigurationsControllerTests.cs`,
  `SqlServer/SqlServerAdminDataProviderTests.cs` (SQLite), `File/FileAdminDataProviderTests.cs`.

## Files

Create (in `src/Config.DataProvider.Interfaces/`):
- `SaveOptions.cs` (`SaveMode` enum + `SaveOptions`)
- `HeaderHistoryEntry.cs`
- `DatabaseStamp.cs` (record: sorted `(HeaderId, Version)` list of live headers, sorted
  application ids, sorted `(EnvironmentId, AgentsMayWrite)` list, `EncryptAllJson`; value
  equality; `ToCanonicalString()` used by task 07's fingerprint)
- `ConfigurationSaveException.cs` (kinds `VersionConflict`, `NameTaken`, `SectionNotInHeader`,
  `HeaderNotFound`, `StampChanged`)

Create (tests): `src/Config.UnitTests/SqlServer/SqliteAdminDataProvider.cs` (test subclass: no-op
write locks)

Change:
- `src/Config.DataProvider.Interfaces/IAdminDataProvider.cs`
- `src/Config.DataProvider.SqlServer/AdminDataProvider.cs`
- `src/Config.DataProvider.File/AdminDataProvider.cs`
- `src/Config.UnitTests/TestDataProvider.cs` (new members: simple in-memory or
  `NotSupportedException` where no test needs them)
- `src/Config.Admin.Api/Controllers/ConfigurationsController.cs`
- tests: `SqlServer/SqlServerAdminDataProviderTests.cs`, `ConfigurationsControllerTests.cs`,
  `File/FileAdminDataProviderTests.cs` (history return type)

## Steps

1. Types:
   - `enum SaveMode { Upsert, ConditionalUpdate, ConditionalCreate }`.
   - `class SaveOptions { SaveMode Mode = Upsert; int? ExpectedVersion; string? UpdatedBy;
     string? UpdatedByToken; string? ChangeNote; BeforeWrite; AfterWrite; }` where both hooks
     are `Func<DbConnection, DbTransaction, CancellationToken, Task>?`:
     - `BeforeWrite` runs right after the write lock, **before** the snapshot and any write
       (task 08 re-reads the `DatabaseStamp` there; a mismatch throws `StampChanged`);
     - `AfterWrite` runs after the header and sections are written, before the commit (task 08
       writes the audit row there).
     An exception in either hook rolls the transaction back.
   - `class HeaderHistoryEntry { int Id; DateTime CreatedUtc; ConfigurationHeader Header; }`.
   - `IAdminDataProvider`:
     - `Task<int> InsertConfiguration(ConfigurationHeader header, CancellationToken ct,
       SaveOptions? options = null)` — returns the new `Version`.
     - `void DeleteConfiguration(string id, bool permanent, string? deletedBy = null)`.
     - `Task<List<HeaderHistoryEntry>> GetHeaderHistory(string id, int page, int pageSize,
       CancellationToken ct)` (return type change; the controller's `headerhistory` endpoint maps
       `entry.Header` so its response stays the same).
     - `Task<HeaderHistoryEntry?> GetHeaderHistoryEntry(string headerId, int historyId,
       CancellationToken ct)` — `null` when the row does not exist **or** belongs to another
       header.
     - `Task<DatabaseStamp> ReadStamp(DbConnection conn, DbTransaction tx, CancellationToken ct)`.
2. Tests first (SQLite, through `SqliteAdminDataProvider`):
   - Upsert (no options): behaves as today; a new header gets `Version = 1`, each update adds 1
     (insert → 1, update → 2, update → 3; a row written before this change starts at 0);
     `UpdatedBy` from options; `UpdatedByToken` and `ChangeNote` cleared when `null`.
   - ConditionalUpdate with the right version: saves, returns version + 1. Stale version →
     `VersionConflict`, nothing changed (sections, history, header). Deleted header →
     `HeaderNotFound`. A rename to a name another live header has (case-insensitive, the target
     itself excluded) → `NameTaken`.
   - ConditionalCreate: inserts when no live header has the name (`Database` vs `database`
     counts as taken); `NameTaken` otherwise; a soft-deleted header with the name does not block.
   - Conditional modes set `UpdateUtc` to the server time (`DateTime.UtcNow`), ignoring the
     passed value; create also sets `CreatedUtc`.
   - A section whose `Id` exists under **another** header → `SectionNotInHeader`; the other
     header's section is unchanged.
   - `DeleteConfiguration` (soft) increments `Version`, sets `UpdatedBy`, clears
     `UpdatedByToken` and `ChangeNote`.
   - History: after two saves, `GetHeaderHistory` returns entries with `Id` and `CreatedUtc`; the
     snapshot carries `UpdatedBy`/`UpdatedByToken`/`ChangeNote` of the state it holds; the stored
     JSON has no `Version` property. `GetHeaderHistoryEntry` returns `null` for an id of another
     header.
   - Hooks: `BeforeWrite` runs before the snapshot (assert: when it throws, no history row
     exists) and sees the pre-save `Version`; `AfterWrite` runs after the sections are written;
     an exception in either rolls back everything.
   - `ReadStamp` returns the live headers' versions, application ids, environment flags and
     `EncryptAllJson`; it changes after any save.
3. Implementation in `AdminDataProvider` (SqlServer):
   - Lock members: `protected virtual Task AcquireConfigurationWriteLock(DbConnection,
     DbTransaction, CancellationToken)` and `protected virtual void
     AcquireConfigurationWriteLockSync(DbConnection, DbTransaction)` running `EXEC @rc =
     sp_getapplock @Resource = N'ConfigService.ConfigurationWrite', @LockMode = 'Exclusive',
     @LockOwner = 'Transaction', @LockTimeout = 10000;` (a negative `@rc` throws). The SQLite
     subclass overrides both with no-ops. Tasks 03 and 08 reuse them (make them `internal
     protected` or expose a small helper if another class needs them).
   - `InsertConfiguration` order inside one transaction: lock → read `Settings` (moved inside the
     transaction, so `EncryptAllJson` is read under the lock) → encrypt sections → `BeforeWrite`
     → `SnapshotToHistory` → header write → sections → `AfterWrite` → read `Version` → commit.
   - Header write by mode:
     - Upsert: today's `UPDATE`/`INSERT`, plus `Version = Version + 1` (update) or `Version = 1`
       (insert), plus the three author columns.
     - ConditionalUpdate: name check `SELECT COUNT(*) FROM ConfigurationHeaders WHERE Deleted = 0
       AND LOWER(Name) = LOWER(@Name) AND Id <> @Id` (> 0 → `NameTaken`), then `UPDATE … SET …,
       UpdateUtc = @now, Version = Version + 1 WHERE Id = @Id AND Version = @Expected AND
       Deleted = 0`; 0 rows → `HeaderNotFound` or `VersionConflict` (check which).
     - ConditionalCreate: the same name check without the `Id` condition, then `INSERT` with
       `Version = 1`, `CreatedUtc = UpdateUtc = @now`.
     - The name checks run under the write lock, so they are atomic with respect to other
       writers that take the lock (all configuration writes do after tasks 02/03).
   - Section upsert: `SELECT HeaderId FROM Configurations WHERE Id = @Id`; another header →
     `SectionNotInHeader`; else `UPDATE [Configurations] SET … WHERE [Id] = @Id AND [HeaderId] =
     @HeaderId`.
   - `DeleteConfiguration`: lock (sync) as the first statement, then today's flow; the soft delete
     sets `Version = Version + 1, UpdatedBy = @deletedBy, UpdatedByToken = NULL, ChangeNote =
     NULL`.
   - Snapshot: add `[Version], [UpdatedBy], [UpdatedByToken], [ChangeNote]` to the header selects
     in `SnapshotToHistory`, `SnapshotToHistorySync`, `GetConfiguration(id)`,
     `GetAllConfigurationHeaders`. Serialize snapshots with `JsonSerializerSettings` whose
     contract resolver skips `Version` (a small `DefaultContractResolver` subclass). (The spec
     says `[JsonIgnore]`; DbModel has no Newtonsoft reference, so the serializer setting
     implements the same rule.)
   - `GetHeaderHistory`: `SELECT [Id], [Content], [CreatedUtc]`; map to `HeaderHistoryEntry`.
     `GetHeaderHistoryEntry`: `WHERE Id = @historyId AND HeaderId = @headerId`; decrypt as
     `GetHeaderHistory` does.
   - `ReadStamp`: four portable selects on the given connection/transaction.
4. File provider: `InsertConfiguration` keeps working for `Upsert` (ignores author columns and
   hooks, returns 0); other modes, `GetHeaderHistoryEntry` and `ReadStamp` throw
   `NotSupportedException`. `GetHeaderHistory` returns entries with `Id = 0`.
5. `ConfigurationsController.Insert`: pass `new SaveOptions { UpdatedBy = User.Identity?.Name }`
   (token and note stay `null`, so a human save clears them). `Delete`: pass the user name.
   Response bodies stay the same.
6. Update `ConfigurationsControllerTests` (NSubstitute `Received()` with
   `Arg.Is<SaveOptions>(o => o.UpdatedBy == "…" && o.UpdatedByToken == null)`),
   `FileAdminDataProviderTests` and `TestDataProvider` for the new signatures.

## Acceptance checks

- All tests green; the REST responses of `Configurations` endpoints are unchanged.
- A stale `ConditionalUpdate` leaves no trace (no history row, no section change).
- A section id of another header can never be updated through `InsertConfiguration`.
- History snapshots carry the author columns and no `Version`.
- `BeforeWrite` sees the database before any write of this save.
