# Edit Configuration Workbench

## Status
in progress  <!-- todo | in progress | blocked | done -->

## Grade
Minor

## Task
Jira DARK-60 (https://fragt.atlassian.net/browse/DARK-60)
Redesign the editor page of the Admin WebClient as design B, "Workbench", in light and dark mode. It applies to EditConfiguration and EditSecret (both use `HeaderEditorPage.svelte`). Add a stored color group to environments.

- Save, Duplicate, Delete and Discard act on the full header. They are in the top bar of the page, not at the sections. Section actions have the word "section" in the label.
- Three columns: section list, editor of the selected section, details of the header (name, active, encryption, usages, not covered, version history). The columns stack on a narrow screen.
- Unhandled applications and environments show as counts. A link opens the full list with a filter.
- Usages always load, lazily, after the page is shown. There is no "Load usages" button.
- Environment chips and the header band of the selected section get their color from the color group of the environment.

## Proof
Approved by Paw, 2026-12-28: Playwright e2e tests check the four complaints (header actions not at the sections; unhandled shown as counts with an expandable list; usages load without a click; environment colors by group) in light and dark mode. They run locally. Then the same four checks on a real configuration in the test environment. Expected result: all checks pass.

## Notes
Reviewers: Opus, Astra

Decisions by Paw, 2026-12-28:
- Design B. Design sources: canvas https://claude.ai/artifact/KqLuxFZFLZ47aiwU6UxW1Q (artboards B-Light and B-Dark).
- The environment color is stored on the environment and set on the Environments page. It is not derived from the name.
- Both editor pages get the design. Secrets show a value field, without tests, history and encryption.
- Grade Minor is kept. Paw was told that the new database column and API field go past the Minor definition ("contracts and data stay as they are"), and accepts that risk for an additive column and field.
- Reviewers: Opus replaces Fable, Astra replaces Sol.

Defaults from the main session, not yet confirmed. Show them at the human plan review:
- Fixed groups: Development, Test, Staging, Production, and None (neutral). Existing environments start as None.
- A section with environments from more than one group: each chip has its own color, and the band uses the group nearest to production.
- The column is additive, with a default. Old clients and the MCP tools keep their behaviour.
- The app keeps its current fonts. The mockup font is not part of the work.
- `CONTEXT.md` says that Usage is "Always loaded on demand". Update that line.

Reviewer check, 2026-12-28: Astra is ready in the Codex CLI (signed in with ChatGPT, newest id `gpt-6.3-astra`). The T3 Code tools are not available. Opus is a Claude subagent.

Progress:
- 2026-12-28: plan written, `docs/plans/2026-12-28-edit-configuration-workbench-plan.md`.

## Questions
