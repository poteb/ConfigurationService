# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

ConfigurationService is a centralized configuration management system for .NET applications. It resolves JSON configurations with a `$ref` reference syntax, supports per-application and per-environment overrides, and provides a Blazor WebAssembly admin UI.

## Build Commands

```bash
# Build entire solution
dotnet build src/Config.sln

# Build a specific project
dotnet build src/Config.Api/Config.Api.csproj

# Run tests
dotnet test src/Config.UnitTests/Config.UnitTests.csproj

# Run a single test by name
dotnet test src/Config.UnitTests/Config.UnitTests.csproj --filter "FullyQualifiedName~TestMethodName"

# Run the Config API (port 5146)
dotnet run --project src/Config.Api/Config.Api.csproj

# Run the Admin API (port 34246)
dotnet run --project src/Config.Admin.Api/Config.Admin.Api.csproj

# Run the Admin WebClient dev server (port 5071)
cd src/Config.Admin.WebClient && npm run dev

# Admin WebClient: build, unit tests, e2e, type check, regen API types
cd src/Config.Admin.WebClient && npm run build
cd src/Config.Admin.WebClient && npm test
cd src/Config.Admin.WebClient && npm run test:e2e
cd src/Config.Admin.WebClient && npm run check
cd src/Config.Admin.WebClient && npm run gen:api   # requires Admin API running
```

## Architecture

### Three deployable components
- **Config.Api** — Public-facing API that middleware clients call to resolve configurations
- **Config.Admin.Api** — Backend API for managing configurations (CRUD)
- **Config.Admin.WebClient** — Svelte (SvelteKit static SPA, Tailwind + shadcn-svelte, CodeMirror 6) frontend, talks to Admin API. TS types generated from the Admin API OpenAPI spec (`npm run gen:api`, committed). Runtime config in `static/config.json`.

### Core libraries
- **Config.Parser** — JSON parsing engine that resolves `$ref:ConfigName#PropertyPath` references recursively
- **Config.Shared** — Shared models/DTOs (targets netstandard2.0)
- **Config.DbModel** — Entity models for configurations, applications, environments, secrets
- **Config.Encryption** — Encryption/decryption for sensitive configuration values
- **Config.Auth** — API key authentication (`X-API-Key` header)

### Data provider abstraction
- **Config.DataProvider.Interfaces** — `IDataProvider`, `IAdminDataProvider`, `IApplicationDataAccess`, `IEnvironmentDataAccess`, `ISecretDataAccess`, `IUserDataAccess`
- **Config.DataProvider.SqlServer** — SQL Server provider (primary and default; Dapper + numbered `CreateScripts/`, deployed manually in order). Script 24 is a data fix for databases that `Config.SqlMigration` filled; its default is a preview (`@Apply = 0`)
- **Config.DataProvider.File** — File-based storage (legacy; no user storage — admin login requires SqlServer)

Both APIs must point to the same database (`SqlServer:ConnectionString`) and use the same `EncryptionSettings.JsonEncryptionKey`.

### Admin authentication
- Admin API + WebClient use DB-backed session login (see `docs/plans/2026-08-04-admin-login-design.md` and ADRs 0002–0005); Config.Api keeps `X-API-Key` for middleware clients.
- Auth code lives in `src/Config.Admin.Api/Auth/` behind the pluggable `IAuthProviderSetup` seam. Claims contract: `name`, `role` (`Admin`|`User`), `guest`.
- Bootstrap: empty `Users` table seeds `guest`/`guest`, which can only create the first admin and is hard-deleted on the first real login.

### MCP endpoint for AI agents
- Config.Admin.Api hosts `/mcp` (Streamable HTTP, `ModelContextProtocol.AspNetCore`, stateless) — code in `src/Config.Admin.Api/Mcp/` (tools in `Mcp/Tools/`), preview/apply/revert logic in `src/Config.Admin.Api/Changes/`. Spec: `docs/plans/2026-12-09-mcp-server-agents-design.md`.
- Rollout switch `Mcp:Enabled` (default `false`); MCP is on only with `Auth:Provider=Local` and the SqlServer provider. Off → `McpGateMiddleware` answers 404 for `/mcp` and `api/tokens*`.
- Agents authenticate with Personal Access Tokens (`cpat_…`, SHA-256 hash stored), valid only on `/mcp`; a Local-provider feature only (ADR-0006).
- SQL Server `CreateScripts` 20–23 add the token table, `Environments.AgentsMayWrite`, the header `Version`/author columns and `AuditLog.TokenName`.
- Integration tests (test host + C# MCP client over SQLite) live in `src/Config.UnitTests/Mcp/`; the change-flow unit tests in `src/Config.UnitTests/Changes/`.
- The agent skill for this endpoint is `skills/configservice/SKILL.md` (public and generic: no company, server or application names). When a tool's name, arguments or rules change, update the skill in the same PR.

### Middleware (client-side NuGet packages)
Located in `src/Config.Middleware/`:
- **Config.Middleware.Net** — Multi-framework (net6.0–net10.0) extension on `IConfigurationBuilder`
- **Config.Middleware.NetStandard** — NetStandard 2.0 variant
- **Config.Middleware.Web.Net** — Web-specific middleware
- **Config.Middleware.Secrets** — Source generator for `[Secret]` attribute (lazy-resolved secrets)

### Key domain concepts
- **$ref syntax**: `$ref:ConfigName#PropertyPath` resolves references; empty path after `#` takes the entire config
- **"Base" convention**: A property named `base`/`Base` causes its resolved value to replace the parent object entirely
- **Application/Environment scoping**: Configurations can be scoped to specific apps and environments for per-context overrides
- **Application/environment name**: a new or changed name must not be empty or equal (trimmed, no case) to the name of another row, because a client can send a name in place of an id. The rule is `EntityNames` in `Config.DataProvider.Interfaces`; the SqlServer provider checks it under the write lock (no unique index). A name that does not change is not checked
- **Color group**: display-only group of an environment (`Environments.ColorGroup`, script 25, `PUT Environments/{id}/color-group`). Read through `IAdminDataProvider.GetEnvironmentColorGroups`, never through `GetEnvironments`: Config.Api calls that on every resolution
- **API keys (Admin API)**: one call per key (`ApiKeysController`), with the name in the body. The list gives the name and a version (`ApiKeyVersion`, a keyed hash); a write with an old version gives 409. Never put a key in a log line, an error text or an audit row: the audit has names only
- **Glossary**: `CONTEXT.md` at the repo root is the ubiquitous language; ADRs live in `docs/adr/`

## Testing

- Framework: **NUnit** with **NSubstitute** for mocking
- Test project: `src/Config.UnitTests/`
- Coverage collector: coverlet
- **Full run without `--filter`**: a filtered `dotnet test` drops the test case whose name has a control character (`Create_NameWithHashQuoteOrControlCharacter_Refused`), with no message. Do not put filtered parts together as the full run: the result has one test less.

### Admin WebClient tests (agents)

- **e2e port**: without `E2E_PORT`, a run uses port 5071 and reuses a server that already runs there, which can be the dev server of another worktree. Run e2e on a free port of your own: `E2E_PORT=<port> npx playwright test --workers=1` starts its own dev server.
- **Cold start**: the first e2e test of a run can time out while the dev server compiles (seen: `access-tokens.spec.ts`, the configuration list). Run the full suite with `--retries=1`; a first test that passes on the retry is this known cold start.
- **`Intl` text in unit tests**: the exact `Intl.DateTimeFormat` text depends on the ICU version of the runtime, and the build agents have other Node versions than your machine. Pin exact text only for the locales of the proof (for example `da-DK`, `en-US`); for other locales compare with the runtime `Intl` output (see `src/Config.Admin.WebClient/src/lib/format/dateTime.test.ts`).

## Code Conventions

- Root namespace and assembly name: `pote.[ProjectName]` (e.g., `pote.Config.Api`)
- Nullable reference types: enabled
- Implicit usings: enabled
- Target framework: net10.0 (middleware targets multiple frameworks)
- Logging: Serilog (file + console sinks)

## CI/CD

Azure Pipelines (`azure-pipelines.yml`) triggers on main, builds the middleware solution with VSBuild, and runs VSTest.

### TeamCity (PR gate, agents)

- The VCS triggers are off: queue each build for the PR branch yourself (`df-build-deploy` Stage 2). `main` has no required status checks.
- PR gate (shared step 2): **Build Admin Api (pote)** (`ConfigurationService_BuildAdminApi`) and **Build Admin Client Svelte (pote)** (`ConfigurationService_BuildAdminClientSveltePote`). A PR that changes only `src/Config.Admin.WebClient/` needs only the Client Svelte build; a PR that changes only .NET code needs only the Admin Api build. Dockets in `Tasks/` do not count as a change here.
- **Build API (pote)** (`ConfigurationService_Build`) is not a gate: it is red since the Blazor client was removed, because its "Restore" step still restores the deleted `src/Config.Admin.WebClient/Config.Admin.WebClient.sln` (last green build 2026-03-24). A human must fix the configuration. Config.Api builds in `src/Config.sln`. The paused "(legacy) Build Admin Client (pote)" is not a gate.
- Tests: no TeamCity configuration runs the .NET unit tests (`dotnet test` runs only locally); the Admin Client Svelte configuration runs `npm test` (vitest). No configuration runs the e2e suite.
