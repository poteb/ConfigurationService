# Section history author — plan

Date: 2026-12-11
Jira: DARK-50 (Minor, light mode). Branch: `feature/DARK-50-section-history-author` (from `main` after PR #220).
Docket: `Tasks/20261211-102310-section-history-author.md`.

## Short spec

### Goal

The per-section **History** panel (`SectionHistoryPanel.svelte`) shows who made each change and the
change note, in the same display form as the header **Version history**.

### Author rule (grill decision)

A section history entry is one row of `ConfigurationHeaderHistory`: the header state before a save,
filtered to one section. The entry shows the author of the state it holds: `UpdatedBy`,
`UpdatedByToken` and `ChangeNote` of the header snapshot in `ConfigurationHeaderHistory.Content`.
This is the same rule as the "Replaced" rows of the header Version history
(`ConfigurationRevertService`: `UpdatedByDisplay(e.Header.UpdatedBy, e.Header.UpdatedByToken)`).

Display form, from `AgentReadService.UpdatedByDisplay` (server) and `authorLabel` (client):

| Snapshot | Shown author |
|---|---|
| `UpdatedBy` set, no token | `<user>` |
| `UpdatedBy` and `UpdatedByToken` set (agent save) | `<user> (token: <token name>)` |
| No `UpdatedBy` (rows from before DARK-47, file provider) | `unknown` |

The change note is shown only when the snapshot has one.

### Scope

- Data provider interface: `GetConfigurationHistory` returns the section and the author fields of
  its snapshot (new class `SectionHistoryEntry`). SqlServer and File providers fill it from the
  snapshot that they deserialize already. No schema change, no new SQL.
- Admin API: `POST Configurations/history` response items get two additive fields, `updatedBy`
  (display form, never empty: `unknown` when no author) and `changeNote` (null when none). All
  existing fields stay as they are.
- WebClient: regenerate `generated.d.ts`; `SectionHistoryPanel` shows the author on each entry line
  and the change note under it.

### Out of scope

- The header Version history panel (it shows author and note already).
- Date formatting in `SectionHistoryPanel` (DARK-51 changes it on its own branch). This plan does not
  change the date line, so the merge conflict stays small.
- The MCP tool `get_configuration_history` (it reads header history, not section history).
- The entry time. Finding, not changed here: the panel shows the section's `createdUtc`, and the
  SqlServer save sets every section's `CreatedUtc` to the header's `CreatedUtc`. So all entries of a
  section can show the same time. This is a question for the developer (see the docket), not part of
  DARK-50.

### Acceptance criteria

1. Each entry of the section History panel shows the author: `<user>`, `<user> (token: <token name>)`
   for an agent save, `unknown` when the snapshot has no author.
2. An entry with a change note shows the note; an entry without one shows no note text.
3. `POST Configurations/history` keeps every existing field; it adds `updatedBy` and `changeNote`.
4. Build and all tests green: `dotnet build src/Config.sln`,
   `dotnet test src/Config.UnitTests/Config.UnitTests.csproj`, and in `src/Config.Admin.WebClient`
   `npm run check`, `npm test`, `npm run test:e2e`.
5. **Proof** (approved by Paw, 2026-12-11):
   - Test02, after the deploy: open Base-TurplanService-1 → its section → History → Load. The entry
     with `"McpChecklistProbe": "M5"` shows author `Paw (token: Claude)` and the note
     `DARK-47 checklist M5: add test key McpChecklistProbe (will be reverted)`; older entries show
     `unknown`.
   - Locally: a unit test of the section history endpoint (step 3, test B) and an e2e test of the
     panel (step 5) show the same.

## Files

Create:
- `src/Config.DataProvider.Interfaces/SectionHistoryEntry.cs`
- `src/Config.Admin.Api.Model/ConfigurationHistoryEntry.cs`
- `src/Config.UnitTests/Controllers/SectionHistoryEndpointTests.cs`
- `src/Config.Admin.WebClient/e2e/section-history.spec.ts`

Change:
- `src/Config.DataProvider.Interfaces/IAdminDataProvider.cs`
- `src/Config.DataProvider.SqlServer/AdminDataProvider.cs` (`GetConfigurationHistory` only)
- `src/Config.DataProvider.File/AdminDataProvider.cs` (`GetConfigurationHistory` only)
- `src/Config.Admin.Api.Model/RequestResponse/ConfigurationHistoryResponse.cs`
- `src/Config.Admin.Api/Controllers/ConfigurationsController.cs` (section `GetHistory` only)
- `src/Config.UnitTests/TestDataProvider.cs`, `ConfigurationsControllerTests.cs`,
  `SqlServer/SqlServerAdminDataProviderTests.cs`, `File/FileAdminDataProviderTests.cs`
- `src/Config.Admin.WebClient/src/lib/api/generated.d.ts` (regenerated)
- `src/Config.Admin.WebClient/src/lib/components/SectionHistoryPanel.svelte`
- `src/Config.Admin.WebClient/e2e/mocks.ts`

## Steps

Each step ends with a build and the tests of the touched layer green, and one commit with the
message prefix `DARK-50:`. TDD: write the test first, see it fail, then the code.

### 1. Data provider: `SectionHistoryEntry`

1. New class in `Config.DataProvider.Interfaces` (next to `HeaderHistoryEntry`):

   ```csharp
   /// <summary>One section in one header history snapshot, with the author of that snapshot state.</summary>
   public class SectionHistoryEntry
   {
       /// <summary>The section state, decrypted.</summary>
       public Configuration Section { get; set; } = new();
       /// <summary>The author of the header state that holds this section state; null when none is stored.</summary>
       public string? UpdatedBy { get; set; }
       /// <summary>The token name of an agent save; null for a human save.</summary>
       public string? UpdatedByToken { get; set; }
       /// <summary>The change note of that save; null when none.</summary>
       public string? ChangeNote { get; set; }
   }
   ```

   The name `SectionHistoryEntry` follows the glossary term "Configuration Section" and does not clash
   with the API model `ConfigurationHistoryEntry` (step 2); the controller imports both namespaces.
2. `IAdminDataProvider.GetConfigurationHistory` returns `Task<List<SectionHistoryEntry>>`. Add an XML
   summary: "History of one section: its state in each header history entry that holds it, newest
   first, with the author of that state."
3. SqlServer `GetConfigurationHistory`: build a `SectionHistoryEntry` from `header` (the snapshot
   it deserializes now) and the matched section. Keep the SQL, the paging, the skip of entries
   without the section and the final order exactly as they are (the order now sorts on
   `e.Section.CreatedUtc`; `OrderByDescending` is stable, so equal times keep the SQL order).
4. File `GetConfigurationHistory`: the same mapping. File snapshots have no author (the file provider
   ignores author columns), so the fields are null → `unknown`.
5. `TestDataProvider.GetConfigurationHistory`: return type only.
6. Controller, so the solution builds at the end of this step: `GetHistory(ConfigurationHistoryRequest)`
   passes `history.Select(e => e.Section).ToList()` to the mapper. Step 2 replaces this line.
7. Tests:
   - Change the existing SqlServer and File `GetConfigurationHistory_*` tests to read
     `result[i].Section`.
   - New SqlServer test `GetConfigurationHistory_ReturnsAuthorOfTheSnapshotState`: save 1 with
     `SaveOptions { UpdatedBy = "Paw", UpdatedByToken = "Claude", ChangeNote = "note 1" }`, save 2 with
     `SaveOptions { UpdatedBy = "jdoe" }`, save 3 with no options. Give each save an explicit,
     increasing `header.CreatedUtc` (the save copies it to every section, and the result is sorted on
     it), so the order does not depend on the clock. History of the section: entry 0 is state 2
     (`jdoe`, no token, no note), entry 1 is state 1 (`Paw`, `Claude`, `note 1`).
   - New File test `GetConfigurationHistory_ReadsAuthorFromTheSnapshot`: a serialized snapshot with
     `UpdatedBy`/`UpdatedByToken`/`ChangeNote` set maps to the entry; one without gives nulls.

### 2. Admin API: additive response fields

1. New API model in `Config.Admin.Api.Model`:

   ```csharp
   /// <summary>A section history entry: the section state plus the author of the header state that holds it.</summary>
   public class ConfigurationHistoryEntry : Configuration
   {
       /// <summary>Display form: "user", "user (token: name)", or "unknown" when no author is stored.</summary>
       public string UpdatedBy { get; set; } = string.Empty;
       public string? ChangeNote { get; set; }
   }
   ```

   It derives from `Configuration`, so the JSON keeps every existing field and only adds
   `updatedBy` and `changeNote`. The default is empty, not `unknown`: the mapper always sets the
   value from `UpdatedByDisplay`, so the `unknown` text stays in one place.
2. `ConfigurationHistoryResponse.History` becomes `List<ConfigurationHistoryEntry>`.
3. Controller `GetHistory(ConfigurationHistoryRequest)`: map each entry with
   `ConfigurationMapper.ToApi(entry.Section, applications, environments)` for the section fields, and
   `AgentReadService.UpdatedByDisplay(entry.UpdatedBy, entry.UpdatedByToken)` and
   `entry.ChangeNote` for the new fields. Put the mapping in `ConfigurationMapper` as
   `ToApiHistory(SectionHistoryEntry, applications, environments)`, so the controller stays one line
   per step. The section fields are filled by one private generic helper
   (`Fill<T>(DbModel.Configuration, applications, environments) where T : Configuration, new()`)
   that both `ToApi(DbModel.Configuration, ...)` and `ToApiHistory` use, so the field list is not
   copied and a later field cannot be missed in the history response. The display rule stays in one
   place: `AgentReadService.UpdatedByDisplay` (no copy).
4. Tests in `ConfigurationsControllerTests`:
   - Test A `SectionHistory_ReturnsAuthorAndChangeNoteOfEachEntry` (substitute provider): three entries
     (agent `Paw`/`Claude`/note, human `jdoe`, no author) → `UpdatedBy` is `Paw (token: Claude)`,
     `jdoe`, `unknown`; `ChangeNote` is the note, null, null; `Json`, `Id`, `Applications`,
     `Environments` keep their values.

### 3. Endpoint test with the SQLite provider (the local proof, part 1)

Test B in new `Controllers/SectionHistoryEndpointTests.cs`: `ConfigurationsController` on a
`SqliteAdminDataProvider` (same setup as `SqlServerAdminDataProviderTests`), so the real snapshot
JSON goes through the endpoint. Mirror the Test02 case:

1. Save 1 (legacy upsert, no author): section JSON `{"A":1}`.
2. Save 2 by the agent: `SaveOptions { UpdatedBy = "Paw", UpdatedByToken = "Claude",
   ChangeNote = "DARK-47 checklist M5: add test key McpChecklistProbe (will be reverted)" }`, JSON
   `{"A":1,"McpChecklistProbe":"M5"}`.
3. Save 3 by a human (`UpdatedBy = "jdoe"`), JSON `{"A":1}` (the revert).
4. `POST Configurations/history` (`controller.GetHistory(new ConfigurationHistoryRequest {...})`):
   the entry whose JSON is `{"A":1,"McpChecklistProbe":"M5"}` (match on the stored JSON or on
   `McpChecklistProbe`, not on the spaced form of the Test02 proof text) has `UpdatedBy` =
   `Paw (token: Claude)` and the note; the older entry has `unknown` and no note. Give each save an
   explicit, increasing `header.CreatedUtc`, as in step 1.

### 4. Regenerate the API types

1. Export the OpenAPI document with the explicit test `OpenApiDocumentExport.WriteSwaggerJson`
   (`dotnet test ... --filter "FullyQualifiedName~OpenApiDocumentExport"`, with `CONFIG_OPENAPI_OUT`
   set to a scratch file), or `npm run gen:api` against a running Admin API with a database.
2. `npx openapi-typescript <file> -o src/lib/api/generated.d.ts`. Expected diff: a new
   `ConfigurationHistoryEntry` schema and `ConfigurationHistoryResponse.history` pointing to it.
   Any other diff in the file: stop and check it (the file must match `main` apart from this change).
3. `npm run check` green.

### 5. WebClient panel and e2e test (the local proof, part 2)

1. `SectionHistoryPanel.svelte`:
   - `HistoryEntry` gets `author: string` (`authorLabel(h.updatedBy)` from `#lib/revert/preview.js`)
     and `changeNote: string` (`h.changeNote?.trim() ?? ''`).
   - Entry line: add `&nbsp;· {entry.author}` after the applications text, as text. The trigger is a
     flex container with `justify-between`, so a new element there would spread out; text joins the
     existing text run. Do not touch the date line (DARK-51).
   - Change note: when not empty, a `<p class="pb-1 text-xs whitespace-pre-wrap text-muted-foreground">`
     between `Accordion.Trigger` and `Accordion.Content`, so it shows with the entry closed.
   - Add `data-testid="section-history-entry"` on `Accordion.Item`.
2. `e2e/mocks.ts`: a fixture `sectionHistory` (default `[]`) that the `/Configurations/history` mock
   returns as `history`.
3. `e2e/section-history.spec.ts`, mirroring the Test02 proof: fixture with two entries, the newer one
   `{"A":1,"McpChecklistProbe":"M5"}` by `Paw (token: Claude)` with the M5 note, the older one
   `{"A":1}` with `updatedBy: 'unknown'` and no note. Open `/EditConfiguration/cfg-database`, click
   the section History **Load**. Expect entry 0 to contain `Paw (token: Claude)` and the note, entry 1
   to contain `unknown` and no note element; expand entry 0 and expect `McpChecklistProbe` and `M5`
   in its JSON. A second test: an entry with `updatedBy` missing (older API) shows `unknown`.
4. `npm run check`, `npm test`, `npm run test:e2e` green.

### 6. Self-review and local proof

- Review the whole diff (`git diff origin/main...HEAD`): only the files above; no change to the date
  line of the panel; no change to the header history endpoints or the MCP tools.
- Run the local proof: test B (step 3) and the e2e spec (step 5). Write the results to the docket's
  `## Notes`.

## Plan review triage (Fable, 2026-12-11)

All 6 findings accepted; none rejected.

| # | Severity | Finding | Change |
|---|---|---|---|
| 1 | should-fix | Step 1 changes the interface, but the controller changes only in step 2: step 1 does not build | Step 1.6: minimal controller change (`Select(e => e.Section)`) |
| 2 | nitpick | `UpdatedBy = "unknown"` default copies the display rule | Default `string.Empty`; the mapper always sets it |
| 3 | nitpick | `ToApiHistory` copies the section field list of `ToApi` | One generic `Fill<T>` helper for both |
| 4 | nitpick | Tests matched on the spaced JSON form, which the stored JSON does not have | Match on the stored JSON or `McpChecklistProbe`/`M5` |
| 5 | nitpick | Entry order in the SQLite tests depends on the clock (all sections share the header `CreatedUtc`) | Explicit, increasing `header.CreatedUtc` per save |
| 6 | nitpick | Unused `sectionHistoryRequests` counter in the mocks | Removed |

## Risks

- `IAdminDataProvider` is an internal interface (not packed); all implementers are in this repo
  (SqlServer, File, `TestDataProvider`, the SQLite test subclass inherits). The HTTP contract change is
  additive only. No grade raise expected.
- Older snapshots with no author fields deserialize with nulls → `unknown`, as required.
