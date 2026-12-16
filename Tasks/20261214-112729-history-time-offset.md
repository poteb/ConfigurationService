# History Time Offset

## Status
blocked  <!-- todo | in progress | blocked | done -->

## Grade
Minor

## Task
Jira DARK-55 (https://fragt.atlassian.net/browse/DARK-55)
On old history rows, the Admin WebClient shows two different times for the same change: the Version history "before / Replaced at" time is 2 hours later than the section History time. Example on Test02: section History `11:54:39.626Z`, Version history `13:54:39.000Z`. Production shows the same.

- Cause (found 2026-12-15): the file provider named history files with local time (`DateTime.Now`), and `Config.SqlMigration` parsed that name as UTC into `ConfigurationHeaderHistory.CreatedUtc`. Migrated rows are 1 h (winter) or 2 h (summer) too late. The section time is correct.
- Second defect: history files from before 2022-12-11 have a GUID in the name. The migration gave these rows the time of the migration run.
- Goal: a numbered SQL data-fix script in `CreateScripts/` (run by hand on test and prod) corrects both kinds of migrated rows, and `Config.SqlMigration` no longer makes the error.
- Related: DARK-52 (saved time), DARK-53 (saved time in section History, same panel), DARK-50, DARK-51.
- Found during the DARK-50/51/52 release checks on Test02 and Production, 2026-12-14.

## Proof
Approved by Paw, 2026-12-15: run by the AI only (Paw, 2026-12-15: "Only AI check"). (1) Before/after SELECT: each migrated row with a time in its file name moves by exactly -1 h or -2 h, GUID rows get the derived time, other rows do not change, and a second run changes 0 rows. (2) In the Admin WebClient, the Version history and the section History show the same time (at most 1 second apart: the file name has no milliseconds) for one migrated change, one in summer and one in winter. Local where it can run, then test, then prod (read only).

## Notes
- Grade Major set by Paw, 2026-12-14. Filed only; do not start before Paw says so.
- Paw gave the go-ahead on 2026-12-15 and lowered the grade to Minor: "Downgrade to minor (it's only history data). Use Fable and Neon."
- Reviewers: Fable, Neon
- Reviewer check 2026-12-15: Neon ready (Copilot CLI, `gemini-4-neon` answered). Fable needs no check.
- Decisions by Paw, 2026-12-15: fix old rows with a SQL data fix (not a read-side correction); repair the GUID rows in the same script.
- Plan: `docs/plans/2026-12-15-history-time-offset-plan.md`. Local evidence: 102 migrated rows (81 time names, 21 GUID names), 2 rows from the SQL provider. A prototype on a scratch copy changed 102 rows in run 1 and 0 rows in run 2. Test and prod data not checked.
- Change from the grill: the GUID rule uses the **header** `CreatedUtc` of the next state, not the section's. Header time: 81 of 81 time rows match (-0.03 s to +0.93 s). Section time: 23 of 81.
- "The section time is correct" (Task) is true only where the save also wrote the section time. Older sections keep an old time; that belongs to DARK-53.
- AI plan review by Fable, 2026-12-15: no blocker, 2 should-fix, 7 nitpicks. All accepted, none rejected: a route for rows with no safe value; the complete decision in `HistoryTimes` with tests, and a run of the tool on a scratch database; the repeated autumn hour; the Copenhagen time zone name; spec text against script; "at most 1 second" in the proof; how the scratch copy and the sign-in work; the header comment of the tool. For the time zone on build agents, the plan uses the Windows name in both places instead of a fallback.
- Answers by Paw, 2026-12-15. Plan: "Approve, preview default" (script 24 has `@Apply BIT = 0`, and the output says when it is a preview). Proof: "Approve" (local, then test, then prod; the AI does all checks; Paw runs the script on test and prod and gives the output; no separate human test). DARK-53: "Nothing".
- Local proof, before the PR, 2026-12-15 (scratch databases on the local SQL Server; dropped after):
  - (1) pass. Preview: 0 rows changed. `@Apply = 1`: 102 rows changed (36 time rows by -1 h, 45 by -2 h, 21 GUID rows to the derived time); the 2 SQL-provider rows did not change. Second run: 0 rows changed.
  - (2) pass. Admin WebClient, one configuration: 5 summer changes (2023-08-22 to 2023-08-28) and 4 winter changes (2022-12-07 to 2023-02-21) show the same time in both panels (-28 ms to +925 ms). 3 of its 12 Version history rows have no section entry at that time.
  - Extra: the corrected `Config.SqlMigration` (`--history-only`) and the script give the same time for 102 of 102 rows (at most 2 ms apart), and the script then changes 0 rows.
  - The local `ConfigurationService` database is unchanged (same checksum before and after).
- Build and tests, 2026-12-15: `Config.sln` and `Config.SqlMigration` build with 0 errors; 876 unit tests pass (13 new).
- Deviation from the plan: `HistoryTimes` takes nullable state times, so that a file that is not readable is still copied, as before.
- PR #228 (https://github.com/poteb/ConfigurationService/pull/228). TeamCity PR gate green on `9050a1b` (Admin Api #106, Admin Client Svelte #102) and, after the review fixes, on `017b252` (#107, #103).
- AI PR review, 2026-12-15, input SHA `9050a1b`. No blocker. All findings accepted, none rejected:
  - Neon (`gemini-4-neon`, Copilot CLI), should-fix: a file without `CreatedUtc` got the time of the run as its state time, because `ConfigurationHeader` has that default. Fixed. The new unit test for Fable's nitpick 4 found the same defect.
  - Fable, 4 nitpicks: (1) save the undo data at the preview: text in the script and the README; (2) result 3 can contain correct rows on a database that the corrected tool filled: text in the script; (3) the stated compatibility level 130 was wrong: level 110 works (tested) and level 100 gives an error with no change (tested), text corrected; (4) `ReadStateUtc` is now in `HistoryTimes`, with 6 tests.
  - Same reason as the Neon finding: a state time of `0001-01-01` now counts as no time, in the tool and in the script.
- After the review fixes, 2026-12-15: local proof (1) and the tool comparison repeated with the same results (102 / 0 rows; 102 of 102 equal); 882 unit tests pass. Proof (2) was not repeated: no change after it touches the result of the script on this data.
- Human review of the PR (shared step 4), 2026-12-16. Paw: "Approve PR". This approves the PR review only. It is not a merge order and not a prod order.
- Shared step 5 (deploy to test): no app deploy is necessary, because the PR changes no application code and no schema. The test step is script 24, which Paw runs by hand on the test database.

Workflow feedback:
- Grill: the source for the GUID rows (section time) was decided before it was measured, and the data did not support it. Proposal: in the grill, mark a rule about existing data as "to prove" and name the check.
- AI plan review: the plan listed rows that the script cannot correct, but gave no next step for them. Proposal: a plan check "each row or case that is only listed has a route".
- Subagent brief: after `TaskStop` on `npm run dev` (Windows), the `vite` child process stayed on port 5071 and had to be stopped by its process id. Proposal: add "check the port after you stop a dev server" to `df-subagent-brief`.
- `df-build-deploy` says no `Co-Authored-By` line in commits, but the harness and the dispatch prompt ask for it. The dispatch prompt was followed. Proposal: one rule in one place.

## Questions
Step: shared steps 5 and 6 (test). Branch: `DARK-55-history-time-offset`. Script: `src/Config.DataProvider.SqlServer/CreateScripts/24_FixMigratedHistoryTimes.sql`.
1. Paw: run script 24 on the test database as it is (preview), and give the AI the output: the messages and results 1-3. Save the output: it is the undo data.
   - Result 3 has rows: stop. Paw decides what to do with these rows before a run with `@Apply = 1`.
   - Result 3 is empty: set `@Apply = 1`, run the script, then run it one more time. The last run must change 0 rows. Give the AI the output of both runs.

After that, the AI checks the output and the two history panels in the Admin WebClient on test (read only).
