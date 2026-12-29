# Visible List Errors

## Status
blocked  <!-- todo | in progress | blocked | done -->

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

Workflow feedback:
- Local test run: `dotnet test --filter` drops the test case with a control character in its name (`Create_NameWithHashQuoteOrControlCharacter_Refused`), with no message. Proposed change: say this in `CLAUDE.md`, *Testing*.

## Questions
- Shared step 5: may the agent deploy build #122 of the Admin Api to the test environment? No merge and no prod before a separate order.
