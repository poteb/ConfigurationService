# History Time Offset

## Status
in progress  <!-- todo | in progress | blocked | done -->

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
Proposed: run by the AI only (Paw, 2026-12-15: "Only AI check"). (1) Before/after SELECT: each migrated row with a time in its file name moves by exactly -1 h or -2 h, GUID rows get the derived time, other rows do not change, and a second run changes 0 rows. (2) In the Admin WebClient, the Version history and the section History show the same time (to the second) for one migrated change, one in summer and one in winter. Local where it can run, then test, then prod (read only).

## Notes
- Grade Major set by Paw, 2026-12-14. Filed only; do not start before Paw says so.
- Paw gave the go-ahead on 2026-12-15 and lowered the grade to Minor: "Downgrade to minor (it's only history data). Use Fable and Neon."
- Reviewers: Fable, Neon
- Reviewer check 2026-12-15: Neon ready (Copilot CLI, `gemini-4-neon` answered). Fable needs no check.
- Decisions by Paw, 2026-12-15: fix old rows with a SQL data fix (not a read-side correction); repair the GUID rows in the same script.

## Questions
