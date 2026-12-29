# Visible List Errors

## Status
done  <!-- todo | in progress | blocked | done -->

## Grade
Minor

## Task
Jira DARK-65 (https://fragt.atlassian.net/browse/DARK-65)
`GetAllConfigurationHeaders` and `GetAllSecretHeaders` hide every error of a header (decryption fault, database timeout, cancel): the header is missing with no log line. Skip a header only when its content cannot be decrypted or parsed, and log a warning with the header id only. Let a cancel, a database error and a file access error go up to the caller. Both providers (SqlServer and File), configurations and secrets.

## Proof
Approved by Paw, 2026-12-29: Unit tests for both lists show: (1) an undecryptable header is skipped, and one warning has its id and no content or exception text; (2) a database error goes up; (3) a cancel goes up. The new tests fail on the old code, and the full `dotnet test` run passes locally. In test and prod: only a read-only check that the list pages load, because the faults cannot be made there safely.

## Notes
- Found by reading the code during DARK-63 (PR #236); not seen in production. DARK-62 (PR #237) is merged; the branch starts after it.
- Decisions by Paw, 2026-12-29: grade Minor; rule "Only unreadable content", both providers, configurations and secrets.
- Reviewers, permanent decision by Paw: Opus replaces Fable, and Astra replaces Sol. Plan review: Opus. PR reviews: Opus and Astra. Reviewer check 2026-12-29: the Codex CLI is signed in with ChatGPT, newest Astra id `gpt-6.3-astra`.
- AI plan review (Opus, on af33953): 0 blockers, 2 should-fix, 4 nitpicks, all accepted. The table is in the plan.
- Baseline on 19a1331: 936 unit tests passed. Do not split the run with `--filter`: a filtered run drops the test case with a control character in its name.
- Plan: `docs/plans/2026-12-29-visible-list-errors-plan.md`. Branch: `DARK-65-visible-list-errors` from 19a1331.
- Human plan review, 2026-12-29. Question: "Do you approve the DARK-65 plan?" (the question named the `.txt` rule as added scope). Paw: "Approve", which includes the TeamCity build for the branch.
- Proof, local, on the old loops: all 16 new tests failed, and the changed `GetLiveHeaderIds_AreTheFileNames` too, each for the expected reason (no warning, nothing thrown, or a stray file read).
- Proof, local, with the fix: 952 passed, 0 failed (936 + 16 new). `dotnet build src/Config.sln`: 0 errors.
- PR: https://github.com/poteb/ConfigurationService/pull/238. TeamCity gate: Build Admin Api #121 green on 5f10e3b. A new build is needed after the fixes below.
- AI PR review (shared step 3) of 5f10e3b, Opus and Astra (`gpt-6.3-astra`): 0 blockers, 2 should-fix, all accepted:

  | Finding | By | Result |
  |---|---|---|
  | should-fix: `h1.old.txt` (also `h1..txt`, `.txt`) gives an id that the file handler reads as another file, so the list can fail permanently | Opus, Astra | Fixed: only ids with no dot. The tests failed before the fix |
  | should-fix: the warning tests would pass with exception text in the message | Astra | Fixed: the tests compare the exact message |

- After the fixes: full run 952 passed, 0 failed.
- TeamCity gate: Build Admin Api #122 green on 24878be, the last commit with code.
- Human PR review (shared step 4), 2026-12-29. Question: "Do you approve PR 238 (DARK-65)?" Paw: "Approve".
- Deploy to test (shared step 5), Test02, 2026-12-29. Paw: "Deploy to Test02". Admin API 0.1.0.122 (ServerTasks-486137), Success. For a rollback: 0.1.0.120. The web client did not change.
- AI test (shared step 6), Test02, 2026-12-29, read only:
  - Pass: the configuration list loads over MCP (it reads all headers before the filter), encrypted headers included. The log has no error and no skip warning, so all configurations on test can be decrypted.
  - Not done: the secret list. MCP has no call that uses `GetAllSecretHeaders`, and the admin site needs a sign-in.
  - Not possible there (see `## Proof`): the database error, the cancel and the undecryptable header. Unit tests cover them.
- Human test (shared step 7), Test02, 2026-12-29. Question: "Do the secrets and configurations pages load for you on Test02?" Paw: "Both load". The log after that has no error and no skip warning.
- Prod order (shared step 8), 2026-12-29. Paw: "Deploy to Production", and for the merge "After prod check, you" (the agent merges after the human verification).
- Deploy to prod (shared step 10), 2026-12-29: Admin API 0.1.0.122 (ServerTasks-486138), Success. For a rollback: 0.1.0.120.
- AI verification (shared step 11), prod, 2026-12-29, read only: the API starts and answers (401 without a sign-in, as expected), and the log has no new error. Not done: the two list pages, because they need a sign-in.
- Found, not part of this docket: section c46f5d0b-46f6-4411-9b04-439eeeceb823 of configuration cc90e62c-ecb9-426c-806e-a6693a4aa86b in prod is not valid JSON (warning of DARK-62 in the log, before this deploy).
- Human verification (shared step 12) and merge order, 2026-12-29. Question: "Do both list pages load in prod, so that I can merge PR 238?" Paw: "Both load, merge". The prod log after that has no error and no skip warning. The main session read the final diff: no findings. Only this docket changed after build #122.

Workflow feedback:
- Local test run: `dotnet test --filter` drops the test case with a control character in its name (`Create_NameWithHashQuoteOrControlCharacter_Refused`), with no message. Proposed change: say this in `CLAUDE.md`, *Testing*.

## Questions
