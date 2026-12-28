CREATE TABLE [dbo].[Environments] (
    [Id]   NVARCHAR(36)  NOT NULL,
    [Name] NVARCHAR(200) NOT NULL,
    [AgentsMayWrite] BIT NOT NULL CONSTRAINT [DF_Environments_AgentsMayWrite] DEFAULT 0,
    [ColorGroup] NVARCHAR(20) NOT NULL CONSTRAINT [DF_Environments_ColorGroup] DEFAULT N'None',
    CONSTRAINT [PK_Environments] PRIMARY KEY CLUSTERED ([Id])
);
