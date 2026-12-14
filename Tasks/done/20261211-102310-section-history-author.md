# Section History Author

## Status
done  <!-- todo | in progress | blocked | done -->

## Grade
Minor

## Task
Jira DARK-50 (https://fragt.atlassian.net/browse/DARK-50)
The per-section **History** panel in the Admin WebClient (`src/Config.Admin.WebClient/src/lib/components/SectionHistoryPanel.svelte`) shows only the time, environments and applications of each entry, not who made the change.

- Each section History entry shows the author in the same display form as the header Version history: `<user>`, `<user> (token: <token name>)` for an agent save, `unknown` when no author is stored (reuse `authorLabel` from `src/lib/revert/preview.ts`).
- Show the change note of the entry when there is one.
- Scope: Admin API section history response (additive fields), the data providers where needed, and the WebClient panel. Out of scope: the header Version history panel (it already shows author and note).
- Depends on DARK-47 (PR #220, branch `feature/DARK-47-mcp-server-agents`): the author/token/change-note columns and `authorLabel` come from there. Start from that branch, or from `main` after #220 is merged.

Found in the DARK-47 test deploy, checklist M6 on Test02: after an agent save, `ConfigurationHeaders` had `UpdatedBy`/`UpdatedByToken`/`ChangeNote`, but the section History panel showed no author.

## Proof
Approved by Paw, 2026-12-11: on Test02 after the deploy, open Base-TurplanService-1 → its section → History → Load. The entry with `"McpChecklistProbe": "M5"` shows author `Paw (token: Claude)` and the note `DARK-47 checklist M5: add test key McpChecklistProbe (will be reverted)`; older entries show `unknown`. Locally: a unit test of the section history endpoint and an e2e test of the panel show the same.

## Notes
- Grill decisions (Paw, 2026-12-11), light mode, no brainstorm:
  - Base: wait for PR #220 (DARK-47). Dispatch only after #220 is merged to `main`; branch from `main`.
  - Author rule: an entry shows the author of the state it holds (same rule as the header Version history rows): `UpdatedBy`/`UpdatedByToken`/`ChangeNote` of the header snapshot in `ConfigurationHeaderHistory.Content`, display form from `AgentReadService.UpdatedByDisplay`; `unknown` when none.
  - Finding: `AdminDataProvider.GetConfigurationHistory` (SqlServer) deserializes the header snapshot and keeps only the section; the author is in the snapshot already, so no schema change is expected.
- Reviewer check (2026-12-11): Sol ready (Codex CLI logged in with ChatGPT, newest `gpt-6.2-sol`). Fable: Claude subagent. No T3 Code tools in the dispatching session.
- PR #220 merged 2026-12-11 as 4b8da30; branch from origin/main.
- 2026-12-11: plan written (`docs/plans/2026-12-11-section-history-author-plan.md`). Fable plan review: 6 findings (1 should-fix, 5 nitpicks), all accepted and applied; triage in the plan.
- Finding (not in scope): the panel shows the section's `createdUtc`, and the SqlServer save sets every section's `CreatedUtc` to the header's `CreatedUtc`, so all entries of a section can show the same time.
- Human plan review (Paw, 2026-12-11): Q1 "Approve". Q2 "New issue after DARK-52": the section History time is out of scope for DARK-50; the main conversation files a separate Jira issue and docket. The date line is not changed.
- 2026-12-11 implementation (plan steps 1-5), commits `38573e5` (API + providers + tests), `70a0f38` (generated types), `62d687b` (panel + e2e).
- Local proof (before the PR, 2026-12-11, local, PASSED):
  - Endpoint test `SectionHistoryEndpointTests.SectionHistory_ShowsTheAgentAuthorAndNote_AndUnknownForOlderEntries` (controller on the SQLite-backed SQL Server provider; legacy save, agent save with `McpChecklistProbe` "M5" + the M5 note, human save): the probe entry has `Paw (token: Claude)` and the note, the older entry `unknown` and no note. Passed.
  - e2e `e2e/section-history.spec.ts` (2 tests): the probe entry shows `Paw (token: Claude)` and the note, the older entry `unknown` and no note; an entry without `updatedBy` shows `unknown`. Passed.
  - Full checks: `dotnet build src/Config.sln` green; `dotnet test` 860/860 passed; `npm run check` 0 errors (2 old warnings in other files); `npm test` 115/115; `npm run test:e2e` 49/49 with `--workers=1` on a private port (see feedback below).
- Self-review: diff matches the plan; date line of the panel not changed; header history endpoints and MCP tools not changed.
- Workflow feedback:
  - Step: local e2e (self-review). `playwright.config.ts` has `reuseExistingServer: true` on port 5071; another agent worktree had its dev server on 5071, so the first e2e run tested that worktree's code and failed. Proposed change: the e2e rule for parallel agents says to run on a private port (or the repo's config takes the port from an env var, with `reuseExistingServer` only when it is not set).
  - Step: local build/tests. With parallel agents on one machine, `dotnet build` and `npm ci` failed with OutOfMemory once, and `npm ci` left a corrupted file in `node_modules` (a JS SyntaxError in vitest workers). Proposed change: the subagent brief says to retry a build with `-m:1` and to delete `node_modules` and run `npm ci` again on an unexplained SyntaxError in `node_modules`; e2e with `--workers=1` under load.
- Shared step 1: PR #224 opened (https://github.com/poteb/ConfigurationService/pull/224).
- Shared step 2: TeamCity green on `2f453c6`: Admin API build #101 (id 110500), Admin Client build #92 (id 110501).
- Shared step 3 (AI PR review, input SHA `2f453c6`): Fable (no fallback necessary) and Sol (`gpt-6.2-sol`, Codex CLI).
  - Fable 1 (nitpick, BOM added to `SqlServerAdminDataProviderTests.cs`): fixed.
  - Fable 2 (nitpick, File provider doc said the author fields are always null): fixed.
  - Fable 3 (nitpick, `UpdatedByDisplay` gives "" for a stored empty `UpdatedBy`, not `unknown`): rejected. Saves never store "" (the user name or null); the panel shows `unknown` anyway (`authorLabel` trims); the header Version history has the same behaviour, and a change to the shared helper is outside DARK-50.
  - Fable 4 (nitpick, the endpoint test used `Paw` for the human save, plan says `jdoe`): fixed.
  - Sol 1 (blocker, grade): "changes the Admin API response contract ... Regrade ... Major". Rejected by the developer (Paw, 2026-12-14: "keep Minor"). Agent reason given at the gate: the change is two additive response fields on the internal Admin API `POST Configurations/history`, whose only client is the Admin WebClient in this repo, deployed with it; Paw set Minor with this scope written in the docket ("Admin API section history response (additive fields)"); no data, schema or security change; a revert of the PR rolls it back.
  - Sol 2 (should-fix, the e2e test could pass with an empty JSON editor, because the note also names McpChecklistProbe and M5): fixed; the test now asserts in the editor (`.cm-content`).
  - Fixes in `9d3c067`. Rerun: endpoint and provider tests 11/11 passed; `e2e/section-history.spec.ts` 2/2 passed.
- Shared step 2 again (after the step-3 fixes): TeamCity green on `bf16b63`: Admin API build #102 (id 110502), Admin Client build #93 (id 110503). Later commits up to the gate change only this docket.
- Workflow feedback:
  - Step: shared step 3 (Sol). The review guide check "Work that touches contracts ... under a grade below Major is a blocker" made Sol flag an additive field on an internal API that the human graded Minor with that scope. Proposed change: the grade table and the review guide say whether an additive change to an internal API (only clients in the same repo and deploy) is a contract change, and the review guide tells reviewers to read the grade scope in the docket first.
- Human PR review, shared step 4 (Paw, 2026-12-14): "Approve 224, keep Minor". Q1: PR #224 approved. Q2: grade stays Minor; Sol's "must be Major" finding rejected by the developer.
- 2026-12-14: `main` moved (DARK-52 #222 `a513fc2`, #221). PR #224 has no conflict with `main` (`git merge-tree` clean, GitHub MERGEABLE/CLEAN), so no merge.
- Shared step 5 (2026-12-14): deployed the PR branch to Test02 with df-build-deploy. Admin API release **0.1.0.102** (Projects-1144, Releases-33179, ServerTasks-485531, Success 09:49:26Z), then Admin Client release **0.1.0.93** (Projects-1145, Releases-33180, ServerTasks-485532, Success 09:49:48Z). Packages are from the TeamCity builds on `bf16b63` (code equal to the PR head; later commits change only this docket).
  - Before the deploy, Test02 and Production both ran Admin API 0.1.0.103 / Client 0.1.0.97 (from the DARK-52 branch). This branch does not contain DARK-52, so Test02 now runs without DARK-52 (the MCP history output on Test02 has no `savedUtc`) until a build with `main` is deployed.
- Shared step 6, AI test on Test02 (2026-12-14, right after the deploy, Admin API 0.1.0.102 / Client 0.1.0.93): PASSED.
  - Proof: https://swiist04:44323 → Base-TurplanService-1 → its section → History → Load. Entry 1 shows `Test02 · TurplanService · Paw (token: Claude)` and under it the note `DARK-47 checklist M5: add test key McpChecklistProbe (will be reverted)`; its JSON (opened) ends with `"McpChecklistProbe":"M5"`. All 9 older entries show `unknown` and no note.
  - Data check (MCP `get_configuration_history`, read only): history entry 979 has `updatedBy` `Paw (token: Claude)` and the M5 note; entry 978 and older have `unknown`.
  - AC1 (author form) pass; AC2 (note only when there is one) pass; AC3 (old fields stay): `POST Configurations/history` 200, the panel still shows JSON, environments and applications; pass. AC4: checks green before the PR (see above).
  - Seen on Test02, out of scope (Paw: new issue after DARK-52): the two newest entries show the same time (`10/5/2025, 11:54:39 AM`), as predicted.
- Shared steps 7 and 8 (Paw, 2026-12-14), quoted: "I need you to merge it all together and get it released."
  - Step 7 (human test): skipped by the developer.
  - Step 8 (prod order): merge before prod (step 9); the prod release is built from `main` after both PR #224 (DARK-50) and the DARK-51 PR are merged. This answer closes the docket (*Close before the merge*).
  - Main session read the PR #224 diff before the merge: no blocking findings; one nit recorded: `ConfigurationMapper` now depends on the `Mcp` namespace for `UpdatedByDisplay`; accepted, so the display rule stays in one place.
- Closed 2026-12-14: implementation, local proof, PR reviews, test deploy and AI test on Test02 done. Next (after the close, results go to Jira DARK-50): merge PR #224 (squash), then the main session builds `main` and deploys to prod with DARK-51; steps 11 to 14 follow.

## Questions
