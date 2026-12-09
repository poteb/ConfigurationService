# Task 09 — Revert (agent tool and UI endpoints)

Jira DARK-47. Spec: `docs/plans/2026-12-09-mcp-server-agents-design.md`, sections *Revert*,
*Write tools* (`preview_revert`), *Proposed Change* (owner for the UI: the user id), *Audit*
(`Action` `Revert`, change note), *Computing the affected set* (human mode for the UI).
Depends on: task 02 (`GetHeaderHistoryEntry`, history ids), task 08
(`ConfigurationChangeService`, `ProposedChangeStore`). Next: task 11 (UI).

## Goal

- Agents can revert a whole header to one of its history entries: `preview_revert` →
  `apply_change`, with all agent rules.
- The admin UI gets three REST endpoints: the header's revisions, a revert preview (human mode,
  unredacted, no environment limit) and the revert apply.

## Background (code facts)

- A history entry (`ConfigurationHeaderHistory`) is the serialized header **before** a save; it
  holds name, flags, sections (with ids, JSON — decrypted on read —, applications, environments,
  active and deleted flags) and, after task 02, `UpdatedBy`/`UpdatedByToken`/`ChangeNote` of
  that state.
- `GetHeaderHistoryEntry(headerId, historyId)` returns `null` for an entry of another header.
- `ConfigurationsController` is `[Route("[controller]")]` with the `RealUser` policy; it uses
  `IAdminDataProvider`, `IMemoryCache`, `IAuditLogHandler`.

## Files

Create:
- `src/Config.Admin.Api/Changes/RevertBuilder.cs`
- `src/Config.Admin.Api/Controllers/ConfigurationRevertController.cs` (or new actions on
  `ConfigurationsController` — choose the one that keeps `ConfigurationsController` readable;
  routes must match the spec)
- request/response models in `src/Config.Admin.Api.Model/RequestResponse/`
- tests: `src/Config.UnitTests/Changes/RevertBuilderTests.cs`,
  `src/Config.UnitTests/Controllers/ConfigurationRevertControllerTests.cs`,
  `src/Config.UnitTests/Mcp/McpRevertToolTests.cs`

Change:
- `src/Config.Admin.Api/Mcp/Tools/WriteTools.cs` (add `preview_revert`)
- `src/Config.Admin.Api/Changes/ConfigurationChangeService.cs` (owner kinds, human mode, change
  note) if task 08 left these out

## Steps

1. `RevertBuilder` (tests first): input = current header (with all sections), history entry,
   mode. Output = proposed header or a refusal:
   - entry `null` → "history entry not found for this configuration";
   - agent mode: current header or entry encrypted (header flag or any non-deleted section
     flag) → refusal; human mode: allowed;
   - proposed = entry name + entry's non-deleted sections (JSON, applications, environments,
     active flags), keeping the entry's section ids; sections non-deleted now and not in the
     entry → `Deleted = true`; header `IsActive` = current; encryption flags: human mode keeps
     the entry's flags (a human reverting an encrypted header keeps it encrypted), agent mode
     never sets them;
   - applications/environments that no longer exist are dropped from a section; a section left
     without any application or environment is kept (it matches nothing) and the preview shows
     the effect;
   - change note: `Revert to <historyId> (<replacedUtc:u>)`.
   Tests: entry of another header, encrypted cases per mode, section added since → soft-deleted,
   section deleted since → restored with its old id, renamed since → name restored, deleted
   application dropped.
2. `preview_revert(name?, id?, historyId, expectedVersion)` — `ReadOnly = true`,
   `RequireScope("read+write")`; builds via `RevertBuilder` (agent mode) and calls
   `ConfigurationChangeService.Preview` with the change note; result as `preview_change`;
   applied with `apply_change` (audit `Action` `Revert`).
3. REST (Session auth, `RealUser` policy, owner = `("user", userId)`, human mode, no environment
   limit; version check and new-problem rule apply):
   - `GET Configurations/{id}/revisions?page=1&pageSize=10` →
     `{ current: {version, updatedUtc, updatedBy, changeNote}, entries: [{historyId, replacedUtc,
     updatedBy, changeNote}] }` (`updatedBy` display as `<user> (token: <name>)` or `unknown`).
   - `POST Configurations/{id}/revert/preview {historyId, expectedVersion}` → preview result
     (human mode: full diff, also for encrypted headers).
   - `POST Configurations/revert/apply {changeId}` → `{version}`; 409 on version conflict, 422
     with the refusal list on other refusals, 404 when the change is not found.
   - Apply writes the audit row in the transaction with `Action` `Revert`, `TokenName` null,
     `UpdatedBy` = Session user.
4. Tests:
   - controller tests (NSubstitute service): routes, policy, status codes, owner binding (a
     change made by user A cannot be applied by user B → 404);
   - integration (`McpRevertToolTests`, task 05 host): agent revert restores content and adds a
     history entry; history count only grows; entry of another header refused; encrypted entry
     refused; environment limit applies; a `$ref` target deleted since → new-problem refusal;
     `read` token → tool error;
   - integration (REST, Session): human revert of an encrypted header works and shows the
     decrypted diff only to the Session caller; environment limit ignored; version conflict.

## Acceptance checks

- All tests green.
- Revert never deletes or rewrites history; each applied revert adds exactly one history entry
  and one audit row with `Action` `Revert`.
- The UI endpoints return everything task 11 needs (current state first, ids, versions, author,
  change note).
