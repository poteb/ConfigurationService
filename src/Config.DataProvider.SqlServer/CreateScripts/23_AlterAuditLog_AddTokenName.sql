-- Idempotent: safe on fresh databases (where 13_AuditLog.sql already created the column)
-- and on existing databases being upgraded.
IF COL_LENGTH('dbo.AuditLog', 'TokenName') IS NULL
    ALTER TABLE [dbo].[AuditLog] ADD [TokenName] NVARCHAR(50) NULL;
