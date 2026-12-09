# MCP server for AI agents — AI spec review triage

Date: 2026-12-09. Spec: `2026-12-09-mcp-server-agents-design.md`. Reviewers: Fable (Claude
subagent), Sol (`gpt-6.2-sol`, Codex CLI), Neon (`gemini-4-neon`, Copilot CLI). All three
reviews completed. Many findings overlap; each row names every reviewer that raised it.

## Fixed

| # | Finding (reviewers, severity) | Fix in the spec |
|---|---|---|
| 1 | New-problem rule refuses every coverage removal and rename (Fable B1) | *New-problem rule*: the changed header's own removed pairs are exempt; referencing headers never are |
| 2 | Comparing decrypted outputs gives agents a guess oracle on encrypted values (Fable B2); redaction gaps: `Base` to a placeholder, problems from inside encrypted content, `$ref:Enc#A`→`#B` invisible (Neon B4, Sol B5) | Identity placeholders `<encrypted: Header#path>`; parser does not descend into encrypted content in agent mode; `Base` kept; encrypted candidate headers counted affected without resolving; pairs that carry their placeholder counted affected |
| 3 | Agent may pass a section id of another header; `InsertConfiguration` updates by id only (Sol B1, Neon B1) | Ids must belong to the target header; section update scoped by `HeaderId` with affected-row check; create accepts no ids |
| 4 | Affected set checked before the save; a referencing header, env flag, app/env or `EncryptAllJson` can change before commit (Sol B2, Fable S11) | Fingerprint with a database stamp; apply re-runs every preview check; configuration write lock (`sp_getapplock`) for all config writes; stamp re-checked under the lock |
| 5 | Section precedence undefined (all sections share `CreatedUtc`); "order" claims not backed by schema (Sol B3, Neon B3, Fable S4) | Overlaps are a problem and count as affected; new overlaps refused; order claims removed; open point 3 |
| 6 | Reference scan: raw-text regex, case-sensitive, misses escaped strings and the parentheses form; skipped broken headers (Sol B4, Neon B2, Fable S3) | Scan over parsed JSON with the parser's patterns, case-insensitive; unreadable header refuses the preview; `find_references` uses the same scan |
| 7 | History entries that were encrypted are returned decrypted (Sol B5, Fable S9) | Encrypted rule per history entry |
| 8 | 100 KB cap can hide changes while an apply id is issued; hash over the response (Sol B6, Neon N16) | Fingerprint over the full evaluation; truncated preview has no change id; refusals and affected environments never truncated |
| 9 | `null` version mixes "create" and "legacy upsert"; name checks not atomic; duplicate names (Sol B7, Neon S10, Fable S2) | `SaveOptions` modes (legacy upsert, conditional update, conditional create) under the write lock; tools take `name` or `id`, duplicate name → error with ids |
| 10 | Best-effort audit can lose the row of an agent change (Sol B8) | Agent audit row written in the save transaction; failure rolls back |
| 11 | Deploying before the migration breaks UI saves (Sol B9) | Rollout order: scripts first (additive), then binary |
| 12 | Rate limiter after authorization; token scheme not known in `UseAuthentication` (Fable S1, Neon S5, Sol S14) | Policy scheme as default; `UseRateLimiter` between authentication and authorization; per-token and per-IP limits |
| 13 | Newest change not visible in history (snapshot-before-save) (Fable S5, Sol S10) | `current` state first in the tool and in the UI history; `GET Configurations/{id}/revisions` contract |
| 14 | New columns need explicit query changes; `Version` in snapshot; author in a second update changes the version (Fable S6, S7, Neon S7) | Listed query changes; `[JsonIgnore]` on `Version`; author written in the same statement; UI save clears token and note |
| 15 | `historyId` not bound to the header (Fable S8) | Entry must belong to the header |
| 16 | Soft-deleted sections undefined in output and encrypted rule (Fable S10, Neon S8) | Excluded everywhere; do not count for the encrypted rule |
| 17 | `ROWVERSION`/`UPDLOCK` break the SQLite-backed provider tests; spec claimed no SQL test infra (Fable S12) | Version as `INT` column with affected-row check; lock behind a replaceable provider method; claim corrected; SQLite schema extended |
| 18 | Tokens on password reset/change undefined (Fable S13) | Reset deletes tokens; own password change keeps them (Proposed) |
| 19 | Non-object JSON passes validation but throws in the parser; parser contract unstated (Fable S14, Sol S17) | Agent sections must be JSON objects; exceptions are problems; parser contract in tool descriptions |
| 20 | Atomic consume of a Proposed Change; owner binding (Sol S11) | `ConcurrentDictionary.TryRemove`; owner = token id or user id; regenerate/revoke drops entries |
| 21 | Token create races user soft delete; 10-token limit not atomic (Sol S12) | Create/regenerate re-check the live user under lock and the limit in one transaction |
| 22 | Disabled MCP returns 401 not 404; agent bearer on anonymous REST endpoints (Sol S13, Fable N1) | `McpGate` before authentication; criterion 4 narrowed to protected endpoints |
| 23 | Global `UseCors` cannot exclude `/mcp`; `Origin` check required by the transport (Neon S6, Sol S14, Fable N3) | Endpoint CORS on controllers; `Origin` allowlist → 403 |
| 24 | Claude Desktop has no setup path or check (Sol S15) | Bridge setup in README, manual check, open point 4 |
| 25 | "Agents read-only" warning wrong; stored-only changes (Sol S16) | Warning reworded; `storedOnly` in the preview |
| 26 | SQL-specific guarantees untested (Sol S18) | SQL Server checklist on the test DB; SQLite provider tests extended (see rejected part below) |
| 27 | UI Revert on encrypted headers unspecified (Neon S9) | Human mode unredacted; UI can revert encrypted headers |
| 28 | Input validation gaps (Neon S11) | Unknown app/env, empty names, empty sections, sections without app/env refused |
| 29 | Token endpoints when provider is not Local (Neon S12) | MCP on only with Local; 404 otherwise |
| 30 | Audit of "Agents may write"; `EntityType` names (Neon S13, Fable N5) | Audited; PascalCase types; `PersonalAccessToken` for token events |
| 31 | "Regenerate keys on the name" vs `{id}` route (Fable N2, Neon N15) | Reason reworded; Regenerate keeps the row `Id` |
| 32 | `find_references` cache location; superset (Fable N4) | Uses the calculator's scan; Usages panel difference accepted |
| 33 | ADR says endpoints are contributed by `LocalAuthProviderSetup`; `mcpEnabled` public (Fable N6) | ADR reworded; public flag accepted in the spec |
| 34 | Hash input, encrypted-only changes, 401 OAuth confusion (Fable N7) | Covered by fixes 2 and 8; README note added |

## Rejected (with reason)

| Finding (reviewer) | Reason |
|---|---|
| Add a persisted section order rule used by SQL and the overlay (Sol B3, fix part) | A persisted order changes the public resolution behavior for every middleware client; out of DARK-47's scope. The spec treats overlaps as a problem instead and raises the order question as open point 3. |
| Non-decrypting read methods for `AgentReadService` (Neon S14, first option) | Decrypted content stays in-process, as in today's REST reads; separate methods would duplicate the provider queries. The spec documents the acceptance and requires a test that no tool output contains a decrypted value (Neon's second option). |
| Require SQL Server-backed automated tests for the SQL guarantees (Sol S18, part) | The repo has no SQL Server test infrastructure; building it is its own task. The spec keeps a manual SQL Server checklist on the test DB and leaves a test container to the plan as an option. |
| Pre-authorization IP limiter as a separate middleware (Fable S1, suggested option) | Not needed once the token scheme runs in `UseAuthentication` and the limiter runs before authorization; one limiter with token and IP partitions covers both. |
