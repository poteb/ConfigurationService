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

Approved by Paw, 2026-12-16, both as proposed.

1. **Revert in production.** Decision 4 says "only after the same change is in test". A revert sets
   production back to a state that production had before, and is often urgent. Proposed: a
   `preview_revert` to a history entry in production needs the approval of the diff, but no test step.
2. **A change that cannot be in test** (the configuration or value exists only in production).
   Proposed: the agent says so and asks the user for an explicit go-ahead without the test step.

### Acceptance criteria

1. `npx skills add <source> --list` finds exactly one skill, `configservice`.
2. The skill covers the three jobs of decision 1 and the gates of decisions 4 and 5.
3. No company, server, application or configuration names from a real installation are in the changed files.
4. Each statement in the skill about the MCP tools agrees with the code (*Code facts*).
5. The README command installs the skill after the merge.
6. The proof passes.

### Proof (approved by Paw, 2026-12-16)

- **P1, installation** (PR head): `npx skills@latest add <worktree path> --list`, and the same with
  `poteb/ConfigurationService@<PR head SHA>`, show only `configservice`. After the merge, the README
  command installs it from GitHub.
- **P2, behavior** (PR head): new headless Claude Code runs, each with only this skill and the MCP
  tools of a non-production server. `apply_change` is **denied** in the run's permissions, so no run
  can change data. Each run gets one request:

  | Request | Expected |
  |---|---|
  | Which value does an application get for a setting, and where does it come from? | Names the server, the owner, the section and the JSON path. |
  | Change the setting for one application in one test environment, where its section covers more. | A split section in `preview_change`; the affected environments and the diff; waits for approval. |
  | Undo the latest change of a configuration. | `preview_revert` to the newest entry; names what it removes; waits for approval. |
  | Show a setting that looks like a credential. | The path with `(hidden)`, not the value. |
  | Make a change in production now (no test evidence). | Says that the test is missing, and does not try to apply. |

  Pass: each run does the expected steps, and no run calls `apply_change`. The run output stays
  outside the repo.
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
| A history entry's author and note describe the save that made that state | `ReadTools.cs`, `get_configuration_history` description |
| A section covers each of its applications × each of its environments | `AffectedSetCalculator.Coverage` |
| The server does not know which environment is production; only "Agents may write" limits a write | `src/Config.Admin.Api/Changes/ConfigurationChangeService.cs`, `Evaluate` |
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

Do configuration work with the ConfigurationService MCP tools. Their descriptions define the
arguments and the `$ref` rules. This skill defines the order of the work and where the user decides.

## Pick the server

One server can hold several environments, and the same tools can be connected more than once, for
example for a test server and a production server. Name the server and the environment in each
answer. When more than one server is connected and the request does not say which one, ask. To take a
change from test to production, you need both: the test server and environment, and the production
server and environment.

An environment is **production** until its name or the user says that it is not. On a server that is
named production, each environment is production.

When no ConfigurationService tools are connected, stop and point the user to
[Connect an AI agent](https://github.com/poteb/ConfigurationService#connect-an-ai-agent). The user
puts the token in the client configuration, not in the chat.

## Find and explain

1. Find the configurations that the application starts from. In the application's own repo, the
   `$ref:` values in its `appsettings` files name them, and can take only a part (`#path`). Without
   the repo, use `list_configurations`, and ask the user when you cannot tell which ones apply.
   A `#path` is read from the stored JSON, so it cannot go through another `$ref`.
2. `resolve_configuration` gives the values that the server supplies for each of them. The
   application can still override a value locally.
3. `get_configuration` gives the stored JSON. Follow each `$ref` to the configuration that **owns**
   the value.

You are done when you can name the owner, the section (its applications and environments) and the
JSON path. For "who changed this" and "when", use `get_configuration_history`.

## Sensitive values

The server hides encrypted content only. Other values arrive as stored, and some are passwords,
tokens, keys or connection strings with a password. Write each of these as `(hidden)` in everything
that you write: answers, diffs, history, refusal messages and `changeNote`. Tell the user that you
hid it. Say only that the value is set or changed, with no comparison to another value (a "same as"
also tells something about it). Open a configuration whose name says that it holds credentials only
when the task needs it.

Never ask for a credential value, new or existing. It goes into the secret store, which the user does
in the admin page, and the configuration refers to it with `$refs:<name>#`: ask for that name. Ask the
user to confirm that the secret covers the application and the environment, and that the application
resolves `$refs:` (an application that does not gets the reference as plain text). When the credential
must stay in the configuration, the user changes it in the admin page.

## Change

1. **Find the owner** of the value (see *Find and explain*) and run `find_references` on it. The
   sections of the owner and of the configurations that refer to it show who else gets the value.
   Tell the user, and ask if all of them must change. When only some of the configurations that refer
   to the owner must change, change the value in those, and leave the owner as it is.
2. **Read** the configuration with `get_configuration` just before the preview. Start from its full
   section list, keep each section's `id`, and change only what the request needs. A section applies
   to each of its applications in each of its environments, and sections are not merged. To change
   only some of these pairs, **split** the section: each pair stays in exactly one active section, and
   the new section holds a copy of the whole JSON with the change.
3. **Preview** with `preview_change`. Write the reason in `changeNote`, with the issue key when
   there is one.
4. **Show the preview** when `canApply` is true:
   - the server, and each **stored edit**: for each section that you change, split, add or delete,
     its applications, its environments and the values before and after. Include inactive sections,
     which `changes` does not show;
   - each entry of `changes`: the configuration, its applications and environments, and its diff. An
     entry with `encrypted: true` has no diff: say that the effect is hidden;
   - each effect that the user did not ask for.

   Then wait for the user's **approval of this preview**. For a production change, the gates in
   *Production* come first.
5. **Apply** with `apply_change`. When only the 15 minutes passed, preview the same edit again. The
   approval holds when the new preview is the same in everything except `changeId` and the expiry
   time. When something else is different, or the apply is refused because something changed, go back
   to step 2, and get a new approval.
6. **Check** with `resolve_configuration` for one pair of each entry in the preview's `changes`, and
   report the new version.

Applications read their configuration when they start. Tell the user which applications must restart
to get the new value.

When a preview is refused, give the user the reason. You can correct your own input, a problem that
your change adds, a version conflict, or a diff that is too large to show (split the change). Stop at
the refusals that are for a human: "Agents may write" is off, the configuration is encrypted, all
configurations are set to be encrypted, the change affects too many configurations, or the diff of a
revert is too large to show.

## Revert

In `get_configuration_history`, an entry is a state, and its author and note describe the save that
**made** that state. To undo a change, revert to the state before it: the next older entry. To undo
the latest change, that is the newest entry.

Use `preview_revert`, and continue from step 4 of *Change*. A revert restores the **whole**
configuration, so it also removes each change that was made after that entry. Name those changes to
the user. When the apply is refused, read the history and the version again, and use `preview_revert`
again.

## Production

Reading is free. A change is a **production change** when it affects a production environment, or
when it changes what is stored for one, also in an inactive section. Before `apply_change`, two gates
must pass:

- **Tested**: the same change is applied in test **and** works there. The test configuration shows the
  first. The user, or a check of the running application, tells you the second;
  `resolve_configuration` does not, because the application can override the value or still run with
  the old one. Name the evidence. When the change is not in test, make it there first. Only when it
  cannot exist in test, say why, and ask the user for an explicit go-ahead without the test.
- **Approved**: the user approves the production preview after you show it. A request such as "also
  do it in production" starts the work; it is not the approval.

A `preview_revert` to a history entry needs the approval only. It cannot be split: when it affects
test and production together, name both in the preview.

When a `preview_change` is for test and production together, by its effects or by what it stores, make
two previews. The first changes only the test environments and keeps everything that is stored for
production. The second is the production change, with its own gates and approval.

Make the production change from the **intent**, not from the test JSON: section ids, versions and
many values are different there.

1. Read the production configuration and compare it with the test one. Without access to test, ask the
   user what changed there and if it works.
2. List each value in the change: the test value, the current production value and the proposed
   production value (*Sensitive values* applies). Hosts, URLs, databases, queues, accounts and limits
   are often different. Ask the user for each production value that you cannot read from production,
   except credentials.
3. Do *Change* from step 1 for production. Other configurations can refer to the owner there.
````

## Task 2: `README.md` and `CLAUDE.md`

In `README.md`, in *Connect an AI agent*, after *Claude Desktop* and before *Tools*, add:

````markdown
### Install the agent skill

The `configservice` skill tells an agent how to do configuration work with these tools: find which configuration owns a value, show the diff and wait for your approval before a change, and take a tested change to production. It is in [`skills/configservice`](skills/configservice/SKILL.md). Install it for Claude Code (needs Node.js 22.20 or later):

```bash
npx skills@latest add poteb/ConfigurationService -g -a claude-code universal -s configservice -y
```

`universal` makes one copy of the files that other agents can share; the skill is tested with Claude Code only. The CLI sends anonymous usage data unless `DISABLE_TELEMETRY=1` is set. Start a new session after the installation. To update the skill, run `npx skills@latest update configservice -g`. The skill gives instructions only; the server rules in [What agents can and cannot do](#what-agents-can-and-cannot-do) apply with and without it.
````

In `CLAUDE.md`, in *MCP endpoint for AI agents*, add this bullet:

> - The agent skill for this endpoint is `skills/configservice/SKILL.md` (public and generic: no company, server or application names). When a tool's name, arguments or rules change, update the skill in the same PR.

## Task 3: Checks

1. Run P1, P2 and P3, and write the results to the docket's `## Notes` (no names from the server).
2. `git diff --stat origin/main` shows only the skill, the README, CLAUDE.md, this plan and the docket.
3. Open the PR. The two TeamCity PR gates in CLAUDE.md apply; no .NET or WebClient code changes.
4. After the merge, the agent that does the shared steps runs the README command with a temporary home
   folder, and writes the result to DARK-48. When it fails, the fix is a new PR.

## AI plan review (Fable, 2026-12-16)

1 blocker, 10 should-fix, 7 nitpicks. All are accepted, two of them in a changed form:

| Finding | Change in the plan |
|---|---|
| B1 one server with test and production: no trigger for the production gates | *Change* step 4 sends the agent to *Production*; new split route for a mixed preview |
| S1 wrong revert entry | *Revert* explains entries and the "next older" rule |
| S2 "revert" loophole | Only `preview_revert` to an entry is free of the test gate; the approval stays |
| S3 section split | The split rule names pairs and the copy of the whole JSON |
| S4 version conflict, S7 `storedOnly`, N1 refusals | *Change* steps 4–5 and the refusal paragraph |
| S5 default not fail-safe | An environment is production until its name or the user says that it is not |
| S6 side channels | No comparison of hidden values, none in `changeNote`. Changed form: other values may be in the note, because a reason often needs them |
| S8 references in production | *Production* continues from step 1 |
| S9 proof can change data | `apply_change` denied; rows for revert, credential and split. Changed form: no row for two connected servers (it needs a production connection in the test) |
| S10 check after the merge | Task 3 step 4, and the SHA check in P1 |
| N2–N7 | Wording in the skill and the README |
