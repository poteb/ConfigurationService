# Edit configuration workbench: plan

Date: 2026-12-28
Jira: DARK-60 (Minor, light mode). Branch: `DARK-60-edit-configuration-workbench` (from `main`, fdd31ea).
Docket: `Tasks/20261228-092226-edit-configuration-workbench.md`.
Design: canvas https://claude.ai/artifact/KqLuxFZFLZ47aiwU6UxW1Q (artboards B-Light, B-Dark).

Paths: `web/` = `src/Config.Admin.WebClient/`, `cmp/` = `web/src/lib/components/`.

## Short spec

### Goal

EditConfiguration and EditSecret get the "Workbench" layout in light and dark mode. The user sees which
actions act on the full header and which act on one section. Environments get a stored color group.

### Scope

1. **Top bar** (sticky): name, unsaved state, Discard changes, Duplicate, Delete, Save configuration / Save secret.
   These buttons exist only here. Each section action has "section" in its label.
2. **Three columns**: section list; editor of the selected section; header details (name, active, encryption,
   used by, not covered, version). They stack on a narrow screen.
3. **Not covered**: two counts. "Show what is missing" opens the full list with one filter field.
4. **Used by** loads by itself after the page is shown. No "Load usages" button on the editor.
5. **Color group** on environments: `None` (default), `Development`, `Test`, `Staging`, `Production`. It is set on
   the Environments page. It colors the environment chips and the band of the selected section.

### Out of scope

The mockup font; the highlight of changed JSON lines in the mockup; a link to one section in the URL; the section
order after a reload (DARK-49: sections load with `ORDER BY [CreatedUtc] DESC` and equal times,
`Config.DataProvider.SqlServer/AdminDataProvider.cs:75`, so section numbers can change after a reload); color
groups in the MCP tools; the usages on the Applications and Environments pages (they keep their button: one request
per row at page load is too much).

### Where each existing function goes

| Function (today in `HeaderEditorPage.svelte` unless named) | New place and rule |
|---|---|
| Name error | At the Name field. Also in the top bar as the reason that Save is off, because Name can be off screen. |
| Invalid JSON blocks Save | Top bar: "Invalid JSON in section 2". The section card shows "Invalid JSON", or "Empty JSON" (the API refuses it and names only an id). The editor keeps its own message. |
| Save error | In the sticky top bar, under the buttons, `role="alert"`, line breaks kept, max height with scroll. |
| Unsaved state | "Unsaved change in section 2" / "Unsaved changes in sections 2, 4" / "Unsaved changes" (header fields, order). |
| Discard changes (new) | Only when dirty. A confirm dialog, then the header goes back to the last loaded or saved state. |
| Section undo | Band: "Undo section changes". Off when the section is unchanged or has no saved original (new, duplicated). |
| Section soft delete and its undo | Band: "Delete section". The card stays, struck out, "Deleted on save". The center shows "This section is deleted when you save" and "Undo section delete"; no editor. |
| Duplicate section | Band. The copy goes after the original and is selected. |
| Add section | Icon button "Add section" at the list. The new section is selected. |
| Reorder | Icon button "Reorder sections" at the list; same dialog; off with 1 section. |
| Test all | Button "Test all sections" under the list. Runs from a page store, so no panel must be open. See Task 4. |
| Expand all | Removed: one section is open at a time. The list shows the state of every section. |
| Section tests and progress | Tab "Tests": button "Run section tests", progress bar, results. The card shows "Running 3 of 12". |
| Section history | Tab "History". Loads when the tab is opened the first time; "Reload" stays. An error shows in the tab with "Try again". No tab on the New page. |
| Version history and revert | Details column: "Version 14", saved time, button "Version history". The table opens in the center column in place of the section editor (hidden, not removed), with "Close version history". The revert dialog is unchanged. |
| Header "Created" time | Details column, in both page types. Configurations: under the version. |
| Version history Reload, Newer, Older | At the table, as today. |
| "Reloading the reverted version…" (`revert-reloading`, `aria-busy`) | In the top bar. |
| Duplicate and Delete errors | In the top bar, at the place of the save error: `ErrorBanner` can be scrolled off the screen. |
| Lock after a revert, and during a save (new) | `inert` on the top bar actions, the list, the center section editor and the header fields. The history panel is outside the lock, as today. |
| Forced encryption | Header checkbox locked when `encryptAllJson`; section checkbox "Encrypt this section" locked when the header is encrypted. One bug fix, see Task 3.7. |
| New configuration page | Same layout. No Duplicate, Delete, Used by, Version or History. Name gets the focus on load. Top bar: "Enter a name to save". |
| Unsaved-changes guard | Unchanged (`beforeNavigate`, `beforeunload`, confirm dialog). |
| `$ref` links and autocomplete | Unchanged; the callbacks pass to the JSON editor of the selected section. |
| Secrets | A "Secret value" input in place of the tabs. No tests, history, encryption or version (`descriptor.ts` capabilities). |

### Acceptance criteria

1. Save, Duplicate, Delete and Discard are in the top bar and nowhere else; each action in the section list and the section band has "section" in its label.
2. Counts for unhandled applications and environments; the link opens the full list; the filter narrows it.
3. Usages show with no click; the page is usable before they arrive; a failure shows a message and "Try again".
4. Chips and band have the color of the group; a section with two groups has a chip color per group, and the band has the group nearest to production.
5. Criteria 1-4 hold in light and in dark mode, on both editor pages (3 on EditSecret: see question 1).
6. Every row of the table above works. Test all fills the state of every section card with only one section open.
7. A client that does not know the color group keeps its behaviour, and a rename keeps the stored group. MCP results are unchanged.
8. `dotnet build src/Config.sln`, the unit tests, `npm run check`, `npm test`, `npm run build` and `npm run test:e2e` are green.
9. **Proof** (approved by Paw, 2026-12-28): Playwright e2e tests check the four complaints (header actions not at the
   sections; unhandled shown as counts with an expandable list; usages load without a click; environment colors by
   group) in light and dark mode. They run locally. Then the same four checks on a real configuration in the test
   environment. Expected result: all checks pass.

## Decisions

- **Own endpoint for the group**: `PUT Environments/{id}/color-group`, saved at once, like "Agents may write"
  (`EnvironmentsController.cs:68`). `POST Environments` ignores the field. A client that posts only id and name
  thus cannot reset a group.
- **Every signed-in user may set it** (class policy `RealUser`), as for a rename or a delete of an environment. It is display only.
- **Config.Api never reads the column.** `EnvironmentDataAccess` is shared: Config.Api registers it (`Config.Api/Program.cs:48`)
  and the parser calls `GetEnvironments` on every resolution (`Config.Parser/Parser.cs:48`). A cosmetic column in that SELECT could
  stop all resolution when the script is missing. So this differs from the `AgentsMayWrite` pattern: a separate method
  on `IAdminDataProvider` reads the groups, and only `EnvironmentsController.GetAll` calls it.
- **DatabaseStamp does not change.** It holds what the apply step checks again: header versions, application ids, the
  agent flag and `EncryptAllJson` (`DatabaseStamp.cs:18-45`, `ReadStampCore` in `AdminDataProvider.cs:401`). The color changes no resolved output.
- **Text values** in the database, checked by the API. No CHECK constraint, so a later group needs no schema change. The client shows an unknown value as None.

## Task 1. Database, provider, API

**Background.** Highest script on `origin/main`: `24_FixMigratedHistoryTimes.sql`. `UpsertEnvironment` writes the name only
(`AdminDataProvider.cs:446`). `SetAgentsMayWrite` (`AdminDataProvider.cs:478`): write lock, UPDATE, audit in the same transaction,
`false` for an unknown id. `IAdminDataProvider` implementations: SqlServer, File, `TestDataProvider.cs`.
SQLite test schema: `InMemorySqlConnectionFactory.cs:54`.

1. `CreateScripts/25_AlterEnvironments_AddColorGroup.sql`, idempotent as script 21:
   `[ColorGroup] NVARCHAR(20) NOT NULL CONSTRAINT [DF_Environments_ColorGroup] DEFAULT N'None'`. The same column in
   `02_Environments.sql` and in the SQLite schema.
2. `Config.Admin.Api.Model/EnvironmentColorGroups.cs`: the five constants and `IsValid(string?)` (exact match).
3. `IAdminDataProvider`: `Task<Dictionary<string, string>> GetEnvironmentColorGroups(ct)` and
   `Task<bool> SetEnvironmentColorGroup(id, value, audit, ct)` (same contract as `SetAgentsMayWrite`).
   File: an empty dictionary; the setter throws `NotSupportedException`.
4. `Model.Environment.ColorGroup` (string, default `None`). `GetAll` fills it; an id with no entry gets `None`.
   When the group read fails (for example no column), `GetAll` logs the error and returns all groups as `None`: a color must not stop the page.
   `EnvironmentMapper.ToDb` ignores it.
5. `PUT Environments/{id}/color-group`, body `{ "value": "Test" }`: 400 for an unknown value, 404 for an unknown id, 500 with a
   fixed text, audit action `ColorGroupChanged` with the value.
6. `ConfigurationsController.Delete` (`:171`) does not clear the dependency graph cache (saves do, `:136`; the cache lives for one
   day). A deleted configuration thus stays in "Used by". Add the `Remove` call: the list is now always visible.
7. Regenerate `generated.d.ts` (`npm run gen:api` against a local Admin API). README upgrade section; `CLAUDE.md` script list;
   `CONTEXT.md`: new term **Color group**, and **Usage**: "Loads after the page is shown on the editor; on demand on the Applications and Environments pages."

Tests first: default and round trip; rename keeps the group; set, unknown id, audit failure rolls back; 400 / 404 / 200 with audit;
insert ignores the group; `GetAll` returns it, and `None` when the read fails; File provider; delete clears the cache; `list_environments` has no new field.
**Done:** `dotnet build` and all unit tests green.

## Task 2. Color groups in the client, Environments page

**Background.** `NameTablePage.svelte:26-35` has one extra column, used only by `web/src/routes/environments/+page.svelte`. A section's
`NamedItem` objects take part in the dirty compare (`dirty.svelte.ts`), and a new selection takes its objects from
`allEnvironments` (`SectionPanel.svelte`, `applySelection`).

1. `web/src/lib/environments/colorGroups.ts`: `COLOR_GROUPS`, `toColorGroup(value)`, `bandGroup(groups)`
   (Production > Staging > Test > Development > None), `byGroupThenName`.
2. `app.css`: `--group-<name>` and `--group-<name>-ink` in `:root` and `.dark`, and in `@theme inline`:

   | Group | Light | Dark |
   |---|---|---|
   | Development | `#CDE9E4` / `#0B4540` | `#17423E` / `#BFF0E8` |
   | Test | `#1F5FBF` / `#FFFFFF` | `#82B4FF` / `#0A1E3F` |
   | Staging | `#FFC247` / `#2B1B00` | `#FFC247` / `#2B1B00` |
   | Production | `#A61B12` / `#FFFFFF` | `#FF8478` / `#330603` |
   | None | `var(--secondary)` / `var(--secondary-foreground)` | same variables |

3. `cmp/EnvironmentChip.svelte` (`name`, `group`; `data-color-group`).
4. Environments page: a column "Color group" with a select and the chip as preview. Saved at once with a toast; on an error the
   old value stays and the page error shows. Off for an unsaved, deleted or pending row. `extraHead` and `extraCell`
   render their own `Table.Head` / `Table.Cell`, so the page can give two columns.

**Contract (2 → 3, 5):** the group is **not** a field on `NamedItem` (it would make the form dirty). The editor page builds
`environmentGroups: Map<id, ColorGroup>` in `load()`; the components read it by id; a missing id is None.

Tests: unit tests for the three functions; e2e: set a group, error, unsaved row, a User can set it, "Agents may write" still works.
**Done:** `npm run check`, `npm test` and the environments specs green.

## Task 3. Page logic

**Background.** `save()` changes the live header before the call: it sets `createdUtc` to now, and removes the deleted sections
(`HeaderEditorPage.svelte:163-197`). The server keeps the header's stored `CreatedUtc` on an update (`AdminDataProvider.cs:276`) and
copies the sent value to the sections (`:224`, secrets `:583`). So today "Created" shows the save time until a reload.
`undoSection` puts back the old `index` too (`:222`).

1. `save()` builds the payload from a snapshot: `createdUtc` = now, deleted sections out, indexes new. During the request a `saving` state
   locks the form and the top bar (the lock of Task 5), so no edit is lost and no second save starts. The live header changes only
   after a success, and the lock ends after the reload, when there is one. "Created" stays correct, and the center does not jump during a save. The sent payload is the same as today.
2. `selectedId`: `selected` = the section with that id, else the first. It survives a save, a reload and a reorder. After a save
   that removes the selected section: the next one, else the previous one. No sections: an empty state with "Add section".
   The first save of a new header goes to another route, which makes a new page: the first section is selected and the test results are gone.
3. `discard()`: the header becomes `cloneHeader($state.snapshot(tracker.baseline))` (a clone of the proxy itself throws); no baseline = no
   action. The save error is cleared.
4. `web/src/lib/model/sectionChanges.ts`: `isSectionChanged(section, original)` (ignores `index`; no original = changed) and
   `unsavedText(...)`. `undoSection` keeps the current `index`.
5. `web/src/lib/model/coverage.ts`: the `unhandled` rule as a function (active sections only, `:76`), plus the name filter.
   When applications or environments fail to load, it says "Not available", not "0".
6. A failed first load shows only the page error, not an empty form.
7. **Encryption bug fix.** `load()` runs the cascade also when nothing is forced (`:127`), which sets the flag of every section to
   `false` before the baseline. The next save then stores a section that had only its own flag as plain text, with no message.
   New rule: on load, cascade only when `header.isJsonEncrypted || encryptAllJson`. After "Undo section changes", apply the
   forced value again. The header checkbox keeps its cascade.

**Contract (3 → 5):** `originalSections` is replaced after each successful load and save, before `tracker.reset`.
Tests: unit tests for 4 and 5; e2e for a delayed save, discard, a section-only encryption flag that survives load and save, and undo under
an encrypted header (written in Task 6). **Done:** `npm run check` and `npm test` green; the present page still works.

## Task 4. Section test store

**Background.** `testAll()` opens every accordion item and signals the mounted panels (`HeaderEditorPage.svelte:265`,
`testState.svelte.ts`). `SectionTestPanel` keeps its results in component state, and an effect clears them on an edit. With one
mounted section, both stop working. `runSectionTests` (`testRunner.ts`) is a plain function and stays as it is.

`web/src/lib/tests/sectionTests.svelte.ts`, `createSectionTests()`, one store per editor page:

- `view(section)` → `not-run | stale | queued | running (done, total) | passed (count) | failed (failed, count) | empty`, and the results.
- `run(section)` takes a snapshot and an input key (JSON, application ids, environment ids). A result is valid only while the key of
  the section is the same, so each edit, undo or discard needs no clear step, and an edit during a run gives `stale`.
- A new run of the same section aborts the old one; a late result of an old run is dropped.
- `runAll(sections)`: every non-deleted section, at most 4 at a time (as `runAllHeaderTests`); the others are `queued`. The snapshot is taken when a section starts. `dispose()` aborts all.
- `empty` when the section has no application × environment pair.

**Contract (4 → 5):** the page makes the store and calls `dispose()` in `onDestroy`. `run` is called only by a click. Results are in
the store, never in a component. The list-page states (`getTestState`, `clearTestState`) stay. The run signal is removed in
Task 5, with its last user.
Tests: unit tests for each state, an edit during a run, a second run, the cap, dispose. **Done:** `npm run check` and `npm test` green.

## Task 5. Layout and components

**Background.** `main` has padding (`AppShell.svelte`), and `ErrorBanner` is in it above the page. `UsagesPanel` is also used by
`NameTablePage.svelte:128`. bits-ui `Tabs.Content` keeps hidden tabs mounted (`tabs.svelte.js:178`). `JsonEditor` writes an outside
value into the same CodeMirror state (`JsonEditor.svelte:118`).

1. `HeaderEditorPage.svelte` keeps state, load and save, and renders the parts below. `extraPanels` goes away; the
   descriptor capabilities decide the tabs, so the four route files get shorter. `SectionPanel.svelte` is removed.
2. `EditorTopBar.svelte`, `SectionList.svelte`, `SectionEditor.svelte`, `HeaderDetails.svelte`, `CoveragePanel.svelte`.
3. **Layout**: a container query on the page root. From 56rem: 290px / rest / 236px. From 42rem: list and editor, details below. Smaller:
   one column (list, editor, details). The page is full width: `main` drops its padding when it holds the workbench, and the error
   banner gets its own margin there.
4. **Section list**: each card is a button with `aria-current`; number, chips (nearest to production first, at most 8, then
   "+N" with the names in a tooltip), applications (2 lines), state line.
5. **Section editor**: `{#key section.id}`. Without the key, Ctrl+Z in one section could bring back the JSON of another section.
   Band title: the group names, for example "Test" or "Test and Production"; only "Section 2 of 5" when all are None. "Change" at
   Environments and at Applications opens the present multi-select, "Select all" included;
   the accessible names are "Change section environments" and "Change section applications". The JSON tab is mounted for the
   life of the section, so its undo history survives a tab change. A change of section drops the JSON undo history and the loaded
   section history (today an open accordion panel keeps them). The open tab stays the same for the next section. JSON height: `max(400px, 100dvh - 24rem)`.
6. **Used by**: `UsagesPanel` gets `auto`. It loads in `onMount`, which is after the page is shown, and again when the saved name
   changes (references are by name). With `auto`, an error is inline with "Try again", not in the page banner. A late answer is dropped.
7. **Version**: `web/src/lib/revert/revisions.svelte.ts` holds the revisions (moved from `HeaderHistoryPanel`). The details column
   loads page 1 after the page is shown, because the header API has no version; the table uses the same data, so opening it
   sends no second request. It reloads after a save and after a revert, as today. An error shows "Version not available".
   Opening the table moves the focus to its heading; selecting a section closes it.
8. **Section history**: `SectionHistoryPanel` loads when its tab opens the first time, and again after a save if it was loaded.
9. The band and the chips always show text too: color is never the only sign.

**Contract (3 ↔ 5, lock):** `save` sets `saving` before the request; `reloadAfterRevert` sets `revertReloading` before `load()`. Each clears it last,
also after an error. In that time the test ids
`editor-actions`, `editor-sections`, `editor-section` and `editor-fields` are `inert`.
**Done:** `npm run check`, `npm run build` green; screenshots at 1440, 1024 and 390 px in both modes compared with the design.

## Task 6. E2E tests

**Background.** `playwright.config.ts` uses port 5071 with `reuseExistingServer: true`, so a run can test another worktree.
`mocks.ts` has one application, no dependency edges and a fixed encryption setting.

1. `E2E_PORT` in `playwright.config.ts` (default 5071) for `baseURL`, `port` and the command (`npm run dev -- --port <port>`; `vite.config.ts` has
   `strictPort`). With it set, `reuseExistingServer` is off.
2. Mocks: applications, dependency edges, `colorGroup`, the PUT route and `encryptAllJson` as fixtures.
3. `e2e/workbench.spec.ts`, the four proof checks, each in light and dark (`theme-preference`), on both editor pages. The color check
   compares the computed background with the value of the table in Task 2.
4. `e2e/workbench-functions.spec.ts`: each row of the table in the short spec, the Ctrl+Z case of Task 5.5, Test all with one
   section open, usages that fail or come late, phone width.
5. Change the present specs for the new labels: `smoke`, `section-history`, `revert`, `date-format`. Their meaning stays, with one
   exception: the revisions load once after the page is shown, and not at the first open.

**Done:** the full e2e suite is green with one worker.

## Deploy

| Step | Who | Note |
|---|---|---|
| 1. Run script 25 | Paw, by hand | Needs ALTER on `dbo.Environments`. Safe to run twice. |
| 2. Deploy the Admin API | agent (test); prod on order | Uses its present database login; it already updates `Environments`. |
| 3. Deploy the Admin WebClient | agent (test); prod on order | |
| 4. Set the color groups | Paw, or the agent in test | On the Environments page. Until then all chips are neutral. |

- **Old API, new column:** works. It names its columns in each SELECT and INSERT, and the default fills the new one.
- **New Admin API, no column:** works with all groups None and an error in the log; setting a group fails. So the script is first.
- **New API, old client:** works. The extra field is ignored.
- **New client, old API:** works, all groups None; setting a group gives an error. So the API is before the client.
- **Config.Api:** no change in behaviour, no deploy needed for this work.
- **Rollback:** put the old binaries back; leave the column.

Test-environment proof: it needs a signed-in browser session. Paw signs in; the agent never enters the password.

## Risks

- **Grade.** The column and the field are additive, but they go past the definition of Minor. Paw accepted this on 2026-12-28.
- **Load.** Each editor page asks for the dependency graph. After a save clears the cache, the next request reads all configurations. The page does not wait.
- **Stale graph.** A graph build that is in progress during a save can put the old graph in the cache after the save cleared it
  (`DependencyGraphController.cs`). It stays until the next save, at most one day. This exists today and becomes more likely with
  automatic loading. Not fixed here: it needs a change at each place that clears the cache. A follow-up docket is proposed.

## Questions for the plan review

See the docket, `## Questions`. The most important one: **Used by on EditSecret.** The dependency graph has no secrets: it
matches `$ref:` only, not `$refs:` (`DependencyGraphService.cs:19`), and makes no secret vertices. The panel would always say
"No usages", also for a secret in use. Recommendation: no "Used by" on EditSecret now, and a follow-up docket for the graph.

## AI plan review (Opus, 2026-12-28, at c96cfb1): 0 blockers, 7 should-fix, 7 nitpicks

| # | Finding | Result |
|---|---|---|
| 1 | The load removes a section's own encryption flag | Accepted: Task 3.7 (a fix of a present bug, so Paw confirms it) |
| 2 | Edits during a save are lost | Accepted: `saving` lock, Task 3.1 |
| 3 | `discard()` clones a proxy, which throws | Accepted: Task 3.3 |
| 4 | The selection does not survive the first save of a new header | Accepted as a stated rule, Task 3.2; not passed through the navigation (today the sections close there too) |
| 5 | A stale graph can be cached during a save | Rejected for this docket: a present server race, outside the redesign. In Risks, with a follow-up docket |
| 6 | "Created", history paging, reload status and action errors had no place | Accepted: function table |
| 7 | Criterion 1 conflicts with "Change", "Format", "Reload" | Accepted: criterion limited to list and band; accessible names added |
| 8, 9 | The run signal is removed too early; `E2E_PORT` must reach the vite command | Accepted: Tasks 5 and 6.1 |
| 10, 11 | No queued state; empty JSON gives an error with only an id | Accepted: Task 4; shown on the card |
| 12 | State lost on a section change is not stated | Accepted: Task 5.5 |
| 13 | A missing column stops `GET Environments` | Accepted: Task 1.4, Deploy |
| 14 | The list of defaults was in the wrong section and not complete | Accepted: docket |
