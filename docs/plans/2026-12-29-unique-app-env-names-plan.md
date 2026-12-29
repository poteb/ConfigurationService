# Unique application and environment names — plan

Date: 2026-12-29
Jira: DARK-67 (Minor, light mode). Branch: `DARK-67-unique-app-env-names` (from `origin/main`, 1963d6d).
Docket: `Tasks/20261229-084309-unique-app-env-names.md`.
Approved by Paw, 2026-12-29.

## Short spec

### Goal

The Admin API refuses an empty or duplicate name of an application or environment, with a message that the
page can show.

### Cause

- `Controllers/ApplicationsController.cs:54` and `Controllers/EnvironmentsController.cs:70` save the name
  without a check. A test over HTTP shows it: a name of `""` or `"  "` gives 200.
- The tables have no unique index (`CreateScripts/01_Applications.sql`, `02_Environments.sql`).
- `src/Config.Parser/Parser.cs:40` and `:49` take the first row whose id is equal to the text, or whose name
  is equal without regard to case (`InvariantCultureIgnoreCase`). The rows have no order
  (`SqlServer/ApplicationDataAccess.cs:19`, `EnvironmentDataAccess.cs:19`). With a duplicate name, a client
  that sends the name can get the configuration of the wrong application or environment.

### The rule

"Same name" = equal after `Trim()`, with `StringComparison.InvariantCultureIgnoreCase` (the comparison of the
parser). Applications and environments are separate: an application and an environment can have the same name.

| Save (`POST`) | Result |
|---|---|
| The row exists, and the sent name is exactly its stored name | Accepted, the stored name stays as it is. No check, no trim |
| A new row or a changed name: empty, or only white space or characters that the comparison ignores | 400, `The name must not be empty.` |
| A new row or a changed name: another row has the same name | 409, `An application named "Shop" already exists.` / `An environment named "Test" already exists.` (the stored name of the other row) |
| A new row or a changed name: all other cases | Accepted, stored trimmed |

- The first line is necessary for old rows. The page of today posts **every** row at each save, in the order of
  the names, and stops at the first refusal (`lib/components/NameTablePage.svelte:53-64`). Without this line,
  one old duplicate or one old empty name blocks the save of all other rows. It also keeps an old `"Shop "` as
  it is: a trim there can make a new exact duplicate of `"Shop"`, or break a client that sends `"Shop "`.
- The body of a refusal is `{ "errors": ["<message>"] }`, as in `TokensController.cs:82` and
  `EnvironmentsController.cs:115`. The client shows this text already (`src/lib/api/client.ts:89-97`).
- After a refusal: nothing is written, no audit row, and the dependency graph cache stays.
- A `null` name gives 400 from ASP.NET before the controller runs, today and after this change. The page
  never sends `null`.

### Two users at the same time

`UpsertEnvironment` and `UpsertApplication` (`SqlServer/AdminDataProvider.cs:453`, `:517`) take an exclusive
`sp_getapplock` in their transaction before they read. The check runs in that transaction, after the lock. The
second save waits for the commit of the first save, then sees its name and is refused. Paw decided: no unique
index.

### Known limits

- The page of today posts the rows one by one. "Rename A to B and delete the old B" in one save gives 409,
  because A comes first; the same for a swap of two names. The user saves two times. The page of DARK-66 sends
  only the changed rows, with the deletes first, so only the swap stays.
- Old duplicates stay until a person renames or deletes them. Paw runs the duplicate query and decides.

### Other writers

- MCP code: does not write these tables. The only callers of the two upserts are the two controllers.
- `SetAgentsMayWrite` and `SetEnvironmentColorGroup`: do not change the name.
- `src/Config.SqlMigration/Program.cs:106,118`: a tool that fills an empty database one time. No change.

### Out of scope

The client pages (DARK-66), a unique index, a correction of old duplicates, `Parser.cs`, the name length, and
a name that is equal to the *id* of another row.

### Acceptance criteria

1. The table above, for applications and environments, in the SqlServer provider and the File provider.
2. A duplicate that differs only in case and outer spaces gives 409 over HTTP; an empty name gives 400.
3. A save of all rows, unchanged, is accepted while an old duplicate, an old empty name and an old `"Shop "`
   exist, and it changes no stored name.
4. A refused save changes no row and writes no audit row.
5. Proof (approved by Paw, 2026-12-29):
   - Local: `dotnet test src/Config.UnitTests/Config.UnitTests.csproj` is green, with new HTTP tests for 400 and 409.
   - Test environment: the same `POST` calls give 400 and 409, and the list is unchanged.
   - Prod: read only. The duplicate query (in the docket) gives no new rows, compared with its result before the deploy.

## Tasks

### 1. The rule — `src/Config.DataProvider.Interfaces`

New `EntityNameException.cs`, as `ConfigurationSaveException.cs`: `EntityNameException(EntityNameErrorKind kind,
string message)` with the kinds `Empty` and `Taken`.

New `EntityNames.cs`, the one place of the rule, with no database access:

```csharp
/// <summary>The name to store. Throws EntityNameException when a new or changed name is empty or taken.</summary>
/// <param name="storedId">The stored id of the row, or null for a new row.</param>
public static string Check(string entity, string? storedId, string? name, IReadOnlyCollection<(string Id, string? Name)> stored)
```

`entity` is `"An application"` or `"An environment"`. The provider finds the row and gives its stored id, so the
id rule stays in one place (the `WHERE [Id] = @Id` of the database). A stored `null` name (possible in a file)
counts as empty.

### 2. The providers

- SqlServer `UpsertApplication`, `UpsertEnvironment`: after the lock, read `[Id], [Name]` of all rows in the
  transaction (small tables; the parser reads all rows for each resolution), call `EntityNames.Check`, and
  write the returned name. The compare runs in C#, not in SQL, so that it is the comparison of the parser and
  does not depend on the collation. The `SELECT [Id]` that finds the row stays; its result is `storedId`.
  An exception disposes the transaction, which is a rollback.
- File `UpsertApplication`, `UpsertEnvironment` (`File/AdminDataProvider.cs:186,212`): the same check on
  `GetApplications` / `GetEnvironments`, then the write with the trimmed name. The File provider has no lock,
  so two saves at the same time are not safe there. It is legacy.
- Document the exception on the two methods in `IAdminDataProvider.cs:49,68`.

### 3. The controllers

In both `Insert` methods, `catch (EntityNameException ex)` before `catch (Exception ex)`: `Empty` gives
`BadRequest`, `Taken` gives `Conflict`, both with `{ errors = [message] }`, through one helper in
`Helpers/`. Log at Information level, not as an error.

### 4. Tests

- `EntityNamesTests`: the table, `null`, tabs, U+200B only, a change of case only (own row: accepted; when
  another row has the name: 409), and unchanged `"Shop"` + `"Shop "`.
- `SqlServerAdminDataProviderTests` and `FileAdminDataProviderTests`: refused new row, refused rename, stored
  trimmed, criterion 3, nothing written on a refusal. `FileAdminDataProviderTests` needs empty lists from the
  `GetApplications` / `GetEnvironments` substitutes in `SetUp`; its two upsert tests (`:128`, `:150`) get `null` now.
- New `Mcp/EntityNameEndpointTests.cs` on `AdminApiFactory`: over HTTP, 400 and 409 with the exact body for
  both endpoints, list unchanged, no audit row.
- Two saves at the same time: SQLite has no `sp_getapplock`, so a unit test cannot show the wait. A test shows
  that the check runs after the lock: a subclass adds a row with the name inside `AcquireConfigurationWriteLock`,
  and the save is refused. Before the PR, run one manual check on LocalDB with 20 parallel saves of one name:
  one row is stored.

### 5. Docs

`CLAUDE.md`, *Key domain concepts*: one line about the name rule and `EntityNames`.

## AI plan review (Opus, 2026-12-29)

No blockers. 4 should-fix and 4 nitpicks, all accepted:

| # | Finding | Change |
|---|---|---|
| 1 | The page posts every row, so an old empty name blocks every save | An exact unchanged name is accepted |
| 2 | Trim of an unchanged `"Shop "` can make a new exact duplicate | The same: no trim of an unchanged name |
| 3 | An id compare in C# can differ from the database | `SELECT [Id]` stays and gives `storedId` |
| 4 | Two File provider tests get `null` lists | Named in task 4 |
| 5 | Rename and delete in one save gives 409 | *Known limits* |
| 6 | A name of ignored characters only passes `Trim()` | Refused as empty |
| 7 | A file can have a `null` name | Counts as empty |
| 8 | The prod proof has no query and no baseline | Query in the docket; baseline before the deploy |
