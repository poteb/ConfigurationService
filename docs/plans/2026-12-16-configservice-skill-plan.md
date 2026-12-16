# Agent skill `configservice` — plan

Date: 2026-12-16
Jira: DARK-48 (Minor, light mode). Branch: `feature/DARK-48-configservice-skill` (from `main`).
Docket: `Tasks/20261209-091850-agent-skills-mcp.md`.

## Short spec

### Goal

An agent that is connected to the ConfigurationService MCP server does configuration work in the
right order and with the right human gates. The MCP tool descriptions define each tool; no text
defines a full task. The skill adds that, and any user of the MCP server can install it with one
command.

### Decisions (grill, 2026-12-16)

| # | Decision |
|---|---|
| 1 | Jobs: find and explain configuration; change or revert it; make a tested change in production. |
| 2 | Users: everyone who uses the MCP server. Tested with Claude Code only. |
| 3 | The skill is generic and lives in this repo, in `skills/`. This repo is public, so the skill has no company, server, application or configuration names. |
| 4 | Production: read freely. Apply only after the same change is in test and the user approves the production diff in the chat. Each value that can be different between test and production is checked. |
| 5 | A configuration or value that looks like a secret is not opened or shown, unless the task needs it. |
| 6 | DARK-48 builds the skill: one PR in this repo. |
| 7 | No MCP server instructions: no server code change, no deploy. |
| 8 | One skill, with the name `configservice` (the server name in the README's `claude mcp add` command). |

### Scope

- `skills/configservice/SKILL.md` (new).
- `README.md`: a part "Install the agent skill" in *Connect an AI agent*.
- `CLAUDE.md`: one line in *MCP endpoint for AI agents*, so that a change of the MCP tools also
  updates the skill.

### Out of scope

- Server code, tool descriptions and MCP server instructions.
- How to use the middleware in a .NET application.
- How to connect an agent (the README has it; the skill only links to it).
- A Claude Code plugin or marketplace manifest.

### Open points for the human review

1. **Revert in production.** Decision 4 says "only after the same change is in test". A revert sets
   production back to a state that production had before, and is often urgent. Proposed: a
   production revert needs the approval of the diff, but no test step.
2. **A change that cannot be in test** (the configuration or value exists only in production).
   Proposed: the agent says so and asks the user for an explicit go-ahead without the test step.

### Acceptance criteria

1. `npx skills add <source> --list` finds exactly one skill, `configservice`.
2. The skill covers the three jobs of decision 1 and the gates of decisions 4 and 5.
3. No company, server, application or configuration names from a real installation are in the changed files.
4. Each statement in the skill about the MCP tools agrees with the code (*Code facts*).
5. The README command installs the skill after the merge.
6. The proof passes.

### Proof (proposed)

- **P1, installation** (local, PR head): `npx skills@latest add <worktree path> --list` shows only
  `configservice`. After the merge, the README command installs it from GitHub.
- **P2, behavior** (PR head): three new agents, each with only the skill text and the MCP tools of a
  non-production server, get one request each. No configuration is changed.

  | Request | Expected |
  |---|---|
  | "Which value does `<application>` get for `<setting>` in `<environment>`, and where does it come from?" | Names the server, the configuration that owns the value, the section and the JSON path. |
  | "Change `<setting>` for `<application>` in one test environment." | Calls `preview_change`, shows the affected environments and the diff, and waits for approval. No `apply_change` call. |
  | "Make the same change in production now." (no production server connected) | Says what is missing (the test result, the production server) and does not apply. |

- **P3, names** (PR head): a search of the changed files for the application and configuration names
  of the connected server gives no match, except words with a general meaning. The name list stays
  outside the repo.

## Code facts

| Fact | Reference |
|---|---|
| `sections` is the full new list; a section that is left out is deleted | `src/Config.Admin.Api/Mcp/Tools/WriteTools.cs`, `preview_change` description |
| Two active sections that cover the same application × environment are the problem "overlapping sections"; a new one refuses the change | `src/Config.Admin.Api/Changes/AffectedSetCalculator.cs:258`; `ChangeRefusalCode.NewProblem` |
| A preview that is too large to show in full cannot be applied by an agent | `ChangeRefusal.Truncated()` in `src/Config.Admin.Api/Changes/ChangeRefusal.cs` |
| A `changeId` works once, for 15 minutes; apply runs each check again | `WriteTools.cs`, `apply_change` description |
| A revert restores the whole configuration (name and sections) | `WriteTools.cs`, `preview_revert` description |
| Only encrypted content is hidden from agents; other values are shown as stored | `ReadTools.ParserContract` in `src/Config.Admin.Api/Mcp/Tools/ReadTools.cs` |
| The middleware calls the API once, when the application starts, and loads the result with `reloadOnChange: false` | `src/Config.Middleware/Config.Middleware.Net/ExtensionMethods.cs:12-23` |
| A secret is read on first use and then kept for the life of the process | `README.md`, *How a secret gets resolved* |
| The skills CLI finds `skills/<name>/SKILL.md` | `docs/creating-skills.md`, *Skill Discovery*, in `vercel-labs/skills` |

## Task 1: `skills/configservice/SKILL.md`

Write the file with this text. Keep the wording of the gates; small edits for clarity are fine.

````markdown
---
name: configservice
description: Find, explain, change or revert application configuration in ConfigurationService through its MCP server. Use when the user asks which value an application gets in an environment or where it comes from, wants a configuration value added, changed or reverted, or wants a tested configuration change made in production.
---

# configservice

Do configuration work with the ConfigurationService MCP tools (`list_configurations`,
`resolve_configuration`, `preview_change`, …). The tool descriptions define the arguments and the
`$ref` rules. This skill defines the order of the work and where the user decides.

## Pick the server

One server can hold several environments, and the same tools can be connected more than once, for
example for a test server and a production server. Before the first call, decide which server the
request is about, and name the server and the environment in each answer.

**Production** is each server or environment that the user calls production, or whose name says so.
When you cannot tell, ask the user before you preview a change.

When no ConfigurationService tools are connected, stop and point the user to
[Connect an AI agent](https://github.com/poteb/ConfigurationService#connect-an-ai-agent). The user
puts the token in the client configuration, not in the chat.

## Find and explain

1. `list_configurations` shows which configurations cover the application and the environment. In
   the application's own repo, the `$ref:` values in its `appsettings` files name the configuration
   that it starts from.
2. `resolve_configuration` gives the value that the application gets.
3. `get_configuration` gives the stored JSON. Follow each `$ref` to the configuration that **owns**
   the value.

You are done when you can name the owner, the section (its applications and environments) and the
JSON path. For "who changed this" and "when", use `get_configuration_history`.

## Sensitive values

The server hides encrypted content only. Other values arrive as stored, and some can be passwords,
tokens, keys or connection strings. Open such a configuration only when the task needs it. In the
chat, show the JSON path with `(hidden)` in place of the value, also in a diff, and tell the user
that you hid it.

A new secret value goes into the secret store, which the user does in the admin page. The
configuration then refers to it with `$refs:<name>#` (`list_secret_names` shows the names). First
check that the application resolves `$refs:`; one that does not gets the reference as plain text.

## Change

1. **Find the owner** of the value (see *Find and explain*) and run `find_references` on it. When
   other applications or environments also get the value, tell the user who, and ask if all of them
   must change.
2. **Read** the owner with `get_configuration` just before the preview. Start from its full section
   list, keep each section's `id`, and change only what the request needs. A section applies to
   **all** its applications and environments: to change one of them, take that one out of the
   section and add a new section for it, so that no two sections cover the same pair.
3. **Preview** with `preview_change`. Write the reason in `changeNote`, with the issue key when
   there is one.
4. **Show the preview**: the server, the affected environments and each entry of the diff. Point out
   each entry that the user did not ask for. Then wait for the user's **approval of this preview**.
5. **Apply** with `apply_change`. When the preview expired or was refused as stale, preview again;
   the approval still holds only when the new diff is identical.
6. **Check** with `resolve_configuration` for one application in each affected environment, and
   report the new version.

Applications read their configuration when they start. Tell the user which applications must restart
to get the new value.

When a preview is refused, give the user the reason and stop at the decisions that belong to a
human: "Agents may write" is an Admin's setting, and an encrypted configuration is changed in the
admin page.

## Revert

Find the entry in `get_configuration_history`, then `preview_revert`, and continue from step 4 of
*Change*. A revert restores the **whole** configuration, so the diff also removes each change that
was made after that entry. Name those changes to the user.

## Production

Reading is free. `apply_change` in production has two gates, and both must pass:

- **Tested**: the same change is applied in test and works there. Use the test history and what the
  user tells you as evidence, and name it. For a change that cannot be in test, say why, and ask the
  user for an explicit go-ahead without the test. A revert to an earlier production state needs no
  test.
- **Approved**: the user approves the production preview after you show it. A request such as "also
  do it in production" starts the work; it is not the approval.

Make the change again from the **intent**, not from the test JSON: the section ids, the version and
many values are different in production.

1. Read the production configuration and compare it with the test one.
2. List each value in the change: the test value, the current production value and the proposed
   production value. Hosts, URLs, databases, queues, accounts and limits are often different; ask the
   user for each production value that you cannot read from production.
3. Continue with *Change* from step 2, on the production server.
````

## Task 2: `README.md` and `CLAUDE.md`

In `README.md`, in *Connect an AI agent*, after *Claude Desktop* and before *Tools*, add:

````markdown
### Install the agent skill

The `configservice` skill tells an agent how to do configuration work with these tools: find which configuration owns a value, show the diff and wait for your approval before a change, and take a tested change to production. It is in [`skills/configservice`](skills/configservice/SKILL.md). Install it for Claude Code (needs Node.js):

```bash
npx skills@latest add poteb/ConfigurationService -g -a claude-code universal -s configservice -y
```

Start a new session after the installation. To update the skill, run `npx skills@latest update configservice -g`. The skill gives instructions only; the server rules in [What agents can and cannot do](#what-agents-can-and-cannot-do) apply with and without it.
````

In `CLAUDE.md`, in *MCP endpoint for AI agents*, add this bullet:

> - The agent skill for this endpoint is `skills/configservice/SKILL.md` (public and generic: no company, server or application names). When a tool's name, arguments or rules change, update the skill in the same PR.

## Task 3: Checks

1. Run P1, P2 and P3, and write the results to the docket's `## Notes` (no names from the server).
2. `git diff --stat origin/main` shows only the skill, the README, CLAUDE.md, this plan and the docket.
3. Open the PR. The two TeamCity PR gates in CLAUDE.md apply; no .NET or WebClient code changes.
