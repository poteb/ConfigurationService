# MCP server for AI agents — self-review and AI PR review triage

Date: 2026-12-10. Branch: `feature/DARK-47-mcp-server-agents`. Spec:
`2026-12-09-mcp-server-agents-design.md`. Plan: `2026-12-09-mcp-server-agents-plan.md`.

## Self-review (code-review skill: Standards and Spec reviewers, Opus)

### Fixed (commit "DARK-47: self-review fixes")

| # | Finding | Fix |
|---|---|---|
| 1 | Spec: an encrypted header that references the changed header was exempt from the new-problem rule (it is not resolved), so an agent could rename the header or remove one of its pairs | Agent mode refuses a rename or a removed own pair when an encrypted candidate references the changed header directly; content-free message; re-checked at apply; human mode unchanged |
| 2 | Spec: `ConditionalUpdate` checked name uniqueness on every update, so an agent update of a header with a (legacy) duplicate name previewed as applicable and always failed at apply | Name check only when the name changes (create, rename), in the save, `ProposalBuilder` and `RevertBuilder` |
| 3 | Standards (plan convention): inline `DELETE TOP` in `CleanupExpiredTokens` | Behind a `protected virtual` member; SQLite override and test |
| 4 | Standards (`CONTEXT.md`: Proposed Change, "Avoid: draft"): type `ProposalDraft` | Renamed `ProposalRequest`; glossary says "create, update or revert" |
| 5 | Bug: `SetAgentsMayWrite` returned the exception text to the client | Fixed message, exception logged |
| 6 | Bug: a database error in the last-used update of a token gave HTTP 500 | Best-effort with a warning log (no token value or hash) |
| 7 | Spec: the Access tokens page named the README instead of linking it; `preview.ts` hand-typed the generated preview types | Link to the README anchor; generated types used |
| 8 | Stale plan task references in production comments | Removed |

### Rejected or deferred (with reason)

| Finding | Reason |
|---|---|
| `tokensApi.ts` hand-types the token API | The approved plan (index and task 10) says so, as `authApi.ts` does |
| REST policies pinned to the `LocalSession` scheme (ADR-0002) | The spec requires REST policies to authenticate with the Session scheme only, so a token never becomes a REST identity; `LocalSession` was already the default scheme name; only the Local provider exists. A future provider revisits this through `IAuthProviderSetup` |
| `tokenGeneration` claim is a prefix of the token hash | The hash is SHA-256 of a 256-bit random value; a prefix cannot authenticate or lead to the token; claims are not logged |
| `resolve_configuration` by id is refused when another live header has the same name | Kept on purpose: the parser resolves by name, so the output could be another header's |
| Audit `CreatedUtc` comes from the app clock (UTC) instead of `GETUTCDATE()` | Needed for the in-transaction audit on SQLite (plan-review finding 18); value is UTC |
| `Mcp:RequestsPerMinute` is configurable | Default is the spec's 60; tests need a higher limit (plan-review finding 16) |
| "15 minutes" / "200 characters" literals in tool descriptions | `[Description]` needs a constant string; the values are not compile-time strings |
| Smells (judgement calls): repeated `CalculatorMode` checks, `Changes/` uses helpers in `Mcp/`, client-IP expression and `/mcp` path repeated, header INSERT SQL twice, `ConfigurationRevertService` delegates (exists for NSubstitute tests), `DbConnection`/`DbTransaction` in provider interfaces (in-transaction hooks of the spec), string ids, `TokenService` uses `DateTime.UtcNow`, `SnapshotDataProvider` throws on 2 members, File-provider message wording | No behaviour impact; deferred to keep the change focused |
