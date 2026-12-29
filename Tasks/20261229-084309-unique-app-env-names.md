# Unique App Env Names

## Status
in progress  <!-- todo | in progress | blocked | done -->

## Grade
Minor

## Task
Jira DARK-67 (https://fragt.atlassian.net/browse/DARK-67), related to DARK-66
The Admin API refuses an empty or duplicate name of an application or environment.

- `POST Applications` and `POST Environments` give a 4xx answer with a message that the page can show.
- The name is compared trimmed and without regard to case.
- The check is safe when two users save at the same time.
- An old duplicate does not block a save of another row.
- No change to the client pages (DARK-66 redesigns them).

## Proof
Approved by Paw, 2026-12-29:
- Local: `dotnet test src/Config.UnitTests/Config.UnitTests.csproj` is green, with new tests that send an empty name over HTTP (400) and a duplicate name with other case and spaces (409).
- Test environment: the same POST calls give 400 and 409, and the list is unchanged.
- Prod: read only. The duplicate query gives no new rows.

## Notes
- Decisions by Paw, 2026-12-29: no unique index (the check runs inside the exclusive write lock); a save of an old duplicate with its name not changed is accepted.
- Reviewers (Paw's standing rule: Opus replaces Fable, Astra replaces Sol): plan review by Opus; PR review by the line below.
- Reviewers: Opus, Astra
- Reviewer check, 2026-12-29: Codex CLI is signed in with ChatGPT, newest Astra id `gpt-6.3-astra`. The session does not run in T3 Code.
- Duplicate query (read only, tested on LocalDB): given to Paw, who runs it in test and prod.

## Questions
