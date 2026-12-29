# Admin pages redesign: plan

Date: 2026-12-29
Jira: DARK-66 (Minor, light mode). Branch: `DARK-66-admin-pages-redesign` (from `main`, 19a1331).
Docket: `Tasks/20261229-073809-admin-pages-redesign.md`.
Preview: removed before the PR; it is in the history of this branch at 5993d26 (`docs/plans/2026-12-29-admin-pages-redesign-preview.html`).

Paths: `web/` = `src/Config.Admin.WebClient/`, `cmp/` = `web/src/lib/components/`, `routes/` = `web/src/routes/`,
`api/` = `src/Config.Admin.Api/`, `sql/` = `src/Config.DataProvider.SqlServer/`.

## Short spec

### Goal

All pages behind the sign-in have the style of the editor (DARK-60). A new row is visible at once.

### Scope

Eight pages: Configurations and Secrets (`cmp/HeaderListPage.svelte`), Applications and Environments
(`cmp/NameTablePage.svelte`), API keys, Settings, Users, Access tokens.

1. **Top bar** on each page, always visible: title, status text, buttons with text.
2. **New row** at the top of the table, marked "New", cursor in the name field (Environments, Applications, API keys).
3. **Save** is off when nothing changed or a changed row has a problem. The row and the top bar say why.
4. **Usages** on Applications and Environments load without a click: a count that opens the list.
5. **Lists**: the name is the link; environments are colored chips; "Inactive" and the test state are text.
6. **Settings** explains its option and gets the unsaved-changes guard. **Users** uses the dialog of the app.

### Out of scope

Login, first-user, redeem, the editors, the menu; every change to .NET code, the API or the database; hiding the API keys
(open point 7); the font.

### Acceptance criteria

1. Each page has the top bar; it stays in view when the page scrolls to the end; no page scrolls sideways at 390 and 1440 px.
2. On the three pages, "Add ..." puts a row at the top, in view, marked "New", with the cursor in the name field, also when
   the user has scrolled down in a long table. After the save the row is at its alphabetical place.
3. Save is off with no change. An empty or duplicate name in a changed row blocks the save, with the reason at the row.
4. One graph request per page load fills all counts. A long list opens in a dialog with a filter, and the row stays low.
5. The rules of "Color group" and "Agents may write" are as today (table in Task 3).
6. List filters keep `app`, `env` and `search` in the URL. "Test all" and the test state work as today.
7. Users and Access tokens keep every rule (table in Task 6). No browser `confirm()` is left in `web/src`.
8. Every existing e2e check stays, with the selector changes of Task 7 only.
9. `npm run check`, `npm test`, `npm run build` and `npm run test:e2e` are green (locally: TeamCity runs no client tests).
10. **Proof** (approved by Paw, 2026-12-29): Playwright e2e tests on this computer for each page in light and dark mode, also
    that a new row is visible at the top with the cursor in the name field. Then the same checks on the test site.

## Decisions for Paw

Each one is in the plan as recommended. Paw approves or changes it.

| # | Question | Recommendation |
|---|---|---|
| 1 | A save on Applications and Environments posts **every** row today, also the unchanged ones (`cmp/NameTablePage.svelte:58`). Each post writes an audit row and puts back an old name if another user renamed the row. Send only the changed rows? | Yes |
| 2 | A delete of an application or environment is final, and removes it from every configuration and secret (`sql/AdminDataProvider.cs:461`, `:524`). Today the save does this with no question. Ask in a dialog when a save deletes something? Also for API keys. | Yes |
| 3 | API keys: which order after a save? The server gives none (`sql/DataProvider.cs:60` has no `ORDER BY`). | By name, as on the two other pages |
| 4 | API keys: a delete removes the row at once today. Mark it "Deleted on save" with Undo, as on the two other pages? | Yes |
| 5 | Bug, see below: a save after a failed load can delete all API keys. Fix it here? | Yes, the new page state needs the rule |
| 6 | "Refresh" shows only when nothing is unsaved; else "Discard changes" is there. Today Refresh drops the changes with no question. | Yes |
| 7 | API keys are in clear text for every signed-in user (`api/Controllers/ApiKeysController.cs:12`, policy `RealUser`). | Do not change it here. New card: hide the key, with "Show" and "Copy" |
| 8 | Revoke of a pending invite happens at once today. Ask first, as for a token? | Yes |

**Bug found (point 5).** When `GET ApiKeys` fails, the page shows an empty table with Save on (`routes/ApiKeys/+page.svelte:27`,
`:77`). A save then posts an empty list, and the server deletes all keys before it inserts the new ones
(`sql/AdminDataProvider.cs:587`). Settings has the same fault: after a failed load the box is off, and a save turns off the
encryption (`routes/Settings/+page.svelte:11`, `:22`). Rule: **after a failed first load, the page shows only the error and
"Try again"**, with no table, Add or Save. It applies to all eight pages. Access tokens has two loads for an Admin
(`routes/access-tokens/+page.svelte:66`), so there it applies per tab.

Follow-ups, not in this work. Both need an API change. The main session asks Paw for a card for each: (a) two users who edit the
API keys at the same time: the last save wins; (b) the server accepts an empty or duplicate name for applications and environments.

## What the server does today

- `POST Applications` / `Environments`: no check of the name (`api/Controllers/ApplicationsController.cs:50`,
  `EnvironmentsController.cs:66`). No unique index (`sql/CreateScripts/01_Applications.sql`, `02_Environments.sql`). An empty or
  duplicate name is thus stored. A client can send a name in place of an id, and the parser takes the **first** match without
  regard to case (`src/Config.Parser/Parser.cs:41`, `:50`), so a duplicate can resolve to the wrong one. Name: at most 200 characters.
- `POST ApiKeys`: replaces the full list in one transaction. `[Name]` is the primary key (`11_ApiKeys.sql`), so a duplicate name
  fails with a 500 and nothing is saved. An empty name is stored. An empty key is never accepted (`src/Config.Auth/ApiKeyValidation.cs:15`).
- The upsert of an environment writes only the name; the group and the agent flag have their own endpoints (`sql/AdminDataProvider.cs:446`).
- `GET DependencyGraph`: cached for one day; each save of an application, environment, configuration or secret clears it
  (`api/Controllers/DependencyGraphController.cs:32`, `:40`). A build reads all configurations, as the Configurations list does on
  every open without a cache (`api/Controllers/ConfigurationsController.cs:40`). One edge per configuration and
  application or environment (`api/Services/DependencyGraphService.cs:70`), by id. No edges from secrets (`:115`).

## Task 1. Page top bar

**Background.** The editor drops the padding of `main` with `data-workbench` (`cmp/AppShell.svelte:58`), and `ErrorBanner` gets its
own margin then. Its bar is `sticky top-0 z-20 border-b` (`cmp/HeaderEditorPage.svelte:400`). The page itself scrolls, so sticky works.
`EditorTopBar.svelte` has the states of a revert; it stays as it is.

1. `cmp/AdminPage.svelte`: the root with `data-workbench`, the sticky bar and a padded content area. Props: `title`, `status`,
   `tone` (`muted` | `warn` | `bad`), `error` (of the last write; `role="alert"`, as in the editor), `locked` (`inert` on the
   actions and the content during a save), and the snippets `actions`, `filters` (second line in the bar) and `children`.
   The actions have `data-testid="page-actions"`, the status has `role="status"` and `data-testid="page-status"`.
2. Rule for errors: only a failed **first load** shows in `ErrorBanner` (nothing can be scrolled then). A failed write, a failed Refresh and a failed
   reload after a save show in the bar, because the banner can be scrolled away. An error shows in one place only. The next write, load or discard clears it.
3. Button order: quiet actions, "Add ..." (outline), the main action (filled) last. In a row: `ghost`, small; destructive ones in `text-state-bad`.

**Done:** Settings (Task 5) uses it first; `npm run check` green.

## Task 2. Rows that a user edits

**Background.** `NameTablePage` and the API keys page each have rows, a dirty tracker, load and save. The rows of API keys are keyed by index
(`routes/ApiKeys/+page.svelte`, `{#each keys as row, i (i)}`); an insert at the top would then move the cursor and the values.

`web/src/lib/rows/editRows.ts`, pure functions with unit tests:

- `rowState(row, saved)` → `new | changed | deleted | same`. `saved` is the saved row, `undefined` for a new one. Names compare trimmed: a space alone is no change.
- `nameProblem(row, rows, saved)` → `''`, `'Enter a name'` or `'This name already exists'`. Only for a **new or renamed** row that is not
  deleted, so an old duplicate in the data never blocks another save. Compare trimmed and without case, against the other rows that are not deleted.
- `statusText(...)` → "2 unsaved changes", plus the first problem when one blocks the save.

`cmp/RowState.svelte` shows the state under the name field: "New", "Renamed from X", "Key changed", "Deleted on save". The problem comes
**after** the state, not in its place: "New. Enter a name", "New. This name already exists". On Applications and Environments a deleted row with known usages
says "Deleted on save. 3 configurations lose it".

**Add a row** (both pages): the row goes first in the array, the page scrolls to the top, and the name field gets the focus after `tick()`
with `preventScroll`, because the sticky bar would cover a row that the browser scrolls to. A second Add goes above the first.
"Delete" on a new row removes it (label "Remove"): it was never stored.

**Contract (2 → 3, 4):** `saved` is a map from id to the saved row. It is filled after each successful load, and updated after each
successful write, before the next call: a post writes the trimmed name to the row and to `saved`; a delete removes the row from the table **and** from `saved`.
The one post of API keys does this for all rows. So a half-way save or a failed reload leaves only the real rest unsaved. Rows are sorted only after a load, never while the user types. API key rows get a client id at load; it is not sent.

## Task 3. Applications and Environments

1. `NameTablePage` uses `AdminPage`. Buttons: Refresh or Discard changes (with the confirm of the editor), "Add application" /
   "Add environment", "Save changes". The new prop `entity` (`application` | `environment`) gives the labels. Name field: `maxlength=200`.
2. **Save**: first the dialog of decision 2 when saved rows are deleted (names; "Configurations and secrets lose it. This cannot be
   undone. The number of configurations does not include secrets."). Then the deletes, then the new and renamed rows, one call at a time, names trimmed. Deletes go first, so a new row can take the name of a deleted one.
   - All saved: reload and toast, as today. When only the reload fails, the rows stay and are not dirty.
   - A call fails: stop, as today. The rows that are saved are no longer dirty, and the bar shows "Saved 2 of 5 changes." and the error. A second Save sends only the rest.
3. **Usages**: `web/src/lib/usages.svelte.ts`, `createUsages()`: `load()` makes one graph request and fills a map from target id to
   `{ id, name }[]`, sorted by name; `state` is `loading | ready | failed`; a late answer of an old request is dropped. The page calls `load()`
   after the rows show, and on Refresh. **Not after a save**: the edges are by id, so a rename or a new row does not change them.
   The column is "Used by" (today "Usages"). A cell shows "Finding usages…", "No configurations", "1 configuration", "103 configurations", or "Not available".
   Not "Not used": a secret can use the row, and the graph does not know that. On a failure, one line above the table has "Try again".
4. `cmp/dialogs/UsagesDialog.svelte`: the count opens it. Title "103 configurations use Test03", links to the editor, a filter from 9 names,
   and a list that scrolls in the dialog (`max-h-72`). A click on a link closes the dialog first, so that the unsaved-changes dialog is not under it.
5. `UsagesPanel` keeps only its `auto` mode; the "Load usages" button and the prop go away (its last user is this page, `cmp/NameTablePage.svelte:128`).
   `CONTEXT.md:19` (Usage): "Loads by itself after the page is shown."
6. **Environments** (`routes/environments/+page.svelte`): `extraCell(row, savedName)` gets the saved name from `NameTablePage`, and the
   page's own `savedNames` (`:29`) goes away: after a save that stops half-way it would be old. `NameTablePage` gets a bindable prop `error`, which it
   passes to `AdminPage`; the page writes the errors of its two own saves there, in place of `setPageError` (`:68`-`:93`). These rules stay:

   | Rule today | Source |
   |---|---|
   | Both save at once through their own endpoint, with a toast; they are not part of the unsaved changes | `:59`, `saveColorGroup` |
   | "Agents may write": only an Admin has the checkbox; every user sees Yes or No | `{#if admin}` |
   | On asks first ("Turn on"); off does not | `requestToggle` |
   | Both are off for a new, renamed, deleted or pending row | `:116`, `:149` |
   | The title says why: "Color group" for a new and a renamed row, "Agents may write" for a renamed row | `:122`, `:144` |
   | An error keeps the old value | `save`, `saveColorGroup` |

   A new environment starts with `None` and "No" (defaults in `02_Environments.sql`), so a row that a half-way save has stored needs no reload.

**Tests:** see Task 7. The loop in `smoke.spec.ts:110` has all three row pages: its new assertions apply to API keys from Task 4 on.
**Done:** the smoke, `environment-colors` and `environments-agents` specs are green.

## Task 4. API keys

1. The same bar, rows and states. Row buttons with text: Copy, Generate new, Delete / Undo / Remove. "Add API key" makes a key, as today. Name field: `maxlength=200` (one name that is too long fails the full save).
2. Order: by name after each load (decision 3). File provider and SQL Server then show the same order.
3. A new or changed row with an empty key: "Enter a key or generate one".
4. The save sends the full list without the deleted rows, as the endpoint needs; name and key are trimmed in changed rows only. A failed
   save keeps the rows and shows the message in the bar. A delete asks first: "Applications that use this key can no longer get their configuration."
5. No Save without a successful load (decision 5). A failed Refresh keeps the loaded rows.

## Task 5. Settings

1. The bar with Discard changes and Save changes, the guard (`UnsavedChangesGuard`), and the rule of decision 5.
2. Under "Encrypt all configurations", checked in the code:
   - Each configuration is encrypted in the database **the next time it is saved**; the switch itself changes no configuration
     (`sql/AdminDataProvider.cs:225`, `:568`). Older versions in the history stay as they are (the snapshot copies the stored text).
   - Applications get the same values (`src/Config.Parser/Parser.cs:139`).
   - AI agents cannot change configurations while it is on (`api/Changes/ChangeRefusal.cs:73`), and cannot read the encrypted ones.
   - After it is turned off, encrypted configurations stay encrypted until their own Encryption option is turned off and they are saved: the flag is stored
     per section (`:225`).

## Task 6. Lists, Users, Access tokens

**Lists** (`cmp/HeaderListPage.svelte`):
1. Bar: "New configuration" / "New secret" (link), Refresh, Test all (configurations only). Status: "12 of 310" (shown of all). Second line: the two
   selects, Search, and "Reset filters" when a filter is set. `setFilter` (`:39`) and the ignore rule for unknown names (`:31`) do not change.
2. Columns: Name (link to the editor, "Inactive" under it), Environments, Applications (2 lines, all names in the title), Tests. The "Edit" button goes away.
3. Chips: the environments of all sections, once per id, `byGroupThenName`, at most 8, then "+2" with the names in the title, as `cmp/SectionList.svelte:39`.
   The groups come from the `getEnvironments` call that the page makes already. The filter still compares names (`:84`).
4. `TestStatusIcon` becomes `HeaderTestStatus`: "Run tests" (button), "Running…", "Passed", "2 problems" (the tooltip has the problems, as today). Its labels do not
   contain the configuration name, because tests find a row by the cell with that name.
5. An empty result says "No configurations match the filters." A failed first load shows only the error and "Try again".

**Users** (`routes/users/+page.svelte`): the bar has Show deleted and Invite user, and the status "4 users, 1 pending invite". The one `confirm()`
with two texts (Delete, Delete permanently, `:112`) becomes `ConfirmDialog`, with the same texts; Revoke of an invite gets a new question (decision 8). The own user
has "(you)", and "Deleted" is text under the name. A user with no login keeps "—". The table stays during a reload; "Loading…" shows only the first time. The role select
gets the label "Role: ben". Rules that stay: no role select for guest or deleted; no actions for guest; no Delete at the own user (`:192`); Restore and
Delete permanently only for deleted users; the reset and invite links show once in the dialog; server errors ("Cannot demote the last admin.") show as a toast.

**Access tokens** (`routes/access-tokens/+page.svelte`): the bar has "Create token", only when MCP is on. It shows on both tabs; after a create, "My tokens" opens.
The tabs, the dialogs, the queue of token values and the columns do not change. Row buttons: Regenerate (outline), Revoke (quiet red).

## Task 7. Tests

**Mock** (`web/e2e/mocks.ts`). Today a write to Applications, Environments, ApiKeys or Settings is answered and not stored (`:464`, `:467`, `:493`, `:496`).
It must do what the server does:
- Applications / Environments: POST updates the name of a known id, else adds the row at the **end** with group None and the flag off; it ignores other
  fields. DELETE removes the row, and is also 200 for an unknown id. A list of ids that fail, for the half-way save. The bodies are recorded.
- ApiKeys: POST replaces the list; a duplicate name (without case) gives 500 and stores nothing. Settings: POST stores the value.
- A switch per GET to fail it. Users: role, delete, permanent, restore, reset, invite and revoke with the rules of `api/Controllers/UsersController.cs`.

**New `e2e/admin-pages.spec.ts`, the proof**: in light and in dark mode, for each of the eight pages: the title and the buttons are in the bar; the bar is in
view at the end of a long page; the page background and (Lists, Environments) the chip colors are those of the theme; no sideways scroll at 390 and 1440 px.
For the three row pages with 60 rows, after a scroll to the end: Add, then the first row is in the viewport and not under the bar, "New" shows, and the name
field has the focus; type a name, save, and the row is at its alphabetical place.

**New `e2e/admin-pages-functions.spec.ts`**: Save off with no change; empty and duplicate name; an old duplicate does not block; only changed rows are
sent; half-way save and second save (also with a delete, and with a name that ends in a space); a failed Refresh shows in the bar, in view; delete dialog, cancel and confirm; undo; discard; one graph request for the page and none after a save; 103 usages, filter and link;
graph failure and Try again; failed load of API keys and of Settings has no Save; API key order; Settings guard; chips "+N"; Inactive; test states; Users: every row of the rules above.

**Changed selectors** (no check is removed):

| Spec | Now | New |
|---|---|---|
| `smoke` :17, :66 | link `Edit` in the row | link with the name (`Database`, `DbPassword`) |
| `smoke` :109 block | `Add`, `Add key` | `Add application`, `Add environment`, `Add API key` |
| `smoke`, "appends a row" | `names.last()` is empty | `names.first()` is empty and focused; title "adds a row at the top" |
| `environment-colors`, last test | `Add`; `.last()` is disabled | `Add environment`; `.first()` |

These stay as they are: `environments-agents` (test ids, "Yes"/"No", labels), `access-tokens`, `date-format` (column order of `/users`), `auth`, `theme`, `workbench*`.
`Reset` finds "Reset filters". `thead button` has count 0 on the three row pages, so usages "Try again" is above the table.

**Order:** 1 → 5 → 2 → 3 → 4 → 6; the mock change of each page comes with its task, and its e2e tests first. A commit at each green step.

**On the test site** (after the deploy; client only, no script): the checks of the proof in light and dark mode. Environments and Applications: add a
temporary row, save, check its place, delete it. API keys and Settings: check up to the Save button, then Discard: a save there replaces all keys, or changes the
encryption of real data. Users needs an Admin sign-in.

## Risk

Only the client changes, and it can be rolled back with a deploy of the old version. The API key save is the most sensitive part; it gets stricter. Grade Minor holds.

## AI plan review

By Opus, 2026-12-29, at 7f42897: 0 blockers, 6 should-fix, 7 nitpicks. All 13 accepted, none rejected.

| # | Severity | Finding | Change |
|---|---|---|---|
| 1 | should-fix | A fresh row would show the problem and not "New" | State and problem show together (Task 2) |
| 2 | should-fix | "Not used" is false for a row that only secrets use | "No configurations"; the delete dialog says it (Task 3) |
| 3 | should-fix | No way for the write errors of Environments to get to the bar | Bindable `error` prop (Task 3.6) |
| 4 | should-fix | Row state after a write was not complete (delete, trimmed name, API keys) | Contract of Task 2, tests |
| 5 | should-fix | A failed Refresh can be out of view | Banner only for the first load (Task 1.2) |
| 6 | should-fix | Preview shows "Never"; the test expects "—" | Preview corrected (Task 6) |
| 7 | nitpick | The smoke loop has API keys too | Per page until Task 4 |
| 8 | nitpick | The titles are not on every locked row today | Rule table corrected |
| 9 | nitpick | There is one `confirm()`, not three | Text corrected |
| 10 | nitpick | Small differences between the plan and the preview | Both corrected |
| 11 | nitpick | The rule for a failed first load names two pages only | All eight; Access tokens per tab |
| 12 | nitpick | Follow-ups had no route | The main session asks Paw for cards |
| 13 | nitpick | No `maxlength` on the API key name | Added |

## Differences from the plan

The behavior is as approved. These parts of the build are different:

| Plan | Built | Why |
|---|---|---|
| A failed first load shows in `ErrorBanner` | It shows in the page, together with "Try again" (`LoadFailed.svelte`) | One place for the message and its button |
| Bindable `error` prop on `NameTablePage` | The page can pass its own `page` state (`src/lib/pageState.svelte.ts`), which holds the load state and the error | All eight pages use the same state, so the rule for a failed load is in one place |
| `nameProblem`, `statusText` in `editRows.ts` | `rowProblem` (also the empty key) in `editRows.ts`; the rows, `saved` and the status in `rows/rowTable.svelte.ts` | Applications, Environments and API keys share the logic |
| Not in the plan | A list still shows when only the applications or environments fail to load, and the bar says it | Before, the filters were empty with no message; now the colors would be wrong too |
| Not in the plan | A role that the server refuses goes back in the select | The table now stays during a reload, so the select kept the wrong role |
| Not in the plan | The menu says "API keys" (before: "Api keys") | As in the preview |
| Deletes, then the changed rows | Also: a rename goes before the row that takes the old name; rows that swap names are not sent, and the bar says what to do | PR review: a half-way save could leave two rows with one name. DARK-67 needs the same order |
| Delete dialog: the sentence about secrets always shows | It shows only with a count; without usages the dialog says that the number is not known | PR review |
