# Locale Date Format

## Status
done  <!-- todo | in progress | blocked | done -->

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
- Human plan review (Paw, 2026-12-11), quoted: plan "Approve"; proof "B: remove the comma".
  - Proof change (Paw, 2026-12-11): da-DK stays `dd.mm.yyyy hh.mm.ss`; the formatter removes the comma separator between the date part and the time part in all languages (with `formatToParts`, only the literal between the two parts, not a blind replace). The en-US part of the proof changed from `M/D/YY, h:mm:ss AM/PM` to `M/D/YY h:mm:ss AM/PM`. Plan acceptance criteria updated.
- Implementation (2026-12-11): plan steps 1-5 done and committed.
  - Finding: in Node 22, `formatToParts` gives U+202F before AM/PM, but `format` gives a plain space (Chromium 151: a plain space in both). So `formatInstant` keeps the `format` text and uses the parts only for the separator offsets.
  - e2e runs used a local, uncommitted Playwright config on port 5181 (own Vite server, `reuseExistingServer: false`): port 5071 had connections from another worktree, and `playwright.config.ts` reuses an existing server.
  - A first e2e run stopped when the machine ran out of commit memory ("The paging file is too small"; bash could not fork). After memory came back, the Vite server of that run (PID 9848) was stopped and the runs below were made.
- Local proof and checks (self-review, 2026-12-11, local, on the branch after commit a792a87 + the e2e fix commit):
  - Proof 1: `git grep -n "toLocale" src/Config.Admin.WebClient/src` → no hits (exit 1). Pass (zero hits is a pass: the helper uses `Intl.DateTimeFormat`). `formatUtc` / `lastUsedLabel`: no hits.
  - Proof 2: `e2e/date-format.spec.ts`, Chromium 151, `Europe/Copenhagen`: 8/8 passed. da-DK: every date matches `dd.mm.yyyy hh.mm.ss` (for example `09.12.2026 11.00.00` for the no-zone value `2026-12-09T10:00:00`); en-US: `M/D/YY h:mm:ss AM/PM` (for example `12/9/26 11:00:00 AM`). Pages: header editor (Created), Version history, Revert dialog and toast, section History, Users, Access tokens (both tabs). Fixed `time` counts per page, `title`/`datetime` = UTC ISO, no raw ISO text in `main`.
  - Proof 3 (Test02): not local; runs at shared step 6.
  - `npm run check`: 0 errors (2 old warnings in `JsonEditor.svelte` and `SectionTestPanel.svelte`, not touched). `npm test`: 15 files, 129 tests passed. `npm run build`: done.
  - Full e2e suite (`--workers=1 --retries=1`): 54 passed, 1 flaky: the first test of the run (`access-tokens.spec.ts:38`, the configuration list cell "Database" on `/`) times out on the cold dev-server compile and passes on retry. The configuration list shows no dates; this change does not touch it. With 2+ workers on this loaded machine, 6-7 first-load tests failed in different files per run (timing).
- PR #223 opened 2026-12-11 (shared step 1).
- Shared step 3, AI review of PR #223 (Fable + Sol `gpt-6.2-sol`, Codex CLI), input SHA `0760760646c5211d7797c5c23090be91ef0ced61`:
  - Fable nitpick 1 (= Sol should-fix 2): `formatInstant` replaced the whole separator literal, so words in it were lost (`bg` `1.12.26 г., 10:05:07` → `1.12.26 10:05:07`; `mk` lost `во`). Fixed: only the comma is removed and white space is joined (`1.12.26 г. 10:05:07`, `1.12.26 во 10:05:07`); unit test for `bg` and `mk`.
  - Fable nitpick 2: the Revert dialog description showed "replaced at —" for an empty `replacedUtc`. Fixed: "Revert the configuration to this earlier version."
  - Sol blocker 1, REJECTED (question for the developer at step 4): the Version history shows server-written change notes such as `Revert to 7 (2026-03-04 05:06:07Z)` (`RevertBuilder.ChangeNote`, Admin API). Reason: the change note is stored free text (API, audit, MCP agents use it); it is not a date field that the client formats. A fix is an API/data change (out of scope: "no API change") or client parsing of free text. Proposed: a follow-up issue, if the developer wants it.
  - After the fixes: `npm run check` 0 errors; `npm test` 130 passed; e2e `date-format` + `revert` 17 passed; Proof 1 grep: no hits.
- Shared step 2, TeamCity `ConfigurationService_BuildAdminClientSveltePote`:
  - The VCS trigger did not start a build of this branch (other feature branches were built); builds were queued by hand.
  - Build 94 (`bc3eb8d`, agent BuildSrv06): FAILED in `npm ci`: BuildSrv06 has Node v22.16.0, `@sveltejs/kit@3.2.0` (main, #217) needs >=22.17; BuildSrv06 also has no git. Not caused by this PR.
  - Build 95 (`bc3eb8d`, BuildSrv04): FAILED in vitest: the new `mk` unit test pinned an ICU text that differs on BuildSrv04 (`1.12.2026 г. 10:05:07`). Fixed in `ddbf0e9`: the `bg`/`mk` test compares with the runtime `Intl` text (only comma and white space may change).
  - Build 96 (`ddbf0e9`, BuildSrv04): SUCCESS (build + vitest + pack).
- Merge of `main` (2026-12-14, "Resume 51" from Paw via the coordinator; not the PR approval): `git merge` of `a513fc2` (DARK-52 #222, Version history shows the saved time). No rebase, no force-push.
  - Conflicts: `HeaderHistoryPanel.svelte` (imports, Time cell), `RevertDialog.svelte` (imports, toast, description). Semantic conflict: DARK-52's new `src/lib/revert/times.ts` imported `formatUtc`, which this PR removed.
  - Resolution, keeping both sides:
    - Time cell: DARK-52's behaviour (label "Previous", the saved time, `before <replaced time>` when no save time is known), each date through `DateTime`. DARK-52's cell tooltip "Replaced at …" moved into the `<time>` tooltip, after the UTC ISO value: `<UTC ISO>\nReplaced at <time> (<UTC ISO>)`. New optional `note` prop on `DateTime.svelte` for that line.
    - Revert dialog: DARK-52's texts ("the version saved at <time>" / "saved before <time>"), the date as `DateTime`; `show()` now gets the entry times (`EntryTimes`), not a preformatted phrase. Toast: `Reverted to the version saved <savedPhrase>` (shared formatter); with no time at all: "Reverted to the earlier version" (as before in this PR).
    - `times.ts`: `formatDateTime` in place of `formatUtc`; `savedLabel` removed (no caller: the cell uses `DateTime`); new `replacedNote`. `times.test.ts` updated.
    - `e2e/revert.spec.ts` (DARK-52 test): the expected text came from `toLocaleString()`; it now checks the `<time datetime>` values, the "Replaced at" tooltip, `before <time>`, and the dialog text with the shown time.
    - `e2e/date-format.spec.ts`: fixtures with `savedUtc`; expects the saved time, the tooltip note, `before …`, and the new dialog/toast texts; a `title` may have a note line after the UTC ISO value (`datetime` is the ISO value alone).
  - Checks after the merge (local, own Vite port 5181): `npm run check` 0 errors (2 old warnings); `npm test` 16 files, 135 passed; `npm run build` done; Proof 1 grep: no hits; e2e `date-format` + `revert`: 18 passed; full e2e (`--workers=1 --retries=1`): 55 passed, 1 flaky (the same cold-start test `access-tokens.spec.ts:38`). .NET: the merged .NET files equal `main` (no diff to `a513fc2`), so `dotnet test` did not run.
  - Merge commit `0dce6d6`, pushed. TeamCity build 98 (queued by hand on BuildSrv04; the VCS trigger again did not start one): SUCCESS.
- Developer decision (Paw, 2026-12-14, via the coordinator), quoted: "I need you to merge it all together and get it released."
  - This is the shared step 4 approval of PR #223 and the step 8 prod order for DARK-50 and DARK-51: merge before prod (step 9). The prod release is built from `main` after both PRs are merged, by the main session.
  - The developer skipped the step 7 human test.
  - The developer did not take up the offer of a Fable + Sol review of the merge changes (the DARK-52 and DARK-50 merges); no new AI review round.
  - Sol's raw-UTC change-note finding stays out of scope; the main session handles a follow-up issue.
- Merge of `main` (2026-12-14): `git merge` of `1b70607` (DARK-50 #224, section History shows author and change note). No rebase, no force-push.
  - Conflict: `e2e/mocks.ts` (`sectionHistory` fixture: typed in this PR, `unknown[]` in DARK-50). Resolved: typed `MockSectionHistoryEntry` with DARK-50's `updatedBy` and `changeNote` (and the other section fields). `SectionHistoryPanel.svelte` merged without markers: DARK-50's author, note and `data-testid="section-history-entry"` kept, with this PR's `DateTime`.
  - Main-session finding (fixed): the `<time>` element made the date a separate flex item in the `justify-between` `Accordion.Trigger`. The trigger label (date, environments, applications, author) is now one `<span data-testid="section-history-label">`. Visual check (Playwright screenshot): one label `6/15/26 11:30:00 PM · Test · DemoApp · Paw (token: Claude)`, chevron on the right, note under it. Note: without the span the text also stayed together in the screenshot, because the chevron icon has `ml-auto` (it takes the free space); the span keeps the layout safe if the icon classes change. The date e2e now checks the layout (one label item besides the chevron icons, text right after the date).
  - Checks (local, own Vite port 5181): `npm run check` 0 errors (2 old warnings); `npm test` 16 files, 135 passed; Proof 1 grep: no hits; e2e `date-format` + `revert` + `section-history`: 20 passed; full e2e (`--workers=1 --retries=1`): 57 passed, 1 flaky (the same cold-start test `access-tokens.spec.ts:38`). .NET: the merged .NET files equal `main` (no diff to `1b70607`), so `dotnet test` did not run.
  - Merge commit `06b0b67`.
- Closing note (2026-12-14): done. Plan approved, implemented, local proof passed (Proof 1, Proof 2), PR #223 approved by the developer, merge before prod. Proof 3 (Test02, Danish browser) and the prod verification follow after the release from `main` (DARK-50 + DARK-51); results go to Jira DARK-51 (PR #223).
- Workflow feedback:
  - Implementation: unit tests that pin exact `Intl` text for a locale depend on the ICU version of the build agent. Proposed rule (repo AGENTS.md / review guide): pin exact `Intl` strings only for the locales in the proof; for others, compare with the runtime `Intl` output.
  - Build step: the VCS trigger did not pick up this branch, and agent BuildSrv06 cannot build the WebClient (Node 22.16, no git). Proposed change: an agent requirement (Node >= 22.17) on the Svelte build config, or update BuildSrv06.
  - Plan review step: parallel background sub-agents of one session share the session scratchpad, so `<scratchpad>/review/<step>-request.md` collides (DARK-50 overwrote this task's `plan-header.md` during the review; the request file was already built). Proposed change: put the review files under `<scratchpad>/review/<Jira key>/` in df-feature *AI review*. (The coordinator gave this rule for the PR reviews.)
  - e2e step: `playwright.config.ts` has `reuseExistingServer: true` on the fixed port 5071, so parallel agents in other worktrees can test each other's code. Proposed change (repo AGENTS.md or the config): an e2e port per worktree (env var for the port and `baseURL`), or no server reuse for agents.
  - e2e step: the first test of a run is flaky on a cold dev server (5 s expect timeout). Proposed change (repo): a warm-up in `globalSetup`, or `npm run build` + `vite preview` for e2e.

## Questions
