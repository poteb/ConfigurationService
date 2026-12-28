# Theme Color Scheme

## Status
done  <!-- todo | in progress | blocked | done -->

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
- Test order (shared step 5), 2026-12-28. Paw: "Deploy to test". Client release 0.1.0.123 (TeamCity #123, commit `cc9feb0`) deployed to Test02 (swiist04), task ServerTasks-486103: Success. The Admin API is not deployed (no change); the client before this was 0.1.0.120.
- AI test (shared step 6) on Test02, 2026-12-28: pass. The three tests of `e2e/theme.spec.ts` ran against the deployed client (https://swiist04:44323) with a simulated API in the browser, because the agent has no login there: dark computer + Light gives `color-scheme: light` and a light toast; the reverse gives dark; System follows the computer. No calls to the real Admin API, so no data was written. Not checked: the page with a real login and real data.
- Prod order (shared step 8), 2026-12-28. Paw: "Prod, then merge", as the answer to "In which order do I deploy client 0.1.0.123 to prod and merge PR #235?". The agent deploys, and merges after Paw's verification.
- Prod deploy (shared step 10): client release 0.1.0.123 to Production (swiisp02), task ServerTasks-486104: Success. The client before this was 0.1.0.120 (the rollback version).
- AI verification (shared step 11), read-only, 2026-12-28: pass. The client and `/api/auth/provider` of the Admin API answer 200, and `config.json` points to the prod Admin API. The three tests of `e2e/theme.spec.ts` pass against the deployed prod client with a simulated API: no calls to the real Admin API and no page errors. Not checked: the error rate (no log of client errors was read) and the page with a real login.
- Human verification (shared step 12), 2026-12-28. Paw: "Correct, merge it", as the answer to "Does prod look correct, so that I merge PR #235?". The agent merges. The docket is closed here, before the merge.

## Questions
