# Task 02 — Configuration save path

Jira DARK-47. Spec: `docs/plans/2026-12-09-mcp-server-agents-design.md`, sections *Version and
write serialization*, *Audit* (last bullet: author columns, query changes), *Update semantics
of `preview_change`* (section rows scoped to the header), *Revert* (history entry must belong
to the header), *MCP tools* (`historyId`).
Depends on: task 01 (columns and models). Next: task 03.

## Goal

Make the configuration save path ready for agents, without changing what REST callers see:

- every save increments `ConfigurationHeaders.Version` in the statement that writes the header;
- `InsertConfiguration` gets save modes (legacy upsert, conditional update, conditional
  create) and writes the author columns in the same statement;
- section updates are scoped to the header;
- every configuration write takes the configuration write lock;
- the history query returns its row id, and a single history entry can be read for a header.

## Background (code facts)

- `AdminDataProvider.InsertConfiguration` (SqlServer): sets every section's `CreatedUtc` to
  `header.CreatedUtc`, sets `IsJsonEncrypted` from the header flag or `Settings.EncryptAllJson`,
  encrypts, opens a transaction, calls `SnapshotToHistory` (state **before** the save), upserts
  the header row (`UPDATE … WHERE Id` or `INSERT`), then upserts each section by `Id` only and
  rewrites its junction rows.
- `DeleteConfiguration` (sync) snapshots, then soft- or hard-deletes.
- `SnapshotToHistory` / `SnapshotToHistorySync` select an explicit header column list and
  serialize the header with Newtonsoft `JsonConvert.SerializeObject`.
- `GetHeaderHistory` selects only `[Content]`; `GetConfiguration(id)` and
  `GetAllConfigurationHeaders` select explicit column lists.
- `UserDataAccess` already uses `sp_getapplock` with `@LockOwner = 'Transaction'` (resource
  `ConfigService.AdminRail`); follow that pattern.
- `ConfigurationsController.Insert` validates JSON, calls `InsertConfiguration`, clears the
  dependency-graph cache, writes a best-effort audit row. Its tests are in
  `src/Config.UnitTests/ConfigurationsControllerTests.cs`; provider tests in
  `src/Config.UnitTests/SqlServer/SqlServerAdminDataProviderTests.cs` (SQLite).

## Files

Create:
- `src/Config.DataProvider.Interfaces/SaveOptions.cs` (`SaveMode` enum + `SaveOptions`)
- `src/Config.DataProvider.Interfaces/HeaderHistoryEntry.cs`
- `src/Config.DataProvider.Interfaces/ConfigurationSaveException.cs` (`VersionConflict`,
  `NameTaken`, `SectionNotInHeader`, `HeaderNotFound` kinds)
- `src/Config.UnitTests/SqlServer/SqliteAdminDataProvider.cs` (test subclass: no-op write lock)

Change:
- `src/Config.DataProvider.Interfaces/IAdminDataProvider.cs`
- `src/Config.DataProvider.SqlServer/AdminDataProvider.cs`
- `src/Config.DataProvider.File/AdminDataProvider.cs`
- `src/Config.Admin.Api/Controllers/ConfigurationsController.cs`
- `src/Config.UnitTests/SqlServer/SqlServerAdminDataProviderTests.cs`,
  `src/Config.UnitTests/ConfigurationsControllerTests.cs`

## Steps

1. Types:
   - `enum SaveMode { Upsert, ConditionalUpdate, ConditionalCreate }`.
   - `class SaveOptions { SaveMode Mode = Upsert; int? ExpectedVersion; string? UpdatedBy;
     string? UpdatedByToken; string? ChangeNote; Func<DbConnection, DbTransaction,
     CancellationToken, Task>? InTransaction; }`. `InTransaction` is an optional callback that
     runs inside the save transaction after the header and sections are written and before the
     commit (task 03 uses it to write the audit row; task 08 uses it to re-check the database
     stamp). Keep `DbConnection`/`DbTransaction` from `System.Data.Common`.
   - `class HeaderHistoryEntry { int Id; DateTime CreatedUtc; ConfigurationHeader Header; }`.
   - `IAdminDataProvider`:
     - `Task<int> InsertConfiguration(ConfigurationHeader header, CancellationToken ct,
       SaveOptions? options = null)` — returns the new `Version`.
     - `void DeleteConfiguration(string id, bool permanent, string? deletedBy = null)`.
     - `Task<List<HeaderHistoryEntry>> GetHeaderHistory(string id, int page, int pageSize,
       CancellationToken ct)` (return type change; update the controller's `headerhistory`
       endpoint to map `entry.Header` so its response stays the same).
     - `Task<HeaderHistoryEntry?> GetHeaderHistoryEntry(string headerId, int historyId,
       CancellationToken ct)` — `null` when the row does not exist **or** belongs to another
       header.
2. Tests first (SQLite, through `SqliteAdminDataProvider`):
   - Upsert (no options): behaves as today; `Version` goes 0 → 1 → 2 over two updates; author
     columns are set from options (`UpdatedBy`), `UpdatedByToken` and `ChangeNote` are cleared
     when `null`.
   - ConditionalUpdate with the right version: saves, returns version + 1. With a stale version:
     throws `ConfigurationSaveException(VersionConflict)`, nothing changed (sections, history,
     header), transaction rolled back. Deleted header: `HeaderNotFound`.
   - ConditionalCreate: inserts when no live header has the name (case-insensitive: `Database`
     vs `database`); throws `NameTaken` otherwise; a soft-deleted header with the name does not
     block.
   - A section whose `Id` exists under **another** header: throws `SectionNotInHeader`; the other
     header's section is unchanged.
   - `DeleteConfiguration` (soft) increments `Version` and sets `UpdatedBy`.
   - History: after two saves, `GetHeaderHistory` returns entries with `Id` and `CreatedUtc`,
     the snapshot carries `UpdatedBy`/`UpdatedByToken`/`ChangeNote` of the state it holds, and
     the stored JSON has no `Version` property. `GetHeaderHistoryEntry` returns `null` for an
     id of another header.
   - `InTransaction` callback: runs inside the transaction; when it throws, the save is rolled
     back.
3. Implementation in `AdminDataProvider` (SqlServer):
   - `protected virtual Task AcquireConfigurationWriteLock(DbConnection, DbTransaction,
     CancellationToken)` = `EXEC sp_getapplock @Resource = N'ConfigService.ConfigurationWrite',
     @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;` (check the
     return code; a negative code throws). Call it as the first statement of the transaction in
     `InsertConfiguration` and `DeleteConfiguration`.
   - Header write by mode:
     - Upsert: today's `UPDATE`/`INSERT`, plus `Version = Version + 1` (update) or `Version = 1`
       (insert), plus the three author columns.
     - ConditionalUpdate: `UPDATE … SET …, Version = Version + 1 WHERE Id = @Id AND Version =
       @Expected AND Deleted = 0`; 0 rows → find out why (`HeaderNotFound` vs
       `VersionConflict`) and throw; the transaction is rolled back.
     - ConditionalCreate: `SELECT COUNT(*) FROM ConfigurationHeaders WHERE Deleted = 0 AND
       LOWER(Name) = LOWER(@Name)` (portable to SQLite) inside the transaction, after the lock;
       > 0 → `NameTaken`. Then `INSERT` with `Version = 1`.
     - Order in the transaction: lock → `SnapshotToHistory` (it must hold the state before the
       save) → header write → sections. A failed conditional update rolls the snapshot back with
       the rest. The affected-row check of the conditional update makes the version check
       atomic.
   - Section upsert: `UPDATE [Configurations] SET … WHERE [Id] = @Id AND [HeaderId] = @HeaderId`;
     if the id exists under another header (check with `SELECT HeaderId FROM Configurations WHERE
     Id = @Id` first), throw `SectionNotInHeader`.
   - After sections: call `options.InTransaction` when set; then read `Version` of the header in
     the transaction and return it after commit.
   - Snapshot: add `[Version], [UpdatedBy], [UpdatedByToken], [ChangeNote]` to the header
     selects in `SnapshotToHistory`, `SnapshotToHistorySync`, `GetConfiguration(id)`,
     `GetAllConfigurationHeaders`. Serialize the snapshot with `JsonSerializerSettings` whose
     contract resolver skips the `Version` property (a small `DefaultContractResolver` subclass).
     The spec says `[JsonIgnore]`; DbModel has no Newtonsoft reference, so the serializer setting
     implements the same rule.
   - `GetHeaderHistory`: `SELECT [Id], [Content], [CreatedUtc]`; map to `HeaderHistoryEntry`.
   - `GetHeaderHistoryEntry`: `WHERE Id = @historyId AND HeaderId = @headerId`; decrypt as
     `GetHeaderHistory` does.
4. File provider: `InsertConfiguration` keeps working for `Upsert` (ignore author columns,
   return 0); other modes throw `NotSupportedException`. `GetHeaderHistory` returns entries with
   `Id = 0`; `GetHeaderHistoryEntry` throws `NotSupportedException`.
5. `ConfigurationsController.Insert`: pass `new SaveOptions { UpdatedBy = User.Identity?.Name }`
   (token and note stay `null`, so a human save clears them). `Delete`: pass the user name.
   Response bodies stay the same.
6. Update `ConfigurationsControllerTests` for the new signatures (NSubstitute `Received()`
   with `Arg.Is<SaveOptions>(o => o.UpdatedBy == "…" && o.UpdatedByToken == null)`).

## Acceptance checks

- All tests green; the REST responses of `Configurations` endpoints are unchanged (existing
  controller tests pass without changes to their asserted bodies).
- A stale `ConditionalUpdate` leaves no trace (no history row, no section change).
- A section id of another header can never be updated through `InsertConfiguration`.
- History snapshots carry the author columns and no `Version`.
