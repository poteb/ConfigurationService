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

## AI PR review (Fable, Sol, Neon)

Reviewers: Fable (Claude subagent, model `fable`), Sol (`gpt-6.2-sol`, Codex CLI 0.175.0),
Neon (`gemini-4-neon`, Copilot CLI 1.0.123). Request: header, `review-guide.md`, and the PR diff
(`git diff origin/main...origin/feature/DARK-47-mcp-server-agents`, because `gh pr diff`
refuses diffs over 20,000 lines). All three reviews completed.

### Fixed (commits "DARK-47: PR review fixes (Fable, Neon)" and "DARK-47: PR review fixes (Sol)")

| # | Finding (reviewer, severity) | Fix |
|---|---|---|
| 1 | History of a header that is encrypted now returns older plaintext entries (Fable S) | When the current header is encrypted, every history entry is metadata only. Spec amendment: this tightens the per-entry rule of *get_configuration_history*. Accepted in the human PR review 2026-12-11 |
| 2 | UI Revert can remove encryption without notice (Fable S) | Revert never lowers encryption: header and section flags are the OR of current and entry. Spec amendment: *Revert* restores content, never fewer encryption flags. Accepted in the human PR review 2026-12-11 |
| 3 | Name longer than 200 characters passes preview, fails at apply; `#` / `"` names cannot be referenced (Fable S, Sol S) | Preview refuses such create/rename names (`Invalid`) |
| 4 | Docket has no `## Proof` (Fable S, Sol B, Neon S) | `## Proof` added (the approved plan's checklist, runs at the test deploy) and the local run in `## Notes` |
| 5 | Raw exception messages reach the agent (Fable N, Sol S) | Fixed texts; `resolve_configuration` logs the exception |
| 6 | No per-owner limit in the Proposed Change store (Fable N) | At most 20 pending changes per owner, the oldest is dropped |
| 7 | Computed reference names (`$ref:($ref:X#name)#`) are not seen by the reference scan (Fable N, Sol B) | Headers with such a reference (and their referencers) are candidates in every preview; class comment names the limit |
| 8 | Ambiguous application/environment names resolved with `FirstOrDefault` (Neon S) | Several matches → refusal / tool error asking for the id |
| 9 | Rejected `Origin` and `apply_change` results not logged (Neon N) | Warning / Information logs (no token values, no content) |
| 10 | `Mcp:RequestsPerMinute < 1` fails only at the first request (Neon N) | Startup fails fast when MCP is on |
| 11 | Spec status line still says draft (Fable N) | Status line says approved and names the amendments |
| 12 | Preview picks sections by header time, Config.Api by section time (Sol B) | Snapshot orders by section `CreatedUtc` like SQL; the proposal models the save (sections get the header time) |
| 13 | Scope delete + re-create with the same id restores the old stamp (Sol B) | Scope delete increments the version of every live header with a section in that scope, in the same transaction |
| 14 | Password reset: password update and credential revocation not atomic; a token create authenticated before the reset can insert after it (Sol B, Fable N) | One transaction for password + Sessions + tokens; `InsertToken` checks the issuing Session still exists under the same user-row lock (401 otherwise) |
| 15 | Rollback to the old binary leaves tokens that a reset/delete under the old binary did not remove (Sol B) | README "Roll back" note (MCP off before rollback; delete all tokens before MCP is enabled again) and checklist item M11 |
| 16 | Claude Desktop example: a header argument with spaces is split on Windows (Sol B) | `Authorization:${AUTH_HEADER}` with the value in `env`, as mcp-remote documents; M3 checks it on Windows |
| 17 | Environments toggle confirm names the edited (unsaved) row name (Sol S) | Toggle disabled while the row has an unsaved rename |
| 18 | Apply re-reads the header after the lock and can report another writer's result (Sol S) | Apply returns the version and metadata of its own save |
| 19 | `find_references` of an encrypted target misses readable referencing headers (Sol S) | Inbound lookup by name over the readable scan |
| 20 | History paging offset can overflow (Sol S) | 64-bit offset; empty page past the end |
| 21 | Revert dialog closes before the editor reload ends; edits to the stale form can be lost (Sol S) | Editor locked until the reload has finished, also when the dialog is dismissed |
| 22 | A UI save keeps the client's `UpdateUtc`, so the history shows an old time (Sol S) | Every save sets `UpdateUtc` to server time |
| 23 | Overlapping Create/Regenerate can replace a one-time token value before it is copied (Sol S) | The value dialog queues values |

### Rejected (with reason)

| Finding (reviewer, severity) | Reason |
|---|---|
| Ordinal ignore-case and no trailing-space rule differ from SQL Server collation (Sol B) | The approved spec chose ordinal ignore-case (*Computing the affected set* step 2). The environment limit still holds: a reference resolves in the same application × environment, and every changed pair of the changed header is counted itself; only the new-problem rule can miss a reference that differs by collation-only rules (accents are not ignored by the collation; trailing spaces in names are a legacy-data case) |
| JSON integers beyond JavaScript's safe range are rounded in the Revert diff display (Sol S) | Display only; the apply uses the server-side data, not the displayed values; integers above 2^53 are rare in configuration data. Accepted limit, for the human review to confirm |
| History paging should page in SQL (Sol S, part) | History per header is small; the in-memory paging of task 02 stays; the overflow is fixed (row 20) |
| Two unrelated dockets (DARK-48 agent skills, DARK-49 section order) are in the PR (Fable N) | They were committed on the branch before the implementation; they are docket files only. The PR body says so |

## Main-session diff read before the merge (2026-12-11)

Read: the SQL scripts, `Program.cs`, `Auth/` (token handler, scheme selection, `TokenService`, `TokensController` routes),
`Mcp/McpGateMiddleware.cs`, `McpServerSetup.cs`, `AgentContext.cs`, `Tools/WriteTools.cs`, `ConfigurationChangeService.Apply`,
the SQL `InsertConfiguration` save (applock, conditional update, before/after-write hooks), `UserDataAccess.GetTokenUser` and
`TouchTokenLastUsed`, and the `Parser`/`IParser` change. No blocker found.

| # | Finding | Decision |
|---|---|---|
| 1 | Authentication runs before the rate limiter, so on `/mcp` every request with a `cpat_` bearer does one token lookup in the database, also after the limit is reached (the 429 comes after the lookup). | Recorded, not fixed. Tokens are 256-bit random, so this is load only, not a guessing risk; the limit still stops the tool calls. Revisit if `/mcp` gets abuse traffic. |
| 2 | `IParser` in `Config.Shared` (netstandard2.0, referenced by the middleware NuGet packages) gets a new optional parameter. That changes the method signature: code compiled against an older `Config.Shared` that implements or calls `IParser` needs a rebuild. | Recorded, not fixed. Only `Config.Api` and `Config.Admin.Api` use `IParser`, and both build from this solution; the middleware packages do not call it. |
| 3 | Not in the diff: the Octopus variable `EncryptionSettings:JsonEncryptionKey` of the Admin API project is not marked sensitive. | Told the operator 2026-12-11; operator action in Octopus. |
