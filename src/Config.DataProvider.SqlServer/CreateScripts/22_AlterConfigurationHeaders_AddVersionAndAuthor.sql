-- Idempotent: safe on fresh databases (where 03_ConfigurationHeaders.sql already created the
-- columns) and on existing databases being upgraded.
IF COL_LENGTH('dbo.ConfigurationHeaders', 'Version') IS NULL
    ALTER TABLE [dbo].[ConfigurationHeaders] ADD [Version] INT NOT NULL
        CONSTRAINT [DF_ConfigurationHeaders_Version] DEFAULT 0;

IF COL_LENGTH('dbo.ConfigurationHeaders', 'UpdatedBy') IS NULL
    ALTER TABLE [dbo].[ConfigurationHeaders] ADD [UpdatedBy] NVARCHAR(100) NULL;

IF COL_LENGTH('dbo.ConfigurationHeaders', 'UpdatedByToken') IS NULL
    ALTER TABLE [dbo].[ConfigurationHeaders] ADD [UpdatedByToken] NVARCHAR(50) NULL;

IF COL_LENGTH('dbo.ConfigurationHeaders', 'ChangeNote') IS NULL
    ALTER TABLE [dbo].[ConfigurationHeaders] ADD [ChangeNote] NVARCHAR(200) NULL;
