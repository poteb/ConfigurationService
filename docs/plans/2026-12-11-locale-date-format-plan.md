# Locale date format — plan (light mode)

Date: 2026-12-11
Jira: DARK-51 (Minor). Branch: `feature/DARK-51-locale-date-format` (from `origin/main` at `4b8da30`, PR #220 merged).
Docket: `Tasks/20261211-102311-locale-date-format.md`.

## Short spec

### Goal

Every date and time that the Admin WebClient shows uses one shared formatter. The formatter
follows the browser locale (`navigator.languages`) and the local time zone, with one style:
`Intl.DateTimeFormat(navigator.languages, { dateStyle: 'short', timeStyle: 'medium' })`
(date + time with seconds), with the comma separator between the date part and the time
part removed in all languages (decision Paw, 2026-12-11, option B). A tooltip (`title`) on each shown date gives the full UTC ISO
value. The user never sees a raw ISO/UTC string.

### Scope

- A new module `src/lib/format/dateTime.ts` with the formatter, the backend-timestamp
  parser and the tooltip value, plus a small component `src/lib/components/DateTime.svelte`
  that renders `<time datetime=… title=…>…</time>`.
- All current date output moves to it:

  | Place | Today | Value |
  |---|---|---|
  | `lib/components/HeaderEditorPage.svelte` ("Created:", configurations and secrets editor) | `new Date(x).toLocaleString()` | `header.createdUtc` |
  | `lib/components/HeaderHistoryPanel.svelte` (Version history, Time column) | `formatUtc` | `current.updatedUtc`, `entry.replacedUtc` |
  | `lib/components/dialogs/RevertDialog.svelte` (description and success toast) | `formatUtc` | `target.replacedUtc` |
  | `lib/components/SectionHistoryPanel.svelte` (section History accordion) | `new Date(x).toLocaleString()` | `entry.createdUtc` |
  | `routes/users/+page.svelte` (Last login, Created, invite Expires) | local `formatDate` with `toLocaleString()` | `lastLoginUtc`, `createdUtc`, `expiresUtc` |
  | `routes/access-tokens/+page.svelte` (Expires, Last used on both tabs) | `formatUtc`, `lastUsedLabel` | `expiresUtc`, `lastUsedUtc` |

  A `git grep` for `toLocale`, `formatUtc`, `toISOString`, `Intl.`, `new Date(` and `Utc` in
  `src/Config.Admin.WebClient/src` found no other date output (other hits are parsing,
  expiry checks, or new-object defaults that are never shown).
- `parseUtc` moves from `lib/tokens/tokens.ts` to the new module (the tokens module imports
  it); `formatUtc` and `lastUsedLabel` are removed (the page uses the component with
  `empty="never"`).
- Side fix that comes with the shared parser: `SectionHistoryPanel`, the Users page and
  `HeaderEditorPage` use `new Date(x)` today, which reads a backend value with no zone
  designator (`2026-12-09T10:00:00`, as the revisions API sends) as local time. The shared
  parser reads it as UTC, as `formatUtc` already does.
- Unit tests (Vitest) for the module, and one new e2e spec for the proof.

### Out of scope

- Any API change. No fixed Danish format, no user setting for the format, no relative
  times ("2 hours ago").
- Dates that are not shown to the user (session expiry check, `isExpired`, new-object
  defaults in `model/types.ts`).
- Date inputs (there are none; token expiry is a number of days).

### Acceptance criteria

1. One shared formatter: every shown date in the table above goes through
   `src/lib/format/dateTime.ts`. `git grep -n "toLocale" src/Config.Admin.WebClient/src`
   finds only the shared helper and its test (zero hits is also a pass: the helper uses
   `Intl.DateTimeFormat`, not `toLocale*`). (Proof 1.)
2. e2e with Playwright `locale: 'da-DK'`, `timezoneId: 'Europe/Copenhagen'`: every date on
   the header editor, Version history (with the Revert dialog and its toast), section
   History, Users and Access tokens pages matches `dd.mm.yyyy hh.mm.ss`; with
   `locale: 'en-US'` every date matches `M/D/YY h:mm:ss AM/PM` (no comma). (Proof 2.)
3. Each shown date has `title` = the UTC ISO value (`Date.prototype.toISOString()`, for
   example `2026-12-01T09:05:07.000Z`) and `datetime` = the same value.
4. No raw ISO string in the visible text of these pages (e2e: the `innerText` of `main`
   has no match for `\d{4}-\d{2}-\d{2}T`).
5. A backend value with no zone designator is read as UTC (unit test and e2e).
6. Proof 3 (Test02, at shared step 6): with browser language Danish, the same pages show
   the Danish format. Manual or Playwright against Test02; recorded in `## Notes`.
7. `npm run check`, `npm test`, `npm run build` and `npm run test:e2e` are green.

### Proof decision (plan gate, Paw, 2026-12-11)

The real `Intl` output, measured on 2026-12-11 in Playwright's Chromium 151 and in Node 22
(ICU 77), for `2026-12-01T09:05:07Z` in `Europe/Copenhagen`:

| Locale | `Intl` output | After the separator fix |
|---|---|---|
| `da-DK` | `01.12.2026, 10.05.07` | `01.12.2026 10.05.07` |
| `en-US` | `12/1/26, 10:05:07 AM` | `12/1/26 10:05:07 AM` |

The plan gate asked: A, accept the comma and change the proof; or B, keep the da-DK proof
and remove the comma separator in all languages. Paw chose **B** ("B: remove the comma").
The en-US part of the proof changed to `M/D/YY h:mm:ss AM/PM`. The removal must touch only
the separator between the date part and the time part (`formatToParts`), not a blind
replace.

## Design

### `src/lib/format/dateTime.ts`

```ts
/** Parses a backend timestamp; a value with no zone designator is UTC. NaN when invalid. */
export function parseUtc(iso: string): number;

/** The formatter for the given locales and zone (cached per key). Defaults: navigator.languages, local zone. */
export function dateTimeFormatter(locales?: readonly string[], timeZone?: string): Intl.DateTimeFormat;

/** Formats an instant (ms) with the formatter, with the date/time comma separator replaced by one space. */
export function formatInstant(ms: number, locales?: readonly string[], timeZone?: string): string;

/** Formats a backend timestamp in the browser locale and local zone. Empty → `empty` (default '—'); invalid → the input as is. */
export function formatDateTime(iso: string | null | undefined, empty?: string): string;

/** The full UTC ISO value for the tooltip and `datetime`; '' when empty or invalid. */
export function utcIso(iso: string | null | undefined): string;
```

- Options: `{ dateStyle: 'short', timeStyle: 'medium' }`; `timeZone` only when given (tests).
- Separator fix (`formatInstant`): `formatToParts`; find the last date part (`year`,
  `month`, `day`, `weekday`, `era`, `relatedYear`, `yearName`) and the first time part
  (`hour`, `minute`, `second`, `fractionalSecond`, `dayPeriod`). When the date comes first
  and every part between them is a `literal`, and that separator text has a comma (`,`,
  Arabic `،`, full-width `，`, ideographic `、`), replace the separator with one space. Every
  other part stays as `Intl` gives it (for example the space or U+202F before AM/PM, and
  the `.` inside a da-DK date or time). A separator without a comma (for example a plain
  space) and a time-first order stay unchanged.
- Locales: `navigator.languages` when it is defined and not empty, else `undefined` (the
  runtime default). The app is a static SPA (`ssr = false`), but the guard keeps Vitest and
  any future prerender safe.
- Cache: one `Intl.DateTimeFormat` per `locales.join(',') + '|' + timeZone` key in a `Map`,
  so a table of rows does not build a formatter per cell, and a language change in the
  browser (new `navigator.languages`) gets a new formatter on the next render.
- Invalid input: return the input unchanged (today's `formatUtc` behaviour). Backend values
  are always valid; this only keeps a broken value visible for a bug report.

### `src/lib/components/DateTime.svelte`

```svelte
<script lang="ts">
	import { formatDateTime, utcIso } from '#lib/format/dateTime.js';
	let { value, empty = '—' }: { value: string | null | undefined; empty?: string } = $props();
	const iso = $derived(utcIso(value));
</script>

{#if iso}<time datetime={iso} title={iso}>{formatDateTime(value, empty)}</time>{:else}{formatDateTime(value, empty)}{/if}
```

- Every date cell and label uses `<DateTime value={…} />`. The e2e finds all shown dates
  with `page.locator('time')`.
- The RevertDialog toast is a plain string: it uses `formatDateTime` (no tooltip possible
  in a toast). The RevertDialog description uses `<DateTime>`. When `replacedUtc` is empty
  (possible: `HeaderHistoryPanel` passes `entry.replacedUtc ?? ''`), the toast says
  `Reverted to the earlier version` (no "at …", no `—`).
- Access tokens "Last used": `<DateTime value={token.lastUsedUtc} empty="never" />`.
  `lastUsedLabel` then has no caller; remove it from `tokens.ts` and its test.

## Steps

Each step ends with `npm run check` and `npm test` green in `src/Config.Admin.WebClient`.
Commit message prefix `DARK-51:`.

1. **Helper and unit tests** (TDD). Add `src/lib/format/dateTime.ts` and
   `src/lib/format/dateTime.test.ts`:
   - `parseUtc`: new cases for `Z`, `+01:00`, `+0100` and no-zone values; invalid → NaN.
     (`tokens.test.ts` has no `parseUtc` cases; its `isExpired` no-zone test stays there.)
   - `formatInstant(ms, ['da-DK'], 'Europe/Copenhagen')` for `2026-12-01T09:05:07Z` →
     `01.12.2026 10.05.07`; `['en-US']` → matches `^12/1/26 10:05:07\sAM$`; a summer date
     (`2026-06-15T21:30:00Z` → `15.06.2026 23.30.00`) to cover DST.
   - Separator fix: no comma remains between date and time for `da-DK`, `en-US`, `en-GB`,
     `de-DE`, `ar` (Arabic comma); a locale whose separator has no comma (for example
     `sv-SE`, `ja-JP`) gives the same text as `Intl.DateTimeFormat.format`; the
     date-internal and time-internal literals are unchanged (da-DK keeps its `.`).
   - `formatDateTime`: null/undefined/'' → '—'; custom `empty`; invalid → input; a no-zone
     value equals the same value with `Z`; with `navigator.languages` stubbed to
     `['da-DK']` (`vi.stubGlobal`), the output equals `formatInstant(ms, ['da-DK'])`
     (same default zone, so the test passes on a build agent in any zone) and matches the
     da-DK pattern regex.
     `afterEach(() => vi.unstubAllGlobals())`, because the stub replaces jsdom's `navigator`.
   - `utcIso`: no-zone value → `…Z` ISO; invalid/empty → ''.
   - Cache: the same key returns the same instance.
2. **Component**: add `src/lib/components/DateTime.svelte` as in *Design*.
3. **Move callers** (one commit):
   - `tokens.ts`: import `parseUtc` from the new module (for `isExpired`), delete
     `formatUtc` and `lastUsedLabel`; update `tokens.test.ts` (no `toLocaleString`).
   - `HeaderHistoryPanel.svelte`: both Time cells → `<DateTime value={…} />`.
   - `RevertDialog.svelte`: description → `<DateTime>`, toast → `formatDateTime`.
   - `HeaderEditorPage.svelte` line 370: `Created: <DateTime value={header.createdUtc} />`.
   - `SectionHistoryPanel.svelte`: only the import and line 50 (keep the DARK-50 conflict
     small).
   - `routes/users/+page.svelte`: remove `formatDate`; three cells → `<DateTime>`.
   - `routes/access-tokens/+page.svelte`: Expires → `<DateTime>` (the Expired badge stays);
     both Last used cells → `<DateTime … empty="never" />`.
4. **e2e mocks**: in `e2e/mocks.ts` add `users: { users, invites }` (GET `api/users`,
   default empty, as today) and `sectionHistory: [] ` (POST `Configurations/history`,
   default empty, as today) to the fixtures. No change for other specs.
5. **e2e spec** `e2e/date-format.spec.ts`, fixed UTC inputs, two `test.describe` blocks with
   `test.use({ locale, timezoneId: 'Europe/Copenhagen' })`:
   - Inputs: header `createdUtc: '2026-01-01T00:00:00Z'`; revisions with no-zone values
     (`2026-12-09T10:00:00`, `2026-12-01T08:00:00`); one section history entry; users with
     `lastLoginUtc`, `createdUtc`, one `null` last login, and one invite; tokens with
     `expiresUtc` and `lastUsedUtc` (and `mcpEnabled: true`).
   - For each page (header editor + Version history opened + section History loaded, Users,
     Access tokens both tabs): every `time` element's text matches the locale pattern and
     its `title` matches `^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z$`; known inputs give the
     exact expected text (for example `09.12.2026 11.00.00` for `2026-12-09T10:00:00`,
     no zone, read as UTC); `main`'s `innerText` has no `\d{4}-\d{2}-\d{2}T`.
   - Patterns (option B): da-DK `^\d{2}\.\d{2}\.\d{4} \d{2}\.\d{2}\.\d{2}$`; en-US
     `^\d{1,2}/\d{1,2}/\d{2} \d{1,2}:\d{2}:\d{2}\s(AM|PM)$` (`\s` also accepts U+202F,
     which some ICU versions put before AM/PM).
   - The count of `time` elements per page is checked against a fixed number calculated
     from the fixture, so a date that is not wrapped fails the test. Header editor: 1
     (Created) + Version history (1 current + number of entries) + section History (number
     of loaded entries). Users: 2 per user with a last login, 1 per user with `null` last
     login, 1 per invite. Access tokens: My tokens 1 per token (Expires) + 1 per token with
     `lastUsedUtc`; All users 1 per token with `lastUsedUtc`.
   - RevertDialog (dialog and toast are outside `main`): open the dialog for the
     `2026-12-09T10:00:00` entry; the description `time` has the text for that value
     (`09.12.2026 11.00.00` in da-DK) and `title` `2026-12-09T10:00:00.000Z`. After the
     apply, the toast text ends with the same formatted value. Both locales.
6. **Self-review and local proof**: `git grep -n "toLocale" src/Config.Admin.WebClient/src`
   (Proof 1); `npm run check`, `npm test`, `npm run build`, `npm run test:e2e` (Proof 2 and
   the full suite). Write results to the docket `## Notes`.

## Risks

- `Intl` output differs between ICU versions (for example U+202F before AM/PM in some
  Chrome/Node versions). The e2e uses the pinned Playwright Chromium; the patterns accept
  any white space before AM/PM. Unit tests pin the exact `da-DK` string and check `en-US`
  with the same regex as the e2e, so a Node with another ICU does not fail on the
  AM/PM space.
- DARK-50 edits `SectionHistoryPanel.svelte` at the same time: the edit here is two lines.
- Browser language vs Windows regional format: by design (docket decision), the output
  follows the browser language, not the Windows format.

## AI plan review (Fable, 2026-12-11)

0 blockers, 2 should-fix, 3 nitpicks. All accepted, none rejected.

| # | Severity | Finding | Change |
|---|---|---|---|
| 1 | should-fix | RevertDialog description and toast have no test (outside `main`) | Step 5: dialog `time` text/title and toast text, both locales; criterion 2 names the dialog |
| 2 | should-fix | Stubbed-`navigator.languages` unit test had no zone-safe expected value | Step 1: compare with `dateTimeFormatter(['da-DK'])` in the default zone + pattern; `vi.unstubAllGlobals()` |
| 3 | nitpick | `tokens.test.ts` has no `parseUtc` cases to move | Step 1: write new cases; keep the `isExpired` no-zone test |
| 4 | nitpick | `time` counts not defined | Step 5: fixed counts from the fixture per page |
| 5 | nitpick | Empty `replacedUtc` would give "replaced at —" in the toast | Design: toast says "Reverted to the earlier version" when empty |
