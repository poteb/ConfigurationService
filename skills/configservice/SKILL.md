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

A new secret value goes into the secret store, which the user does in the admin page. The
configuration then refers to it with `$refs:<name>#`, so ask the user for the name of the secret, not
for its value. Ask the user to confirm that the secret covers the application and the environment, and
that the application resolves `$refs:` (an application that does not gets the reference as plain
text).

## Change

1. **Find the owner** of the value (see *Find and explain*) and run `find_references` on it. The
   sections of the owner and of the configurations that refer to it show who else gets the value.
   Tell the user, and ask if all of them must change. When only one of the configurations that refer
   to the owner must change, change the value there, not in the owner.
2. **Read** the configuration with `get_configuration` just before the preview. Start from its full
   section list, keep each section's `id`, and change only what the request needs. A section applies
   to each of its applications in each of its environments, and sections are not merged. To change
   only some of these pairs, **split** the section: each pair stays in exactly one active section, and
   the new section holds a copy of the whole JSON with the change.
3. **Preview** with `preview_change`. Write the reason in `changeNote`, with the issue key when
   there is one.
4. **Show the preview** when `canApply` is true:
   - the server, and each **stored edit**: the sections that you change, split, add or delete, also
     inactive ones, which the diff does not show;
   - the affected environments and each entry of the diff. An entry with `encrypted: true` has no
     diff: name the configuration, and say that the effect is hidden;
   - each effect that the user did not ask for.

   Then wait for the user's **approval of this preview**. For a production change, the gates in
   *Production* come first.
5. **Apply** with `apply_change`. When only the 15 minutes passed, preview the same edit again; the
   approval holds when the version and the diff are the same. When the apply is refused because
   something changed, go back to step 2, and get a new approval.
6. **Check** with `resolve_configuration` for one pair of each entry in the preview's `changes`, and
   report the new version.

Applications read their configuration when they start. Tell the user which applications must restart
to get the new value.

When a preview is refused, give the user the reason. You can correct your own input, a problem that
your change adds, a version conflict, or a diff that is too large to show (split the change). Stop at
the refusals that are for a human: "Agents may write" is off, the configuration is encrypted, all
configurations are set to be encrypted, or the change affects too many configurations.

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
  first; a check or the user tells you the second. Name the evidence. When the change is not in test,
  make it there first. Only when it cannot exist in test, say why, and ask the user for an explicit
  go-ahead without the test.
- **Approved**: the user approves the production preview after you show it. A request such as "also
  do it in production" starts the work; it is not the approval.

A `preview_revert` to a history entry needs the approval only. It cannot be split: when it affects
test and production together, name both in the preview.

When a `preview_change` affects test and production together, split the sections so that the test
environments change first and everything that is stored for production stays the same. The production
change is then a second preview with its own approval.

Make the production change from the **intent**, not from the test JSON: section ids, versions and
many values are different there.

1. Read the production configuration and compare it with the test one. Without access to test, ask the
   user what changed there and if it works.
2. List each value in the change: the test value, the current production value and the proposed
   production value (*Sensitive values* applies). Hosts, URLs, databases, queues, accounts and limits
   are often different. Ask the user for each production value that you cannot read from production.
3. Do *Change* from step 1 for production. Other configurations can refer to the owner there.
