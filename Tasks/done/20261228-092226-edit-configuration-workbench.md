# Edit Configuration Workbench

## Status
done  <!-- todo | in progress | blocked | done -->

## Grade
Minor

## Task
Jira DARK-60 (https://fragt.atlassian.net/browse/DARK-60)
Redesign the editor page of the Admin WebClient as design B, "Workbench", in light and dark mode. It applies to EditConfiguration and EditSecret (both use `HeaderEditorPage.svelte`). Add a stored color group to environments.

- Save, Duplicate, Delete and Discard act on the full header. They are in the top bar of the page, not at the sections. Section actions have the word "section" in the label.
- Three columns: section list, editor of the selected section, details of the header (name, active, encryption, usages, not covered, version history). The columns stack on a narrow screen.
- Unhandled applications and environments show as counts. A link opens the full list with a filter.
- Usages always load, lazily, after the page is shown. There is no "Load usages" button.
- Environment chips and the header band of the selected section get their color from the color group of the environment.

## Proof
Approved by Paw, 2026-12-28: Playwright e2e tests check the four complaints (header actions not at the sections; unhandled shown as counts with an expandable list; usages load without a click; environment colors by group) in light and dark mode. They run locally. Then the same four checks on a real configuration in the test environment. Expected result: all checks pass.
Change approved by Paw, 2026-12-28: check 3 (usages load without a click) runs only on EditConfiguration, because the dependency graph does not know secrets.

## Notes
Reviewers: Opus, Astra

Decisions by Paw, 2026-12-28:
- Design B. Design sources: canvas https://claude.ai/artifact/KqLuxFZFLZ47aiwU6UxW1Q (artboards B-Light and B-Dark).
- The environment color is stored on the environment and set on the Environments page. It is not derived from the name.
- Both editor pages get the design. Secrets show a value field, without tests, history and encryption.
- Grade Minor is kept. Paw was told that the new database column and API field go past the Minor definition ("contracts and data stay as they are"), and accepts that risk for an additive column and field.
- Reviewers: Opus replaces Fable, Astra replaces Sol.

Defaults from the main session, not yet confirmed. Show them at the human plan review:
- Fixed groups: Development, Test, Staging, Production, and None (neutral). Existing environments start as None.
- A section with environments from more than one group: each chip has its own color, and the band uses the group nearest to production.
- The column is additive, with a default. Old clients and the MCP tools keep their behaviour.
- The app keeps its current fonts. The mockup font is not part of the work.
- `CONTEXT.md` says that Usage is "Always loaded on demand". Update that line.

Reviewer check, 2026-12-28: Astra is ready in the Codex CLI (signed in with ChatGPT, newest id `gpt-6.3-astra`). The T3 Code tools are not available. Opus is a Claude subagent.

Progress:
- 2026-12-28: plan written, `docs/plans/2026-12-28-edit-configuration-workbench-plan.md`.
- 2026-12-28: AI plan review by Opus: 0 blockers, 7 should-fix, 7 nitpicks. 13 accepted, 1 rejected. The table is at the end of the plan.
- 2026-12-28: human plan review. Paw: "Approve plan. I implement the plan with all recommendations and defaults, up to an open PR" (the option that Paw selected). This confirms all defaults, and:
  1. No "Used by" on EditSecret.
  2. The encryption bug is fixed here (plan Task 3.7). The e2e test comes first and must fail on the old code.
  3. The red group is Production.
  4. The usage cache fix for a delete is included. The main session files the follow-ups (secrets in the dependency graph, the stale-graph race).
- 2026-12-28: implemented (Tasks 1-6).
- Encryption bug, reproduced on the old client code: `e2e/section-encryption.spec.ts` failed (the save sent `isJsonEncrypted: false` for a section that was loaded with `true`). It passes with the fix of Task 3.7.
- Script 25 ran two times on a local SQL Server LocalDB, on the old schema and on a new one: OK. Existing rows and an old-style INSERT get `None`.
- Local proof (step: before the PR; environment: local, Playwright with a mock Admin API), 2026-12-28: passed. `e2e/workbench.spec.ts` has the four checks in light and dark mode, on both editor pages; usages on EditConfiguration only. Full e2e suite: 101 passed, 0 failed, one worker.
- Not run yet: the four checks on a real configuration in the test environment (shared step 6).
- Differences from the plan: closed test results no longer mount a JSON editor (with one section per page there can be hundreds); the JSON editor fills its full height; the Name column of the name tables has a minimum width; the e2e `expect` timeout is 15 s, because the first compile of a new dev server is slow.
- PR: https://github.com/poteb/ConfigurationService/pull/234.
- TeamCity gate at 12c8551: Build Admin Api #113 and Build Admin Client Svelte #117, both green.
- AI PR reviews at 12c8551 (step-3 input SHA), by Opus and Astra (`gpt-6.3-astra`). 2 blockers, 9 should-fix or nitpick findings after the duplicates are merged:

  | Finding | By | Result |
  |---|---|---|
  | blocker: "Delete section" does not delete. The client left the section out, and the server keeps a section that is not in the request. The bug is also on `main`, for configurations and secrets | both | Fixed. The client sends the stored content of the section with `deleted: true` |
  | blocker: when the reload after a revert fails, the old form unlocks, and a save can undo the revert | Astra | Fixed: stays locked, with "Try again" |
  | Stored deleted sections show as "Deleted on save" | Opus | Fixed: the client leaves them out; the usages ignore them too |
  | The list of what is missing fails on equal names | both | Fixed: key is the id |
  | Inactive sections count as coverage | Astra | Fixed |
  | "Select all" clears the selection when the list did not load | both | Fixed: no "Change" then |
  | The old version stays when its reload fails | Astra | Fixed |
  | Section history is old after a revert; a late answer can win | both | Fixed |
  | The color select is on during an unsaved rename | Astra | Fixed |
  | "Discard changes" loads the usages again | Opus | Fixed |
  | A chip shows its group by color only in a section with more than one group | Astra | Accepted in part: the group is in the tooltip of the chip. A visible group label is rejected, because the approved design B shows only the name |
  | `CLAUDE.md` describes the old e2e port method | Astra | Fixed |

- Difference from the plan (Task 3.1, "the sent payload is the same as today"): a deleted section is now sent as deleted. The page does not reload after such a save.
- Review of the fix diff (12c8551..f0b36a9) by Astra, one round because of the blockers: 2 blockers, 1 should-fix, all fixed. (1) No revert is possible while the editor is locked. (2) A delete sends the stored content, not the unsaved edits, and the API again checks the JSON of each section. (3) A failed reload of the section history clears the old entries.
- After all fixes: 903 unit tests, 152 vitest tests and 107 e2e tests passed. One earlier full e2e run had 1 failure (`smoke.spec.ts`, unsaved-changes guard): the dev server did not deliver a module. The test then passed 10 of 10 times, and the next full run was green.
- For shared step 6, also test in the test environment: delete a section, save, reload. The section must stay away. The e2e mock cannot prove this.
- Sections that a user "deleted" before this fix are still active in the database. They show as normal sections.
- Human PR review, 2026-12-28, Paw: "Fix Duplicate first. I fix the copy of deleted sections in this PR, then you review it". Done by the main session: a duplicate of a header leaves out the sections that are marked as deleted. The bug was also on `main`. The unit test failed before the fix. After it: 153 vitest and 108 e2e tests passed, type check 0 errors. No server code changed. The PR waits for the review again.
- TeamCity gate at a8b47f8: Build Admin Client Svelte #120 green. Admin Api #115 (e7fa750) stands, because no server code changed after it.
- Human PR review, 2026-12-28, Paw: "Approve PR" (for the test deploy; no merge, no prod deploy).
- Shared step 5, 2026-12-28: Paw ran script 25 on the test database. Admin Api 0.1.0.115 and then Admin Client 0.1.0.120 deployed to Test02, both successful.
- Shared step 6 (AI test, Test02, dark mode), 2026-12-28: header actions, counts with the list, and usages without a click pass on the real configuration `ApiUrls` (nothing saved). On a temporary configuration: a deleted section stays away after save and reload, and a section keeps its own encryption flag after a save. The temporary configuration is soft-deleted.
- Shared step 6, open: the environment colors (every group is None until Paw sets the groups) and light mode.
- Shared step 6 finished, 2026-12-28: Paw ordered the groups, the main session set them on Test02 (Development: Autotest, Build, Development; Test: Test01-03; Staging: Staging; Production: the four SortingFacility environments). They stay after a reload. The colors of the environments and of the section band pass on `ApiUrls` and `ExchangeTypes` in dark and light mode, and the header actions, counts and usages pass in light mode too. The proof passes in test.
- Not seen on test: a section with the red band, because no configuration on test uses a Production environment. The e2e tests cover it.
- Found in step 6, not caused by this work (also on `main`): with the theme Light on a computer in dark mode, the scroll bars are dark. `mode-watcher` (used by the toast component) sets `color-scheme` from the computer, not from the theme of the app.
- Shared step 7 (human test on Test02), 2026-12-28, Paw: "Test passed".
- Shared step 8 (prod order), 2026-12-28, Paw: "Deploy, then merge. Script 25 is run on prod. I deploy 115 and 120, and merge after your prod check". The main session merges.
- Shared step 10, 2026-12-28: Admin Api 0.1.0.115 and Admin Client 0.1.0.120 deployed to Production, both successful. The versions before: 0.1.0.105 and 0.1.0.101.
- Shared step 11, in part: the Admin API starts, asks for a sign-in, and has no errors in its log. The client is the same as on test. The pages are not checked yet, because prod needs the sign-in of Paw.
- Shared step 11 finished (prod, read only, dark mode), 2026-12-28: on `ExchangeTypes` the header actions are in the top bar, what is not covered shows as counts, and the usages load without a click. The list, a secret page and the Environments page open. No errors in the Admin API log, also none for the color column, so script 25 is in place. Not checked: the colors in prod, because the only environment (`Production`) has the group None, and the agent writes no data in prod.
- Shared step 12 (human verification), 2026-12-28, Paw: "Approve and merge". This closes the docket. `main` has not moved since the last merge into the branch.
- Before the merge, the main session read the code changes of the PR: no new findings.

Workflow feedback:
- `df-feature`, `df-add-docket` and `review-guide.md` still name Fable and Sol. Paw replaced them permanently by Opus and Astra on 2026-12-28. Proposed change: update the names.
- The e2e mock replaced the full stored configuration on a save, and the real server does not. So the e2e suite could not find the delete bug. Proposed change to the review checks: compare a mock with the server for each write that the change uses.

## Questions
