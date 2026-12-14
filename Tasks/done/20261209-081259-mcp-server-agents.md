# Mcp Server Agents

## Status
done  <!-- todo | in progress | blocked | done -->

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

## Proof
The proof is the one in the approved plan (task 12): `docs/plans/2026-12-09-mcp-server-agents-checklist.md`, with the SQL Server checks S1–S9, the manual client check M1–M11 (Claude Code and Claude Desktop against the test Admin API) and the map from each of the 22 acceptance criteria to a test or a checklist item. It cannot run locally: no SQL Server database and no deployed Admin API are available to the agent. It runs at the test deploy (shared steps 5–6), and the results go into the checklist file.

## Notes
- Reviewers: Fable, Sol, Neon
- Admin API auth today: DB-backed session login behind `IAuthProviderSetup` (`src/Config.Admin.Api/Auth/`, `Program.cs` line ~106). ADRs 0002–0005 and `docs/plans/2026-08-04-admin-login-design.md` describe it.
- Secret names for agents: same source as the `$refs:` editor autocomplete (see `Tasks/done/20260824-105028-secret-refs-intellisense.md`).
- Glossary: `CONTEXT.md`; ADRs in `docs/adr/`.
- Spec: `docs/plans/2026-12-09-mcp-server-agents-design.md`; AI spec-review triage: `docs/plans/2026-12-09-mcp-server-agents-spec-review.md`.
- Spec approved by human review 2026-12-09, no changes.
- Plan: `docs/plans/2026-12-09-mcp-server-agents-plan.md` (12 task files); AI plan-review triage: `docs/plans/2026-12-09-mcp-server-agents-plan-review.md` (4 spec changes listed there, for confirmation in the human plan review).
- Plan approved by human review 2026-12-09, including the 4 spec changes.
- Implementation 2026-12-09/10: tasks 01–12 done, one commit each; self-review fixes; PR #220 (https://github.com/poteb/ConfigurationService/pull/220); AI PR review by Fable, Sol, Neon, triage in `docs/plans/2026-12-09-mcp-server-agents-pr-review.md`.
- Local run (automated proof part), head after the PR-review fixes: `dotnet build src/Config.sln` 0 errors; `dotnet test` 856 passed, 0 failed; WebClient `npm run check` 0 errors, `npm test` 115 passed, `npm run test:e2e` 47 passed (warm dev server), `npm run build` OK.
- TeamCity: "Build Admin Api (pote)" and "Build Admin Client Svelte (pote)" green on the branch. "Build API (pote)" (`ConfigurationService_Build`) fails at its step "Restore" because it restores `src/Config.Admin.WebClient/Config.Admin.WebClient.sln`, which was deleted with the Blazor client (before this branch; its last green build is from 2026-03-24). The build configuration needs a fix by a human; Config.Api itself builds in `src/Config.sln`.
- Human PR review 2026-12-11: the two spec amendments from the AI PR review are accepted (history of a now-encrypted header is metadata only; a Revert never lowers encryption).
- Test deploy 2026-12-11 (head e2b2404): operator ran CreateScripts 20–23 on the test database; TeamCity Admin Api #98 and Admin Client Svelte #89 green; Octopus Test02: Admin API 0.1.0.98 (Deployments-50587), then Admin Client 0.1.0.89 (Deployments-50588), both successful. HTTP check: `/mcp` 404 (`Mcp:Enabled=false`), `/api/auth/me` 401 without a session, Swagger 200. Checklist S1–S9 and M1–M11 not run yet.
- MCP on for Test02 2026-12-11 (operator approved): Octopus project variable `Mcp:Enabled=true` scoped to Test02 only (variable set version 17), release 0.1.0.98 variables snapshot updated, redeployed (Deployments-50589). `POST /mcp` without a token now gives 401 (was 404). Production keeps the default `false`; remove or set the variable before a production deploy only after the checklist passes.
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
  - Step "Implement" (child agents): an `isolation: "worktree"` child starts at the default branch, not at the dispatcher's branch, and cannot switch to a branch that another worktree has checked out. What worked: the child runs `git switch --detach <dispatcher head SHA>` first, commits on the detached HEAD, and the dispatcher fast-forwards its branch to the child's SHA (`git merge --ff-only <sha>`), then removes the child worktree and its branch. Proposal: `df-subagent-brief` *Dispatching* describes this pattern for child implementers that must build on the dispatcher's branch.
  - Step "Implement": a session restart left a task-10 child's work uncommitted in its worktree, and the dispatcher had no record of it. Proposal: `df-subagent-brief` tells implementer children to make a WIP commit at each green checkpoint, so a cut-off run leaves a commit, not loose files.
  - Step "Implement" (WebClient tasks): on this machine the first Playwright test of each worker fails on a cold Vite dev server (> 5 s first load), also on unchanged code. Proposal: a repo `AGENTS.md` note (start `npm run dev` and warm it before `npm run test:e2e`), or raise the first-navigation timeout in `playwright.config.ts` in its own small PR.
  - Step "Self-review" (code-review skill): the Spec reviewer found two real bugs that the per-task verification (build + tests) could not: an encrypted referencing header exempt from the new-problem rule (a spec contradiction between two sections) and a name check that made agent updates of legacy duplicate names fail at apply. Proposal: the spec review checks for rules that conflict between sections (a "not resolved" rule vs a "never exempt" rule).
  - Step "AI PR review": `gh pr diff` refuses a diff over 20,000 lines (HTTP 406). Used `git diff origin/main...origin/<branch>` instead. Proposal: *AI review* in `df-feature` names this fallback.
  - Step "AI PR review" (Sol): a 1.16 MB request on stdin fails in the Codex CLI ("Input exceeds the maximum length of 1048576 characters"). The retry with a short prompt that tells Sol to read the request file worked. Proposal: *Sol* in `df-feature` uses the "Read `<request path>`" prompt when the request is over 1 MB, as the T3 delegate rule already does at 120,000 characters. Also: the Codex CLI is now on PATH (`codex-cli 0.175.0`), so the bundled-binary fallback from the spec review was not needed.
  - Step "AI PR review": all three reviewers flagged the missing `## Proof` section, but the `df-add-docket` docket template has no `## Proof` section, and no docket in `Tasks/done/` has one. Proposal: add `## Proof` to the docket template and to the clarity check, or drop the check from `review-guide.md`.
  - Step "AI PR review": the three reviewers found mostly different issues (overlap only on the missing proof, the name length and the exception texts); Sol found the most real ones (precedence vs SQL, scope-delete stamp, reset atomicity, Windows header splitting in the Claude Desktop example). Keep three reviewers for Major.
  - Step "TeamCity build" (shared step 2): one of the three build configurations of the repo was already broken on main (it restores a deleted `.sln`), and no configuration runs the .NET unit tests. Proposal: `df-build-deploy` lists per repo which configurations gate a PR, and the repo's AGENTS.md says whether TeamCity runs the tests.
- Checklist results 2026-12-11 (Test02), in `docs/plans/2026-12-09-mcp-server-agents-checklist.md`: M1–M3, M5–M11 pass; M4 partial (no Config.Api compare, no placeholder in the test data); S1–S4, S5a, S5b, S9 pass; S5c, S6, S7, S8 not run by operator decision (covered by unit tests named in the checklist). Rollback rehearsal (M11) passed.
- Main-session diff read before the merge: no blocker; three findings recorded in `docs/plans/2026-12-09-mcp-server-agents-pr-review.md`.
- Merge 2026-12-11: PR #220 squash-merged as 4b8da30 (human go-ahead "Yes, squash-merge"); worktrees and branches removed.
- Production 2026-12-14: released with DARK-52 (Admin API 0.1.0.103, Admin Client 0.1.0.97), then with DARK-50/51 (Admin API 0.1.0.105, Admin Client 0.1.0.101). At the first production deploy `Mcp:Enabled` was `false` (`/mcp` 404). Later on 2026-12-14 the operator set up an MCP client connection to production with a production token (creating a token needs the table from CreateScript 20).
- Closed 2026-12-14 after the merge (the close-before-merge step was missed). Retro: see the Jira issue.
- Open items, not part of this task: TeamCity "Build API (pote)" restores a deleted `.sln`; "Agents may write" is on for several environments on Test02 (operator to review); DARK-48 (agent skills) and DARK-49 (persist section order) are separate dockets.

## Questions
