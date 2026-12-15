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
Proposed: run by the AI only (Paw, 2026-12-15: "Only AI check"). (1) Before/after SELECT: each migrated row with a time in its file name moves by exactly -1 h or -2 h, GUID rows get the derived time, other rows do not change, and a second run changes 0 rows. (2) In the Admin WebClient, the Version history and the section History show the same time (at most 1 second apart: the file name has no milliseconds) for one migrated change, one in summer and one in winter. Local where it can run, then test, then prod (read only).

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

Workflow feedback:
- Grill: the source for the GUID rows (section time) was decided before it was measured, and the data did not support it. Proposal: in the grill, mark a rule about existing data as "to prove" and name the check.
- AI plan review: the plan listed rows that the script cannot correct, but gave no next step for them. Proposal: a plan check "each row or case that is only listed has a route".

## Questions
Step: human review of the plan (light mode step 5). Branch: `DARK-55-history-time-offset`. Document: `docs/plans/2026-12-15-history-time-offset-plan.md`.
1. Do you approve the plan? It includes one change from your grill decision: the GUID rows get the next state's *header* time, not the *section* time.
2. Do you approve the `Proposed:` proof, change it, or confirm `No proof` with a reason? The AI has no access to the test and prod databases. So for part (1) there, you run the script and give the printed output to the AI. The AI does part (2) read only.
