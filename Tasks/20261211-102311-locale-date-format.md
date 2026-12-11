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
Approved by Paw, 2026-12-11: (1) `git grep -n "toLocale" src/Config.Admin.WebClient/src` finds only the shared helper (and its test). (2) e2e with Playwright locale `da-DK`, timezone `Europe/Copenhagen`: every date on the header editor, Version history, section History, Users and Access tokens pages matches `dd.mm.yyyy hh.mm.ss`; with `en-US` they match `M/D/YY h:mm:ss AM/PM` (no comma). (3) Test02: with browser language Danish, the same pages show the Danish format.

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

- Human plan review (Paw, 2026-12-11), quoted: plan "Approve"; proof "B: remove the comma".
  - Proof change (Paw, 2026-12-11): da-DK stays `dd.mm.yyyy hh.mm.ss`; the formatter removes the comma separator between the date part and the time part in all languages (with `formatToParts`, only the literal between the two parts, not a blind replace). The en-US part of the proof changed from `M/D/YY, h:mm:ss AM/PM` to `M/D/YY h:mm:ss AM/PM`. Plan acceptance criteria updated.
- Implementation (2026-12-11): plan steps 1-4 done and committed; step 5 e2e spec `e2e/date-format.spec.ts` written and committed but NOT run yet.
  - `npm run check`: 0 errors (2 old warnings in files this task does not touch). `npm test`: 15 files, 129 tests passed. (A first run at the same time as `check` gave 5 environment errors; the run after it was clean.)
  - Finding: in Node 22, `formatToParts` gives U+202F before AM/PM, but `format` gives a plain space (Chromium 151: a plain space in both). So `formatInstant` keeps the `format` text and uses the parts only for the separator offsets.
  - e2e: port 5071 had recent connections from another worktree, and `playwright.config.ts` reuses an existing server. So the run used a local, uncommitted config on port 5181 (`playwright.dark51.config.ts`, not committed). The run did not finish: the machine ran out of commit memory ("The paging file is too small"), bash could not fork, and `taskkill` timed out. The Vite dev server of this run (port 5181, PID 9848) is still running and could not be stopped.
- Workflow feedback:
  - e2e step: `playwright.config.ts` has `reuseExistingServer: true` on the fixed port 5071, so parallel agents in other worktrees can test each other's code. Proposed change: an e2e port per worktree (env var for the port and `baseURL`), or `reuseExistingServer: !process.env.CI && !process.env.E2E_OWN_SERVER`.

## Questions
- Roadblock (technical), step: df-feature *After the plan* step 2 (self-review, local proof). Branch: `feature/DARK-51-locale-date-format`. The machine is out of memory (paging file too small, fork fails, `taskkill` times out). Please free memory (close browsers or agents, or restart), and stop PID 9848 (my Vite server on port 5181) if it still runs. Then resume me: I run the e2e (Proof 2), the grep (Proof 1), the build, and continue to the PR.
