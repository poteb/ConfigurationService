# 0006 — Personal access tokens for agents (Local provider only)

**Status:** Accepted (2026-12-09)

## Context

AI agents (Claude Code, Claude Desktop) connect to the new MCP endpoint of the Admin API
(DARK-47). They cannot log in interactively, and they must act as one Real User with that
user's Role, so that audit and permissions stay per person. The obvious alternatives were
OAuth (what claude.ai connectors expect) or reusing Sessions. The Local Auth Provider has no
authorization server, and a Session is an 8-hour browser login (ADR-0003), not a credential
to put in an agent's config file.

## Decision

Agents authenticate with a **Personal Access Token**: a `cpat_`-prefixed, 256-bit random value
that a Real User creates for themselves, with a name, a scope (`read` or `read+write`) and a
required expiry (default 30 days, max 90). The database stores only its SHA-256 hash. Each use
reads the user row live (current Role; deleted users and the guest are refused). Tokens are
accepted only on `/mcp`, never on the REST API, and Sessions are not accepted on `/mcp`.
Deleting or soft-deleting a user deletes their tokens; Restore does not bring them back.

Tokens are a feature of the **Local** Auth Provider, like invites and reset links (ADR-0002):
the token store and its authentication handler are registered by `LocalAuthProviderSetup`, and
the token endpoints and `/mcp` answer only when the Local provider is active. A future OIDC
provider gets no tokens from this decision.

## Considered options

- **OAuth 2.1 for MCP**: what claude.ai connectors need, but the Local provider would have to
  become an authorization server (client registration, consent, refresh). Rejected for v1;
  Claude Code and Claude Desktop accept a static header.
- **Reuse Sessions / long-lived Sessions**: a browser credential with an 8-hour lifetime, valid
  on every REST endpoint. Rejected: an agent credential must be narrower (one endpoint, a scope)
  and longer-lived.
- **API keys (`X-API-Key`)**: not tied to a Real User or Role, so no per-person audit. Rejected.

## Consequences

- Agent access exists only on instances with `Auth:Provider=Local`. An OIDC deployment needs
  its own agent authentication (likely OAuth against its authority) — a new decision then.
- Tokens are hashed, unlike Sessions (raw tokens, ADR-0003): an agent token can live 90 days on
  a developer machine, so a database read must not give usable credentials.
- The token's scope and the "Agents may write" environment setting limit an agent more than
  its user; the Role still sets the upper bound.
