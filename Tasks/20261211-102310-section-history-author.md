# Section History Author

## Status
in progress  <!-- todo | in progress | blocked | done -->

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

## Questions
