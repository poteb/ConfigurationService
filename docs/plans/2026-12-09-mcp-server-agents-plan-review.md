# MCP server for AI agents — AI plan review triage

Date: 2026-12-09. Plan: `2026-12-09-mcp-server-agents-plan.md` and the 12 task files.
Reviewers: Fable (Claude subagent), Sol (`gpt-6.2-sol`, Codex CLI), Neon (`gemini-4-neon`,
Copilot CLI). All three reviews completed. Many findings overlap; each row names every reviewer
that raised it (B = blocker, S = should-fix, N = nitpick, in the reviewer's own order).

## Fixed in the plan

| # | Finding (reviewers) | Fix |
|---|---|---|
| 1 | Stamp check in the `InTransaction` hook runs after the write, so every apply fails; the stamp cannot be read back from a hash (Fable B1, Sol B1, Neon B1) | Task 02: `BeforeWrite` (after the lock, before snapshot and write) and `AfterWrite` hooks; `EncryptAllJson` read under the lock. Task 08: stamp stored with the Proposed Change, compared in `BeforeWrite`; audit in `AfterWrite` |
| 2 | `MoveBaseChildrenToRoot` change not limited to redaction; Config.Api would start to return unresolved `Base` strings (Fable B2, Sol S2) | Task 06: keep `Base` only for a placeholder this parse produced with redaction on; test that a plain string `Base` is still removed |
| 3 | Optional `tokenName` breaks the method-group call sites of `AuditLogConfiguration` (Fable S1, Sol B11, Neon B3) | Task 03: keep the 5-parameter method, add an overload |
| 4 | Bare `[Authorize]` on `Logout` uses the default policy, so a token passes it (Fable S2, Sol B4) | Task 05: default policy restricted to `LocalSession`; token forwarding only on `/mcp`; Session handler ignores `cpat_` values without a lookup; tests for logout and anonymous routes |
| 5 | Snapshot content and stamp read without a fixed order; `ReadStamp` needs a connection the loader does not have (Fable S3, Sol B2) | Task 07: stamp-checked snapshot (stamp → content → stamp, retry 3 times); `ReadStamp(ct)` overload |
| 6 | Application and environment upserts/deletes change stamp inputs without the lock; deletes not atomic (Sol B2) | Task 03 step 4: scope writes and settings under the write lock, each delete one transaction. Spec change 2 |
| 7 | Rename name uniqueness checked only on create (Sol B3, Neon B2) | Task 02: `ConditionalUpdate` checks the name under the lock, target excluded |
| 8 | Human mode at apply not specified; revert apply re-runs `ProposalBuilder` rules that reject valid reverts; `EncryptAllJson` missing in agent `RevertBuilder` (Fable S4, Sol B10, Neon B4) | Task 08: per-check mode rules; `Kind`/`HistoryId` on the Proposed Change and an `IProposalRebuilder` per kind. Task 09: `Revert` rebuilder, `EncryptAllJson` refusal in agent mode, tests through apply |
| 9 | SQLite tests of `UserDataAccess` cannot run: private AdminRail lock, `N'Admin'` literal, `SqlException`-only unique check; `Guid` mapping on SQLite (Fable S5, Neon S6) | Task 04: virtual lock, parameter, `IsUniqueViolation`, name check under the user-row lock. Task 01: Dapper `Guid` type handler in the test setup |
| 10 | Reset redemption deletes Sessions and tokens in two calls (Sol B5) | Task 04: `RevokeCredentialsForUser` in one transaction, rollback test |
| 11 | A preview in flight during Regenerate can be applied with the new value (Sol B6) | Task 05: `tokenGeneration` claim. Task 08: owner includes the generation. Spec change 3 |
| 12 | `resolve_configuration(id)` resolves by name; snapshot picks by section id instead of SQL's `CreatedUtc DESC` (Sol B7) | Task 06: ambiguous name → error. Task 07: `CreatedUtc DESC`, real ties reported and counted affected |
| 13 | Rename with same JSON classified `storedOnly` (Sol B8) | Task 07: pair key includes the header name; old-name pairs removed, new-name pairs added; test |
| 14 | Placeholder vs literal with the same text compare equal; environment names not unique (Sol B9) | Task 06/07: nonce placeholders in comparison, display form at the boundary; affected environments by id |
| 15 | Flag change commits before its audit row (Sol B11) | Task 03: `SetAgentsMayWrite` writes the audit row in its transaction; rollback test |
| 16 | Rate limit makes later integration tests fail at random (Fable S6) | Task 04/05: `Mcp:RequestsPerMinute` option; test host sets it high, 429 tests use 60 |
| 17 | Factory settings arrive too late for reads before `Build()` (Fable S7) | Task 05: `builder.UseSetting`; MCP-on and MCP-off tests prove it |
| 18 | `GETUTCDATE()` blocks the real audit handler on SQLite; a fake would not test the audit table (Fable S8) | Task 03: `@createdUtc` parameter; task 05 host uses the real handler |
| 19 | Lock method does not fit the sync `DeleteConfiguration`; `SaveSettings` has no transaction; soft delete keeps the agent's token and note (Fable S9, Neon S5) | Task 02: sync lock variant; soft delete clears token and note. Task 03: `SaveSettings` in a transaction |
| 20 | `UpdateUtc` not set by apply (Fable S10) | Task 02: conditional modes set `UpdateUtc` (and `CreatedUtc` on create) to server time |
| 21 | Task 08 test of the UI author display cannot run before task 09 (Fable S11) | Task 08 checks through MCP tools; task 09 checks `revisions` |
| 22 | No `getProvider` caller exists (Fable S12, Sol S14) | Task 10: load in `+layout.ts` or a store, fail closed, direct navigation case |
| 23 | Empty `tools/list` cannot show the `$id` effect (Fable S13) | Task 05 tests `initialize`/`ping`; task 06 checks `$id` on a real result |
| 24 | `TestDataProvider` and File provider history tests missing from the file lists (Sol S12) | Tasks 02, 03, 07 list them |
| 25 | `callerIp` has no source for the in-transaction audit (Neon S7) | Task 05: `AgentContext.CallerIp`; task 08: `actor` carries it; task 09: from `HttpContext` |
| 26 | MCP fail-fast runs after `EnsureGuestSeeded` (Neon S8) | Task 05: check before `EnsureGuestSeeded` / `Build()` |
| 27 | `PreviewResult` fields not named; omitted count missing; Revert change note not in the audit (Neon S9, Sol S13, Fable N) | Task 08: exact property names incl. `canApply`, `omittedChanges`; task 09: note in `ChangeNote` and audit content; task 11 uses the names |
| 28 | Token list DTO differs between tasks 04 and 10; regenerate response type missing (Neon S10) | Task 04: list shape as the spec; task 10: `RegeneratedToken` |
| 29 | Index vs task 10 on `gen:api`; `gen:api` needs a database (Fable N, Neon N12, Sol S14) | Index: only task 11 regenerates; task 11: fallback through the test host |
| 30 | Route casing `Environments/…` (Neon N13) | Task 11 uses the controller's casing |
| 31 | Gate path matching without segment boundaries (Neon N14) | Task 04: `StartsWithSegments` |
| 32 | Two previews on the same stamp cannot both apply; checklist expected both to succeed (Sol S15) | Task 12 checklist item 5 rewritten; scope-delete race case added |
| 33 | Nitpicks (Fable): version numbering wording; `maxPerUser` value; `ReferenceScanner` should walk only property strings (verified in `Parser.cs`); AC 12 referencing-header test; exactly-11-tools test; `IsActive`/encryption kept on update; hard delete (AC 19) checklist; no `tabs`/`switch` UI components; `AgentContext` principal source; `public partial class Program` warning | Fixed in tasks 02, 04, 06, 08, 09, 10, 11, 05, 12 |

## Rejected

| Finding (reviewer) | Reason |
|---|---|
| No task updates `CONTEXT.md` (Neon S11) | Done in the spec phase (commit 8b43611, with ADR-0006); the index now says so |

## Spec changes

Each was needed because a finding showed the approved spec text was wrong or incomplete. No
decision was changed.

1. *Audit* and *Database changes*: `Version` is kept out of history content by a serializer
   setting, not `[JsonIgnore]` (DbModel has no Newtonsoft reference). Same rule, other
   mechanism.
2. *Version and write serialization*: application and environment upserts and deletes also take
   the write lock (each delete in one transaction); the stamp is re-read before any write of the
   save and compared with the stamp stored with the Proposed Change (finding 1, 6).
3. *Proposed Change → Store*: the value includes the database stamp; the MCP owner includes the
   token's credential generation, so a preview in flight during Regenerate cannot be applied
   with the new value (finding 11).
4. *Testing*: the integration host uses the real SqlServer data providers and audit handler on
   in-memory SQLite (test subclasses without the SQL Server lock statements); only the user store
   is a fake. The spec said "in-memory fakes".
