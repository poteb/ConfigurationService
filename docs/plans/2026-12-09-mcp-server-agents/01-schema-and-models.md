# Task 01 — Schema and models

Jira DARK-47. Spec: `docs/plans/2026-12-09-mcp-server-agents-design.md`, sections *Database
changes*, *Version and write serialization* (the `Version` column only), *Audit* (the author
columns only), *Rollout switch and rate limit* (rollout order: scripts are additive).
Depends on: nothing. Next: task 02.

## Goal

Add the new table and columns to the SQL Server create scripts, the DbModel classes and the
SQLite test schema, without changing any behavior. After this task the old code still works
against the new schema, and the new schema is ready for tasks 02–04.

## Background

- Scripts live in `src/Config.DataProvider.SqlServer/CreateScripts/`, numbered, run manually in
  order. The last one is `19_AlterAuditLog_AddUsernameAndAction.sql`, an idempotent alter that
  uses `IF COL_LENGTH(...) IS NULL`. Fresh installs run the base scripts (`02_…`, `03_…`,
  `13_…`), so the base scripts get the new columns too, and the alter scripts must be safe on a
  fresh install (no-op) and safe to run twice.
- Existing queries use explicit column lists, so additive columns with defaults or `NULL` do not
  break the running old binary. Spec rollout step 1 relies on this.
- `Users` uses `UNIQUEIDENTIFIER` ids and `Latin1_General_100_CI_AS` collation on name columns
  (see `15_Users.sql`, `18_Sessions.sql`).

## Files

Create:
- `src/Config.DataProvider.SqlServer/CreateScripts/20_PersonalAccessTokens.sql`
- `src/Config.DataProvider.SqlServer/CreateScripts/21_AlterEnvironments_AddAgentsMayWrite.sql`
- `src/Config.DataProvider.SqlServer/CreateScripts/22_AlterConfigurationHeaders_AddVersionAndAuthor.sql`
- `src/Config.DataProvider.SqlServer/CreateScripts/23_AlterAuditLog_AddTokenName.sql`
- `src/Config.DbModel/PersonalAccessToken.cs`
- `src/Config.UnitTests/SqlServer/SchemaTests.cs`

Change:
- `src/Config.DataProvider.SqlServer/CreateScripts/02_Environments.sql`,
  `03_ConfigurationHeaders.sql`, `13_AuditLog.sql` (new columns for fresh installs)
- `src/Config.DbModel/Environment.cs`, `src/Config.DbModel/ConfigurationHeader.cs`
- `src/Config.UnitTests/SqlServer/InMemorySqlConnectionFactory.cs` (SQLite schema)
- the `.csproj` of `Config.DataProvider.SqlServer` if create scripts are listed there (check
  how 15–19 are included; follow the same pattern)

## Steps

1. `20_PersonalAccessTokens.sql` (guarded with `IF NOT EXISTS (SELECT * FROM sys.tables WHERE
   name = 'PersonalAccessTokens')`):
   - `Id UNIQUEIDENTIFIER NOT NULL` PK
   - `UserId UNIQUEIDENTIFIER NOT NULL`, FK → `Users(Id) ON DELETE CASCADE`, index
   - `Name NVARCHAR(50) COLLATE Latin1_General_100_CI_AS NOT NULL`; unique index
     (`UserId`, `Name`)
   - `TokenHash BINARY(32) NOT NULL`, unique index
   - `Scope NVARCHAR(20) NOT NULL`, `CHECK (Scope IN (N'read', N'read+write'))`
   - `CreatedUtc DATETIME2(7) NOT NULL DEFAULT GETUTCDATE()`, `ExpiresUtc DATETIME2(7) NOT NULL`
     (index), `LastUsedUtc DATETIME2(7) NULL`
2. `21_…`: `IF COL_LENGTH('dbo.Environments','AgentsMayWrite') IS NULL ALTER TABLE … ADD
   [AgentsMayWrite] BIT NOT NULL CONSTRAINT DF_Environments_AgentsMayWrite DEFAULT 0;`.
   Add the column to `02_Environments.sql`.
3. `22_…`: idempotent adds of `Version INT NOT NULL DEFAULT 0` (named default constraint),
   `UpdatedBy NVARCHAR(100) NULL`, `UpdatedByToken NVARCHAR(50) NULL`,
   `ChangeNote NVARCHAR(200) NULL`. Add them to `03_ConfigurationHeaders.sql`.
4. `23_…`: idempotent add of `TokenName NVARCHAR(50) NULL` to `AuditLog`; add it to
   `13_AuditLog.sql`.
5. DbModel:
   - `Environment.AgentsMayWrite` (`bool`).
   - `ConfigurationHeader.Version` (`int`), `UpdatedBy` (`string?`), `UpdatedByToken`
     (`string?`), `ChangeNote` (`string?`). Do not add a serializer attribute here: DbModel has
     no Newtonsoft reference; task 02 keeps `Version` out of the history content in the
     serializer settings.
   - `PersonalAccessToken`: `Id` (`Guid`), `UserId` (`Guid`), `Name`, `TokenHash` (`byte[]`),
     `Scope`, `CreatedUtc`, `ExpiresUtc`, `LastUsedUtc` (`DateTime?`). Plus a static
     `TokenScopes` class with `Read = "read"`, `ReadWrite = "read+write"`, like `UserRoles`.
6. SQLite schema in `InMemorySqlConnectionFactory.CreateSchema()`:
   - `Environments.AgentsMayWrite INTEGER NOT NULL DEFAULT 0`
   - `ConfigurationHeaders.Version INTEGER NOT NULL DEFAULT 0`, `UpdatedBy TEXT NULL`,
     `UpdatedByToken TEXT NULL`, `ChangeNote TEXT NULL`
   - `AuditLog.TokenName TEXT NULL`
   - new tables `Users` (columns as `15_Users.sql`, TEXT ids) and `PersonalAccessTokens`
     (`TokenHash BLOB`, `UNIQUE (UserId, Name COLLATE NOCASE)`, `UNIQUE (TokenHash)`), and
     `Sessions` and `PasswordResets` if task 04's tests need them (add them now, matching
     `17_…`/`18_…`).
7. Dapper and SQLite: `Users` and `PersonalAccessTokens` are the first `Guid` columns in the
   SQLite schema; SQLite stores them as TEXT and Dapper does not map TEXT to `Guid` by itself.
   Add a Dapper `SqlMapper.TypeHandler<Guid>` (parse from string, write as string) and register
   it once in the test setup (for example a static constructor of `InMemorySqlConnectionFactory`).
   Production code on SQL Server does not need it.
8. Tests first (`SchemaTests.cs`): insert and read back one row with each new column through
   Dapper on the SQLite factory, including a `Guid` round trip on `PersonalAccessTokens`; assert
   defaults (`AgentsMayWrite = 0`, `Version = 0`).
9. Run the full test suite: every existing test must stay green (the new columns are unused).

## Acceptance checks

- `dotnet build src/Config.sln` and `dotnet test src/Config.UnitTests/Config.UnitTests.csproj`
  green.
- Each alter script has a guard for every column; reading it shows it is a no-op on a fresh
  install and safe to run twice (the SQL Server run is in task 12's checklist).
- No production code path reads or writes the new columns yet.
