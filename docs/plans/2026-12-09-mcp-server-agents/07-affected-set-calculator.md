# Task 07 — Affected-set calculator

Jira DARK-47. Spec: `docs/plans/2026-12-09-mcp-server-agents-design.md`, sections
*Affected-environment rule*, *Computing the affected set* (all ten steps), *New-problem rule*,
*Encrypted headers* (resolution and diffs), *Preview result* (the `diff` format only).
Depends on: task 06 (parser redaction option, `ReferenceScanner`). Next: task 08.

## Goal

A pure, unit-tested service `AffectedSetCalculator` that, for a current header state and a
proposed one, returns: candidate headers, per-pair before/after outputs and problems, the
affected environments, new problems (with the removed-pair exemption), JSON-path diffs and a
fingerprint. No database access during the computation (it gets a loaded snapshot); no MCP
code. Task 08 calls it for preview and apply.

## Background (code facts)

- Resolution query (`DataProvider.GetConfiguration`, SqlServer): header name `=` (database
  collation, case-insensitive by default), header and section `Deleted = 0`, section
  `IsActive = 1`, inner joins on the application and environment junction rows (a section with
  no applications or no environments matches nothing), `ORDER BY c.CreatedUtc DESC`. The header
  `IsActive` flag is **not** filtered. All sections of a header share `CreatedUtc`, so overlaps
  are ambiguous.
- `Parser` (with task 06's `redactEncrypted`) calls `IDataProvider.GetConfiguration(name, appId,
  envId)`, `GetApplications`, `GetEnvironments`; throws on a referenced section whose JSON is not
  an object.
- `ReferenceScanner` (task 06) gives references by header, case-insensitive.

## Files

Create (folder `src/Config.Admin.Api/Changes/`):
- `ConfigurationSnapshot.cs` — loaded state: live headers (with non-deleted sections, decrypted),
  applications, environments (with `AgentsMayWrite`), `EncryptAllJson`, and the database stamp
  (`(Id, Version)` of every live header, application ids, environment ids + flags,
  `EncryptAllJson`).
- `SnapshotLoader.cs` — builds a `ConfigurationSnapshot` from `IAdminDataProvider` (+ settings).
  Refuses (`SnapshotException`) when a live header cannot be read: compare
  `GetAllConfigurationHeaders` with a plain id list query (add
  `IAdminDataProvider.GetLiveHeaderIds(ct)` → `SELECT Id FROM ConfigurationHeaders WHERE
  Deleted = 0`; File provider: from its files).
- `SnapshotDataProvider.cs` — `IDataProvider` over a snapshot (+ optional replacement header):
  `GetConfiguration(name, appId, envId)` with the SQL rule above (case-insensitive name; among
  matching sections, if more than one → report ambiguity to the caller through a callback and
  return the first by `Id` ordinal, so the output is deterministic); `GetApplications`,
  `GetEnvironments` from the snapshot; `GetApiKeys`/`GetSecretValue` throw. The snapshot holds
  section JSON already decrypted (the loader reads through `GetAllConfigurationHeaders`), so the
  provider returns the JSON as it is and keeps `IsJsonEncrypted` only as the "this is encrypted
  content" marker: the parser must never decrypt snapshot content. In agent mode the parser
  redacts on that marker; in human mode the provider returns `IsJsonEncrypted = false` so the
  parser does not try to decrypt plain text.
- `AffectedSetCalculator.cs`, `AffectedSetResult.cs` (pairs, diffs, problems, affected envs,
  candidate list, `storedOnly`, fingerprint), `JsonPathDiff.cs`, `CalculatorMode.cs`
  (`Agent` = redacted, `Human`).
- tests: `src/Config.UnitTests/Changes/SnapshotDataProviderTests.cs`,
  `AffectedSetCalculatorTests.cs`, `JsonPathDiffTests.cs`.

Change:
- `src/Config.DataProvider.Interfaces/IAdminDataProvider.cs` and both providers (`GetLiveHeaderIds`).

## Algorithm (implements spec steps 1–10)

Input: `snapshot`, `currentHeader` (null for a create), `proposedHeader`, `mode`.

1. Candidates: names = {current name, proposed name}; `C` = changed header ∪ every live header
   that references any name in the set, transitively (`ReferenceScanner` over the snapshot;
   the changed header's own references come from the **proposed** sections for "after" and the
   current ones for "before" — union both).
2. Pairs per candidate: (app, env) where the header has an active, non-deleted section listing
   both, in the before **or** after state. For the changed header, before = current sections,
   after = proposed sections; for other candidates the same sections in both states.
3. Overlaps: a pair covered by ≥ 2 active sections of one header in a state → problem
   `overlapping sections for <app> × <env>` in that state; the pair counts as affected.
4. Resolution limit: count `|pairs| × 2` before resolving; > 5,000 → throw
   `ChangeTooLargeException`.
5. Resolve each (header, pair) in both states with `IParser` (a `new Parser(snapshotProvider)`
   per state) on `{"Base":"$ref:<header name>#"}`, `redactEncrypted: mode == Agent`; remove
   `generated_timestamp_utc`; catch exceptions → problem `resolution failed: <message>` (the
   message must not contain decrypted content: use the exception type and a fixed text for
   `JsonReaderException`).
   - Agent mode, encrypted candidate header (header flag or any non-deleted section flag in
     either state): do not resolve; all its pairs affected; mark `encrypted`.
   - Agent mode: a pair of another candidate whose redacted output contains
     `<encrypted: E#` for an encrypted candidate `E` → affected.
6. Compare with `JToken.DeepEquals`; different → affected; build `JsonPathDiff`
   (`added` / `removed` / `changed`, paths `$.a.b[0]`); a pair present only before → one
   `removed` entry for `$`; only after → one `added` entry for `$`.
7. Affected environments = environments of affected pairs (names), sorted.
8. Problems: multiset per (header, pair). New problems = after − before. Exempt: for the
   **changed header's own** pairs that exist before but not after (removed coverage, old name of
   a rename), the changed header's own "Reference could not be resolved" problem for its root
   `$ref`. Never exempt for other candidates.
9. `storedOnly` = no affected pair and the proposal differs from the current header.
10. Fingerprint: SHA-256 (hex) over a canonical string: candidates sorted by id; per pair sorted
    by (header id, app id, env id): compared before/after output (`JToken.ToString(Formatting.None)`
    after sorting object properties recursively), sorted problems; plus the snapshot stamp. No
    change ids, times or truncation flags.

## Steps (test-first)

1. `SnapshotDataProviderTests`: selection rule — inactive section ignored, soft-deleted ignored,
   section missing the app or env ignored, empty app/env lists match nothing, name
   case-insensitive, header `IsActive=false` still resolves, overlap reported and deterministic,
   replacement header used and the old name of a renamed header resolves to nothing.
2. `JsonPathDiffTests`: nested objects, arrays, type changes, placeholder vs literal.
3. `AffectedSetCalculatorTests` (build snapshots in memory; use the real `Parser`):
   - direct and transitive referencing headers become candidates; affected envs only where the
     output changed; a referencing header with `$ref:database#` and header `Database` is found;
   - rename: referencing header gets a new problem (refused case); no references → allowed;
     create that makes a dangling `$ref` resolve → that header affected;
   - removal: section soft-deleted / set inactive / narrowed → changed header's removed pairs
     are `removed` and exempt; a referencing header that now fails → new problem;
   - overlap in the proposal → new problem; pre-existing overlap elsewhere → affected, not new;
   - encrypted: in agent mode no encrypted section's content reaches a compared output or the
     result (seed a known value in an encrypted section and scan the whole result for it);
     identity placeholders
     make `$ref:Enc#A` → `#B` a change; **guess oracle**: header X has `"x":"$ref:Enc#Pw"`,
     proposal sets `"x":"guess"` and `"x":"<the real value>"` → both report X affected with the
     same diff shape (no difference between a right and a wrong guess); encrypted candidate →
     all pairs affected, `encrypted`, no diff; human mode → real diff;
   - unchanged output → not affected, `generated_timestamp_utc` ignored;
   - exception in resolution → problem; limit → `ChangeTooLargeException`;
   - fingerprint: same input → same hash; any change of output, problem or stamp → new hash.

## Acceptance checks

- All tests green; the calculator touches no database and no MCP types.
- In agent mode no decrypted value is part of any compared output or result.
- The guess-oracle test passes.
