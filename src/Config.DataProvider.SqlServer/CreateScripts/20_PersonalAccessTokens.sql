-- Personal access tokens for AI agents (MCP). Idempotent: safe to run twice.
-- TokenHash is the SHA-256 of the token value; the value itself is never stored.
IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'PersonalAccessTokens')
BEGIN
    CREATE TABLE [dbo].[PersonalAccessTokens] (
        [Id]          UNIQUEIDENTIFIER NOT NULL,
        [UserId]      UNIQUEIDENTIFIER NOT NULL,
        [Name]        NVARCHAR(50) COLLATE Latin1_General_100_CI_AS NOT NULL,
        [TokenHash]   BINARY(32)    NOT NULL,
        [Scope]       NVARCHAR(20)  NOT NULL,
        [CreatedUtc]  DATETIME2(7)  NOT NULL CONSTRAINT [DF_PersonalAccessTokens_CreatedUtc] DEFAULT GETUTCDATE(),
        [ExpiresUtc]  DATETIME2(7)  NOT NULL,
        [LastUsedUtc] DATETIME2(7)  NULL,
        CONSTRAINT [PK_PersonalAccessTokens] PRIMARY KEY CLUSTERED ([Id]),
        CONSTRAINT [FK_PersonalAccessTokens_Users] FOREIGN KEY ([UserId]) REFERENCES [dbo].[Users]([Id]) ON DELETE CASCADE,
        CONSTRAINT [CK_PersonalAccessTokens_Scope] CHECK ([Scope] IN (N'read', N'read+write'))
    );

    CREATE INDEX [IX_PersonalAccessTokens_UserId] ON [dbo].[PersonalAccessTokens]([UserId]);
    -- Token names are unique per user (case-insensitive via column collation).
    CREATE UNIQUE INDEX [UX_PersonalAccessTokens_UserId_Name] ON [dbo].[PersonalAccessTokens]([UserId], [Name]);
    CREATE UNIQUE INDEX [UX_PersonalAccessTokens_TokenHash] ON [dbo].[PersonalAccessTokens]([TokenHash]);
    CREATE INDEX [IX_PersonalAccessTokens_ExpiresUtc] ON [dbo].[PersonalAccessTokens]([ExpiresUtc]);
END
