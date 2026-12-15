# History time offset — plan

Date: 2026-12-15
Jira: DARK-55 (Minor, light mode). Branch: `DARK-55-history-time-offset` (from `origin/main`).
Docket: `Tasks/20261214-112729-history-time-offset.md`.

## Short spec

### Goal

`ConfigurationHeaderHistory.CreatedUtc` (the Version history "Replaced at" time) is correct UTC for
the rows that `Config.SqlMigration` wrote, and the tool does not make the error again.

### Cause

| Migrated row | What the tool stored | Error |
|---|---|---|
| File name has a time (`{id}_{yyyyMMddHHmmss}`) | Danish local time, read as UTC | 1 h (winter) or 2 h (summer) too late |
| File name has a GUID (before 2022-12-11) | The time of the migration run | Years too late; the row is also in the wrong place in the list |

### The rule

**Which rows are migrated.** The snapshot text tells who wrote it. The file provider stored the
header's `CreatedUtc` as the client sent it, with `Z`. The SQL provider reads it from SQL Server
(`DateTimeKind.Unspecified`) and writes it without `Z`. So: a UTC suffix in `$.CreatedUtc` of
`Content` = migrated. No id block, no run time and no parameter is necessary, so the same script works
on test and prod. A migrated row without the suffix would stay as it is (the safe direction).

**The correct time.** The client set the header's `CreatedUtc` to "now" at each save. So the
**header** `CreatedUtc` of the next state of the same header is the time when this state was
replaced. "Next" = the smallest header `CreatedUtc` later than the row's own, in the history rows and
the current `ConfigurationHeaders` row.

1. *Time row*: convert Danish time to UTC. Change the row only when the result is within 5 minutes
   of the next state's time (the browser clock can differ from the server clock).
2. *Already correct*: the stored value is within 5 minutes of the next state's time. No change.
3. *GUID row*: not 1 or 2, and the value has a fraction of a second (or is within 60 s of such a
   row: about 1 of 300 run times falls on a whole second). It gets the next state's time.
4. *No safe value*: no match, or (GUID row) two states of the header have the same time. No change;
   the script lists the row.

**Guard for a second run.** Rule 1 is the guard: a corrected row agrees with the next state, so a
second conversion would be 1-2 h wrong and cannot match. No marker column or table is necessary.
Rows that the corrected tool writes are safe for the same reason.

**Change from the grill decision.** The grill said "the next state's *section* `CreatedUtc`". The
data shows that this is not reliable: older saves kept the old section time. The *header* time is
the correct source.

### Evidence (local file store and local migrated database, read only)

| Check | Result |
|---|---|
| Files: time name / GUID name / current | 81 / 21 / 34; all 136 states have `Z` |
| Migrated rows in the local database | 102 (81 + 21). All have `Z`. The 2 rows from the SQL provider have none |
| Header rule on the time rows: next header time minus converted name time | 81 of 81 match: -0.03 s to +0.93 s (the name has whole seconds). 36 winter, 45 summer |
| Section rule on the same rows (within 5 s) | 23 of 81 match. On GUID rows: 0 of 21 |
| Header rule on GUID rows, against an independent clock (modification time of the next file; a move keeps it) | 18 of 21 match within 0.1 s. For 3 rows (one header) the files were written again later, so this clock says nothing |
| Prototype on a scratch copy of the times | Run 1: 36 rows -60 min, 45 rows -120 min, 21 GUID rows, 2 rows unchanged. Run 2: 0 rows |
| Prototype edge cases | Whole-second GUID row, whole-second SQL-provider row, `+02:00` text, equal times, missing next state, text that is not JSON, ambiguous autumn hour, empty tables: each as the rule says |

Not checked: the test and prod databases (no access to the raw rows). The preview (`@Apply = 0`)
shows the counts there before a change. One case of rule 4 is known from the code: the state before a
soft delete (`_deleted` in the file name) of a header that was made again with the same id. Its next
state has the time of the restore, so the row does not match and is listed (0 locally). A missing history file between a GUID row and the next known
state cannot be found from the database: that row would get a later time than the real one, but
still a better one than the run time.

### Scope

In: `24_FixMigratedHistoryTimes.sql`; the time rule in `Config.SqlMigration` with unit tests; README
and CLAUDE.md lines about the script.

Out: the section History time (DARK-53), server-written change notes (DARK-54), the WebClient date
formatter, the file provider's file names, the order of `GetConfigurationHistory`.

### Acceptance criteria

1. On a database with migrated rows, the script changes time rows by exactly -1 h or -2 h, gives GUID
   rows the derived time, changes no other row, and lists the migrated rows with no safe value.
2. A second run changes 0 rows. On an empty database the script runs with no error.
3. The script prints the old and the new value of each changed row (the undo data).
4. `Config.SqlMigration` stores UTC for time names and the derived time for GUID names. With no safe
   value for a GUID name it stores the run time, as today, and prints a warning.
5. `dotnet build src/Config.sln`, a build of `Config.SqlMigration.csproj`, and
   `dotnet test src/Config.UnitTests/Config.UnitTests.csproj` are green.
6. **Proof** (proposed; waits for Paw), run by the AI only:
   - (1) Before/after SELECT: each migrated row with a time in its file name moves by exactly -1 h or
     -2 h, GUID rows get the derived time, other rows do not change, and a second run changes 0 rows.
   - (2) In the Admin WebClient, the Version history and the section History show the same time (at most
     1 second apart: the file name has no milliseconds) for one migrated change, one in summer and one
     in winter.
   - Where: (1) and (2) local, on a scratch copy of the local database. Test and prod: Paw runs the
     script by hand and gives the printed results to the AI for (1); the AI does (2) read only. Choose
     changes where the save also wrote the section time (23 of 81 locally); for the others, the old
     section time is DARK-53.

## Files

Create:
- `src/Config.DataProvider.SqlServer/CreateScripts/24_FixMigratedHistoryTimes.sql`
- `src/Config.SqlMigration/HistoryTimes.cs`
- `src/Config.UnitTests/SqlMigration/HistoryTimesTests.cs`

Change:
- `src/Config.SqlMigration/Program.cs` (history part and header comment only)
- `src/Config.UnitTests/Config.UnitTests.csproj` (link `HistoryTimes.cs`: `Config.SqlMigration` is not in
  the solution, and a reference would bring a second `Program` class)
- `README.md` (upgrade section), `CLAUDE.md` (CreateScripts line)

## Steps

Each step ends with a green build and tests and one commit (`DARK-55: …`).

### Step 1 — the script

Add the script below, with a header comment: what, why, how to preview, how to undo (`UPDATE` from the
saved result 2), and "safe to run again". Test on a scratch database `DARK55_Scratch` on the local
SQL Server: the copy of the local history, then the edge cases of the evidence table. Done: the
results are equal to the evidence table, run 2 changes 0 rows, and the scratch database is dropped.

```sql
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Apply BIT = 1;                -- 0 = preview: same output, no change
DECLARE @ToleranceSeconds INT = 300;   -- the state time is from the browser clock; must stay far below 3600

DROP TABLE IF EXISTS #States;
DROP TABLE IF EXISTS #Migrated;

BEGIN TRANSACTION;

-- The same lock as a configuration save: no save can come between the read and the update.
DECLARE @rc INT;
EXEC @rc = sp_getapplock @Resource = N'ConfigService.ConfigurationWrite', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;
IF @rc < 0 THROW 50055, 'Could not take the configuration write lock. Nothing was changed. Run the script again.', 1;

-- Every known state of every header with its own time (header CreatedUtc = the time of the save that made the state).
SELECT h.[Id] AS [HistoryId], h.[HeaderId], h.[CreatedUtc] AS [OldUtc],
       CASE WHEN j.[Raw] LIKE '%Z' OR j.[Raw] LIKE '%[+-][0-9][0-9]:[0-9][0-9]' THEN 1 ELSE 0 END AS [IsMigrated],
       CAST(SWITCHOFFSET(TRY_CONVERT(DATETIMEOFFSET(7), j.[Raw]), '+00:00') AS DATETIME2(7)) AS [StateUtc]
INTO #States
FROM [dbo].[ConfigurationHeaderHistory] h
CROSS APPLY (SELECT CASE WHEN ISJSON(h.[Content]) = 1 THEN JSON_VALUE(h.[Content], '$.CreatedUtc') END AS [Raw]) j
UNION ALL
SELECT NULL, [Id], NULL, 0, [CreatedUtc] FROM [dbo].[ConfigurationHeaders];

SELECT s.[HistoryId], s.[HeaderId], s.[OldUtc], s.[StateUtc],
       (SELECT MIN(o.[StateUtc]) FROM #States o WHERE o.[HeaderId] = s.[HeaderId] AND o.[StateUtc] > s.[StateUtc]) AS [NextUtc],
       (SELECT COUNT(*) FROM #States o WHERE o.[HeaderId] = s.[HeaderId] AND o.[StateUtc] = s.[StateUtc]) AS [SameTime],
       CAST(s.[OldUtc] AT TIME ZONE 'Romance Standard Time' AT TIME ZONE 'UTC' AS DATETIME2(7)) AS [ConvertedUtc],
       CAST(NULL AS DATETIME2(7)) AS [NewUtc],
       CAST(NULL AS VARCHAR(20)) AS [Rule]
INTO #Migrated
FROM #States s
WHERE s.[IsMigrated] = 1;

-- 1. A time in the file name, stored as UTC but Danish time.
UPDATE #Migrated SET [Rule] = 'time', [NewUtc] = [ConvertedUtc]
WHERE ABS(DATEDIFF_BIG(MILLISECOND, [NextUtc], [ConvertedUtc])) <= @ToleranceSeconds * 1000;

-- 2. Already correct (an earlier run, or the corrected Config.SqlMigration).
UPDATE #Migrated SET [Rule] = 'correct'
WHERE [Rule] IS NULL AND ABS(DATEDIFF_BIG(MILLISECOND, [NextUtc], [OldUtc])) <= @ToleranceSeconds * 1000;

-- 3. A GUID in the file name: the stored value is the time of the migration run.
UPDATE #Migrated SET [Rule] = 'guid' WHERE [Rule] IS NULL AND DATEPART(NANOSECOND, [OldUtc]) <> 0;
UPDATE m SET [Rule] = 'guid' FROM #Migrated m
WHERE m.[Rule] IS NULL
  AND EXISTS (SELECT 1 FROM #Migrated g WHERE g.[Rule] = 'guid' AND ABS(DATEDIFF_BIG(SECOND, g.[OldUtc], m.[OldUtc])) <= 60);
UPDATE #Migrated SET [NewUtc] = [NextUtc] WHERE [Rule] = 'guid' AND [SameTime] = 1 AND [NextUtc] < [OldUtc];

IF @Apply = 1
    UPDATE h SET [CreatedUtc] = m.[NewUtc]
    FROM [dbo].[ConfigurationHeaderHistory] h
    INNER JOIN #Migrated m ON m.[HistoryId] = h.[Id]
    WHERE m.[NewUtc] IS NOT NULL;

COMMIT TRANSACTION;

-- Result 1: summary.
SELECT CASE WHEN [NewUtc] IS NOT NULL THEN 'changed: ' + [Rule] WHEN [Rule] = 'correct' THEN 'no change: already correct' ELSE 'NOT CORRECTED: no safe value' END AS [Result],
       COUNT(*) AS [Rows], MIN(DATEDIFF_BIG(MINUTE, [NewUtc], [OldUtc])) AS [MinShiftMinutes], MAX(DATEDIFF_BIG(MINUTE, [NewUtc], [OldUtc])) AS [MaxShiftMinutes]
FROM #Migrated
GROUP BY CASE WHEN [NewUtc] IS NOT NULL THEN 'changed: ' + [Rule] WHEN [Rule] = 'correct' THEN 'no change: already correct' ELSE 'NOT CORRECTED: no safe value' END
ORDER BY [Result];
-- Result 2: changed rows with the old value (keep this result: it is the undo data).
SELECT [HistoryId], [HeaderId], [Rule], [OldUtc], [NewUtc] FROM #Migrated WHERE [NewUtc] IS NOT NULL ORDER BY [HistoryId];
-- Result 3: migrated rows without a safe value.
SELECT [HistoryId], [HeaderId], [Rule], [OldUtc], [StateUtc], [NextUtc], [SameTime] FROM #Migrated WHERE [NewUtc] IS NULL AND ISNULL([Rule], '') <> 'correct' ORDER BY [HistoryId];

DROP TABLE #Migrated;
DROP TABLE #States;
```

Notes on the script:
- It takes the same application lock as a configuration save, so no save can come between the read
  and the update.
- `AT TIME ZONE` needs SQL Server 2016, and the JSON functions need compatibility level 130. With an
  older level the script stops with an error and changes nothing.
- In the repeated autumn hour, `AT TIME ZONE` takes summer time. A row from the second pass does not
  match and is listed.

### Step 2 — the migration tool (TDD)

`HistoryTimes` (pure, no I/O) makes the complete decision for one header, with the tests first:

```csharp
public static class HistoryTimes
{
    /// The replaced time (UTC) of each history file of one header, in the order of the input.
    /// null = no safe value. currentStateUtc: the header CreatedUtc of the current file.
    public static IReadOnlyList<DateTime?> ReplacedTimes(
        IReadOnlyList<(string FileName, DateTime StateUtc)> history, DateTime currentStateUtc);
}
```

- Time name: Danish time to UTC. In the repeated autumn hour it takes the offset that is nearest to
  the next state's time, or standard time when there is no next state.
- GUID name: the smallest state time later than its own; null when there is none or when two states
  have its time.

Tests: winter name (-1 h), summer name (-2 h), `_deleted` name, GUID name with a GUID, a time and the
current state as the next state, files not in time order, no next state, equal times, both passes of
the repeated hour, and a name in the skipped hour (no exception).

`Program.cs` does only I/O: it reads the files of a header, calls `ReplacedTimes`, inserts the rows, and
for null stores `DateTime.UtcNow` with a warning. Time zone: `Romance Standard Time` (Copenhagen; the
same name as in the script, and it is always present on the Windows build agents), with
`GetUtcOffset`, which does not throw for a skipped hour. Done: tests green, the tool builds.

### Step 3 — docs

README, after "Upgrading to the MCP version": run `24_FixMigratedHistoryTimes.sql` once on a database
that `Config.SqlMigration` filled; preview first; keep the output. CLAUDE.md: one line for script 24.
`Program.cs` header comment: the script range,
and that a full migration also runs script 24, with no effect on the empty history table. Done: the text agrees with the script.

### Step 4 — local proof, self-review, PR

Scratch database: run CreateScripts 01-23, then copy the rows of the local database with
`INSERT … SELECT`, but not `Users` (no backup file on disk: the rows can hold credentials). Run proof
(1). Then start the Admin API with `SqlServer__ConnectionString` set to the scratch database, and the
WebClient, for proof (2). Sign in with the seeded `guest` user and make a test admin in the scratch
database only. Also run the tool's `--history-only` mode into a second, empty scratch database from a
temporary local edit of the two constants (not committed), and compare: the times must be equal to the
result of the script (time rows exact, GUID rows within 10 ms). Stop the servers, drop both databases,
and write the results to the docket.

## Rollout (Paw runs the script by hand)

1. Test: run with `@Apply = 0`. When result 3 has rows, stop and give the list to the AI; Paw then
   decides: accept these rows as they are, or correct them by hand. Else run with `@Apply = 1`, save the
   output, and run again (0 changed).
2. The AI checks the output and the Admin WebClient on test.
3. Prod: the same steps after the prod order. The script does not depend on a deploy: no application
   code changes.
