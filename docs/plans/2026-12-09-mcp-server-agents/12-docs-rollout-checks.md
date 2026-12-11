# Task 12 — Docs, rollout and checks

Jira DARK-47. Spec: `docs/plans/2026-12-09-mcp-server-agents-design.md`, sections *Developer
docs*, *Rollout switch and rate limit* (rollout order), *Testing* (SQL Server checklist, manual
check), *Security posture*, *Acceptance criteria* (final pass).
Depends on: tasks 01–11. Last task.

## Goal

Document how to connect an agent, make the rollout safe, and run the checks that the automated
tests cannot cover (SQL Server-specific behavior and real clients). End with an acceptance
criteria pass.

## Files

Change:
- `README.md` — new section "Connect an AI agent"
- `CLAUDE.md` — short notes: `/mcp` in Config.Admin.Api, `Mcp:Enabled`, tokens are Local-provider
  only (ADR-0006), new CreateScripts 20–23, integration tests in `src/Config.UnitTests/Mcp/`
- `src/Config.Admin.Api/appsettings.json` — confirm `"Mcp": { "Enabled": false,
  "AllowedOrigins": [] }` (added in task 04)

Create:
- `docs/plans/2026-12-09-mcp-server-agents-checklist.md` — the SQL Server checklist and the manual
  check, with a result column filled in during the test deploy (the PR links it)

## Steps

1. README "Connect an AI agent" (follow the README's existing tone and heading levels):
   - prerequisites: Admin API with SQL Server, `Auth:Provider=Local`, `Mcp:Enabled=true`
     (operator), and an Admin has turned on "Agents may write" where agents may change things;
   - create a token: user menu → Access tokens → Create (scope, expiry; value shown once);
   - Claude Code: `claude mcp add --transport http configservice https://<admin-api>/mcp --header "Authorization: Bearer cpat_…"`;
   - Claude Desktop: `claude_desktop_config.json` entry that runs the stdio-to-HTTP bridge
     (`npx mcp-remote https://<admin-api>/mcp --header "Authorization: Bearer cpat_…"`), with the
     note that the token sits in that file and that the built-in remote connectors are not
     supported;
   - the tool list (8 read tools, 3 write tools) with one line each;
   - what agents can and cannot do: no secret values, encrypted content as placeholders, no
     deletes, no flag changes, environment limit, version check, new-problem rule, preview
     before apply (the client asks you to approve `apply_change`);
   - troubleshooting: 401 after expiry, revoke or regenerate (Claude Code may show an OAuth
     discovery error) → make or regenerate a token and update the header; 404 → MCP is off;
     403 → `Origin` not allowed; 429 → rate limit;
   - revoke a token: Access tokens page; Admins: All users tab.
   - Use placeholders only (`<admin-api>`, `cpat_…`); no real host names or values.
2. `CLAUDE.md`: add the notes listed above in the existing sections (Architecture / Admin
   authentication), a few lines only.
3. Checklist file with two parts and a "result / date / by" column:
   - **SQL Server checklist** (on a copy of the test database, then on test):
     1. scripts 20–23 run without error on the existing schema, then a second time (no-op);
     2. the old binary still lists and saves configurations against the new schema;
     3. the new binary: a UI save sets `Version + 1`, `UpdatedBy`, clears `UpdatedByToken`;
     4. a UI save between an agent preview and apply → version conflict on apply;
     5. two agent previews against the same database state, then two parallel applies on
        different headers → one succeeds, the other is refused as stale ("preview again",
        because the first commit changed the stamp); a fresh preview of the second change then
        applies; no deadlock, lock wait visible; two on the same header → one success, one
        refusal; an environment or application delete running in parallel with an apply →
        the apply either commits before it or is refused (no partly deleted scope);
     6. a token of a user who is soft-deleted is gone, Restore does not bring it back; a hard
        delete of a user removes the tokens through the foreign key cascade (AC 19);
     7. reset-link redemption deletes the user's tokens;
     8. a failing audit insert (temporarily deny INSERT on `AuditLog` for the app login, or
        rename the column on a scratch copy) rolls the agent save back;
     9. `LastUsedUtc` changes at most once per minute under load.
   - **Manual check on test** (spec *Testing*): Claude Code and Claude Desktop (bridge) connect
     with a token; `tools/list`; `resolve_configuration`; `preview_change` then `apply_change`
     in the test environment (with "Agents may write" on); the UI history shows
     `<user> (token: <name>)`; apply refused for an environment with the flag off; neither
     client sends an `Origin` header (check the Admin API log or a proxy).
4. Rollout notes in the PR body (from the spec): run scripts 20–23 first (additive), deploy the
   binary with `Mcp:Enabled=false`, enable MCP on test, an Admin turns on "Agents may write" for
   the test environment only, run the checklist, later decisions per environment.
5. Final acceptance pass: go through the spec's 22 acceptance criteria and note for each the test
   (file and test name) or checklist item that proves it; add the table to the checklist file.
   Fix any gap before the PR.

## Acceptance checks

- README and CLAUDE.md updated; no host names, credentials or customer data in any doc.
- Checklist file committed; every acceptance criterion maps to a test or a checklist item.
- `dotnet build`, `dotnet test`, and the WebClient `check`, `test`, `test:e2e`, `build` green.
