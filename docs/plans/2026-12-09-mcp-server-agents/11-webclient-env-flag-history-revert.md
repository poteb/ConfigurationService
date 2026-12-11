# Task 11 — WebClient: "Agents may write", header history and Revert

Jira DARK-47. Spec: `docs/plans/2026-12-09-mcp-server-agents-design.md`, sections *"Agents may
write"* (Admin toggle), *Revert* (Admin UI and UI endpoints), *Audit* (author display),
*Preview result* (what the dialog shows).
Depends on: task 03 (environment flag + endpoint), task 09 (revisions and revert endpoints).
Next: task 12.

## Goal

- The environments page shows "Agents may write" for everyone and lets only an Admin toggle it.
- The configuration editor gets a header-level history list (current state first, then history
  entries with author and change note) with "Revert to this version", which opens a preview
  dialog and applies the revert.

## Background (code facts)

- `src/routes/environments/+page.svelte` uses the shared `NameTablePage.svelte` list pattern.
- The editor is `src/lib/components/HeaderEditorPage.svelte` (sections, `SectionPanel`,
  `SectionHistoryPanel` per section, `UsagesPanel`, unsaved-changes guard
  `UnsavedChangesGuard.svelte` / `dirty.svelte.ts`).
- Configuration API types are generated (`src/lib/api/generated.d.ts`, `npm run gen:api` against
  a running Admin API on port 34246, committed); helpers in `src/lib/api/adminApi.ts`.
- Session role in `src/lib/auth/session.svelte.ts`.
- E2E with mocked routes in `e2e/` (`mocks.ts`).

## Files

Create:
- `src/Config.Admin.WebClient/src/lib/components/HeaderHistoryPanel.svelte`
- `src/Config.Admin.WebClient/src/lib/components/dialogs/RevertDialog.svelte`
- `src/Config.Admin.WebClient/src/lib/revert/preview.ts` (pure: group/format diff entries,
  author label) + `preview.test.ts`
- `src/Config.Admin.WebClient/e2e/revert.spec.ts`, `e2e/environments-agents.spec.ts`

Change:
- `src/Config.Admin.WebClient/src/lib/api/generated.d.ts` (regenerate), `adminApi.ts`
  (`getRevisions`, `previewRevert`, `applyRevert`, `setAgentsMayWrite`)
- `src/Config.Admin.WebClient/src/routes/environments/+page.svelte` (and `NameTablePage.svelte`
  only if a column slot is needed; keep other pages unchanged)
- `src/Config.Admin.WebClient/src/lib/components/HeaderEditorPage.svelte` (place the panel)
- `src/Config.Admin.WebClient/e2e/mocks.ts`

## Steps

1. Regenerate API types (`npm run gen:api` with the Admin API from tasks 03/09 running locally;
   the Admin API needs a reachable SQL Server database at startup). When no database is
   available: write the OpenAPI document from the integration test host of task 05 (a test,
   marked `[Explicit]`, that fetches `/swagger/v1/swagger.json` from `AdminApiFactory` and saves
   it to a temp file), then run `npx openapi-typescript <file> -o src/lib/api/generated.d.ts`.
   Add the helpers:
   - `setAgentsMayWrite(envId, value)` → `PUT Environments/{id}/agents-may-write {value}` (same
     casing as the controller route and the generated path);
   - `getRevisions(id, page, pageSize)` → `GET Configurations/{id}/revisions`;
   - `previewRevert(id, historyId, expectedVersion)` → `POST Configurations/{id}/revert/preview`;
   - `applyRevert(changeId)` → `POST Configurations/revert/apply`.
   `client.ts` may need a `putJson`; add it with a test in `client.test.ts` if missing.
2. `preview.ts` + tests: format a diff entry (`changed $.A: 30 → 60`), group by configuration,
   label pairs (`App × Env`), author label (`jdoe (token: laptop)` or `unknown`), status text for
   `refusals`, `truncated` (with `omittedChanges`: "N more entries not shown"), `storedOnly`,
   `encrypted` entries. Field names as task 08's `PreviewResult`.
3. Environments page: column "Agents may write" (Yes/No badge for everyone); for an Admin a
   checkbox per row (`ui/checkbox` exists; there is no `switch` component, do not add one) that
   calls `setAgentsMayWrite` with a confirm when turning it **on**
   ("Agents with a read+write token can then change configurations that affect this
   environment"). Errors in `ErrorBanner`.
4. `HeaderHistoryPanel` on the editor page (collapsed by default, loads on open):
   - first row "Current" (time, author, change note, version);
   - then entries (replaced time, author, change note), paging 10;
   - each entry: "Revert to this version" button, disabled while the editor has unsaved changes
     (tooltip: "Save or discard your changes first").
5. `RevertDialog`: calls `previewRevert` with the current version; shows affected environments,
   per configuration the pairs and diff lines, new problems and refusals; "Revert" enabled only
   when `canApply` (human mode: a truncated preview still has a `changeId`); on apply success reload the header and the panel and toast
   "Reverted to …"; on 409 show "This configuration was changed since you opened it; reload and
   try again"; on 422 show the refusals.
6. E2E (mocked): Admin toggles the flag (request body checked), `User` sees the badge but no
   control; history panel shows the current row first and entries with authors; revert dialog
   shows the diff and applies; 409 message; button disabled with unsaved changes.
7. Run `npm run check`, `npm test`, `npm run test:e2e`, `npm run build`.

## Acceptance checks

- All WebClient checks and tests green.
- Only Admins can toggle the flag; everyone sees it.
- The history shows the newest change (current state) with its author at once; Revert always
  shows the preview before it applies.
