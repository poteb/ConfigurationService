-- Idempotent: safe on fresh databases (where 02_Environments.sql already created the column)
-- and on existing databases being upgraded.
IF COL_LENGTH('dbo.Environments', 'ColorGroup') IS NULL
    ALTER TABLE [dbo].[Environments] ADD [ColorGroup] NVARCHAR(20) NOT NULL
        CONSTRAINT [DF_Environments_ColorGroup] DEFAULT N'None';
