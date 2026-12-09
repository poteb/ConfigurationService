# Task 08 — Proposed Change, preview and apply

Jira DARK-47. Spec: `docs/plans/2026-12-09-mcp-server-agents-design.md`, sections *Write tools*,
*Preview result*, *Update semantics of `preview_change`*, *Proposed Change* (*Store*, *Apply*,
*Human gate*), *Affected-environment rule*, *New-problem rule*, *Encrypted headers* (*Writes*),
*Version and write serialization*, *Audit* (agent rows in the save transaction).
Depends on: task 02 (`SaveOptions`, write lock, `InTransaction`), task 03 (in-transaction
audit, `AgentsMayWrite`), task 04 (`ITokenEvents`), task 05 (host, `AgentContext`), task 07
(calculator, snapshot, fingerprint). Next: task 09.

## Goal

Agents can create and update Configuration Headers through `preview_change` → `apply_change`,
with every rule of the spec enforced server-side, in one service that task 09 reuses for
Revert.

## Files

Create (folder `src/Config.Admin.Api/Changes/`):
- `ProposedChange.cs` (owner kind + owner id, header id or null, proposed `ConfigurationHeader`,
  expected version, fingerprint, mode, change note, created/expires)
- `ProposedChangeStore.cs` (singleton; `ConcurrentDictionary<string, ProposedChange>`; `Add`,
  `TryConsume(changeId, owner, now)` → change or null, `DropForOwner(owner)`, sweep timer every
  minute; subscribes to `ITokenEvents.TokenInvalidated`)
- `ProposalBuilder.cs` (validates the agent's input and builds the proposed `ConfigurationHeader`)
- `ConfigurationChangeService.cs` (`Preview(...)`, `Apply(...)`; used by MCP and, in task 09, by
  the UI Revert)
- `PreviewResult.cs` (shape of the spec's preview result) and `ChangeRefusal.cs`
- `src/Config.Admin.Api/Mcp/Tools/WriteTools.cs` (`preview_change`, `apply_change`)
- tests: `src/Config.UnitTests/Changes/ProposedChangeStoreTests.cs`, `ProposalBuilderTests.cs`,
  `ConfigurationChangeServiceTests.cs`; `src/Config.UnitTests/Mcp/McpWriteToolsTests.cs`

Change: `src/Config.Admin.Api/Mcp/McpServerSetup.cs` (register services and `WriteTools`).

## Steps

1. `ProposedChangeStore` (tests first): random 128-bit id (hex); `TryConsume` = `TryRemove`
   then owner and expiry checks (a consumed change is gone whatever the result); two parallel
   `TryConsume` calls → exactly one gets the change; TTL 15 minutes absolute; another owner →
   null (same as unknown); `TokenInvalidated(tokenId)` drops that token's changes.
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
     (case-insensitive);
   - encryption: target header encrypted (header flag or any non-deleted section flag) →
     refusal; `EncryptAllJson` on → refusal; the proposal never sets encryption flags;
   - builds the proposed header: header active flag kept (update) or `true` (create); sections
     in list order; new sections get new ids; existing non-deleted sections not in the list are
     added with `Deleted = true`; soft-deleted sections are not touched; `CreatedUtc` stays the
     header's.
3. `ConfigurationChangeService.Preview(owner, proposal, mode, changeNote)` (unit tests with
   NSubstitute providers and the real calculator):
   - expected version ≠ current → refusal "version conflict: … changed by <author> at <time>";
   - load snapshot (`SnapshotLoader`; `SnapshotException` → refusal naming the header);
   - run the calculator (`ChangeTooLargeException` → refusal);
   - refusals: environment limit (agent mode only: every affected environment must have
     `AgentsMayWrite`), new problems (list them per configuration and pair);
   - result: group pairs with identical diff per configuration; `affectedEnvironments`,
     `refusals`, `storedOnly`; cap `changes` at 100 KB of serialized JSON (refusals and affected
     environments are never cut); `truncated` → no change id; otherwise, when there are no
     refusals, store a `ProposedChange` (fingerprint included) and return `changeId` and
     `expiresUtc`.
4. `ConfigurationChangeService.Apply(owner, changeId, actor)`:
   1. `TryConsume` → null → "change not found or expired".
   2. Owner token still has `read+write` (MCP: `AgentContext`).
   3. Fast version check (current `Version` = expected).
   4. Recompute: load a fresh snapshot, re-run `ProposalBuilder` checks that depend on the
      database (ids, names, applications/environments exist, encryption, `EncryptAllJson`),
      re-run the calculator; fingerprint ≠ stored → "the configurations changed since the
      preview; preview again". Environment limit and new problems again.
   5. Save: `InsertConfiguration(proposedHeader, ct, new SaveOptions { Mode = ConditionalUpdate
      | ConditionalCreate, ExpectedVersion, UpdatedBy = user, UpdatedByToken = token name (MCP)
      or null (UI), ChangeNote, InTransaction = async (conn, tx, ct) => { re-read the database
      stamp on (conn, tx) and compare it with the fingerprint's stamp; write the audit row with
      AuditLogConfigurationInTransaction(…, action: "Insert" | "Revert", tokenName) } })`.
      The stamp re-read needs a provider method that runs on a given connection/transaction:
      add `IAdminDataProvider.ReadStamp(DbConnection, DbTransaction, ct)` (live header
      `(Id, Version)`, application ids, environment ids + flags, `EncryptAllJson`) and use the
      same method in `SnapshotLoader` so both stamps have one source.
      `ConfigurationSaveException` → mapped refusal (version conflict, name taken, section not
      in header).
   6. Clear the dependency-graph cache (`IMemoryCache.Remove(DependencyGraphService.CacheName)`).
   7. Return `{id, name, version, updatedUtc}`.
   Unit tests: each refusal path; consumed on failure; stamp mismatch inside the transaction
   rolls back (no history row, no audit row); audit failure rolls back the save.
5. Tools (`WriteTools`):
   - `preview_change` — `[McpServerTool(ReadOnly = true)]`, `RequireScope("read+write")`,
     arguments as the spec's write-tools table, returns the preview result JSON; refusals are a
     normal result with `canApply: false` (not a tool error), input validation errors are tool
     errors.
   - `apply_change(changeId)` — `[McpServerTool(Destructive = true)]`, description starts with
     "Show the diff to the user before you call this."; `RequireScope("read+write")`.
   - Owner = `("token", tokenId)`; actor = user name + token name.
6. Integration tests (`McpWriteToolsTests`, task 05 host, SQLite-backed data):
   - happy path create and update in an environment with `AgentsMayWrite`; the UI then shows
     `UpdatedBy` + `UpdatedByToken`; an audit row with `TokenName`;
   - `read` token → tool error on both tools;
   - environment limit refusal (one affected env off), including an environment affected only
     through a transitive, differently cased reference;
   - new problem refusal; pre-existing problem does not block; removing a pair allowed unless
     referenced; rename refused while referenced;
   - stale version (save through `POST Configurations` between preview and apply) → version
     conflict; an environment flag flip between preview and apply → fingerprint refusal;
   - apply twice → second "not found"; parallel applies → one success; another token → not
     found; after regenerate of the owning token → not found; expiry (inject a clock:
     `TimeProvider` in the store) → not found;
   - foreign section id → refusal and the other header unchanged;
   - encrypted target → refusal; `EncryptAllJson` on → refusal;
   - oversized preview (many pairs) → `truncated`, no change id; > 5,000 resolutions → refusal;
   - no tool result contains a seeded decrypted value.

## Acceptance checks

- All tests green.
- Every refusal in the spec has a test; every apply re-runs every preview check.
- An agent save always has its audit row (same transaction) and its author columns.
