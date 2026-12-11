# MCP server for AI agents — implementation plan (index)

Date: 2026-12-09
Jira: DARK-47 (Major). Branch: `feature/DARK-47-mcp-server-agents`.
Spec (approved 2026-12-09, no changes): `docs/plans/2026-12-09-mcp-server-agents-design.md`.
Spec-review triage: `docs/plans/2026-12-09-mcp-server-agents-spec-review.md`.
Plan-review triage: `docs/plans/2026-12-09-mcp-server-agents-plan-review.md`.
Already done in the spec phase (no task): the `CONTEXT.md` terms (Personal Access Token,
Proposed Change, Revert) and ADR-0006.

Each task is one file under `docs/plans/2026-12-09-mcp-server-agents/`. An implementer gets
only its own task file plus the spec. Each task leaves the solution building and every test
green (`dotnet build src/Config.sln`, `dotnet test src/Config.UnitTests/Config.UnitTests.csproj`,
and for WebClient tasks `npm run check`, `npm test`, `npm run test:e2e`). Each task is one
commit (or a few) on the feature branch, with the message prefix `DARK-47:`.

## Tasks

| # | Task | One line | Depends on |
|---|---|---|---|
| 01 | [Schema and models](2026-12-09-mcp-server-agents/01-schema-and-models.md) | CreateScripts 20–23, base scripts, DbModel properties, SQLite test schema | — |
| 02 | [Configuration save path](2026-12-09-mcp-server-agents/02-configuration-save-path.md) | `SaveOptions` modes, version, author columns, write lock, history ids | 01 |
| 03 | [Environment flag, audit, secret names](2026-12-09-mcp-server-agents/03-environment-flag-audit-secrets.md) | "Agents may write" data + Admin endpoint, audit token name + in-transaction audit, `GetSecretNames` | 01, 02 |
| 04 | [Token store, service and endpoints](2026-12-09-mcp-server-agents/04-token-store-service-endpoints.md) | Token SQL, `TokenService`, `api/tokens`, `McpOptions`, `McpGate` | 01, 03 |
| 05 | [Auth pipeline, MCP host and test host](2026-12-09-mcp-server-agents/05-auth-pipeline-mcp-host.md) | PAT scheme, forwarding scheme, policies, rate limits, CORS, `MapMcp`, WebApplicationFactory host | 04 |
| 06 | [MCP read tools](2026-12-09-mcp-server-agents/06-mcp-read-tools.md) | Parser redaction, `ReferenceScanner`, `AgentReadService`, 8 read tools | 02, 03, 05 |
| 07 | [Affected-set calculator](2026-12-09-mcp-server-agents/07-affected-set-calculator.md) | Stamp-checked snapshot, before/after resolution, overlaps, new-problem rule, diff, fingerprint | 02, 03, 06 |
| 08 | [Proposed Change, preview and apply](2026-12-09-mcp-server-agents/08-proposed-change-preview-apply.md) | `ProposedChangeStore`, `ConfigurationChangeService`, `preview_change`, `apply_change` | 02, 03, 04, 05, 07 |
| 09 | [Revert](2026-12-09-mcp-server-agents/09-revert.md) | `preview_revert`, UI revisions/revert endpoints, change note | 08 |
| 10 | [WebClient: Access tokens page](2026-12-09-mcp-server-agents/10-webclient-access-tokens.md) | User-menu page, My tokens / All users tabs | 04, 05 |
| 11 | [WebClient: environment flag, history and Revert](2026-12-09-mcp-server-agents/11-webclient-env-flag-history-revert.md) | Admin toggle, header history list, Revert dialog | 03, 09 |
| 12 | [Docs, rollout and checks](2026-12-09-mcp-server-agents/12-docs-rollout-checks.md) | README, CLAUDE.md, appsettings, SQL Server checklist, manual check | all |

Order: 01 → 02 → 03 → 04 → 05 → 06 → 07 → 08 → 09; 10 can run after 05; 11 after 09; 12 last.
Task 11 regenerates `generated.d.ts` (`npm run gen:api`, or from the test host when no
database is available; see task 11). Task 10 uses hand-typed API code in `tokensApi.ts`, as
`authApi.ts` does.

## Spec coverage

| Spec section | Task(s) |
|---|---|
| Architecture (MCP on rule, SDK wiring, thin tools, JSON options, CORS, Origin, data provider fail-fast) | 04, 05 |
| Middleware order | 05 |
| Personal Access Tokens: lifecycle, format and storage, password reset/change | 04 |
| Authentication on `/mcp`, scope check | 05 (scheme, policy), 06/08 (scope per tool) |
| UI "Access tokens" page | 10 |
| REST endpoints for tokens, `mcpEnabled` | 04 |
| "Agents may write" (data, endpoint, audit) | 03 (backend), 11 (UI) |
| Affected-environment rule, Computing the affected set, New-problem rule | 07 (calculator), 08 (enforcement) |
| Encrypted headers | 06 (reads, parser redaction), 07 (calculator), 08 (write refusals) |
| MCP tools: header lookup, parser contract, read tools | 06 |
| Write tools, preview result, update semantics | 08 |
| Proposed Change: store, apply, human gate | 08 |
| Version and write serialization | 02 (data), 08 (apply) |
| Revert | 09 (backend), 11 (UI) |
| Audit | 02 (author columns), 03 (handler), 04 (token events), 08/09 (change rows) |
| Rollout switch and rate limit | 04 (`McpGate`), 05 (limits, startup logs), 12 (rollout order) |
| Database changes | 01 (scripts, models), 02–04 (queries) |
| Developer docs | 12 |
| Testing | every task (unit/provider/integration), 12 (SQL Server checklist, manual check) |
| Open points for the human review | no task: approved as written; the spec's behavior is implemented |

## Acceptance criteria → tasks

| AC | Task(s) | AC | Task(s) |
|---|---|---|---|
| 1 MCP off → 404, page hidden | 04, 10 | 12 Stale version / changed stamp refused | 02, 08 |
| 2 Create token, hash only | 04, 10 | 13 Single-use, TTL, owner; truncated → no id | 08 |
| 3 Claude Code / Desktop connect | 05, 12 | 14 Revert restores, entry of other header refused | 09 |
| 4 Token never a REST identity; rejections on `/mcp` | 05 | 15 UI history + Revert | 09, 11 |
| 5 Role change next request | 05 | 16 Audit row in tx; UI shows author | 02, 03, 08, 11 |
| 6 Read tool shapes, duplicates | 06 | 17 Agents may write Admin-only, audited | 03, 11 |
| 7 No decrypted content | 06, 07 | 18 Regenerate / revoke / All users | 04, 10 |
| 8 `read` token refused on writes | 08, 09 | 19 Tokens on delete / reset / password change | 04 |
| 9 Preview shape, transitive, case | 07, 08 | 20 429 limits, Origin 403 | 04, 05 |
| 10 Environment limit | 08 | 21 README | 12 |
| 11 New-problem rule, removals | 07, 08 | 22 Agent cannot delete / flip flags / foreign section / other entities | 06, 08 |

## Conventions for every task

- C#: root namespace `pote.<Project>`, nullable enabled, implicit usings, net10.0, Serilog.
- Tests: NUnit + NSubstitute in `src/Config.UnitTests/` (folders by area: `Auth/`, `Controllers/`,
  `SqlServer/`, new `Mcp/`). SQL provider tests run on in-memory SQLite through
  `src/Config.UnitTests/SqlServer/InMemorySqlConnectionFactory.cs`; SQL Server-only statements
  (`sp_getapplock`, lock hints, `DELETE TOP`) sit behind `protected virtual` members that a
  test subclass replaces.
- File provider (`Config.DataProvider.File`): every new interface member throws
  `NotSupportedException("… requires the SqlServer provider")`, unless the task says otherwise.
- Never log token values, hashes, `Authorization` headers or decrypted content.
- Test-first where it fits: write the failing test, then the code.
