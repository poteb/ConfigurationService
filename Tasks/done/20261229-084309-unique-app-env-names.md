# Unique App Env Names

## Status
done  <!-- todo | in progress | blocked | done -->

## Grade
Minor

## Task
Jira DARK-67 (https://fragt.atlassian.net/browse/DARK-67), related to DARK-66
The Admin API refuses an empty or duplicate name of an application or environment.

- `POST Applications` and `POST Environments` give a 4xx answer with a message that the page can show.
- The name is compared trimmed and without regard to case.
- The check is safe when two users save at the same time.
- An old duplicate does not block a save of another row.
- No change to the client pages (DARK-66 redesigns them).

## Proof
Approved by Paw, 2026-12-29:
- Local: `dotnet test src/Config.UnitTests/Config.UnitTests.csproj` is green, with new tests that send an empty name over HTTP (400) and a duplicate name with other case and spaces (409).
- Test environment: the same POST calls give 400 and 409, and the list is unchanged.
- Prod: read only. The duplicate query gives no new rows.

## Notes
- Decisions by Paw, 2026-12-29: no unique index (the check runs inside the exclusive write lock); a save of an old duplicate with its name not changed is accepted.
- Reviewers (Paw's standing rule: Opus replaces Fable, Astra replaces Sol): plan review by Opus; PR review by the line below.
- Reviewers: Opus, Astra
- Reviewer check, 2026-12-29: Codex CLI is signed in with ChatGPT, newest Astra id `gpt-6.3-astra`. The session does not run in T3 Code.
- Duplicate query (read only, tested on LocalDB): given to Paw, who runs it in test and prod.

- Baseline for the prod proof, 2026-12-29: Paw ran the query. Paw's words: "I ran the query, there are no duplicates."
- AI plan review by Opus, 2026-12-29: 8 findings, all accepted (table in the plan).
- Hand-over to DARK-66: its page sends only changed rows with deletes first, which fits this rule.

```sql
-- DARK-67: applications and environments with an empty or duplicate name.
-- Read only. Names are compared trimmed and without regard to case.
-- No rows = no problem. Run it in the ConfigurationService database of test and of prod.
WITH AllNames AS (
    SELECT N'Application' AS [Kind], a.[Id], a.[Name],
           (SELECT COUNT(*) FROM [dbo].[ConfigurationApplications] ca WHERE ca.[ApplicationId] = a.[Id]) AS [Sections],
           (SELECT COUNT(*) FROM [dbo].[SecretApplications] sa WHERE sa.[ApplicationId] = a.[Id]) AS [Secrets]
    FROM [dbo].[Applications] a
    UNION ALL
    SELECT N'Environment', e.[Id], e.[Name],
           (SELECT COUNT(*) FROM [dbo].[ConfigurationEnvironments] ce WHERE ce.[EnvironmentId] = e.[Id]),
           (SELECT COUNT(*) FROM [dbo].[SecretEnvironments] se WHERE se.[EnvironmentId] = e.[Id])
    FROM [dbo].[Environments] e
), Normalized AS (
    SELECT *, LTRIM(RTRIM(REPLACE(REPLACE(REPLACE(REPLACE([Name], NCHAR(9), N' '), NCHAR(10), N' '), NCHAR(13), N' '), NCHAR(160), N' ')))
              COLLATE Latin1_General_100_CI_AS AS [CompareName]
    FROM AllNames
), Counted AS (
    SELECT *, COUNT(*) OVER (PARTITION BY [Kind], [CompareName]) AS [SameName]
    FROM Normalized
)
SELECT CASE WHEN [CompareName] = N'' THEN N'Empty name' ELSE N'Duplicate name' END AS [Problem],
       [Kind], [Id], N'[' + [Name] + N']' AS [Name], [SameName], [Sections], [Secrets]
FROM Counted
WHERE [SameName] > 1 OR [CompareName] = N''
ORDER BY [Kind], [CompareName], [Id];
```
- Human plan review: Paw approved the plan, 2026-12-29 ("Approve the plan").
- Proof before the PR (local), 2026-12-29: passed. The full unit test suite is green (1003 tests), with the new HTTP tests for 400 and 409 in `Mcp/EntityNameEndpointTests.cs`.
- Parallel check on LocalDB (SQL Server, real `sp_getapplock`), 2026-12-29: 20 parallel saves of one name in other case and spaces: 1 stored, 19 refused as taken, for applications and environments.
- PR: https://github.com/poteb/ConfigurationService/pull/241. TeamCity Build Admin Api (pote) 110808 on ec99aba: green.
- AI review of the PR, 2026-12-29, input SHA ec99aba:
  - Opus: 1 nitpick (doc comment "stored trimmed" is not true for an unchanged name). Fixed.
  - Astra: 1 blocker (a name of white space between ignored characters, U+200B, passes the empty check). Fixed, with tests over HTTP.
  - Astra: 1 nitpick (the HTTP test must compare the exact body). Fixed.
  - Astra: should-fix, rejected: a strict read in the File provider. One damaged file would then block every save; this provider is legacy, and the plan accepts that its check is not safe.
  - Astra: should-fix, rejected: other normalization in the duplicate query. An inner tab can only give a row too many, and the baseline has no rows. The proof compares the same query before and after the deploy.
- After the fixes (e6256fa): 1006 unit tests green, TeamCity Build Admin Api (pote) 110810 green, Astra check of the fix diff: no findings.
- Human review of the PR (shared step 4): approved by Paw, 2026-12-29 ("Approve the PR").
- Deploy to test (shared step 5), 2026-12-29. Paw: "Deploy to Test02". Admin API 0.1.0.124 (TeamCity 110810, e6256fa) to Test02, task ServerTasks-486140: Success. Before: 0.1.0.122.
- AI test (shared step 6) on Test02, 2026-12-29: proof passed. Done with the real page (https://swiist04:44323) in Paw's login, one new row for each case:
  - Applications: 47 unchanged rows 200; empty name 400 "The name must not be empty."; " wEBfRAGT " 409 `An application named "WebFragt" already exists.`; the same 47 names after a reload.
  - Environments: 11 unchanged rows 200; empty name 400; " tEST02 " 409 `An environment named "Test02" already exists.`; the same 11 rows, groups and "Agents may write" values after a reload.
  - Side effect: the page of today posts every row, so each save wrote audit rows for the unchanged rows, with Paw as the user.
- Human test (shared step 7): passed. Paw, 2026-12-29: "It passes".
- Correction, 2026-12-29: the earlier test totals (1003, 1006) came from three filtered runs, which drop one test (see CLAUDE.md, PR 239). The full run without a filter is green: 1007 tests.
- Prod order (shared step 8), 2026-12-29. Asked: deploy Admin API 0.1.0.124 to Production, and merge PR 241 after the verification. Paw: "Deploy, merge after". The agent merges.
- Deploy to prod (shared step 10), 2026-12-29 10:17: 0.1.0.124 to Production (swiisp02), task ServerTasks-486141: Success. Before: 0.1.0.122.
- AI verification (shared step 11), read only: `GET /Applications` and `/Environments` give 401 without a login (correct), the client page gives 200. The log has no error since the deploy, only the known start warnings. The duplicate query in prod is run by Paw at step 12.
- Human verification (shared step 12), 2026-12-29. Asked: the duplicate query in the prod database, a look at the pages, and the merge. Paw: "It passes, merge".
- Before the merge: `origin/main` (f0119f2) merged into the branch, 1007 unit tests green, the diff read again with no findings. The build of the closing commit is in the Jira issue.

## Questions
