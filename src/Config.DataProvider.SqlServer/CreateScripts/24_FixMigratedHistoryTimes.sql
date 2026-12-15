-- DARK-55: correct [ConfigurationHeaderHistory].[CreatedUtc] (the Version history "Replaced at" time) of the
-- rows that an old version of Config.SqlMigration copied from the file provider.
--
-- Run this script by hand, only on a database that Config.SqlMigration filled. Elsewhere it has no effect.
--   1. Run it as it is. The default is a PREVIEW: it changes nothing and shows what it would change.
--      Save result 2: it has the old value of each row that will change (the undo data).
--   2. If the preview lists rows with no safe value (result 3), first decide what to do with them.
--   3. Set @Apply = 1 and run it again. Save result 2 of this run too. A later run does not show these
--      old values again.
-- It is safe to run again: a row that is already correct does not change.
-- To undo: set [CreatedUtc] to [OldUtc] of result 2, by [Id] = [HistoryId].
--
-- The two errors:
--   time: the history file name had Danish local time, and the tool read it as UTC (1 or 2 hours too late).
--   guid: the history file name had a GUID, and the tool stored the time of the migration run.
-- The rule:
--   A row is migrated when the header CreatedUtc in its snapshot has a UTC suffix. The file provider wrote
--   one, the SQL Server provider does not.
--   The header CreatedUtc of a state is the time of the save that made it. So the next state of the same
--   header tells when this state was replaced. A time row changes only when its converted time agrees with
--   the next state; a guid row gets the time of the next state.
-- Result 3 can also have correct rows when the corrected Config.SqlMigration filled the database: a row that
-- does not agree with the next state is listed in both cases.
-- Needs SQL Server 2016 or later and database compatibility level 110 or higher (else: an error, no change).

SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Apply BIT = 0;                -- 0 = preview, no change; 1 = change the rows
DECLARE @ToleranceSeconds INT = 300;   -- the state time is from the browser clock; must stay far below 3600

DECLARE @Changed INT = 0;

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
       NULLIF(CAST(SWITCHOFFSET(TRY_CONVERT(DATETIMEOFFSET(7), j.[Raw]), '+00:00') AS DATETIME2(7)), '00010101') AS [StateUtc]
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
BEGIN
    UPDATE h SET [CreatedUtc] = m.[NewUtc]
    FROM [dbo].[ConfigurationHeaderHistory] h
    INNER JOIN #Migrated m ON m.[HistoryId] = h.[Id]
    WHERE m.[NewUtc] IS NOT NULL;
    SET @Changed = @@ROWCOUNT;
END;

COMMIT TRANSACTION;

IF @Apply = 1
    PRINT CONCAT('APPLIED: ', @Changed, ' row(s) changed. Save result 2: it is the undo data.');
ELSE
    PRINT 'PREVIEW: nothing is changed. Set @Apply = 1 to change the rows.';

-- Result 1: summary.
SELECT r.[Result], COUNT(*) AS [Rows],
       MIN(DATEDIFF_BIG(MINUTE, m.[NewUtc], m.[OldUtc])) AS [MinMinutesEarlier],
       MAX(DATEDIFF_BIG(MINUTE, m.[NewUtc], m.[OldUtc])) AS [MaxMinutesEarlier]
FROM #Migrated m
CROSS APPLY (SELECT CASE
        WHEN m.[NewUtc] IS NOT NULL AND @Apply = 1 THEN 'changed: ' + m.[Rule]
        WHEN m.[NewUtc] IS NOT NULL THEN 'PREVIEW, would change: ' + m.[Rule]
        WHEN m.[Rule] = 'correct' THEN 'no change: already correct'
        ELSE 'NOT CORRECTED: no safe value' END AS [Result]) r
GROUP BY r.[Result]
ORDER BY r.[Result];

-- Result 2: the changed rows (preview: the rows that would change), with the old value.
SELECT CASE WHEN @Apply = 1 THEN 'changed' ELSE 'PREVIEW' END AS [Result],
       [HistoryId], [HeaderId], [Rule], [OldUtc], [NewUtc]
FROM #Migrated
WHERE [NewUtc] IS NOT NULL
ORDER BY [HistoryId];

-- Result 3: migrated rows with no safe value. They do not change.
SELECT [HistoryId], [HeaderId], [Rule], [OldUtc], [StateUtc], [NextUtc], [SameTime]
FROM #Migrated
WHERE [NewUtc] IS NULL AND ISNULL([Rule], '') <> 'correct'
ORDER BY [HistoryId];

DROP TABLE #Migrated;
DROP TABLE #States;
