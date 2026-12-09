-- Idempotent: safe on fresh databases (where 02_Environments.sql already created the column)
-- and on existing databases being upgraded.
IF COL_LENGTH('dbo.Environments', 'AgentsMayWrite') IS NULL
    ALTER TABLE [dbo].[Environments] ADD [AgentsMayWrite] BIT NOT NULL
        CONSTRAINT [DF_Environments_AgentsMayWrite] DEFAULT 0;
