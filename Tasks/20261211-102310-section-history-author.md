# Section History Author

## Status
blocked  <!-- todo | in progress | blocked | done -->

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

## Questions
- Step: df-feature light mode, step 5 (human plan review). Branch: `feature/DARK-50-section-history-author`. Plan: `docs/plans/2026-12-11-section-history-author-plan.md`.
  - Review triage (Fable): changed: (1) step 1 now also adapts the controller so each step builds; (2) API `UpdatedBy` default is empty, not `unknown` (one place for the display rule); (3) one generic `Fill<T>` mapper helper, so the section field list is not copied; (4) tests match the stored JSON, not the spaced form; (5) explicit increasing `CreatedUtc` per save in the SQLite tests; (6) unused e2e counter removed. Rejected: none.
  - Q1: Approve the plan, or ask for changes?
  - Q2 (out of scope, needs your decision): every section history entry can show the same time (the save copies the header's `CreatedUtc` to every section). Leave it as it is, give it to DARK-51 (date formatting), or file a new issue?
