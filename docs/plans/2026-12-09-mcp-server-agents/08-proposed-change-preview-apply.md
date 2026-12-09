# Task 08 — Proposed Change, preview and apply

Jira DARK-47. Spec: `docs/plans/2026-12-09-mcp-server-agents-design.md`, sections *Write tools*,
*Preview result*, *Update semantics of `preview_change`*, *Proposed Change* (*Store*, *Apply*,
*Human gate*), *Affected-environment rule*, *New-problem rule*, *Encrypted headers* (*Writes*),
*Version and write serialization*, *Audit* (agent rows in the save transaction).
Depends on: task 02 (`SaveOptions` with `BeforeWrite`/`AfterWrite`, `DatabaseStamp`, server-set
`UpdateUtc`), task 03 (in-transaction audit, `AgentsMayWrite`), task 04 (`ITokenEvents`),
task 05 (host, `AgentContext` with `TokenGeneration` and `CallerIp`), task 07 (calculator,
snapshot, fingerprint). Next: task 09.

## Goal

Agents can create and update Configuration Headers through `preview_change` → `apply_change`,
with every rule of the spec enforced server-side, in one service that task 09 reuses for
Revert (agent and UI).

## Files

Create (folder `src/Config.Admin.Api/Changes/`):
- `ProposedChange.cs`: `Owner` (record `(OwnerKind Kind, string Id, string? Generation)`;
  MCP = `(Token, tokenId, tokenGeneration)`, UI = `(User, userId, null)`), `Kind` (`Change` |
  `Revert`), `HistoryId` (Revert only), header id or null, the original input (Change) or
  nothing (Revert), the proposed `ConfigurationHeader`, expected version, fingerprint, the
  `DatabaseStamp` it was computed on, mode, change note, created/expires.
- `ProposedChangeStore.cs` (singleton; `ConcurrentDictionary<string, ProposedChange>`; `Add`,
  `TryConsume(changeId, owner, now)` → change or null, `DropForOwner(kind, id)`, sweep timer
  every minute; subscribes to `ITokenEvents.TokenInvalidated`; clock = `TimeProvider`)
- `ProposalBuilder.cs` (validates the agent's input and builds the proposed header)
- `IProposalRebuilder.cs`: `Task<RebuildResult> Rebuild(ProposedChange, ConfigurationSnapshot,
  CalculatorMode, ct)`, one implementation per `Kind`; this task registers `Change` (wraps
  `ProposalBuilder`), task 09 registers `Revert` (wraps `RevertBuilder`).
- `ConfigurationChangeService.cs` (`Preview(...)`, `Apply(...)`; used by MCP and, in task 09,
  by the UI Revert)
- `PreviewResult.cs`, `ChangeRefusal.cs`
- `src/Config.Admin.Api/Mcp/Tools/WriteTools.cs` (`preview_change`, `apply_change`)
- tests: `src/Config.UnitTests/Changes/ProposedChangeStoreTests.cs`, `ProposalBuilderTests.cs`,
  `ConfigurationChangeServiceTests.cs`; `src/Config.UnitTests/Mcp/McpWriteToolsTests.cs`

Change: `src/Config.Admin.Api/Mcp/McpServerSetup.cs` (register services and `WriteTools`).

## Steps

1. `ProposedChangeStore` (tests first): random 128-bit id (hex); `TryConsume` = `TryRemove`
   then owner (all three fields) and expiry checks (a consumed change is gone whatever the
   result); two parallel `TryConsume` calls → exactly one gets the change; TTL 15 minutes
   absolute; another owner or another generation → null (same as unknown);
   `TokenInvalidated(tokenId)` drops that token's changes; a change added **after** the
   invalidation with the old generation still cannot be consumed with the new generation.
2. `ProposalBuilder` (tests first) — input: target (`name`/`id`, none for create), `newName`,
   `expectedVersion`, `sections[{id?, isActive, applications[], environments[], json}]`;
   checks (each failure is a refusal message):
   - create needs `newName` and no `expectedVersion`; update needs `expectedVersion`;
   - at least one section; each `json` parses with `JToken.Parse` and is a `JObject`; each
     section has ≥ 1 application and ≥ 1 environment; names/ids resolve (case-insensitive name)
     else "unknown application 'X'";
   - section ids: unique; each must be a non-deleted section of the target header; a create
     accepts no ids;
   - names trimmed, non-empty; create/rename name not used by another live header
     (case-insensitive; the save re-checks under the lock, task 02);
   - agent mode: target header encrypted (header flag or any non-deleted section flag) →
     refusal; `EncryptAllJson` on → refusal; the proposal never sets encryption flags;
   - builds the proposed header: header active flag and encryption flags kept (update) or
     `true`/`false` (create); sections in list order; new sections get new ids; existing
     non-deleted sections not in the list are added with `Deleted = true`; soft-deleted sections
     are not touched. `CreatedUtc`/`UpdateUtc` are set by the save (task 02, server time).
3. `ConfigurationChangeService.Preview(owner, rebuilder input, mode, changeNote)` (unit tests
   with NSubstitute providers and the real calculator):
   - expected version ≠ current → refusal "version conflict: … changed by <author> at <time>";
   - load snapshot (`SnapshotLoader`; `SnapshotException` → refusal with its message);
   - build the proposal (`ProposalBuilder` or, task 09, `RevertBuilder`);
   - run the calculator (`ChangeTooLargeException` → refusal);
   - refusals: environment limit (**agent mode only**: every affected environment **id** must
     have `AgentsMayWrite`), new problems (both modes; list them per configuration and pair);
   - `PreviewResult` properties (JSON names): `changeId?`, `expiresUtc?`, `canApply`,
     `refusals[]`, `affectedEnvironments[]` (names), `storedOnly`, `changes[]` (`configuration`,
     `encrypted`, `pairs[{application, environment}]`, `diff[{path, op, before?, after?}]`,
     `newProblems[]`), `truncated`, `omittedChanges` (count of `changes` entries left out; 0
     when not truncated). Task 11 uses these names.
   - group pairs with identical diff per configuration; cap `changes` at 100 KB of serialized
     JSON (refusals and affected environments are never cut);
   - `canApply` = no refusals and (mode = Human or not truncated). When `canApply`, store a
     `ProposedChange` (fingerprint and stamp included) and return `changeId` and `expiresUtc`.
4. `ConfigurationChangeService.Apply(owner, changeId, actor)` where `actor` = `{Username,
   TokenName?, CallerIp, Mode}` (MCP: from `AgentContext`; UI: Session user and
   `HttpContext.Connection.RemoteIpAddress`):
   1. `TryConsume` → null → "change not found or expired".
   2. MCP: the token still has `read+write` (`AgentContext`).
   3. Fast version check (current `Version` = expected; create: none).
   4. Recompute: load a fresh snapshot; `IProposalRebuilder` for the change's `Kind` re-runs its
      database-dependent checks (Change: section ids, names, applications/environments exist,
      agent-mode encryption and `EncryptAllJson`; Revert: task 09's rules) and returns the
      proposed header; re-run the calculator; fingerprint ≠ stored → "the configurations
      changed since the preview; preview again". Environment limit (agent mode) and new
      problems again.
   5. Save: `InsertConfiguration(proposedHeader, ct, new SaveOptions { Mode = ConditionalUpdate
      | ConditionalCreate, ExpectedVersion, UpdatedBy = actor.Username, UpdatedByToken =
      actor.TokenName, ChangeNote, BeforeWrite = re-read `ReadStamp(conn, tx, ct)` and compare
      with the stamp of the snapshot from step 4 (equal to the stored one, since the fingerprint
      matched); different → throw `ConfigurationSaveException(StampChanged)`, AfterWrite =
      `AuditLogInTransaction(conn, tx, "Configuration", headerId, actor.CallerIp,
      actor.Username, actor.TokenName, Kind == Revert ? "Revert" : "Insert", content)` })`.
      `ConfigurationSaveException` → mapped refusal (version conflict, name taken, section not
      in header, stamp changed → "preview again").
   6. Clear the dependency-graph cache (`IMemoryCache.Remove(DependencyGraphService.CacheName)`).
   7. Return `{id, name, version, updatedUtc}` (read after the save).
   Unit tests: each refusal path; consumed on failure; stamp mismatch in `BeforeWrite` rolls
   back (no history row, no audit row); audit failure in `AfterWrite` rolls back the save;
   human mode skips the environment limit, encryption and truncation rules.
5. Tools (`WriteTools`):
   - `preview_change` — `[McpServerTool(ReadOnly = true)]`, `RequireScope("read+write")`,
     arguments as the spec's write-tools table, returns the preview result JSON; refusals are a
     normal result with `canApply: false` (not a tool error), input validation errors are tool
     errors.
   - `apply_change(changeId)` — `[McpServerTool(Destructive = true)]`, description starts with
     "Show the diff to the user before you call this."; `RequireScope("read+write")`.
   - Owner = `(Token, tokenId, tokenGeneration)`; actor from `AgentContext`, mode `Agent`.
6. Integration tests (`McpWriteToolsTests`, task 05 host, SQLite-backed data, real audit):
   - happy path create and update in an environment with `AgentsMayWrite`; then
     `get_configuration` / `get_configuration_history` show `updatedBy` = `<user> (token:
     <name>)` and the change note; an audit row with `TokenName`; update keeps the header
     `IsActive` and encryption flags; `UpdateUtc` is the server time;
   - `read` token → tool error on both tools;
   - environment limit refusal (one affected env off), including an environment affected only
     through a transitive, differently cased reference;
   - new problem refusal; pre-existing problem does not block; removing a pair allowed unless
     referenced; rename refused while referenced; rename of an unreferenced header reports all
     its environments as affected;
   - stale version (save through `POST Configurations` between preview and apply) → version
     conflict; a change to a **referencing** header between preview and apply → fingerprint
     refusal (AC 12); an environment flag flip between preview and apply → fingerprint refusal;
   - apply twice → second "not found"; parallel applies → one success; another token → not
     found; after regenerate of the owning token → not found; expiry (fake `TimeProvider`) →
     not found;
   - foreign section id → refusal and the other header unchanged;
   - encrypted target → refusal; `EncryptAllJson` on → refusal;
   - oversized preview (many pairs) → `truncated`, `omittedChanges` > 0, no change id; > 5,000
     resolutions → refusal;
   - `tools/list` returns exactly the read tools of task 06 plus these two (task 09 adds
     `preview_revert`; it updates this assertion to the spec's full list);
   - no tool result contains a seeded decrypted value.

## Acceptance checks

- All tests green.
- Every refusal in the spec has a test; every apply re-runs every preview check.
- An agent save always has its audit row (same transaction) and its author columns.
- The stamp check runs before any write of the save.
