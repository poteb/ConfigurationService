# MCP server for AI agents — design

Date: 2026-12-09
Status: Approved 2026-12-09 (spec and plan human reviews); amended by the 4 spec changes in
`2026-12-09-mcp-server-agents-plan-review.md` and by the PR-review amendments listed in
`2026-12-09-mcp-server-agents-pr-review.md` (accepted in the human PR review 2026-12-11).
Jira: DARK-47 (Major). Related: DARK-48 (agent skills, separate discussion).
Related: ADR-0002 (pluggable auth provider), ADR-0003 (DB-backed sessions),
ADR-0006 (personal access tokens, Local provider only), CONTEXT.md glossary,
`docs/plans/2026-08-04-admin-login-design.md` (the auth model this builds on), AI spec-review
triage in `2026-12-09-mcp-server-agents-spec-review.md`.

Items marked **Proposed — confirm in spec review** are implementation choices that the
grilling left open. Each one is grounded in the current code and has a reason; the human
spec review confirms or changes them. *Open points for the human review* lists the places
where the code and the decisions do not fit together cleanly.

## Goal

Let AI agents (Claude Code and Claude Desktop) read and change configurations through an MCP
server, as one Real User and with that user's Role, without weakening what the admin page
guarantees today: no decrypted secrets or encrypted content leave the server to an agent,
every agent change is audited, and a change shows its effect on the resolved output before it
is saved.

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
- A header-level history view with a "Revert to this version" button in the admin UI, with
  the same diff preview.
- Audit identity for agent changes: user + token name.
- Rollout switch `Mcp:Enabled` (default off), an `Origin` check and rate limits.
- README section "Connect an AI agent" (Claude Code and Claude Desktop).

The existing REST endpoints keep their routes and their behavior for callers (admin UI saves
stay last-save-wins). Internally, the configuration save path changes: it records the author
(see *Audit*), increments the version and takes the configuration write lock (see *Version and
write serialization*). New REST endpoints are added only for token management, the "Agents
may write" setting and the UI history/Revert.

## Out of scope

- claude.ai connectors and OAuth, including Claude Desktop's built-in remote connectors (they
  connect from Anthropic's infrastructure and expect OAuth).
- Personal Access Tokens for an OIDC Auth Provider (ADR-0006).
- A version check for admin UI saves (UI keeps last-save-wins).
- Agent deletes of any kind. Sections are soft-deleted only as part of an update (see *Update
  semantics*).
- Agent writes to secrets, applications, environments, users, API keys, settings.
- Changing the header active flag or any encryption flag through an agent.
- A persisted section order (see *Open points*).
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

Used in this spec (not new glossary terms): **affected environment**, **pair** (one
Application × Environment of one header), **resolution problem**, **version**, **Agents may
write** — defined in the sections below.

## Decisions

Numbers refer to the grilling questions (Q1–Q27) of 2026-12-09.

1. **Clients**: Claude Code and Claude Desktop, configured with a static
   `Authorization: Bearer cpat_…` header. No OAuth, no claude.ai connectors. Reason: both
   clients can send a static header (Claude Desktop through a local stdio-to-HTTP bridge, see
   *Developer docs*); OAuth would need an authorization server that the Local provider does
   not have. Any other MCP client that speaks Streamable HTTP and sends a static bearer header
   works too, but is not tested.
2. **Hosting**: `/mcp` inside Config.Admin.Api; tools call the same data providers, parser and
   reference logic as the controllers. Reason: one deployable, one database connection, one
   encryption key; the REST API stays as it is for callers.
3. **Auth** (Q3–Q6, Q12, Q16, Q23, Q24): Personal Access Tokens, a Local Auth Provider
   feature (ADR-0006). Valid only on `/mcp`. Expiry required (default 30 days, max 90). Role
   read live at each use. Scopes `read` and `read+write`. Prefix `cpat_`; the DB stores the
   SHA-256 hash only.
4. **Writes** (Q1, Q8, Q10, Q11, Q27): create and update of Configuration Headers only, always
   as preview → apply. A write is allowed only when every affected environment has "Agents
   may write" on, the header version still matches, and the change adds no new resolution
   problems. The human gate is the MCP client's permission prompt on `apply_change`.
5. **Secrets and encryption** (Q2, Q13): no tool returns a secret value or encrypted content.
   Secret names only. Values from encrypted sections show as a placeholder. Agents cannot
   create or change encrypted headers.
6. **Audit** (Q14): every agent change is audited as `<user> (token: <token name>)`; the admin
   UI history shows the same. Agents cannot edit or delete history.
7. **Revert** (Q25–Q27): whole-header revert to one header-history entry, as a forward change,
   both as an agent tool and as a UI button.
8. **Rollout** (Q17): `Mcp:Enabled` default off (`/mcp` → 404); 60 requests/min per token.
9. **Visibility** (Q19): agents see inactive headers (marked inactive), never soft-deleted
   headers or soft-deleted sections.

## Architecture

```
Claude Code / Claude Desktop (via local bridge)
   │  Streamable HTTP, Authorization: Bearer cpat_…
   ▼
Config.Admin.Api
   ├─ McpGate middleware (404 when disabled, Origin check)
   ├─ /mcp  (MapMcp, only when enabled)  ── PersonalAccessToken scheme, Agent policy
   │     └─ MCP tools (thin) ──┐
   ├─ REST controllers ────────┤  (existing, Session scheme)
   │                           ▼
   │        ConfigurationChangeService  (preview, apply, revert — shared by MCP + UI revert)
   │        AffectedSetCalculator       (reference scan, resolution before/after, problems)
   │        ProposedChangeStore         (in-memory, 15 min, single-use, atomic consume)
   │        AgentReadService            (redacted reads for MCP)
   │        TokenService                (Local provider)
   ▼
IAdminDataProvider / IParser / IUserDataAccess / IAuditLogHandler  (SQL Server)
```

- **MCP is on** only when `Mcp:Enabled` is true **and** `Auth:Provider` is `Local`. Otherwise
  `/mcp` and the token endpoints return 404 (see *Rollout switch*).
- **MCP SDK wiring**: `builder.Services.AddMcpServer().WithHttpTransport(...).WithTools<...>()`
  and `app.MapMcp("/mcp").RequireAuthorization(AuthPolicies.Agent)`.
  **Proposed — confirm in spec review**: run the HTTP transport in stateless mode. Reason: no
  tool needs server-to-client requests or MCP sessions, and Proposed Changes carry their own
  id, so a recycle never strands an MCP session.
- **Thin tools**: each tool class only maps MCP arguments to a service call and the result
  back. All rules (scope, environment limit, encryption, version, problems, audit) live in the
  services, so the UI Revert endpoints and the MCP tools share one implementation.
- **JSON options**: Program.cs sets `ReferenceHandler.Preserve` on the minimal-API JSON options.
  The plan must verify that this does not reach the MCP JSON-RPC serializer (it would add
  `$id` fields to tool results); if it does, the MCP server gets its own serializer options.
- **CORS**: `app.UseCors("allowall")` is global today. **Proposed — confirm in spec review**:
  switch to endpoint CORS — `app.UseCors()` plus `.RequireCors("allowall")` on
  `MapControllers()` — so `/mcp` gets no CORS headers. The REST endpoints keep the same CORS
  behavior.
- **Origin check** (MCP Streamable HTTP transport rule): a request to `/mcp` with an `Origin`
  header that is not in `Mcp:AllowedOrigins` (default empty) gets 403. A request without
  `Origin` passes. **Proposed — confirm in spec review**; the manual check confirms that Claude
  Code and the Claude Desktop bridge send no `Origin`.
- **Data provider**: tokens need user storage, which only the SQL Server provider has
  (ADR-0005). The File provider gets `NotSupportedException` stubs for the new data-access
  methods; with MCP on and the File provider, startup fails fast with a clear message.

### Middleware order

```
UseMcpGate            404 for /mcp and api/tokens* when MCP is off; 403 on a bad Origin
UseCors()             endpoint CORS (REST only)
UseAuthentication()   default = policy scheme: "Bearer cpat_…" → PersonalAccessToken, else LocalSession
UseRateLimiter()      moved here (was after UseAuthorization)
UseAuthorization()
```

- The default authentication scheme becomes a **policy scheme** that forwards a bearer value
  starting with `cpat_` to the `PersonalAccessToken` scheme and everything else to the
  existing `LocalSession` scheme. So the token is known before the rate limiter runs, and the
  Session handler never sees a token.
- Every existing policy (`RealUser`, `AdminOnly`, `GuestOnly`, the fallback) sets
  `AuthenticationSchemes = LocalSession`, so a token identity never satisfies a REST
  endpoint (401). The new `Agent` policy sets `AuthenticationSchemes = PersonalAccessToken`, so
  a Session never satisfies `/mcp` (401). Anonymous REST endpoints (`api/auth/provider`,
  login, redeem) stay anonymous: an agent bearer there establishes no identity.
- Moving `UseRateLimiter()` before `UseAuthorization()` does not change the existing `auth`
  policy on login/redeem (partitioned by IP, endpoint metadata).

## Personal Access Tokens

### Lifecycle

- **Create** (owner, logged in with a Session): name, scope (`read` | `read+write`), expiry in
  days (default 30, 1–90). The response returns the token value once. It is never shown
  again.
- **Use**: an agent sends `Authorization: Bearer cpat_…` to `/mcp`. Each use reads the user
  row live: a soft-deleted or deleted user, or the guest user, gets 401. The token carries
  the user's current Role, not the Role at creation.
- **Regenerate** (owner only, Q24): new value under the same name and scope, same row `Id`;
  the old value stops at once; a new expiry is chosen (default 30, max 90); the value is shown
  once. Regenerate works on an expired token too. Regenerate also drops the token's pending
  Proposed Changes.
- **Revoke**: the owner revokes own tokens; an Admin revokes any token (All-users view, Q23).
  Revoke deletes the row; the next request with that value gets 401.
- **Expiry**: authoritative at validation time. No non-expiring tokens.
- **User delete** (Q6): soft delete and hard delete of a user delete all the user's tokens
  (same as Sessions, ADR-0003). Restore does not bring tokens back.
- **Guest**: the guest user cannot create tokens (the token endpoints need a Real User), and
  validation rejects a token whose user is the guest (defensive).
- **Atomicity**: create and regenerate run in one transaction that re-checks inside it that the
  owner is live (`Deleted = 0`, not guest, row locked with `UPDLOCK`) and, for create, that the
  user has fewer than the maximum number of tokens. So a create that races a user soft delete
  cannot leave a token behind for a later Restore.

**Proposed — confirm in spec review**:

- Token name: trimmed, 1–50 characters, letters, digits and `. - _`; unique per user
  (case-insensitive). Reason: the name is the human handle on the page and part of the audit
  identity, so it must be short, safe to display and unambiguous per user.
- At most 10 tokens per user. Reason: bounds the table and the All-users view; enough for
  several machines and clients.
- Expired tokens stay in the owner's list, marked "Expired", so the owner can regenerate or
  delete them. Tokens expired more than 30 days ago are deleted opportunistically (on token
  creation, bounded `DELETE TOP (n)`, as for Sessions).
- **Password reset and password change**: redeeming a reset link deletes all the user's tokens
  (a reset is used after a compromise, and an attacker could have created a token; same rule as
  Sessions). An own password change keeps the tokens (the owner sees and manages them on the
  same page; rotating a password must not break every agent).

### Format and storage (Q16)

- Value: `cpat_` + 256 random bits, base64url (≈ 48 characters). The prefix makes leaked
  tokens easy to find with secret scanners and routes the value to the right scheme.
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

- New authentication scheme `PersonalAccessToken` (`PersonalAccessTokenAuthenticationHandler`)
  and the forwarding policy scheme, both registered by `LocalAuthProviderSetup.ConfigureAuthentication`.
  Claims: `name`, `role`, `userId` (same contract as Sessions), plus `tokenId`, `tokenName`,
  `tokenScope`. No `guest` claim is ever issued.
- New policy `AuthPolicies.Agent` (scheme `PersonalAccessToken` only). `/mcp` requires it.
- Scope check: read tools need `read` or `read+write`; `preview_change`, `preview_revert` and
  `apply_change` need `read+write`. A missing scope returns a tool error ("this token has
  scope read; create a read+write token to make changes").
- Role: all tools are open to both Roles (both may change configurations today). The Role is
  still carried, read live, so future Admin-only tools need no new auth work.

### UI: "Access tokens" page (Q15, Q18, Q23)

Reached from the **user menu** (`UserMenu.svelte`), not the main menu. Hidden when MCP is off.

- **My tokens** tab (every Real User): list of own tokens — name, scope, expiry (with
  "Expired" state), last used. Actions: Create (name, scope, expiry days; the value is shown
  once in a copy box with "You will not see this value again"), Regenerate (choose new expiry;
  value shown once), Revoke (with confirmation).
- **All users** tab (Admin only): token name, owner, last used — nothing else (no scope, no
  expiry, Q18). Action: Revoke (with confirmation). An Admin cannot regenerate another
  user's token.
- The page shows a short "Connect an AI agent" hint with the `claude mcp add` command and a
  link to the README section.

### REST endpoints (Session auth)

**Proposed — confirm in spec review** (routes follow `api/auth` / `api/users`). The token
controller is part of the Local provider feature: `IAuthProviderSetup` has no endpoint hook
today, so the controller is a normal controller, and `McpGate` returns 404 for `api/tokens*`
when MCP is off (which includes "provider is not Local").

- `GET api/tokens` → own tokens `{id, name, scope, createdUtc, expiresUtc, lastUsedUtc}`.
- `POST api/tokens` `{name, scope, expiresInDays}` → `{id, name, scope, expiresUtc, token}`.
- `POST api/tokens/{id}/regenerate` `{expiresInDays}` → `{expiresUtc, token}`; owner only.
- `DELETE api/tokens/{id}` → owner, or Admin for any token.
- `GET api/tokens/all` (AdminOnly) → `{id, name, owner, lastUsedUtc}`.
- The anonymous `GET api/auth/provider` gains `mcpEnabled: bool`, so the SPA can hide the page.
  Accepted: this tells an anonymous caller whether MCP is on, which `/mcp` (404 or 401) tells
  anyway.

## Environment limit

### "Agents may write" (Q7)

- New per-environment setting, default **off** for existing and new environments.
- Set only by an Admin through the admin UI (environments page: a toggle column, Admin only).
  Environments are read-only for agents, so a token can never set it.
- **Proposed — confirm in spec review**: a dedicated endpoint
  `PUT environments/{id}/agents-may-write {value}` with the AdminOnly policy; the existing
  environment upsert keeps ignoring the column (it updates `Name` only today). Reason: the
  existing upsert stays open to both Roles and cannot change the flag by accident.
- Every change of the flag is audited (`EntityType` `Environment`, `Action`
  `AgentsMayWriteChanged`, content `on`/`off`).
- `list_environments` shows the flag to agents, so an agent knows where it may write.

### Affected-environment rule (Q1)

A write is allowed only when **every affected environment** has "Agents may write" on.

An environment is affected when the resolved output of **any** configuration changes in it,
including configurations that reference the changed one through `$ref` (directly or
transitively). The rule applies to agent writes only; the UI Revert by a human ignores it
(Q27). A change that affects no environment (for example a new header whose sections are all
inactive) passes the rule; the preview shows it as "stored change, no resolved output
changes".

### Computing the affected set

**Proposed — confirm in spec review.** The whole computation is one service,
`AffectedSetCalculator`, unit-tested on its own (Q20). It runs in one of two modes: **agent**
(redacted, for MCP) and **human** (unredacted, for the UI Revert).

1. **Load**: all live headers with their non-deleted sections, all applications and
   environments — once per preview. If any live header cannot be loaded or decrypted
   (`GetAllConfigurationHeaders` skips such headers today), the preview is refused ("header X
   cannot be read; fix it in the admin UI first"). Reason: a skipped header could be a
   referencing header, and missing it would hide an affected environment.
2. **Reference scan**: walk the **parsed** JSON of every non-deleted section (decrypted in
   memory where needed; JSON string escapes decoded) and match each string value with the
   parser's own two patterns (quotes and parentheses form). Header names match
   **case-insensitively** (ordinal ignore-case), which is how the SQL resolution query matches
   with the database's case-insensitive default collation. The scan result is used only to
   pick candidates; it is never returned for encrypted sections.
3. **Candidate headers** `C`: the changed header, plus every live header that references it
   directly or transitively. For a rename or a create, references to the **old** and the
   **new** name both count (a create or rename can make a dangling `$ref` resolve).
4. **Pairs** per candidate header: every Application × Environment pair for which the header
   has an active, non-deleted section **before or after** the change. Pairs with no section in
   either state cannot change and are skipped.
5. **Overlapping sections**: when two or more active, non-deleted sections of one header cover
   the same pair, the SQL query picks one arbitrarily (all sections of a header share
   `CreatedUtc`, see *Open points*). Such a pair gets the problem "overlapping sections for
   <application> × <environment>" and counts as **affected** (its output cannot be predicted).
   An overlap that the proposal creates is a new problem, so the change is refused.
6. **Resolve before and after** each (header, pair). "Resolved output of a header" = the parser
   output for the input `{"Base": "$ref:<header name>#"}`, the same resolution a middleware
   client gets for a whole-config reference. `generated_timestamp_utc` is removed.
   - Both states resolve against an **in-memory snapshot** built in step 1, through a data
     provider that answers `GetConfiguration(name, app, env)`, `GetApplications` and
     `GetEnvironments` from memory with the same selection rule as
     `DataProvider.GetConfiguration` (header not deleted; section active, not deleted, and its
     application **and** environment lists contain the pair; name matched case-insensitively).
     *After* is the same snapshot with the proposed header in place of the current one (a
     renamed header's old name resolves to nothing). One snapshot for both states means the
     comparison never mixes two database states.
   - **Agent mode (redacted)**: the parser gets a redaction option. A `$ref` that hits an
     encrypted section resolves to the identity placeholder `"<encrypted: Header#path>"` and the
     parser does not descend into that content (no decryption, no nested references, no
     problem messages from inside it). When `Base` resolves to a placeholder, the root keeps
     `"Base": "<encrypted: Header#>"` as it is instead of lifting it. The comparison uses this
     redacted output. Reason: a comparison on decrypted values would let an agent test guesses
     against an encrypted value (put `$ref:Enc#Password` in its own header, then preview
     literal guesses and watch "affected"). With identity placeholders, a literal vs a
     placeholder, or two different placeholders, always count as changed; the same placeholder
     counts as unchanged.
   - **Encrypted candidate headers** (agent mode): an encrypted header in `C` is not resolved
     at all; all its pairs count as affected and are listed as "encrypted, content hidden".
     Reason: conservative for the environment limit, and no decrypted content is compared.
     Any pair of another candidate header whose redacted output contains a placeholder of such
     an encrypted candidate header also counts as affected (its real output changes through
     the encrypted header, which the redacted comparison cannot see). Accepted: this tells the
     agent that the encrypted header references the changed one (reference structure, not
     values).
   - **Human mode** (UI Revert): no redaction; humans can read encrypted content in the UI
     today.
7. **Affected environments** = the environments of every pair whose normalized output
   (`JToken.DeepEquals`) differs, plus the pairs counted as affected in steps 5 and 6.
8. **Problems**: the parser's problem messages per pair, before and after. An exception during
   one resolution (for example a referenced section whose JSON is not an object) is caught and
   recorded as a problem for that pair.
9. **Limit**: when the number of resolutions would exceed 5,000, preview fails with
   "change affects too many configurations for an agent preview; use the admin UI". Reason:
   keeps one request bounded on a single IIS instance.
10. **Fingerprint**: a SHA-256 over a canonical form of the complete evaluation (per pair:
    header id, application id, environment id, before/after output as compared, before/after
    problems) plus the *database stamp*: every live header's `(Id, Version)`, the application
    and environment ids, every environment's "Agents may write", and `EncryptAllJson`. Response
    metadata (change id, expiry, truncation) is not part of it.

### New-problem rule (Q10)

For every pair, the after-problems minus the before-problems (multiset of messages) must be
empty. Problems that existed before do not block.

One exception, so that an update can remove coverage on purpose: for the **changed header's
own pairs** that the proposal removes (a section soft-deleted, set inactive, or narrowed; the
old name of a rename), the changed header's own "Reference could not be resolved" result is
not a problem — the diff lists the pair as "removed". Problems in **referencing** headers are
never exempt: removing a pair or renaming a header that something still references is refused
(for example: rename `Database` while `Billing` contains `$ref:Database#`).

## Encrypted headers (Q2, Q13)

**Proposed — confirm in spec review**: "encrypted" = the section's `IsJsonEncrypted` flag. A
header counts as encrypted for agents when the header flag or any of its **non-deleted**
sections' flags is set. Reason: the parser decides decryption per section, and the header flag
cascades to its sections on save, so the section flag is where the truth lives at resolve time.
Soft-deleted sections are never shown to agents and never changed by them, so they do not
count.

- **Reads**: `get_configuration` on an encrypted header returns metadata (name, sections'
  scope, flags, version) but no section JSON. `resolve_configuration` on an encrypted header
  returns `{ "encrypted": true, "problems": [] }` without parsing (no decryption).
  `get_configuration_history` applies the rule **per entry**: an entry whose header flag or
  any non-deleted section flag is set is returned as metadata only (time, author, change note,
  "encrypted"), so a header that is unencrypted today does not leak its encrypted past.
- **Resolution and diffs**: identity placeholders, as in *Computing the affected set*. Because
  the placeholder carries the path, changing `$ref:Enc#A` to `$ref:Enc#B` shows as a change.
- **Writes**: a preview is refused when the target header is encrypted, when the proposal sets
  any encryption flag, or when `Settings.EncryptAllJson` is on (a save would then encrypt the
  header and the agent could not read it back). Apply checks these again.
- **In-memory decryption**: the existing provider reads (`GetAllConfigurationHeaders`,
  `GetConfiguration(id)`, `GetHeaderHistory`) decrypt eagerly. Accepted: decrypted content
  stays inside `AgentReadService` / `AffectedSetCalculator` and is redacted before mapping to a
  tool result. A test asserts that no tool output contains a known decrypted value.

## MCP tools

All names are snake_case. Tools exclude soft-deleted headers and soft-deleted sections from
every result and count. Applications and environments are accepted by name or id
(case-insensitive name match, as the parser does); an unknown one is an error.

**Header lookup**: every tool that takes a header accepts `name` or `id`. Header names are
not unique in the database today (no unique index, and the UI does not check). When a name
matches more than one live header, the tool returns an error that lists the matching ids and
asks for the id.

Errors are MCP tool errors (`isError: true`) with a plain message that tells the agent what to
do next.

**Parser contract** (documented in the tool descriptions): references are resolved in string
property values only (`"$ref:Name#path"` and the `($ref:Name#path)` form inside a string);
`Base`/`base` is lifted at the root only; `$refs:` secret references are never resolved and
pass through as text.

### Read tools (scope `read` or `read+write`, annotation `readOnlyHint: true`)

| Tool | Input | Output |
|---|---|---|
| `list_configurations` | `filter?` (name substring) | `[{id, name, isActive, isEncrypted, sectionCount, applications[], environments[], version, updatedUtc, updatedBy}]`; `applications` / `environments` = names covered by active sections |
| `list_applications` | — | `[{id, name}]` |
| `list_environments` | — | `[{id, name, agentsMayWrite}]` |
| `get_configuration` | `name` or `id` | `{id, name, isActive, isEncrypted, version, updatedUtc, updatedBy, changeNote, sections: [{id, isActive, isEncrypted, applications[], environments[], json}]}`; `json` omitted for encrypted headers |
| `resolve_configuration` | `name` or `id`, `application`, `environment` | `{output, problems[]}`, redacted; `{encrypted: true, problems: []}` for an encrypted header |
| `find_references` | `name` or `id` | `{referencedBy[], referencedByTransitive[], references[]}` (header names) |
| `list_secret_names` | — | `[name]` |
| `get_configuration_history` | `name` or `id`, `page = 1`, `pageSize = 10 (max 50)` | `{current: {...}, entries: [{historyId, savedUtc, replacedUtc, updatedBy, changeNote, isActive, encrypted, sections: [...]}]}`; encrypted entries as metadata only |

- `find_references` uses the reference scan of `AffectedSetCalculator` (parsed JSON,
  case-insensitive, live headers, non-deleted sections), not the cached dependency graph.
  Accepted: the admin UI's Usages panel (cached graph, raw-text regex, case-sensitive) can
  show fewer references than this tool; aligning it is out of scope.
- `list_secret_names` uses the same source as the `$refs:` editor autocomplete (the secret
  header list); **Proposed — confirm in spec review**: a new names-only query
  (`ISecretDataAccess.GetSecretNames`) so that no secret value is even decrypted for this tool.
- `get_configuration_history`: a history entry is the state of the header **before** a save
  (`SnapshotToHistory` runs before each save); `replacedUtc` is when that state was replaced.
  `savedUtc` (DARK-52) is when that state was saved: the save of its `updatedBy` and
  `changeNote`; `null` for a state saved before saves recorded the author.
  `current` is the header's current state with its author and change note, so the newest change
  is visible at once. **Proposed — confirm in spec review**: the history query also returns the
  row `Id` (`ConfigurationHeaderHistory.Id`) as `historyId`, the handle for Revert.

### Write tools (scope `read+write`)

| Tool | Input | Output | Annotations |
|---|---|---|---|
| `preview_change` | `name` or `id` (omit both for a create), `expectedVersion` (omit for a create), `newName` (required for a create; optional rename), `sections: [{id?, isActive, applications[], environments[], json}]` | Preview result | `readOnlyHint: true` |
| `preview_revert` | `name` or `id`, `historyId`, `expectedVersion` | Preview result | `readOnlyHint: true` |
| `apply_change` | `changeId` | `{id, name, version, updatedUtc}` | `destructiveHint: true` |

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
  "storedOnly": false,         // true: the save changes stored data but no resolved output
  "changes": [
    {
      "configuration": "Database",
      "encrypted": false,
      "pairs": [{"application": "Billing", "environment": "test"}],
      "diff": [{"path": "$.ConnectionTimeout", "op": "changed", "before": 30, "after": 60}],
      "newProblems": []
    }
  ],
  "truncated": false
}
```

- `diff` is a JSON-path diff (`added` | `removed` | `changed`) of the compared output, built
  with Newtonsoft `JToken` (already a dependency; no diff library needed). A pair that the
  change removes from coverage shows as one `removed` entry for the root. Pairs with identical
  diffs are grouped into one entry. Reason: agents and humans read a path list more reliably
  than a text diff of large JSON, and grouping keeps the output small.
- Cap (**Proposed**: 100 KB) on `changes`. `refusals` and `affectedEnvironments` are never
  truncated. When `changes` does not fit, the result is marked `truncated`, says how many
  entries were left out, and has **no `changeId`**: a change that cannot be shown in full
  cannot be applied by an agent ("split the change or use the admin UI").
- A preview with refusals returns no `changeId`.

### Update semantics of `preview_change`

**Proposed — confirm in spec review**:

- `sections` is the complete new section list (replace semantics), at least one entry. A
  section with an `id` must be an existing, non-deleted section **of the target header**
  (unique in the list); any other id is an error, and a create accepts no ids. A section
  without `id` is new (the server makes the id). An existing non-deleted section that is not in
  the list is soft-deleted (`Deleted = true`), as the admin UI does it. Soft-deleted sections
  are left as they are.
- The save writes section rows scoped to the target header (`UPDATE … WHERE Id = @Id AND
  HeaderId = @HeaderId`; an affected-row count of 0 fails the save), so a section id of another
  header can never be changed.
- Section JSON must parse **and be a JSON object** (the parser loads referenced sections as
  `JObject`). Each section lists at least one application and one environment (a section with
  none matches nothing at resolve time).
- The save goes through the same mapping and `InsertConfiguration` as the UI save, so the
  stored shape is identical.
- Header active flag: kept as it is on update; `true` on create. Encryption flags: never set.
  Section `isActive` is content and may be changed.
- Names: trimmed, non-empty. Create and rename are refused when a live header with the same
  name exists (case-insensitive); the check runs again inside the save transaction (see
  *Version and write serialization*). This check applies to agent saves only; UI saves stay as
  they are.

## Proposed Change (Q8, Q10, Q11, Q27)

### Store

- In memory, in a `ProposedChangeStore` singleton over a `ConcurrentDictionary`, key = random
  128-bit `changeId`. Value: owner, header id, the proposed header, the expected version, the
  fingerprint and the database stamp it was computed on, created and expiry time. A timer sweep removes expired entries.
- **Owner**: for MCP, the token row `Id` plus the token's credential generation (derived from
  the stored hash, so it changes on Regenerate); for the UI Revert, the user id (any Session of
  that user). Regenerating or revoking a token drops its entries, and a preview that was in
  flight during a Regenerate cannot be applied with the new value.
- **Consume** is one atomic operation: `TryRemove(changeId)`, then the owner and expiry checks
  on the removed value. So a change can be claimed once, whatever the outcome; on failure the
  agent previews again.
- Absolute TTL 15 minutes. Another owner gets "change not found or expired" — the same message
  as an unknown id, so ids cannot be probed.
- An app-pool recycle or restart loses all Proposed Changes; the agent previews again. The
  Admin API is one IIS instance per deployment, so no shared store is needed.

### Apply

`apply_change(changeId)` re-runs every preview check; any failure refuses the apply with a
message:

1. Consume the change (above); the token still has `read+write` scope.
2. **Version** (fast fail): the target header's current version equals the expected version,
   else "version conflict: the configuration was changed by <author> at <time>; read it and
   preview again".
3. **Recompute** the whole evaluation (load, scan, resolve, problems) against the current
   database and compare the fingerprint with the preview's. A mismatch refuses: "the
   configurations changed since the preview; preview again". Reason: the version covers only
   the changed header; a referencing header, an environment flag, an application or
   environment, or `EncryptAllJson` can change in between.
4. **Preview refusals again**: encryption rules, `EncryptAllJson`, every application and
   environment in the proposal still exists, name uniqueness.
5. **Environment limit**: every affected environment has "Agents may write" on (MCP only).
6. **New-problem rule** as above.
7. **Save transaction** (*Version and write serialization*): take the write lock, recompute the
   database stamp and compare it with the one in the fingerprint, check the version and the
   name, save with the author columns, write the history snapshot and the audit row, read the
   new version, commit. Then clear the dependency-graph cache, as the controller does.

### Human gate (Q11)

The MCP client's permission prompt for `apply_change` is the human gate. `apply_change` has
`destructiveHint: true`; its description asks the agent to show the diff first. No extra
server-side confirmation step.

## Version and write serialization

**Proposed — confirm in spec review.**

- **Version** = a new `Version INT NOT NULL DEFAULT 0` column on `ConfigurationHeaders`,
  incremented by every save path in the same statement that writes the header row
  (`InsertConfiguration` and `DeleteConfiguration`). Returned to agents as a number. Reason:
  `UpdateUtc` is sent by the client, so it cannot be trusted; an INT column works on SQL Server
  and on the SQLite-backed provider tests (a `ROWVERSION` column would not), and the check is a
  plain affected-row check.
- **Save modes** of `InsertConfiguration` (new parameter object `SaveOptions`):
  - *Legacy upsert* (UI, `ExpectedVersion = null`, `Mode = Upsert`): today's behavior,
    last-save-wins.
  - *Conditional update* (agent update/revert, UI revert): `UPDATE ConfigurationHeaders SET …,
    Version = Version + 1 WHERE Id = @Id AND Version = @Expected AND Deleted = 0`; 0 rows →
    version conflict, roll back.
  - *Conditional create* (agent create): insert only when no live header with that name exists
    (case-insensitive), checked inside the transaction.
  - `SaveOptions` also carries the author (`UpdatedBy`, `UpdatedByToken`) and `ChangeNote`.
    They are written in the same statement as the header row, so the returned version is final
    and the author is in the same transaction as the content. A UI save sets `UpdatedBy` to the
    Session user and clears `UpdatedByToken` and `ChangeNote` (so a human save after an agent
    save is never shown as the agent's).
- **Write serialization**: every configuration write transaction (UI save, UI delete, agent
  apply, UI revert apply), the application and environment upserts and deletes (each delete in
  one transaction), and the "Agents may write" and settings saves first take an exclusive
  application lock (`sp_getapplock 'ConfigurationWrite', 'Exclusive', owner =
  Transaction`). Inside the agent apply transaction, under that lock, the database stamp is read
  again (before any write of the save) and compared with the stamp stored with the Proposed
  Change, so nothing that the check depends on can change
  between the check and the commit. Readers (Config.Api, the UI) are not blocked. Reason:
  admin-side writes are rare and short; serializing them is cheap and closes the race between
  the affected-set check and the commit. The lock statement sits behind a small provider
  method, so the SQLite-backed provider tests can replace it.
- Admin UI saves keep last-save-wins (out of scope), but they increment the version, so an
  agent always sees a UI save as a conflict.

## Revert (Q25–Q27)

- Granularity: a whole Configuration Header back to one header-history entry.
- A Revert is a forward change, like `git revert`: it creates a Proposed Change whose content is
  the history entry's content, and it is applied like any other change. It never deletes or
  rewrites history; the save writes a new history entry as every save does.
- **History entry check**: the entry must belong to the header (`ConfigurationHeaderHistory.HeaderId
  = header.Id`), else "history entry not found for this configuration".
- **Content restored** (**Proposed — confirm in spec review**): the name and the non-deleted
  sections of the entry (JSON, applications, environments, section active flags), keeping the
  entry's section ids. Sections that are non-deleted now but not in the entry are soft-deleted.
  The header active flag stays as it is now (agents cannot change it). A section that refers to
  an application or environment that no longer exists loses that reference; the preview shows
  the effect. Section order is not restored: the schema stores none (*Open points*).
- **Agent** (`preview_revert` → `apply_change`): same rules as any agent change — version check,
  environment limit, new-problem rule (for example a `$ref` target deleted since), and refused
  when the current header or the history entry is encrypted.
- **Admin UI**: a header-level history list on the configuration editor page. The first row is
  the current state (author, change note, time); then one row per history entry (time it was
  saved (DARK-52; `before <replaced time>` when not known), author, change note), each with a "Revert to this version" button. The button
  opens a dialog with the preview (human mode: unredacted, so encrypted headers can be reverted
  in the UI and show their diff). Apply runs the version check and the new-problem rule; the
  environment limit does not apply to humans. The existing section history panel stays.
- **UI endpoints** (**Proposed — confirm in spec review**), RealUser policy, Session auth:
  - `GET Configurations/{id}/revisions?page&pageSize` → `{current: {version, updatedUtc,
    updatedBy, changeNote}, entries: [{historyId, savedUtc, replacedUtc, updatedBy, changeNote}]}`.
  - `POST Configurations/{id}/revert/preview {historyId, expectedVersion}` → preview result.
  - `POST Configurations/revert/apply {changeId}` → `{version}`.
- **Change note**: the reverted state carries `ChangeNote = "Revert to <historyId> (<savedUtc>)"`
  (DARK-52; `(before <replacedUtc>)` when the save time is not known), which the history list and
  the audit row show.

## Audit (Q14)

- Every agent save writes an `AuditLog` row **in the save transaction** (`EntityType`
  `Configuration`, as `AuditLogHandler` writes today; `EntityId` header id; `Action` `Insert`
  or `Revert`) with `Username` = the user and the new column `TokenName` = the token name. If
  the audit insert fails, the save rolls back. The existing best-effort audit of REST saves
  stays as it is. The display form everywhere is `jdoe (token: laptop-claude)`.
- UI Revert applies write `Action` `Revert` the same way (no token name).
- Token events: `EntityType` `PersonalAccessToken`, `EntityId` token id, `Action`
  `TokenCreated`, `TokenRegenerated`, `TokenRevoked` (content: revoked by owner or by Admin
  `<name>`). Token values never appear in the audit log.
- "Agents may write" changes are audited (see *Environment limit*).
- The MCP tools cannot change environments, settings or history, so agents cannot edit or delete
  history.
- `IAuditLogHandler` (both providers) gets the token-name parameter and a variant that writes on
  a given connection and transaction.
- **Who changed what in the UI history**: new columns on `ConfigurationHeaders`: `UpdatedBy`,
  `UpdatedByToken`, `ChangeNote` (written by every save, see *Version and write
  serialization*). Each history entry then carries the author of that state. This needs code
  changes in every query with an explicit column list: `SnapshotToHistory`,
  `SnapshotToHistorySync`, `GetConfiguration(id)`, `GetAllConfigurationHeaders`. `Version` is
  excluded from the history content (a serializer setting of the history snapshot; DbModel has
no Newtonsoft reference). Old entries show "unknown". Reason: the
  history table has no actor today, and joining the audit log by time is fragile.

## Rollout switch and rate limit (Q17)

- `Mcp:Enabled` in appsettings, default `false`. MCP is on only with `Mcp:Enabled=true` and
  `Auth:Provider=Local`. Off → `McpGate` answers 404 for `/mcp` and `api/tokens*` before
  authentication (so also an anonymous request gets 404, not 401), and the SPA hides the
  Access tokens page. Existing tokens stay in the DB and work again when MCP goes back on
  (unless expired).
- Rate limits on `/mcp` (fixed window, one minute):
  - per token: 60 requests (partition = token id), for requests authenticated with a token;
  - per client IP: 60 requests, for requests to `/mcp` without a valid token (so bad or missing
    tokens are limited too). Each bad `cpat_` value costs one indexed hash lookup before the
    limit; accepted.
  - The MCP endpoint gets `RequireRateLimiting("mcp")`; the limiter runs after authentication
    (see *Middleware order*).
- Startup log line when MCP is on (`MCP endpoint enabled at /mcp`), and a warning when no
  environment has "Agents may write" on ("agents can only make changes that affect no
  environment").

**Rollout order**:

1. Run the new CreateScripts (all additive: new table, new nullable columns or columns with
   defaults). The running old binary keeps working: its queries use explicit column lists and
   its inserts get the defaults.
2. Deploy the new binary with `Mcp:Enabled=false` (UI saves now write the author columns and
   the version).
3. Enable MCP on the test deployment; an Admin turns on "Agents may write" for the test
   environment only.
4. Manual check (*Testing*). Later decisions per environment.

## Database changes (SQL Server `CreateScripts`, run manually in order)

Fresh installs get the columns in the base scripts too; the alter scripts are idempotent (same
pattern as `19_AlterAuditLog_AddUsernameAndAction.sql`) and safe to run twice.

`20_PersonalAccessTokens.sql`:

| Column      | Type                | Notes                                                   |
|-------------|---------------------|---------------------------------------------------------|
| Id          | UNIQUEIDENTIFIER PK | stays the same on Regenerate                            |
| UserId      | UNIQUEIDENTIFIER    | FK → Users ON DELETE CASCADE, indexed                   |
| Name        | NVARCHAR(50)        | CI collation; unique (`UserId`, `Name`)                 |
| TokenHash   | BINARY(32)          | SHA-256 of the value; unique index                      |
| Scope       | NVARCHAR(20)        | CHECK: `read` \| `read+write`                           |
| CreatedUtc  | DATETIME2           |                                                         |
| ExpiresUtc  | DATETIME2           | indexed                                                 |
| LastUsedUtc | DATETIME2 NULL      | updated at most once per minute                         |

`21_AlterEnvironments_AddAgentsMayWrite.sql`: `AgentsMayWrite BIT NOT NULL DEFAULT 0`
(`02_Environments.sql` updated for fresh installs).

`22_AlterConfigurationHeaders_AddVersionAndAuthor.sql`: `Version INT NOT NULL DEFAULT 0`,
`UpdatedBy NVARCHAR(100) NULL`, `UpdatedByToken NVARCHAR(50) NULL`,
`ChangeNote NVARCHAR(200) NULL` (`03_ConfigurationHeaders.sql` updated).

`23_AlterAuditLog_AddTokenName.sql`: `TokenName NVARCHAR(50) NULL` (`13_AuditLog.sql` updated).

Code: `IUserDataAccess` gets the token methods (create, get by hash with the live user, list
own, list all, regenerate, delete, delete by user, touch last-used, cleanup); the user
soft-delete path and reset redemption delete the user's tokens in the same transaction that
revokes Sessions. `DbModel.Environment` gets `AgentsMayWrite`; `DbModel.ConfigurationHeader`
gets `Version` (kept out of history content), `UpdatedBy`, `UpdatedByToken`, `ChangeNote` (Dapper maps by
column name). `IAdminDataProvider.InsertConfiguration` gets `SaveOptions`;
`GetHeaderHistory` returns the history `Id`. The SQLite schema in
`src/Config.UnitTests/SqlServer/InMemorySqlConnectionFactory.cs` gets the new columns and table.

## Developer docs (Q21)

README section "Connect an AI agent":

- Create a token on the Access tokens page (user menu).
- **Claude Code**: `claude mcp add --transport http configservice https://<admin-api>/mcp --header "Authorization: Bearer cpat_…"`.
- **Claude Desktop** (**Proposed — confirm in spec review**): Claude Desktop's local MCP
  configuration starts stdio servers, so it reaches `/mcp` through a local stdio-to-HTTP bridge
  that adds the header (for example the `mcp-remote` npm package:
  `npx mcp-remote https://<admin-api>/mcp --header "Authorization: Bearer cpat_…"` in
  `claude_desktop_config.json`). The connection runs from the developer's machine, so the
  Admin API only needs to be reachable on the internal network. Not the built-in remote
  connectors (out of scope).
- The tool list; what agents can and cannot do (no secrets, no deletes, environment limit,
  encrypted headers, version check, new-problem rule).
- An expired, revoked or regenerated token gets 401; Claude Code may then try an OAuth
  discovery and show a confusing error — make or regenerate a token and update the header.
- How to revoke a token.

## Testing (Q20)

- **Integration tests** (new): a test host of the Admin API (`WebApplicationFactory`) with the
  C# MCP client (`ModelContextProtocol` client over Streamable HTTP). They cover every tool,
  scopes (`read` token refused on write tools), token on a protected REST endpoint → 401 and
  Session on `/mcp` → 401, deleted user / expired / regenerated-away token → 401, MCP off →
  404 also without a token, bad `Origin` → 403, environment limit, encrypted placeholder (and no
  known decrypted value in any tool output, also for formerly encrypted history entries),
  version conflict, new-problem refusal, rename refused while referenced, overlapping sections,
  foreign section id refused, Revert (incl. history entry of another header refused), Proposed
  Change single-use (two parallel applies, one wins) / TTL / bound to token, 429 after 60
  requests. The user store is an in-memory fake; the configuration data providers and the
  audit handler are the real SqlServer classes on in-memory SQLite (`InMemorySqlConnectionFactory`,
  test subclasses without the SQL Server lock statements).
- **Provider tests** (existing SQLite-backed `SqlServer*Tests`, extended): `SaveOptions` modes
  (legacy upsert, conditional update with stale version, conditional create with a taken name,
  section update scoped to the header), author columns written and cleared, history snapshot
  carries the author and not `Version`, token store (create with the live-user re-check, the
  10-token limit, hash lookup, regenerate keeps `Id`, delete by user). The application lock is
  replaced in these tests (SQLite has none).
- **Unit tests**: `AffectedSetCalculator` (direct and transitive references, case-insensitive
  names, escaped strings, parentheses form, rename and create with dangling references, removed
  pairs exempt only for the changed header, overlaps, encrypted candidates, identity
  placeholders incl. the guess-oracle case, unchanged outputs, timestamp ignored, problem
  multiset, exceptions as problems, the 5,000 limit, fingerprint stability); token service
  (format, hash, expiry bounds, name rules, last-used throttle); parser redaction (incl. `Base`
  to an encrypted header); JSON-path diff; Proposed Change store (atomic consume, owner, TTL).
- **Frontend (Vitest, Playwright with mocked routes)**: Access tokens page (create shows value
  once, regenerate, revoke, Admin All-users tab shows only name/owner/last used), "Agents may
  write" toggle (Admin only), header history list with the current state first and the Revert
  dialog.
- **SQL Server checklist on the test database** (manual, recorded in the PR): scripts 20–23 run
  twice without error on a copy of the test database; the old binary still saves against the
  new schema; a UI save during an agent preview gives a version conflict on apply; two
  parallel applies serialize on the lock; a token of a soft-deleted user is gone and Restore
  does not bring it back; a failing audit insert rolls back the agent save.
  **Proposed — confirm in spec review**: a SQL Server test container for these cases is left to
  the plan as an option, not a requirement.
- **Manual check on test**: connect Claude Code and Claude Desktop (bridge) with a token,
  resolve a configuration, preview a change, apply it, see it in the UI history as
  `<user> (token: <name>)`; confirm that neither client sends an `Origin` header.

## Acceptance criteria

1. With MCP off (`Mcp:Enabled=false` or a provider other than Local), `/mcp` and the token
   endpoints return 404 (also without credentials) and the Access tokens page is hidden.
2. A Real User creates a token (name, scope, expiry 1–90 days, default 30) from the user menu;
   the value starts with `cpat_`, is shown once, and only its SHA-256 hash is in the DB.
3. Claude Code connects with `claude mcp add --transport http … --header "Authorization: Bearer cpat_…"`,
   and Claude Desktop connects through the documented bridge; both list the tools.
4. A token never establishes a REST identity: every protected REST endpoint returns 401 for it.
   A Session token is rejected on `/mcp`. An expired, revoked or regenerated-away token, a
   token of a soft-deleted or deleted user, and a guest's token are rejected on `/mcp`.
5. A Role change of the token's user takes effect on the next request.
6. Every read tool returns the documented shape; soft-deleted headers and sections never appear;
   inactive headers appear marked inactive; a duplicate name gives an error with the ids.
7. No tool output contains a secret value or decrypted content of an encrypted section;
   encrypted values resolve to `<encrypted: Header#path>`; history entries that were encrypted
   are metadata only.
8. A `read` token gets a tool error on `preview_change`, `preview_revert` and `apply_change`.
9. `preview_change` returns the affected configurations, pairs, JSON-path diffs and affected
   environments, including headers that reference the changed one transitively and with a
   different letter case.
10. A change whose affected environments include one with "Agents may write" off is refused;
    with all affected environments on, it applies.
11. A change that adds a new resolution problem in any pair is refused; a pre-existing problem
    does not block; removing a pair of the changed header is allowed unless another header
    still references it there.
12. `apply_change` with a stale version is refused with a version-conflict message, also when
    the other save came from the admin UI; a change to a referencing header or an environment
    flag between preview and apply is refused too.
13. A Proposed Change cannot be applied twice (also in parallel), after 15 minutes, or with
    another token; a truncated preview has no change id.
14. `preview_revert` + `apply_change` restores the header's content to the chosen history entry
    and adds a new history entry; no history is deleted; an entry of another header is refused.
15. The admin UI header history shows the current state first and has "Revert to this version"
    with the diff preview; it ignores the environment limit and keeps the version check and the
    new-problem rule.
16. Every agent change has an audit row with the user and token name, written in the save
    transaction, and the UI history shows `<user> (token: <name>)` for it at once.
17. Only an Admin can change "Agents may write"; it is off by default for existing and new
    environments; each change is audited.
18. The owner can regenerate (new value, same name, scope and id, old value stops at once) and
    revoke; an Admin sees all tokens (name, owner, last used only) and can revoke but not
    regenerate.
19. Soft- or hard-deleting a user deletes their tokens; Restore does not bring them back; a
    password-reset redemption deletes them; an own password change keeps them.
20. More than 60 requests per minute with one token, or from one IP without a valid token, get
    HTTP 429. A request to `/mcp` with a disallowed `Origin` gets 403.
21. The README has the "Connect an AI agent" section for Claude Code and Claude Desktop.
22. Agents cannot delete headers, change the header active flag or any encryption flag, change
    a section of another header, or write secrets, applications, environments, users, API keys
    or settings.

## ADR outcomes

- **ADR-0006 — Personal access tokens for agents (Local provider only)**: written
  (`docs/adr/0006-personal-access-tokens-local-provider.md`). Hard to reverse (stored credentials
  on developer machines), surprising (an OIDC deployment gets no agent access), and a real
  trade-off against OAuth.
- Considered, no ADR: MCP hosted inside the Admin API (easy to move to its own host later, the
  tools are thin); Proposed Changes in memory (easy to move to a table); version check for agent
  saves only (the UI can adopt it later without a data change, since the version column
  exists); the configuration write lock (an internal detail, easy to remove).

## Open points for the human review

1. **Empty application/environment lists.** The grilling notes say "a section with no
   applications / no environments applies to all". The SQL resolution query
   (`DataProvider.GetConfiguration`) uses inner joins, so such a section matches **nothing** at
   resolve time. The calculator copies the code; agent saves require at least one application
   and one environment per section. Confirm.
2. **"Encrypt all JSON".** When it is on, the UI marks every saved header as encrypted, so
   agents see placeholders everywhere and cannot write. That follows from Q2 as decided; on
   such an instance the MCP server can list names and scopes but not much more. Confirm, or
   decide that "Encrypt all JSON" is encryption at rest only (that needs a separate flag,
   because today the two cannot be told apart after a save).
3. **Section order.** `CONTEXT.md` says sections have an explicit order that affects
   resolution. The schema stores no order: `InsertConfiguration` gives every section of a
   header the same `CreatedUtc`, so when two active sections cover the same pair the SQL query
   picks one arbitrarily. This spec treats such overlaps as a problem (and refuses new ones from
   agents) instead of adding an order column. Confirm, or open a separate task for a persisted
   order (it changes the public resolution behavior).
4. **Claude Desktop bridge.** Claude Desktop needs a third-party stdio-to-HTTP bridge on each
   developer machine. Confirm that this is acceptable, or limit v1 to Claude Code.

## Security posture (accepted for v1)

- A token holder acts as the user within the token's scope until expiry or revoke; the maximum
  exposure is 90 days. Mitigations: hashed storage, `cpat_` prefix for secret scanning, last-used
  shown to the owner and Admins, Admin revoke, user delete and password reset kill tokens.
- The human gate is the MCP client's permission prompt; a client configured to auto-approve
  `apply_change` removes it. The environment limit, the new-problem rule, the version check and
  the fingerprint check stay server-side in every case.
- Prompt injection through configuration content can make an agent propose changes; the same
  server-side rules and the client prompt apply.
- Agents learn the reference structure of encrypted headers (which headers they reference), not
  their values.
- Rate limits per token and per IP; no lockout (tokens are 256-bit random).
- HTTPS is assumed to be handled by the deployment (as for the admin login).
