# Version History Saved Time

## Status
done  <!-- todo | in progress | blocked | done -->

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
- WebClient: the Time cell of a history row shows the saved time (`savedLabel`), the replaced time is the cell's tooltip; the Revert dialog and its toast say "the version saved at <time>" (`savedPhrase`, in `src/lib/revert/times.ts`; kept out of `preview.ts` because the e2e tests load that file in Node). The row label is now "Previous" (was "Replaced"; review finding 3).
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
- Shared step 1: PR #222 (https://github.com/poteb/ConfigurationService/pull/222), base `main`.
- Shared step 2: TeamCity builds queued by hand for the branch (the VCS trigger did not pick it up): Admin API 110496, Admin Client 110497 (on 8df180b). Run again after the step-3 fixes.
- Shared step 3, AI review by Fable (input SHA 8df180b). Findings:
  1. blocker, grade: Trivial, but the PR touches contracts (REST/MCP `savedUtc`, MCP `replacedUtc` with `Z`, the revert note format). Rejected: Paw set the grade with the API models, the MCP output and the regenerated types in the docket's In list, and named only a schema change as the event that raises the grade. The contract change is additive (nullable field; the only REST consumer is this WebClient). Paw can confirm or raise the grade at step 4.
  2. should-fix: a soft delete sets `UpdatedBy` but did not stamp `UpdateUtc`, so a deleted state that reaches history (a later legacy save of the header) would show the time of the save before the delete. Fixed: the soft delete stamps `UpdateUtc` with server time; test `DeleteConfiguration_Soft_StampsUpdateUtc_SoTheDeletedStateInHistoryHasTheDeleteTime`.
  3. should-fix: the row label "Replaced" next to the saved time reads as the replaced time. Fixed: label "Previous".
  4. nitpick: the replaced time is only in a native `title`. Rejected: it is secondary information (also in `get_configuration_history`); the `Tooltip` component around a table cell adds markup for little gain.
  5. nitpick: the "unspecified kind is UTC" rule is in `HeaderHistoryEntry.SavedUtc` and `RevertBuilder.AsUtc`. Rejected: the Interfaces project cannot use `RevertBuilder`; two one-line copies are clearer than a new shared helper.
  6. nitpick: the DARK-47 plan task files (`06-mcp-read-tools.md`, `09-revert.md`) still name `replacedUtc`. Rejected: they record the DARK-47 plan as it was carried out; the design doc is updated.
- After the fixes (local): .NET 859/859; e2e `revert.spec.ts` 10/10; `npm run check` 0 errors.
- Shared step 2 again (after the step-3 fixes): TeamCity Admin API 110498 (#100) and Admin Client 110499 (#91) on 6c2a096: both green. Builds 110496/110497 on 8df180b were green too.
- 2026-12-14, Paw, on the grade question (Fable finding 1): "Keep Trivial". `## Grade` stays Trivial; the Jira label stays `grade:trivial`. This is not the step-4 approval; the PR review is still open.
- 2026-12-14, Paw ordered "deploy PR #222 to Test02" and "Yes, run the proof". This is not the step-4 approval; the PR review is still open.
- Shared step 5 (deploy to test, by the parent session), 2026-12-14: head 7c1c7ca built: TeamCity Admin API #103 and Admin Client #97 green. Octopus: Admin API 0.1.0.103 (Releases-33170, Deployments-50629), then Admin Client 0.1.0.97 (Releases-33171, Deployments-50630) to Test02: both Success.
- Shared step 6 (AI test, proof on Test02), 2026-12-14: PASS.
  - Test configuration McpTest52 (TurplanService/Test02). Agent create through MCP `preview_change` + `apply_change`: v1 at 07:13:44Z. UI saves by Paw: v2 at 07:14:11Z ("ui"), v3 at 07:21:57Z ("ui2").
  - MCP `get_configuration_history`: entry 991 `savedUtc` 07:13:44.04Z, `replacedUtc` 07:14:11.75Z, author "Paw (token: Claude)", note "DARK-52 Test02 proof: agent save"; entry 992 `savedUtc` 07:14:11.73Z, `replacedUtc` 07:21:57.24Z, author Paw. The time of each entry is its own save.
  - Admin UI Version history (checked by Paw): the rows show 8:13:44 AM (Paw (token: Claude)), 8:14:11 AM (Paw), current 8:21:57 AM: match. The 12-hour "AM" format comes from the browser locale; out of scope (separate locale date-format docket).
  - `preview_revert` 991 + `apply_change`: v4 at 07:24:07Z, note "Revert to 991 (2026-12-14 07:13:44Z)": the agent save time, not the replaced time.
  - Live entries from before script 22 show `savedUtc` null, as designed.
  - Paw deletes McpTest52 in the admin UI afterwards.
- 2026-12-14, Paw: "merge PR #222". This is the step-4 approval and the step-8 order: merge now, before any prod deploy; the parent session merges; no prod deploy is ordered yet.
- Step 4 review result (parent session read the PR diff, 2026-12-14): no real findings. One nitpick, not reachable: the Revert dialog text would end "saved ." for an entry with no time at all; the API always gives `replacedUtc`.
- Closed 2026-12-14 (Close before the merge), on the PR branch before the merge by the parent session. Pending: step 10 (prod deploy, when Paw orders it), step 11 (AI verification in prod) and step 12 (human verification). Their results, notes and later questions go to Jira DARK-52 (each entry names PR #222).
- Workflow feedback:
  - Step 2 (TeamCity build): the VCS trigger did not build the PR branch; the agent queued the builds by hand through the REST API. Propose: `df-add-docket` step 2 says how to start the build of a PR branch when no build runs (or the TeamCity trigger covers `feature/*`).
  - Step 3 (AI review): Fable flagged the grade as a blocker (contracts touched under Trivial), although the human set the grade with the contract change in the docket's In list. Propose: the review guide's grade check skips a grade that the human set with the scope written in the docket, or the grade definitions say that an additive contract field inside one repo's API and UI can be Trivial.
  - Local proof: the full e2e suite could not run clean on a memory-starved machine (dev server and browser crashes). Propose: `df-subagent-brief` asks the agent to check free commit memory before e2e and to report a degraded machine early, instead of reruns.

## Questions
