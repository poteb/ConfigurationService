# Theme Color Scheme

## Status
blocked  <!-- todo | in progress | blocked | done -->

## Grade
Trivial

## Task
Jira DARK-64 (https://fragt.atlassian.net/browse/DARK-64)
Scroll bars and toasts in the Admin WebClient follow the theme of the computer, not the theme that the user selected in the app. Cause: the toast component uses `mode` from `mode-watcher`, and that library sets `color-scheme` on `<html>` from its own preference, which the app never writes. Let `color-scheme` and the toasts follow the app theme (Light, Dark, System), and remove `mode-watcher`. Keep the change small: PR 234 (DARK-60) changes many client files.

## Proof
Approved by Paw, 2026-12-28:
- Local: a new e2e test (computer dark + app theme Light, and the reverse) checks `color-scheme` and the toast theme; it fails before the fix and passes after it. `npm test`, `npm run check`, `npm run build` and the full e2e run pass.
- TeamCity: "Build Admin Client Svelte (pote)" (ConfigurationService_BuildAdminClientSveltePote) is green for the PR branch.

## Notes
- Decision by Paw, 2026-12-28: grade Trivial, proof approved.
- Change: `color-scheme` is set in `src/app.css`, next to the variables of `:root` and `.dark`, so it follows the `dark` class. `src/lib/theme.ts` is now `theme.svelte.ts` and gives the toasts the theme on the screen. `mode-watcher` is removed. The lock file loses only the `mode-watcher` entries: `npm uninstall` (npm 11.6.4) also removes six unrelated `libc` blocks, which are kept.
- Local proof, 2026-12-28 (npm 11.6.4): pass. Before the fix, the two tests with opposite themes in `e2e/theme.spec.ts` fail (toast theme `dark` for app theme Light, and the reverse); after the fix they pass. `npm test` (135 passed), `npm run check` (0 errors, 2 warnings in files that this change does not touch) and `npm run build` pass; `npm@10.9.2 ci --dry-run --ignore-scripts` accepts the lock file. Full e2e, own port, one worker, `--retries=1`: 60 passed, 1 flaky (`access-tokens.spec.ts`, the first test: the known cold start).
- PR #235 (https://github.com/poteb/ConfigurationService/pull/235).
- AI PR review by Opus (replaces Fable), 2026-12-28, input SHA `8c601a3`: no blocker, no should-fix, 1 nitpick (the base is out of date, because PR 234 was merged after the branch started). Accepted: `origin/main` merged in `cc9feb0`, with no conflicts.
- Local proof again on `cc9feb0`: pass. `npm test` (153 passed), `npm run check` (0 errors), `npm run build`; full e2e in two shards, each with its own checkout, port and one worker: 111 passed, 0 flaky.
- TeamCity proof, commit `cc9feb0`: pass. `ConfigurationService_BuildAdminClientSveltePote` build #123 (id 110758) is green. The PR changes no .NET code, so the Admin Api build is not a gate.
- Human review of the PR (shared step 4), 2026-12-28. Paw: "I approve it". The answer gives no deploy order and no merge order.

## Questions
- Shared step 5, branch `DARK-64-theme-color-scheme`: deploy the PR branch to test first, or merge with no deploy?
