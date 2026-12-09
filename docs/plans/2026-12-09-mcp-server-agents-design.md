# MCP server for AI agents — design

Date: 2026-12-09
Status: Draft (brainstorm + grilling complete; AI spec review pending)
Jira: DARK-47 (Major). Related: DARK-48 (agent skills, separate discussion).
Related: ADR-0002 (pluggable auth provider), ADR-0003 (DB-backed sessions),
ADR-0006 (personal access tokens, Local provider only), CONTEXT.md glossary,
`docs/plans/2026-08-04-admin-login-design.md` (the auth model this builds on).

Items marked **Proposed — confirm in spec review** are implementation choices that the
grilling left open. Each one is grounded in the current code and has a reason; the human
spec review confirms or changes them.

## Goal

Let AI agents (Claude Code and Claude Desktop) read and change configurations through an MCP
server, as one Real User and with that user's Role, without weakening what the admin page
guarantees today: no decrypted secrets leave the server, every change is audited, and a
change shows its effect on the resolved output before it is saved.

## Scope

- A `/mcp` endpoint inside Config.Admin.Api (Streamable HTTP, official C# MCP SDK
  `ModelContextProtocol.AspNetCore`, `MapMcp()`). No new deployable.
- Read tools for configurations, applications, environments, resolution, references, secret
  names and header history.
- Write tools for creating and updating Configuration Headers through a preview → apply flow
  (Proposed Change), including Revert.
- Personal Access Tokens (Local Auth Provider only): create, list, regenerate, revoke, in a
  new "Access tokens" page in the WebClient user menu, plus an Admin "All users" view.
- A per-environment "Agents may write" setting (Admin only, default off).
- A "Revert to this version" button in the admin UI header history, with the same diff
  preview.
- Audit identity for agent changes: user + token name.
- Rollout switch `Mcp:Enabled` (default off) and a rate limit per token.
- README section "Connect an AI agent".

The existing REST endpoints stay as they are (same routes, same behavior, admin UI saves stay
last-save-wins). New REST endpoints are added only for token management, the "Agents may
write" setting and the UI Revert.

## Out of scope

- claude.ai connectors and OAuth (and therefore any client other than Claude Code / Claude
  Desktop with a static header).
- Personal Access Tokens for an OIDC Auth Provider (ADR-0006).
- A version check for admin UI saves (UI keeps last-save-wins).
- Agent deletes of any kind (headers, sections are only soft-deleted as part of an update,
  see *Proposed Change*).
- Agent writes to secrets, applications, environments, users, API keys, settings.
- Changing the header active flag or any encryption flag through an agent.
- The public Config.Api (middleware clients) — unchanged.
- Agent skills (DARK-48).

## Glossary (CONTEXT.md)

New terms, added to `CONTEXT.md`:

- **Personal Access Token** — a revocable, expiring credential that lets an agent act as one
  Real User through the MCP endpoint. _Avoid_: API key, session, PAT.
- **Proposed Change** — a create or update of a Configuration Header that has been previewed
  but not applied. _Avoid_: draft, pending edit.
- **Revert** — a forward change that sets a Header's content back to the content of one
  earlier history entry. _Avoid_: rollback, undo.

Used in this spec (not new glossary terms): **affected environment**, **resolution problem**,
**version**, **Agents may write** — defined in the sections below.

## Decisions

Numbers refer to the grilling questions (Q1–Q27) of 2026-12-09.

1. **Clients**: Claude Code and Claude Desktop, configured with a static
   `Authorization: Bearer cpat_…` header. No OAuth, no claude.ai connectors. Reason: both
   clients support a static header; OAuth would need an authorization server that the Local
   provider does not have.
2. **Hosting**: `/mcp` inside Config.Admin.Api; tools call the same data providers, parser and
   dependency-graph service as the controllers. Reason: one deployable, one database
   connection, one encryption key; the REST API stays untouched.
3. **Auth** (Q3–Q6, Q12, Q16, Q23, Q24): Personal Access Tokens, a Local Auth Provider
   feature (ADR-0006). Valid only on `/mcp`. Expiry required (default 30 days, max 90). Role
   read live at each use. Scopes `read` and `read+write`. Prefix `cpat_`; the DB stores the
   SHA-256 hash only.
4. **Writes** (Q1, Q8, Q10, Q11, Q27): create and update of Configuration Headers only, always
   as preview → apply. A write is allowed only when every affected environment has "Agents
   may write" on, the header version still matches, and the change adds no new resolution
   problems. The human gate is the MCP client's permission prompt on `apply_change`.
5. **Secrets and encryption** (Q2, Q13): no tool returns a secret value or decrypted encrypted
   content. Secret names only. Values from encrypted headers show as a placeholder. Agents
   cannot create or change encrypted headers.
6. **Audit** (Q14): every agent change is audited as `<user> (token: <token name>)`; the admin
   UI history shows the same. Agents cannot edit or delete history.
7. **Revert** (Q25–Q27): whole-header revert to one header-history entry, as a forward change,
   both as an agent tool and as a UI button.
8. **Rollout** (Q17): `Mcp:Enabled` default off (`/mcp` → 404); 60 requests/min per token.
9. **Visibility** (Q19): agents see inactive headers (marked inactive), never soft-deleted
   ones.

## Architecture

```
Claude Code / Claude Desktop
   │  Streamable HTTP, Authorization: Bearer cpat_…
   ▼
Config.Admin.Api
   ├─ /mcp  (MapMcp, only when Mcp:Enabled)  ── PersonalAccessToken auth scheme
   │     └─ MCP tools (thin) ──┐
   ├─ REST controllers ────────┤  (existing, session auth)
   │                           ▼
   │        ConfigurationChangeService  (preview, apply, revert — shared by MCP + UI revert)
   │        AffectedSetCalculator       (resolution before/after, diff, problems)
   │        ProposedChangeStore         (in-memory, 15 min, single-use)
   │        AgentReadService            (redacted reads for MCP)
   ▼
IAdminDataProvider / IParser / DependencyGraphService / IUserDataAccess  (SQL Server)
```

- **MCP SDK wiring**: `builder.Services.AddMcpServer().WithHttpTransport(...).WithTools<...>()`
  and `app.MapMcp("/mcp").RequireAuthorization(AuthPolicies.Agent)`, both only when
  `Mcp:Enabled` is true. **Proposed — confirm in spec review**: run the HTTP transport in
  stateless mode. Reason: no tool needs server-to-client requests or MCP sessions, and
  Proposed Changes carry their own id, so a recycle or a second instance never strands an MCP
  session.
- **Thin tools**: each tool class only maps MCP arguments to a service call and the result
  back. All rules (scope, environment limit, encryption, version, problems, audit) live in the
  services, so the UI Revert endpoints and the MCP tools share one implementation.
- **JSON options**: Program.cs sets `ReferenceHandler.Preserve` on the minimal-API JSON options.
  The plan must verify that this does not reach the MCP JSON-RPC serializer (it would add
  `$id` fields to tool results); if it does, the MCP server gets its own serializer options.
- **CORS**: `/mcp` has no browser clients. **Proposed — confirm in spec review**: exclude
  `/mcp` from the `allowall` CORS policy (no CORS headers on `/mcp`). Reason: removes a
  browser-based path to the endpoint at no cost.
- **Data provider**: tokens need user storage, which only the SQL Server provider has
  (ADR-0005). The File provider gets `NotSupportedException` stubs for the new data-access
  methods; with `Mcp:Enabled=true` and the File provider, startup fails fast with a clear
  message.

## Personal Access Tokens

### Lifecycle

- **Create** (owner, logged in with a Session): name, scope (`read` | `read+write`), expiry in
  days (default 30, 1–90). The response returns the token value once. It is never shown
  again.
- **Use**: an agent sends `Authorization: Bearer cpat_…` to `/mcp`. Each use reads the user
  row live: a soft-deleted or deleted user, or the guest user, gets 401. The token carries
  the user's current Role, not the Role at creation.
- **Regenerate** (owner only, Q24): new value under the same name and scope; the old value
  stops at once; a new expiry is chosen (default 30, max 90); the value is shown once.
  Regenerate works on an expired token too.
- **Revoke**: the owner revokes own tokens; an Admin revokes any token (All-users view, Q23).
  Revoke deletes the row; the next request with that value gets 401.
- **Expiry**: authoritative at validation time. No non-expiring tokens.
- **User delete** (Q6): soft delete and hard delete of a user delete all the user's tokens
  (same as Sessions, ADR-0003). Restore does not bring tokens back.
- **Guest**: the guest user cannot create tokens (the token endpoints need a Real User), and
  validation rejects a token whose user is the guest (defensive).

**Proposed — confirm in spec review**:

- Token name: trimmed, 1–50 characters, letters, digits and `. - _`; unique per user
  (case-insensitive). Reason: Regenerate keys on the name, and the name appears in the audit
  identity.
- At most 10 tokens per user. Reason: bounds the table and the All-users view; enough for
  several machines and clients.
- Expired tokens stay in the owner's list, marked "Expired", so the owner can regenerate or
  delete them. Tokens expired more than 30 days ago are deleted opportunistically (on token
  creation, bounded `DELETE TOP (n)`, as for Sessions).

### Format and storage (Q16)

- Value: `cpat_` + 256 random bits, base64url (≈ 48 characters). The prefix makes leaked
  tokens easy to find with secret scanners and lets the Session handler skip them.
- The DB stores `SHA-256(value)` only. A fast hash is enough: the value is 256-bit random, so
  a slow password hash adds nothing. (Unlike Sessions, which store raw tokens — an agent token
  lives up to 90 days on a developer machine, so a DB read must not yield usable tokens.)
- Lookup: by hash (unique index), joined to `Users` (`Deleted = 0`, not guest).
- `LastUsedUtc`: updated at most once per minute per token with a guarded update
  (`UPDATE … WHERE Id = @id AND (LastUsedUtc IS NULL OR LastUsedUtc < @now - 1 minute)`), so
  a busy agent does not write on every request.
- Values, hashes and `Authorization` headers are never written to application logs. Token
  responses set `Cache-Control: no-store`.

### Authentication on `/mcp` (Q4)

- New authentication scheme `PersonalAccessToken` (`PersonalAccessTokenAuthenticationHandler`,
  contributed by `LocalAuthProviderSetup`). Claims: `name`, `role`, `userId` (same contract as
  Sessions), plus `tokenId`, `tokenName`, `tokenScope`. No `guest` claim is ever issued.
- New policy `AuthPolicies.Agent`: authenticated by the `PersonalAccessToken` scheme only.
  `/mcp` requires it; a Session token on `/mcp` gets 401.
- The Session handler returns `NoResult` for a bearer value that starts with `cpat_` (no DB
  lookup), so a token on a REST endpoint gets 401. Tokens are valid only on `/mcp`.
- Scope check: read tools need `read` or `read+write`; `preview_change`, `preview_revert` and
  `apply_change` need `read+write`. A missing scope returns a tool error ("this token has
  scope read; create a read+write token to make changes").
- Role: all tools are open to both Roles (both may change configurations today). The Role is
  still carried, read live, so future Admin-only tools need no new auth work.

### UI: "Access tokens" page (Q15, Q18, Q23)

Reached from the **user menu** (`UserMenu.svelte`), not the main menu. Hidden when MCP is
disabled or the Auth Provider is not Local.

- **My tokens** tab (every Real User): list of own tokens — name, scope, expiry (with
  "Expired" state), last used. Actions: Create (name, scope, expiry days; the value is shown
  once in a copy box with "You will not see this value again"), Regenerate (choose new expiry;
  value shown once), Revoke (with confirmation).
- **All users** tab (Admin only): token name, owner, last used — nothing else (no scope, no
  expiry, Q18). Action: Revoke (with confirmation). An Admin cannot regenerate another
  user's token.
- The page shows a short "Connect an AI agent" hint with the `claude mcp add` command and a
  link to the README section.

### REST endpoints (session auth, Local provider)

**Proposed — confirm in spec review** (routes follow `api/auth` / `api/users`):

- `GET api/tokens` → own tokens `{id, name, scope, createdUtc, expiresUtc, lastUsedUtc}`.
- `POST api/tokens` `{name, scope, expiresInDays}` → `{id, name, scope, expiresUtc, token}`.
- `POST api/tokens/{id}/regenerate` `{expiresInDays}` → `{expiresUtc, token}`; owner only.
- `DELETE api/tokens/{id}` → owner, or Admin for any token.
- `GET api/tokens/all` (AdminOnly) → `{id, name, owner, lastUsedUtc}`.
- `GET api/auth/provider` gains `mcpEnabled: bool`, so the SPA can hide the page.
- All token endpoints return 404 when `Mcp:Enabled` is false.

## Environment limit

### "Agents may write" (Q7)

- New per-environment setting, default **off** for existing and new environments.
- Set only by an Admin through the admin UI (environments page: a toggle column, Admin only).
  Environments are read-only for agents, so a token can never set it.
- **Proposed — confirm in spec review**: a dedicated endpoint
  `PUT environments/{id}/agents-may-write {value}` with the AdminOnly policy, and the existing
  environment upsert keeps ignoring the column (it updates `Name` only today). Reason: the
  existing upsert stays open to both Roles and cannot change the flag by accident.
- `list_environments` shows the flag to agents, so an agent knows where it may write.

### Affected-environment rule (Q1)

A write is allowed only when **every affected environment** has "Agents may write" on.

An environment is affected when the resolved output of **any** configuration changes in it,
including configurations that reference the changed one through `$ref` (directly or
transitively). The rule applies to agent writes only; the UI Revert by a human ignores it
(Q27).

### Computing the affected set

**Proposed — confirm in spec review.** The whole computation is one service,
`AffectedSetCalculator`, unit-tested on its own (Q20).

1. **Candidate headers** `C`: the changed header, plus every live header that references it
   directly or transitively by `$ref`. For a rename or a create, references to the **old** and
   the **new** name both count (a create or rename can make a dangling `$ref` resolve). The
   reference scan uses the same `$ref:<name>#` pattern as `DependencyGraphService.GetReferenceMap`,
   run over all live headers, and also matches names with no header yet.
2. **Pairs** per candidate header: every Application × Environment pair for which the header
   has an active, non-deleted section **before or after** the change. Pairs with no section in
   either state cannot change and are skipped. This keeps the work far below
   `|C| × |Applications| × |Environments|`.
3. **Resolve before and after** each (header, application, environment). "Resolved output of a
   header" = the parser output for the input `{"Base": "$ref:<header name>#"}`, the same
   resolution a middleware client gets for a whole-config reference. The
   `generated_timestamp_utc` property is removed before comparison.
   - *Before* reads the database through a **per-preview memoizing data provider**: each
     `GetConfiguration(name, app, env)`, `GetApplications` and `GetEnvironments` result is read
     once per preview. Same SQL selection rule as production, far fewer queries.
   - *After* uses the same memoizing provider with an **overlay** for the changed header: for
     the changed header's name(s), section selection runs in memory over the proposed
     sections with the same rule as `DataProvider.GetConfiguration` (active, not deleted,
     section lists the application **and** the environment, newest first). A renamed header's
     old name resolves to nothing.
   - The comparison uses the full (unredacted) output, in memory only. Redaction applies only
     to what is returned (see *Encrypted headers*).
4. **Affected environments** = the environments of every pair whose normalized output
   (`JToken.DeepEquals`) differs.
5. **Problems**: the parser's problem messages are collected per pair, before and after.
6. **Limit**: when the number of resolutions would exceed 5,000, preview fails with
   "change affects too many configurations for an agent preview; use the admin UI". Reason:
   keeps one request bounded on a single IIS instance.

Note for the human review: the grilling notes say "a section with no applications / no
environments applies to all". The SQL resolution query (`DataProvider.GetConfiguration`) uses
inner joins on `ConfigurationApplications` / `ConfigurationEnvironments`, so such a section
matches **nothing** at resolve time. The calculator copies the resolution rule as the code
has it; the UI coverage display is not used. Confirm that this is the intended behavior.

## Encrypted headers (Q2, Q13)

**Proposed — confirm in spec review**: "encrypted" = the section's `IsJsonEncrypted` flag. A
header counts as encrypted for agents when the header flag or any of its sections' flags is
set. Reason: the parser decides decryption per section (`configuration.IsJsonEncrypted`), and
the header flag cascades to its sections on save, so the section flag is the one place the
truth lives at resolve time.

- **Reads**: `get_configuration` on an encrypted header returns metadata (name, sections'
  scope, flags, version) but no section JSON. `get_configuration_history` refuses encrypted
  headers (Q13).
- **Resolution**: the parser gets a redaction option. With it on, a `$ref` that hits an
  encrypted section resolves to the string `"<encrypted: HeaderName>"` instead of the
  decrypted value; no decryption runs for that reference. `resolve_configuration` on an
  encrypted header returns `{ "encrypted": true }` plus its problems, no output.
- **Diffs**: an affected pair whose header is encrypted is listed as "changed (encrypted,
  content hidden)" without a diff. A value that comes from an encrypted header shows as the
  placeholder on both sides.
- **Writes**: a preview is refused when the target header is encrypted, when the proposal sets
  any encryption flag, or when the setting "Encrypt all JSON" (`Settings.EncryptAllJson`) is
  on (a save would then encrypt the header, and the agent could not read it back).

**Open point for the human review**: when "Encrypt all JSON" is on, the UI marks every saved
header as encrypted, so agents see placeholders everywhere and cannot write. That follows from
Q2 as decided; on such an instance the MCP server can list names and scopes but not much more. Confirm that
this is acceptable, or decide that "Encrypt all JSON" is encryption at rest only (that would
need a separate flag, because today the two cannot be told apart after a save).

## MCP tools

All names are snake_case. All tools exclude soft-deleted headers. Applications and
environments are accepted by name or id (case-insensitive name match, as the parser does).
Errors are MCP tool errors (`isError: true`) with a plain message that tells the agent what to
do next.

### Read tools (scope `read` or `read+write`, annotation `readOnlyHint: true`)

| Tool | Input | Output |
|---|---|---|
| `list_configurations` | `filter?` (name substring) | `[{id, name, isActive, isEncrypted, sectionCount, applications[], environments[], version, updatedUtc, updatedBy}]`; `applications` / `environments` = names covered by active sections |
| `list_applications` | — | `[{id, name}]` |
| `list_environments` | — | `[{id, name, agentsMayWrite}]` |
| `get_configuration` | `name` | `{id, name, isActive, isEncrypted, version, updatedUtc, updatedBy, sections: [{id, isActive, applications[], environments[], json}]}`; `json` omitted for encrypted headers |
| `resolve_configuration` | `name`, `application`, `environment` | `{output, problems[]}`; redacted; `{encrypted: true, problems[]}` for an encrypted header |
| `find_references` | `name` | `{referencedBy[], referencedByTransitive[], references[]}` (header names), from `DependencyGraphService` (cached graph) |
| `list_secret_names` | — | `[name]` |
| `get_configuration_history` | `name`, `page = 1`, `pageSize = 10 (max 50)` | `[{historyId, replacedUtc, updatedBy, changeNote, isActive, sections: [...]}]`; refused for encrypted headers |

- `list_secret_names` uses the same source as the `$refs:` editor autocomplete (the secret
  header list); **Proposed — confirm in spec review**: a new names-only query
  (`ISecretDataAccess.GetSecretNames`) so that no secret value is even decrypted for this tool.
- `get_configuration_history`: a history entry is the state of the header **before** a save
  (`SnapshotToHistory` runs before each save). `replacedUtc` is when that state was replaced.
  **Proposed — confirm in spec review**: the history query also returns the row `Id`
  (`ConfigurationHeaderHistory.Id`) as `historyId`, the stable handle for Revert.

### Write tools (scope `read+write`)

| Tool | Input | Output | Annotations |
|---|---|---|---|
| `preview_change` | `name`, `expectedVersion` (`null` for a create), `newName?`, `sections: [{id?, isActive, applications[], environments[], json}]` | Preview result (below) | `readOnlyHint: true` |
| `preview_revert` | `name`, `historyId`, `expectedVersion` | Preview result | `readOnlyHint: true` |
| `apply_change` | `changeId` | `{name, version, updatedUtc}` | `destructiveHint: true` |

`apply_change` description includes: "Show the diff to the user before you call this." (Q11.)
The previews change no data, so they are marked read-only; they only hold a Proposed Change in
memory.

**Preview result** (**Proposed — confirm in spec review**):

```json
{
  "changeId": "…",            // only when canApply is true
  "expiresUtc": "…",
  "canApply": true,
  "refusals": [],              // e.g. "environment 'production' does not allow agent writes"
  "affectedEnvironments": ["test"],
  "changes": [
    {
      "configuration": "Database",
      "pairs": [{"application": "Billing", "environment": "test"}],
      "diff": [{"path": "$.ConnectionTimeout", "op": "changed", "before": 30, "after": 60}],
      "newProblems": []
    }
  ]
}
```

- `diff` is a JSON-path diff (`added` | `removed` | `changed`) of the normalized resolved
  output, built with Newtonsoft `JToken` (already a dependency; no diff library needed). Pairs
  with identical diffs are grouped into one entry. Reason: agents and humans read a path list
  more reliably than a text diff of large JSON, and grouping keeps the output small.
- The whole result is capped (**Proposed**: 100 KB); beyond the cap, entries are truncated and
  the result says how many were left out.
- A preview with refusals returns no `changeId`: the agent cannot apply it.

### Update semantics of `preview_change`

**Proposed — confirm in spec review**:

- `sections` is the complete new section list (replace semantics). A section with an existing
  `id` is updated; a section without `id` is new; an existing section that is not in the list
  is soft-deleted (`Deleted = true`), exactly as the admin UI does it. Section order is the
  list order, stored the same way a UI save stores it.
- The save goes through the same mapping and `InsertConfiguration` as the UI save, so the
  stored shape is identical. JSON must parse (same check as `ConfigurationsController`).
- Header active flag: kept as it is on update; `true` on create. Encryption flags: never set.
  Section `isActive` is content and may be changed.
- Create: refused when a live header with the same name exists (case-insensitive). Rename
  (`newName`): same check.

## Proposed Change (Q8, Q10, Q11, Q27)

### Store

- In memory (`IMemoryCache`), key = random 128-bit `changeId`. Value: owner (token id for MCP,
  user id + Session for the UI), user id, header id, the proposed header, the expected version,
  the hash of the preview result, created and expiry time.
- Absolute TTL 15 minutes. Single-use: the entry is removed when `apply_change` starts,
  whatever the outcome. On failure the agent previews again.
- Bound to its creator: another token (or another user) gets "change not found or expired" —
  the same message as an unknown id, so ids cannot be probed.
- An app-pool recycle or restart loses all Proposed Changes; the agent previews again. The
  Admin API is one IIS instance per deployment, so no shared store is needed.

### Apply

`apply_change(changeId)` runs these checks; any failure refuses the apply with a message:

1. The change exists, is not expired, and belongs to this token; the token still has
   `read+write` scope.
2. **Recompute** the affected set, diff and problems against the current database. When the
   result hash differs from the preview's, refuse: "the configurations changed since the
   preview; preview again". Reason: the version check covers only the changed header; a
   referencing header can change in between and widen the affected environments.
3. **Environment limit**: every affected environment has "Agents may write" on (MCP only).
4. **New-problem refusal** (Q10): for every pair, the after-problems minus the before-problems
   (as a multiset of messages) is empty. Problems that existed before do not block.
5. **Version check** inside the save transaction (see *Version*).
6. Save via `InsertConfiguration`, clear the dependency-graph cache (as the controller does),
   write the audit row, set the header's `UpdatedBy` / `UpdatedByToken` / `ChangeNote`.

### Human gate (Q11)

The MCP client's permission prompt for `apply_change` is the human gate. `apply_change` has
`destructiveHint: true`; its description asks the agent to show the diff first. No extra
server-side confirmation step.

## Version (concurrency check)

**Proposed — confirm in spec review**: the version is a SQL Server `ROWVERSION` column on
`ConfigurationHeaders`, returned to agents as an opaque string (hex). Reason:
`InsertConfiguration` always updates the header row (also for section-only changes), and a soft
delete updates it too, so the rowversion changes on every save path, UI included, with no code
in those paths. `UpdateUtc` is not usable: the client sends it in the request body.

- `get_configuration` and `list_configurations` return `version`.
- `preview_change` / `preview_revert` take `expectedVersion`; preview refuses at once when it
  no longer matches.
- `InsertConfiguration` gets an optional `expectedVersion` parameter (`null` = today's
  last-save-wins, used by the UI). With a value, the save transaction reads the header row
  `WITH (UPDLOCK, HOLDLOCK)` first and throws a version-conflict error when the rowversion
  differs; for a create it checks that no live header with that name exists.
- Admin UI saves keep last-save-wins (out of scope), but they do change the rowversion, so an
  agent always sees a UI save as a conflict.

## Revert (Q25–Q27)

- Granularity: a whole Configuration Header back to one header-history entry.
- A Revert is a forward change, like `git revert`: it creates a Proposed Change whose content is
  the history entry's content, and it is applied like any other change. It never deletes or
  rewrites history; the save writes a new history entry as every save does.
- **Content restored** (**Proposed — confirm in spec review**): the name and the sections
  (JSON, applications, environments, section active flags, order). Sections that exist now but
  not in the entry are soft-deleted. The header active flag stays as it is now (agents cannot
  change it). A section that refers to an application or environment that no longer exists
  loses that reference; the preview shows the effect.
- **Agent** (`preview_revert` → `apply_change`): same rules as any agent change — version check,
  environment limit, new-problem refusal (for example a `$ref` target deleted since), and
  refused when the current header or the history entry is encrypted.
- **Admin UI**: a header-level history list on the configuration editor page, one row per
  history entry (time, changed by, change note), each with a "Revert to this version" button.
  The button opens a dialog with the same preview (affected configurations and JSON-path diff).
  Apply runs the version check and the new-problem refusal; the environment limit does not
  apply to humans. **Proposed — confirm in spec review**: the existing section history panel
  stays; the header-level list is new (the UI has no header history view today).
- **UI endpoints** (**Proposed — confirm in spec review**), RealUser policy, Session auth:
  `POST Configurations/{id}/revert/preview {historyId, expectedVersion}` → preview result;
  `POST Configurations/revert/apply {changeId}` → `{version}`. The Proposed Change is bound to
  the user.
- **Change note**: the reverted state carries `ChangeNote = "Revert to <historyId> (<replacedUtc>)"`,
  which the history list and the audit row show.

## Audit (Q14)

- Every agent save writes the existing `AuditLog` row (`EntityType` configuration, `EntityId`
  header id, `Action` `Insert` or `Revert`) with `Username` = the user and the new column
  `TokenName` = the token name. The display form everywhere is `paw (token: laptop-claude)`.
- Token events are audited: `TokenCreated`, `TokenRegenerated`, `TokenRevoked` (with who revoked:
  owner or Admin). Token values never appear in the audit log.
- The MCP tools cannot change environments, settings or history, so agents cannot edit or delete
  history.
- MCP tools are not controllers, so the audit write moves into a small service that both the
  existing `AuditLogger` extension and the new services use (same "audit failure is logged,
  never fails the operation" rule).
- **Who changed what in the UI history** (**Proposed — confirm in spec review**): new columns on
  `ConfigurationHeaders`: `UpdatedBy`, `UpdatedByToken`, `ChangeNote`. Every save (UI and agent)
  sets them. `SnapshotToHistory` serializes the header row, so each history entry carries the
  author of that state with no change to the history table. Old entries show "unknown".
  Reason: the history table has no actor today, and joining the audit log by time is fragile.

## Rollout switch and rate limit (Q17)

- `Mcp:Enabled` in appsettings, default `false`. Off → `/mcp` is not mapped (404), token
  endpoints return 404, the SPA hides the Access tokens page. Existing tokens stay in the DB
  and work again when the switch goes back on (unless expired).
- Rate limit: 60 requests per minute per token (fixed window, partition = token id) on `/mcp`.
  Unauthenticated requests on `/mcp` are partitioned by client IP with the same limit. The
  existing `UseRateLimiter()` runs after `UseAuthentication()`, so the token id is known.
- Startup log line when MCP is enabled (`MCP endpoint enabled at /mcp`), and a warning when no
  environment has "Agents may write" on (agents are read-only).

Rollout order: deploy with `Mcp:Enabled=false` → run the CreateScripts → enable on the test
deployment → an Admin turns on "Agents may write" for the test environment only → manual Claude
Code check (Q20) → later decisions per environment.

## Database changes (SQL Server `CreateScripts`, run manually in order)

Fresh installs get the columns in the base scripts too; the alter scripts are idempotent (same
pattern as `19_AlterAuditLog_AddUsernameAndAction.sql`).

`20_PersonalAccessTokens.sql`:

| Column      | Type                | Notes                                                   |
|-------------|---------------------|---------------------------------------------------------|
| Id          | UNIQUEIDENTIFIER PK |                                                         |
| UserId      | UNIQUEIDENTIFIER    | FK → Users ON DELETE CASCADE, indexed                   |
| Name        | NVARCHAR(50)        | CI collation; unique (`UserId`, `Name`)                 |
| TokenHash   | BINARY(32)          | SHA-256 of the value; unique index                      |
| Scope       | NVARCHAR(20)        | CHECK: `read` \| `read+write`                           |
| CreatedUtc  | DATETIME2           |                                                         |
| ExpiresUtc  | DATETIME2           | indexed                                                 |
| LastUsedUtc | DATETIME2 NULL      | updated at most once per minute                         |

`21_AlterEnvironments_AddAgentsMayWrite.sql`: `AgentsMayWrite BIT NOT NULL DEFAULT 0`
(`02_Environments.sql` updated for fresh installs).

`22_AlterConfigurationHeaders_AddVersionAndAuthor.sql`: `RowVersion ROWVERSION`,
`UpdatedBy NVARCHAR(100) NULL`, `UpdatedByToken NVARCHAR(50) NULL`,
`ChangeNote NVARCHAR(200) NULL` (`03_ConfigurationHeaders.sql` updated).

`23_AlterAuditLog_AddTokenName.sql`: `TokenName NVARCHAR(50) NULL` (`13_AuditLog.sql` updated).

`IUserDataAccess` gets the token methods (create, get by hash with the live user, list own,
list all, regenerate, delete, delete by user, touch last-used, cleanup); `DbModel.Environment`
gets `AgentsMayWrite`; `DbModel.ConfigurationHeader` gets `Version`, `UpdatedBy`,
`UpdatedByToken`, `ChangeNote`. The user soft-delete path deletes the user's tokens in the same
transaction that revokes Sessions.

## Developer docs (Q21)

README section "Connect an AI agent": create a token on the Access tokens page, then
`claude mcp add --transport http configservice https://<admin-api>/mcp --header "Authorization: Bearer cpat_…"`;
the tool list; what agents can and cannot do (no secrets, no deletes, environment limit,
encrypted headers, version check); how to revoke a token. Skills are DARK-48.

## Testing (Q20)

- **Integration tests** (new): a test host of the Admin API (`WebApplicationFactory`) with the
  C# MCP client (`ModelContextProtocol` client over Streamable HTTP). They cover every tool,
  scopes (`read` token refused on write tools), token on REST → 401 and Session on `/mcp` → 401,
  deleted user / expired token → 401, environment limit, encrypted placeholder (and no decrypted
  value in any tool output), version conflict, new-problem refusal, Revert, Proposed Change
  single-use / TTL / bound-to-token, `Mcp:Enabled=false` → 404. **Proposed — confirm in spec
  review**: the data providers are in-memory fakes behind the interfaces (the repo has no SQL
  Server test infrastructure, see the admin-login spec); the SQL for the new scripts and the
  rowversion check is reviewed by hand and checked in the manual test.
- **Unit tests**: `AffectedSetCalculator` (direct and transitive references, rename and create
  with dangling references, pairs before/after, unchanged outputs, timestamp ignored, problem
  multiset, the 5,000 limit, in-memory section selection matches the SQL rule); token service
  (format, hash, expiry bounds, name rules, regenerate, revoke by owner/Admin, last-used
  throttle); parser redaction; JSON-path diff.
- **Frontend (Vitest, Playwright with mocked routes)**: Access tokens page (create shows value
  once, regenerate, revoke, Admin All-users tab shows only name/owner/last used), "Agents may
  write" toggle (Admin only), header history list with the Revert dialog.
- **Manual check on test**: connect Claude Code with a token, resolve a configuration, preview a
  change, apply it, see it in the UI history as `<user> (token: <name>)`.

## Acceptance criteria

1. With `Mcp:Enabled=false`, `/mcp` and the token endpoints return 404 and the Access tokens page
   is hidden.
2. A Real User creates a token (name, scope, expiry 1–90 days, default 30) from the user menu;
   the value starts with `cpat_`, is shown once, and only its SHA-256 hash is in the DB.
3. Claude Code connects with `claude mcp add --transport http … --header "Authorization: Bearer cpat_…"`
   and lists the tools.
4. A token is rejected (401) on every REST endpoint; a Session token is rejected on `/mcp`; an
   expired, revoked or regenerated-away token, a token of a soft-deleted or deleted user, and a
   guest's token are rejected on `/mcp`.
5. A Role change of the token's user takes effect on the next request.
6. Every read tool returns the documented shape; soft-deleted headers never appear; inactive
   headers appear marked inactive.
7. No tool output contains a secret value or decrypted content of an encrypted section; encrypted
   values resolve to `<encrypted: HeaderName>`; `get_configuration_history` refuses encrypted
   headers.
8. A `read` token gets a tool error on `preview_change`, `preview_revert` and `apply_change`.
9. `preview_change` returns the affected configurations, pairs, JSON-path diffs and affected
   environments, including headers that reference the changed one transitively.
10. A change whose affected environments include one with "Agents may write" off is refused; with
    all affected environments on, it applies.
11. A change that adds a new resolution problem in any pair is refused; a pre-existing problem
    does not block.
12. `apply_change` with a stale version is refused with a version-conflict message, also when the
    other save came from the admin UI.
13. A Proposed Change cannot be applied twice, after 15 minutes, or with another token.
14. `preview_revert` + `apply_change` restores the header's content to the chosen history entry
    and adds a new history entry; no history is deleted.
15. The admin UI header history has "Revert to this version" with the same diff preview; it
    ignores the environment limit and keeps the version check and new-problem refusal.
16. Every agent change has an audit row with the user and token name, and the UI history shows
    `<user> (token: <name>)`.
17. Only an Admin can change "Agents may write"; it is off by default for existing and new
    environments.
18. The owner can regenerate (new value, same name and scope, old value stops at once) and revoke;
    an Admin sees all tokens (name, owner, last used only) and can revoke but not regenerate.
19. Soft- or hard-deleting a user deletes their tokens; Restore does not bring them back.
20. More than 60 requests per minute with one token get HTTP 429.
21. The README has the "Connect an AI agent" section.
22. Agents cannot delete headers, change the header active flag or any encryption flag, or write
    secrets, applications, environments, users, API keys or settings (no such tool exists, and
    the preview refuses flag changes).

## ADR outcomes

- **ADR-0006 — Personal access tokens for agents (Local provider only)**: written
  (`docs/adr/0006-personal-access-tokens-local-provider.md`). Hard to reverse (stored credentials
  on developer machines), surprising (an OIDC deployment gets no agent access), and a real
  trade-off against OAuth.
- Considered, no ADR: MCP hosted inside the Admin API (easy to move to its own host later, the
  tools are thin); Proposed Changes in memory (easy to move to a table); version check for agent
  saves only (the UI can adopt it later without a data change, since the rowversion exists).

## Security posture (accepted for v1)

- A token holder acts as the user within the token's scope until expiry or revoke; the maximum
  exposure is 90 days. Mitigations: hashed storage, `cpat_` prefix for secret scanning, last-used
  shown to the owner and Admins, Admin revoke, user delete kills tokens.
- The human gate is the MCP client's permission prompt; a client configured to auto-approve
  `apply_change` removes it. The environment limit, the new-problem refusal and the version check
  stay server-side in every case.
- Prompt injection through configuration content can make an agent propose changes; the same
  server-side rules and the client prompt apply.
- Rate limit 60/min per token; no lockout (tokens are 256-bit random).
- HTTPS is assumed to be handled by the deployment (as for the admin login).
