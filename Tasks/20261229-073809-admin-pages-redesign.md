# Admin Pages Redesign

## Status
blocked  <!-- todo | in progress | blocked | done -->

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

## Questions
Step: human plan review (df-feature, light mode, step 5). Branch: `DARK-66-admin-pages-redesign`.
Plan: `docs/plans/2026-12-29-admin-pages-redesign-plan.md`. Preview: `docs/plans/2026-12-29-admin-pages-redesign-preview.html`.
Do you approve the plan and the look in the preview? The plan has 8 decisions, each with a recommendation ("Decisions for Paw"). Name the numbers that you want to change.
