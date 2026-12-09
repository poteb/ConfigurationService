# Mcp Server Agents

## Status
in progress  <!-- todo | in progress | blocked | done -->

## Grade
Major

## Task
Jira DARK-47 (https://fragt.atlassian.net/browse/DARK-47)
Add an MCP server to ConfigurationService so AI agents (Claude Code, Claude Desktop, other MCP clients) can read and change configurations. It is a thin MCP layer on top of the Admin API (C# MCP SDK, `MapMcp()`) that calls the same services as the REST controllers; the REST API stays as it is.

- Read tools: list configurations, applications and environments; resolve a configuration for an application and environment (all `$ref` and `base` resolved); find the configurations that reference a given configuration.
- Write tools: change a configuration with a preview diff of the resolved output before save, and a check for concurrent edits.
- Non-interactive agent authentication (personal access token or OAuth) that keeps the user's `Admin`/`User` role. The guest bootstrap user cannot be used.
- No tool returns decrypted secret values; secret names only.
- Audit log of agent changes, with the agent identity.
- Environment limits for writes (for example no production writes at first).

## Notes
- Reviewers: Fable, Sol, Neon
- Admin API auth today: DB-backed session login behind `IAuthProviderSetup` (`src/Config.Admin.Api/Auth/`, `Program.cs` line ~106). ADRs 0002–0005 and `docs/plans/2026-08-04-admin-login-design.md` describe it.
- Secret names for agents: same source as the `$refs:` editor autocomplete (see `Tasks/done/20260824-105028-secret-refs-intellisense.md`).
- Glossary: `CONTEXT.md`; ADRs in `docs/adr/`.
- Spec: `docs/plans/2026-12-09-mcp-server-agents-design.md`; AI spec-review triage: `docs/plans/2026-12-09-mcp-server-agents-spec-review.md`.
- Spec approved by human review 2026-12-09, no changes.
- Plan: `docs/plans/2026-12-09-mcp-server-agents-plan.md` (12 task files); AI plan-review triage: `docs/plans/2026-12-09-mcp-server-agents-plan-review.md` (4 spec changes listed there, for confirmation in the human plan review).
- Plan approved by human review 2026-12-09, including the 4 spec changes.
- Workflow feedback:
  - Step "AI spec review" (Sol): the Codex CLI is not on PATH on this machine; only the binary bundled with the Codex desktop app exists (`%LOCALAPPDATA%\OpenAI\Codex\bin\<hash>\codex.exe`, codex-cli 0.171.0-alpha). It worked with the documented flags. Proposal: *Sol* in `df-feature` names this fallback location (or a check that installs the CLI), so an agent does not have to search the disk.
  - Step "AI spec review" (Fable): the Fable subagent's worktree (`isolation: "worktree"`) did not contain the feature-branch commits, so it reviewed the request-file text and read other files with `git show`. Proposal: *Fable* in `df-feature` tells the reviewer to `git switch --detach <feature branch>` in its own worktree first (or names the branch to read from).
  - Step "Grill" → "Write the spec": a recorded code fact was wrong ("a section with no applications / no environments applies to all"; the SQL resolution query uses inner joins). Proposal: the grilling notes give each code fact a file reference, and the spec step re-checks each one against the code.
  - Step "AI spec review": all three reviewers found the same spec-author gaps where the spec reused existing code without stating its exact rule (section precedence by `CreatedUtc`, case-sensitive vs collation name matching, middleware order). Proposal: add a spec check to `review-guide.md` and a rule for the spec author: "for every existing code path the design reuses, state its exact matching, ordering and transaction rule, verified in the code".
  - Step "AI spec review": only Fable found the equality-oracle on encrypted values through the preview's "affected" result. Proposal: add a check to `review-guide.md`: "for every redaction or secrecy rule, look for side channels (comparison results, error and problem messages, counts) that reveal the hidden value".
  - Step "AI plan review": all three reviewers found the same blocker: a hook defined in one task (run after the write) and used in another task for a check that must run before the write. Cross-task contracts were written without tracing what each side sees. Proposal: the plan step names, for every hook, callback or shared type that crosses tasks, its call order and the data state at that point, and the plan author traces one end-to-end call through the tasks before the review.
  - Step "Write the plan": many findings were unchecked code claims ("call sites compile unchanged" for method-group delegates, a private lock constant, `GETUTCDATE()` on SQLite, a `getProvider` call that does not exist). Proposal: the plan step requires a grep of the call sites or definition for every claim about existing code, with the file reference in the task's *Background*.
  - Step "AI plan review": the review found 4 gaps in the approved spec (lock coverage, stamp storage, token generation, test-host wording). Proposal: `df-feature` asks the plan triage to list spec changes for explicit confirmation in the human plan review (done here in the plan-review file).
  - Step "AI plan review" (Fable): giving the request file with the full plan text plus `git show <branch>:<path>` for the spec and code worked around the worktree issue without problems.

## Questions
