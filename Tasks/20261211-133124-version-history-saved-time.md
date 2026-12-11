# Version History Saved Time

## Status
in progress  <!-- todo | in progress | blocked | done -->

## Grade
Trivial

## Task
Jira DARK-52 (https://fragt.atlassian.net/browse/DARK-52)
In the Admin UI configuration editor, *Version history* shows on a *Replaced* row the time that state was **replaced** (`replacedUtc` = `ConfigurationHeaderHistory.CreatedUtc`), but the Author and Change note of the save that **made** that state. Make each row show the time that state was **saved**, so time, author and note on one row describe one save. The revert change note `Revert to <historyId> (<time>)` and the revert dialog use the saved time too.

- In: Admin API history/revert models and service (`RevertModels.cs`, `ConfigurationRevertService`, `RevertBuilder.ChangeNote`), the MCP `get_configuration_history` output and tool descriptions where they name the time, `HeaderHistoryPanel.svelte`, `RevertDialog.svelte`, regenerated API types, and the tests that pin these.
- Out: the section History panel (DARK-50); no database schema change unless the saved time cannot be read from the stored history content (then stop and ask: that raises the grade).
- Base: the DARK-47 branch `feature/DARK-47-mcp-server-agents` (PR #220, not merged yet).
- Found during DARK-47 checklist S3–S5 on Test02 (2026-12-11): the S3 agent save at 13:05:58Z showed on the row timed 13:15:33Z.

## Proof
Approved by Paw, 2026-12-11:
- Local (PR head): a .NET test with two saves of one header (agent save at t1, UI save at t2 > t1) shows that the history entry of the agent's state has time t1 and author `<user> (token: <name>)`, and that the revert note of that entry names t1. A WebClient e2e test shows t1 on that Version history row. Expected: both tests pass (and fail on the base branch).
- Test02: on a test configuration, an agent save (MCP `preview_change` + `apply_change`), then a UI save. Expected: the Version history row with author `<user> (token: <name>)` shows the agent save time, and `preview_revert` to that entry gives the note `Revert to <id> (<agent save time>)`.

## Notes
- 2026-12-11 Started (Trivial route). Branch `feature/DARK-52-version-history-saved-time`, first cut from the DARK-47 branch (920da3a); PR #220 was squash-merged to `main` (4b8da30) during the work, so the branch was rebased onto `origin/main` and the PR targets `main`.
- Finding: no schema change is needed. `ConfigurationHeaderHistory.Content` is the serialized previous header, with its own `UpdateUtc`, `UpdatedBy`, `UpdatedByToken` and `ChangeNote` (`SnapshotToHistory` reads the header columns). Since DARK-47 every save stamps `UpdateUtc` with server time, so the state's `UpdateUtc` is the time of the save that made it.
- Decision (fallback): the snapshot's `UpdateUtc` is the saved time only for a state with a recorded author (`UpdatedBy` not empty; script 22 + DARK-47 save path). Before that, the legacy UI upsert stored the `updateUtc` that the client sent (the WebClient sends the loaded value unchanged, so it is stale). For such a state the saved time is `null`: the row shows `before <replaced time>`, the dialog says "the version saved before <replaced time>", and the revert note is `Revert to <id> (before <replacedUtc:u>)`. Known gap: on Test02, UI saves between the DARK-47 task-02 deploy and the "every save stamps UpdateUtc" fix (f219170) have an author but a stale `UpdateUtc`; prod never ran that code.
- Decision (contract, additive): `savedUtc` (nullable) is added next to `replacedUtc` in `GET Configurations/{id}/revisions` entries and in the MCP `get_configuration_history` entries; `replacedUtc` stays. The rule lives in one place: `HeaderHistoryEntry.SavedUtc`. The MCP `replacedUtc` is now marked UTC (`Z`), as the REST one already was, so both times of an entry have the same form. Tool texts of `get_configuration_history` and `preview_revert` name `savedUtc`.
- WebClient: the Time cell of a history row shows the saved time (`savedLabel`), the replaced time is the cell's tooltip; the Revert dialog and its toast say "the version saved at <time>" (`savedPhrase`). The row label "Replaced" stays.
- `generated.d.ts` regenerated with `openapi-typescript` from the swagger document of the test host (`OpenApiDocumentExport`, no SQL Server needed); the only change is `savedUtc?: string | null`.
- Design doc `docs/plans/2026-12-09-mcp-server-agents-design.md` updated where it named `replacedUtc` as the row time and the revert note time.
- Build note: the machine was low on commit memory; `dotnet build` of the solution failed with OutOfMemoryException in the static web assets task. `dotnet build src/Config.UnitTests/Config.UnitTests.csproj -m:1 -nodeReuse:false` built.
- Proof, local (PR head, rebased on `origin/main` 90d85b5), 2026-12-11:
  - .NET: `McpRevertToolTests.AgentSaveThenUiSave_EntryOfTheAgentState_HasTheAgentSaveTime_AndTheRevertNoteNamesIt` (agent `preview_change` + `apply_change` at t1, UI-style save at t2): the entry of the agent's state has `savedUtc` = t1 and author `writer (token: writer-agent)` in `GET Configurations/{id}/revisions` and in `get_configuration_history`, `replacedUtc` is the t2 save, and the revert note is `Revert to <id> (<t1:u>)`. PR head: pass. Base (`origin/main` 90d85b5 with only this test added): fail (`KeyNotFoundException`: no `savedUtc`).
  - WebClient e2e: `revert.spec.ts` "a row shows when its state was saved ...": PR head: pass. Base UI with the same spec: fail; the row showed the replaced time ("Replaced 12/9/2026, 11:00:00 AM anna (token: claude) Host moved"), not the saved time 10:30 (local).
  - Full .NET suite: 858/858 pass. WebClient `npm test`: 118/118 pass; `npm run check`: 0 errors (2 old warnings in other files). e2e `revert.spec.ts`: 10/10 pass.
  - Full e2e suite: no clean run on this machine. With parallel workers every spec timed out at page load; with `--workers=1` 35/48 passed, and the failures moved from run to run (dev server gone: `ERR_CONNECTION_REFUSED`, `browserType.launch: spawn UNKNOWN`, worker exit 0xC0000409, `Target crashed`). Every test outside `revert.spec.ts` passed in at least one run, except `access-tokens.spec.ts:38` (cold-start timeout twice, browser crash once). That spec and its page are not in this change. Run the full e2e suite again on a healthy machine at shared step 2/6.
- Proof, Test02: pending for shared steps 5/6 (deploy to test, AI test). No deploy by this agent. Note for step 6: `preview_revert` returns no change note; the note `Revert to <id> (<agent save time>)` is visible after `apply_change` (the current `changeNote` in `get_configuration_history`, or the audit row).
- Base: PR #220 is merged, so the PR targets `main`; no rebase or retarget is left.

## Questions
