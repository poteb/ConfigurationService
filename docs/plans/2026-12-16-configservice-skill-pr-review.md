# Agent skill `configservice` — AI PR review

PR #229, input SHA `430a710`, 2026-12-16. Reviewers: Fable (3 should-fix, 4 nitpicks) and Sol
(4 blockers, 5 should-fix, 1 nitpick). The fixes are in `skills/configservice/SKILL.md`, and the copy in
the plan is the same.

## Accepted

| Finding | Reviewer | Fix |
|---|---|---|
| An edit of stored production data in an inactive section has no affected environment, so no production gate | Sol (blocker), Fable 2 | A production change is also a change of what is stored for production; the split keeps the stored production data |
| After a version conflict, an identical diff can hide that the new write overwrites another person's inactive section | Sol (blocker) | The preview report shows each stored edit; a refused apply needs a new approval. Only an expired preview with the same version and diff keeps it |
| *Production* asks for each value in the chat; a refusal message can quote a value | Sol (blocker) | *Sensitive values* covers everything that the agent writes; for a secret, the agent asks for the name in the secret store |
| Test history shows a save, not that the change works | Sol (blocker) | The gate needs both: applied in test, and a check or the user says that it works |
| A revert cannot be split, and its retry goes to `preview_change` | Fable 1, 4; Sol | *Revert* has its own retry; a mixed revert is shown as one preview |
| "Too large" has two refusals, and only one can be split | Fable 3; Sol | Only a diff that is too large to show can be split; too many configurations is for a human |
| The test server can be unclear in a production follow-up | Sol | The agent needs both servers and both environments |
| An owner change can reach more configurations than the request needs | Sol | When only one referring configuration must change, the value changes there |
| `resolve_configuration` is one configuration, not all that the application gets | Fable 7; Sol | Several start configurations, parts (`#path`) and local overrides are named |
| The check after an apply can miss a changed group | Sol | One pair of each entry in `changes` |
| An encrypted entry has no diff; `EncryptAllJson` is in no list | Fable 5, 6 | Both are named |
| The README needs the Node.js version | Sol | Node.js 22.20 or later |

## Rejected

| Finding | Reviewer | Reason |
|---|---|---|
| Hide the grouping of pairs in a preview, because it can show that hidden values are equal | Sol (part of a blocker) | The user must see which pairs change to approve. The group tells that the pairs change in the same way, which the stored section shows too |
| Say that a revert keeps the active flag of the configuration and drops deleted applications | Sol (part) | That is the rule of the tool; its description and the preview show it. The skill does not repeat tool descriptions |
| Keep each apply on the connection that made the `changeId` | Sol (part) | Another server does not know the `changeId` and refuses it |
| The `universal` target is `~/.config/agents/skills` | Sol | A real installation with the README command in an empty home folder uses `~/.agents/skills`. The README no longer names the path |

## Second round: Sol on the fixes (`430a710..16f1275`)

4 blockers and 4 should-fix, all accepted. Most are fixes of the first round that were not exact enough.

| Finding | Fix |
|---|---|
| The same version and diff can hide a new affected pair after an expired preview | The approval holds only when all of the new preview is the same, except `changeId` and the expiry time |
| The approval can miss stored values and the pairs of an encrypted entry | *Show the preview* names the values before and after, and the applications and environments of each entry |
| The agent can still ask for an existing production credential | It never asks for a credential value |
| `resolve_configuration` could be the evidence that a change works in test | The evidence is the user or a check of the running application |
| A mixed edit with an inactive production section is not split | The rule looks at the effects and at what is stored |
| A revert with a diff that is too large cannot be split | It is for a human |
| A change for some of the referring configurations still changes the owner | Change the value in those, leave the owner |
| A `#path` can give another result than the full resolution | A `#path` is read from the stored JSON and cannot go through another `$ref` |

Sol then confirmed the eight fixes and found one new conflict: the rule to make two previews also applied
to a revert, which cannot be split. The rule now names `preview_change` only.
