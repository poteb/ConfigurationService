# Admin Pages Redesign

## Status
done  <!-- todo | in progress | blocked | done -->

## Grade
Minor

## Task
Jira DARK-66 (https://fragt.atlassian.net/browse/DARK-66)
Give the other pages of the Admin WebClient the same style as the EditConfiguration page (DARK-60, PR #234): the Configurations and Secrets lists (shared `HeaderListPage`), Applications and Environments (shared `NameTablePage`), API keys, Settings, Users and Access tokens. Pain point: a new row, for example in Environments, shows at the bottom of the table; it must show at the top. No API or database change. Out of scope: login, first-user, redeem, and the editors.

## Proof
Approved by Paw, 2026-12-29: Playwright e2e tests on this computer for each page in light and dark mode, also that a new row is visible at the top with the cursor in the name field. Then the same checks on the test site.

## Notes
Reviewers, permanent decision by Paw: Opus replaces Fable, and Astra replaces Sol. Plan review: Opus. PR reviews: Opus and Astra. Reviewer check 2026-12-29: the Codex CLI is signed in with ChatGPT, newest Astra id gpt-6.3-astra.

Decisions by Paw, 2026-12-29:
- Grade Minor. Scope: the six pages that Paw named (Secrets, Applications, Environments, API keys, Settings, Users) plus the Configurations list and Access tokens, so that all pages behind the sign-in have one style.
- A new row on Environments, Applications and API keys: at the top of the table, marked "New", with the cursor in the name field. It goes to its alphabetical place after the save.

Progress:
- 2026-12-29: plan and preview written. The preview was looked at in light and dark mode at 1440 px and 390 px.
- 2026-12-29: AI plan review by Opus at 7f42897: 0 blockers, 6 should-fix, 7 nitpicks. All 13 accepted. The table is at the end of the plan.
- Bug found by reading the code (not run): on the API keys page, a save after a failed load posts an empty list, and the server deletes all keys. Settings has the same fault. Plan, decision 5.
- Human plan review, 2026-12-29, Paw: "Approve plan. I build all eight pages with the eight recommendations, up to an open PR". The plan, the look of the preview and the eight recommendations are approved as written.
- Built as planned; the differences are at the end of the plan. The preview is removed; it is in the history at 5993d26.
- The bug of decision 5 is confirmed on the old pages with the mock API: after a failed load, Save sent `keys: []` and `encryptAllJson: false`.
- Local proof, 2026-12-29: `npm run check` 0 errors (1 old warning in `JsonEditor.svelte`), `npm test` 165 passed, `npm run build` OK, `npm run test:e2e` 179 passed (116 old + 63 new). All eight pages looked at in light and dark mode at 1440 px and 390 px with mock data, and compared with the preview.
- PR: https://github.com/poteb/ConfigurationService/pull/240. TeamCity build 127 green on b4b06f4.
- AI PR review of b4b06f4. Opus: 0 blockers, 2 should-fix, 5 nitpicks. Astra (`gpt-6.3-astra`): 3 blockers, 6 should-fix, 1 nitpick. 12 different findings, all accepted; two parts of them rejected:

| # | Severity (reviewer) | Finding | Result |
|---|---|---|---|
| 1 | blocker (Astra), should-fix (Opus) | An API key with an extra space counts as not changed, but is stored with the space | Such rows are sent as they are stored; test |
| 2 | blocker (Astra), nitpick (Opus) | Users: after a role change and a failed reload, the old role cannot be set again | The role is updated at once; test. Rejected part: lock the select during the call; the page shows the stored role after each answer |
| 3 | blocker (Astra) | Rename A to B plus a new A: a half-way save can store two rows with the name A | Renames go first; a swap of names is refused; tests |
| 4 | should-fix (Astra) | An OK answer without a list of keys counts as an empty list | It is a failed load, also in Settings; test |
| 5 | should-fix (Astra) | A renamed API key with an old empty key does not block | It blocks; test |
| 6 | should-fix (Astra), nitpick (Opus) | Environments: a space at the end locks the two controls | Same rule as the rows; test |
| 7 | should-fix (Astra) | The buttons of a delete dialog with many long names can be out of view | The text scrolls; test |
| 8 | should-fix (Astra), nitpick (Opus) | The Users mock accepts wrong methods and roles, and counts admins differently | Corrected. Rejected part: rules for the username and the identity of the user; the client only shows the message of the server, and all tests sign in as anna |
| 9 | should-fix (Astra) | A configuration with no name has no visible link | "(no name)"; test |
| 10 | should-fix (Opus), nitpick (Astra) | Settings: Discard keeps the error of a failed save | Cleared; test |
| 11 | nitpick (Opus) | The delete dialog does not say that the usages are not known | It says so; test |
| 12 | nitpick (Opus) | Lists: only one of two load errors shows | Both show; test |

- Second review by Astra, of the fixes (af70ea9): 1 blocker, 3 should-fix, all accepted. Blocker: an old answer of a reload could replace a newer one on Users; now the answer of an older load is dropped, on all eight pages (unit test). Should-fix: names with accents in two forms compare as equal; an empty 200/204 answer and a `keys` that is not a list are failed loads; a name of only spaces shows "(no name)".
- Third review by Astra, of af70ea9..c0d09b6: 1 blocker, 2 should-fix, 1 nitpick, all accepted. Blocker: a reload that ends during a role change replaced the row, so the page could show the old role; now the row is updated by its id (test). Should-fix: the Greek sigma compares as on the server (test); an empty answer for the applications or environments of a list shows as an error (test). Nitpick: the mock compares names as the client does. No further AI review of these small fixes.
- DARK-67 (PR #241, not merged) makes the server refuse an empty or taken name. The page works with the server before and after it: deletes first, then a row that gives up a name before the row that takes it, so a chain A to B, B to C saves in one go. A swap (A to B, B to A) is not sent; the bar says what to do. This was the simpler choice. The message of the server shows in the bar. The mock has the 400 and the 409, with a switch for the old server; tests for the chain (both servers) and for a refusal.
- Final local proof on the PR head: `npm run check` 0 errors, `npm test` 170 passed, `npm run build` OK, `npm run test:e2e` 192 passed (116 old + 76 new). The TeamCity build number is in the PR.
- Main session, 2026-12-29: read the code of PR 240 at 2977492, no findings. The proof spec ran again: all passed.
- Human review of the PR (shared step 4) and test order, 2026-12-29. Question: "What do I do with PR 240 (DARK-66)?" Paw: "Approve, deploy to test. I deploy client 0.1.0.130 to Test02 and check the pages. No prod and no merge".
- Deploy to test (shared step 5), Test02, 2026-12-29: client 0.1.0.130 (ServerTasks-486142), Success. Before: 0.1.0.126. The Admin API there is 0.1.0.124, with DARK-67.
- AI test (shared step 6), test site, 2026-12-29: pass.
  - All eight pages load with no error, with the bar and its buttons. The bar stays at the top at the end of the Configurations (93 rows) and Applications (47 rows) lists. No page scrolls sideways at the window size used (1617 px).
  - Applications, from the end of the page: "Add application" puts the row at the top, "New", with the cursor in the name field (typed with no click). A duplicate name blocks the save. Two new rows gave two POSTs, and the rows went to their alphabetical place.
  - With the real DARK-67 server: a chain of renames is saved in one go; a swap is not sent, with the message; a 409 of the server shows in the bar and the row stays unsaved.
  - Delete asks first and names the rows. The temporary rows (two applications, one environment) are deleted again: 47 and 11 rows, as before.
  - Usages: one graph request per page load and none after a save. The list of 86 configurations scrolls in its dialog.
  - API keys and Settings: change, status, Save and Discard work. Nothing was saved there, as planned.
  - Configurations: search in the URL, Reset filters and "Run tests" work. The Admin API log has no errors.
  - Not checked on the test site: light mode only by its background color, a narrow window, and writes on Users and Access tokens. The e2e tests cover them.
- Human test (shared step 7) and prod order (step 8), 2026-12-29. Question: "What is the result of your test of the new pages on the test site?" Paw: "Passed, to prod. I deploy client 0.1.0.130 to prod, check read only, then ask about the merge". The merge comes after the human verification.
- Deploy to prod (shared step 10), 2026-12-29: client 0.1.0.130 (ServerTasks-486143), Success. Before (rollback): 0.1.0.126. The Admin API there is 0.1.0.124, with DARK-67.
- AI verification (shared step 11), prod, read only, 2026-12-29: pass. The check blocked every write call in its tab.
  - All eight pages load with no error: 75 configurations, 6 secrets, 41 applications, 1 environment, 8 API keys, 11 users. The bar stays at the top at the end of the lists. No page scrolls sideways.
  - Applications, from the end of the list: a new row shows at the top with the cursor in the name field, Save is off without a name, and Discard removes the row. Nothing was saved.
  - The Admin API log has no errors today.
- Human verification in prod (shared step 12) and the merge order (step 13), 2026-12-29. Question: "Does prod pass your check, so that I can merge PR 240?" Paw: "Approve and merge. I update the branch with main, test, build, close the docket, merge and clean up".
- `main` (cb233f7, DARK-67) merged into the branch with no conflict. The tests and the build run again on the closing commit; their result is in the Jira issue.
- Closed 2026-12-29. PR 240.

## Questions
