# Unique application and environment names — plan

Date: 2026-12-29
Jira: DARK-67 (Minor, light mode). Branch: `DARK-67-unique-app-env-names` (from `origin/main`, 1963d6d).
Docket: `Tasks/20261229-084309-unique-app-env-names.md`.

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

| Save (`POST`, new row or existing row) | Result |
|---|---|
| Name is empty or only white space | 400, `The name must not be empty.` |
| Another row has the same name; the row is new, or its own stored name is not the same name | 409, `An application named "Shop" already exists.` / `An environment named "Test" already exists.` (the stored name of the other row) |
| Another row has the same name, but the stored name of this row was already the same name (an old duplicate) | Saved |
| All other saves | Saved |

- The name is stored trimmed.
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
3. A save of another row is accepted while an old duplicate exists.
4. A refused save changes no row and writes no audit row.
5. Proof (approved by Paw, 2026-12-29):
   - Local: `dotnet test src/Config.UnitTests/Config.UnitTests.csproj` is green, with new HTTP tests for 400 and 409.
   - Test environment: the same `POST` calls give 400 and 409, and the list is unchanged.
   - Prod: read only. The duplicate query gives no new rows.

## Tasks

### 1. The rule — `src/Config.DataProvider.Interfaces`

New `EntityNameException.cs`, as `ConfigurationSaveException.cs`: `EntityNameException(EntityNameErrorKind kind,
string message)` with the kinds `Empty` and `Taken`.

New `EntityNames.cs`, the one place of the rule, with no database access:

```csharp
/// <summary>The trimmed name to store. Throws EntityNameException when it is empty or taken.</summary>
public static string Check(string entity, string id, string? name, IEnumerable<(string Id, string Name)> stored)
```

`entity` is `"An application"` or `"An environment"`. Ids are compared with `OrdinalIgnoreCase`, because the
SQL Server `WHERE [Id] = @Id` of the upsert follows the database collation.

### 2. The providers

- SqlServer `UpsertApplication`, `UpsertEnvironment`: after the lock, read `[Id], [Name]` of all rows in the
  transaction (small tables; the parser reads all rows for each resolution), call `EntityNames.Check`, and
  write the returned name. The compare runs in C#, not in SQL, so that it is the comparison of the parser and
  does not depend on the collation. These rows also replace the separate `SELECT [Id]` that finds out if the
  row exists. An exception disposes the transaction, which is a rollback.
- File `UpsertApplication`, `UpsertEnvironment` (`File/AdminDataProvider.cs:186,212`): the same check on
  `GetApplications` / `GetEnvironments`, then the write with the trimmed name. The File provider has no lock,
  so two saves at the same time are not safe there. It is legacy.
- Document the exception on the two methods in `IAdminDataProvider.cs:49,68`.

### 3. The controllers

In both `Insert` methods, `catch (EntityNameException ex)` before `catch (Exception ex)`: `Empty` gives
`BadRequest`, `Taken` gives `Conflict`, both with `{ errors = [message] }`, through one helper in
`Helpers/`. Log at Information level, not as an error.

### 4. Tests

- `EntityNamesTests`: the table, `null`, tabs, an old duplicate with a change of case only, own row.
- `SqlServerAdminDataProviderTests` and `FileAdminDataProviderTests`: refused new row, refused rename, stored
  trimmed, old duplicate accepted, other row accepted while a duplicate exists, nothing written on a refusal.
- New `Mcp/EntityNameEndpointTests.cs` on `AdminApiFactory`: over HTTP, 400 and 409 with the exact body for
  both endpoints, list unchanged, no audit row.
- Two saves at the same time: SQLite has no `sp_getapplock`, so a unit test cannot show the wait. A test shows
  that the check runs after the lock: a subclass adds a row with the name inside `AcquireConfigurationWriteLock`,
  and the save is refused. Before the PR, run one manual check on LocalDB with 20 parallel saves of one name:
  one row is stored.

### 5. Docs

`CLAUDE.md`, *Key domain concepts*: one line about the name rule and `EntityNames`.
