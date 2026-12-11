# Locale Date Format

## Status
blocked  <!-- todo | in progress | blocked | done -->

## Grade
Minor

## Task
Jira DARK-51 (https://fragt.atlassian.net/browse/DARK-51)
All dates and times in the Admin WebClient use one shared formatter that follows the user's browser locale (`navigator.languages` with `Intl.DateTimeFormat`) and the local time zone, in one consistent style (date + time with seconds). No raw ISO/UTC strings are shown to the user.

- Today the formatting is spread out: `toLocaleString()` in `HeaderEditorPage.svelte`, `SectionHistoryPanel.svelte`, `routes/users/+page.svelte`, `routes/access-tokens/+page.svelte`; `formatUtc` in `src/lib/tokens/tokens.ts` (used by `HeaderHistoryPanel.svelte`); find any other date output.
- Decision (developer, 2026-12-11): browser locale, one helper. A web page cannot read the Windows regional format; the output matches the OS only when the browser language matches it. No fixed Danish format, no user setting.
- Scope: Admin WebClient only, no API change. Some of the files above exist only on the DARK-47 branch (`feature/DARK-47-mcp-server-agents`, PR #220): start from `main` after #220 is merged, or cover them in a follow-up.

## Proof
Approved by Paw, 2026-12-11: (1) `git grep -n "toLocale" src/Config.Admin.WebClient/src` finds only the shared helper (and its test). (2) e2e with Playwright locale `da-DK`, timezone `Europe/Copenhagen`: every date on the header editor, Version history, section History, Users and Access tokens pages matches `dd.mm.yyyy hh.mm.ss`; with `en-US` they match `M/D/YY, h:mm:ss AM/PM`. (3) Test02: with browser language Danish, the same pages show the Danish format.

## Notes
- Grill decisions (Paw, 2026-12-11), light mode, no brainstorm:
  - Base: wait for PR #220 (DARK-47). Dispatch only after #220 is merged to `main`; branch from `main`. If DARK-50 is open at the same time, expect a small conflict in `SectionHistoryPanel.svelte`.
  - Style: `Intl.DateTimeFormat(navigator.languages, { dateStyle: 'short', timeStyle: 'medium' })`, local time zone. Tooltip (`title`) with the full UTC ISO value.
- Reviewer check (2026-12-11): Sol ready (Codex CLI logged in with ChatGPT, newest `gpt-6.2-sol`). Fable: Claude subagent. No T3 Code tools in the dispatching session.
- PR #220 merged 2026-12-11 as 4b8da30; branch from origin/main.
- Plan written: `docs/plans/2026-12-11-locale-date-format-plan.md`. Real `Intl` output measured (Playwright Chromium 151, Node 22 ICU 77), `2026-12-01T09:05:07Z` in `Europe/Copenhagen`: `da-DK` → `01.12.2026, 10.05.07`; `en-US` → `12/1/26, 10:05:07 AM`.
- Fable plan review (2026-12-11): 0 blockers, 2 should-fix, 3 nitpicks; all accepted, none rejected. Triage in the plan, section *AI plan review*.
- Workflow feedback:
  - Plan review step: parallel background sub-agents of one session share the session scratchpad, so `<scratchpad>/review/<step>-request.md` collides (DARK-50 overwrote this task's `plan-header.md` during the review; the request file was already built). Proposed change: put the review files under `<scratchpad>/review/<Jira key>/` in df-feature *AI review*.

## Questions
- Step: df-feature light mode step 5, human plan review. Branch: `feature/DARK-51-locale-date-format`. Plan: `docs/plans/2026-12-11-locale-date-format-plan.md`.
  1. Approve the plan, or give changes. Fable triage: all 5 findings accepted (RevertDialog dialog/toast e2e, zone-safe unit test, new `parseUtc` cases, fixed `time` counts, toast text when the date is empty); none rejected.
  2. Proof question: the real `da-DK` output is `01.12.2026, 10.05.07` (comma + space between date and time). The approved proof says `dd.mm.yyyy hh.mm.ss` (no comma). Option A (recommended): change the proof to `dd.mm.yyyy, hh.mm.ss` and use the browser `Intl` output as is. Option B: keep the proof; the helper removes the separator for all locales, so `en-US` becomes `12/1/26 10:05:07 AM` and the `en-US` proof also changes. Only the developer changes an approved proof.
