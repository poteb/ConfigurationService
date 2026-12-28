# Parse5 Audit Finding

## Status
done  <!-- todo | in progress | blocked | done -->

## Grade
Trivial

## Task
Jira DARK-61 (https://fragt.atlassian.net/browse/DARK-61)
`npm audit` in `src/Config.Admin.WebClient` reports 1 high finding for `parse5` 7.0.0 - 8.1.0 (denial of service, GHSA-wp8c-jm64-5g84). The lock file has `parse5` 8.0.1, only through the dev dependency `jsdom` (unit tests). Update `parse5` to a fixed version with the smallest lock file change; other packages stay as they are, except what the fixed `parse5` needs.

## Proof
Approved by Paw, 2026-12-28:
- Local: `npm audit` shows no `parse5` finding; `npm ci`, `npm run build`, `npm test` and `npm run check` pass; `npx -y npm@10.9.2 ci --dry-run --ignore-scripts` accepts the lock file.
- TeamCity: "Build Admin Client Svelte (pote)" (ConfigurationService_BuildAdminClientSveltePote) is green for the PR branch.

## Notes
- Decision by Paw, 2026-12-28: "Trivial, proof approved".
- Change: `parse5` 8.0.1 -> 8.1.1 and `entities` 8.0.0 -> 9.0.0. `parse5` 8.1.1 needs `entities` ^9.0.0, and only `parse5` uses `entities` in this lock file. `jsdom` 29.1.1 accepts `parse5` ^8.0.1, so `package.json` does not change.
- `npm update parse5` (npm 11.6.4) also removes six unrelated `libc` blocks from the lock file. The change therefore takes only the `parse5` and `entities` entries from the npm result.
- Local proof, 2026-12-28 (node 22.18.0, npm 11.6.4): pass. `npm audit` 0 findings; `npm ci`, `npm run build`, `npm test` (135 passed) and `npm run check` (0 errors, 2 warnings in files that this change does not touch) pass; `npm@10.9.2 ci --dry-run --ignore-scripts` accepts the lock file.
- PR #233 (https://github.com/poteb/ConfigurationService/pull/233). Code commit `499fc8b85cdd31395c93f6fa79989b2b3496ce4c`.
- TeamCity proof, 2026-12-28, commit `499fc8b`: pass. `ConfigurationService_BuildAdminClientSveltePote` build #116 (id 110722) is green on BuildSrv02. The other PR gate, `ConfigurationService_BuildAdminApi` build #112 (id 110723), is green on BuildSrv06.
- AI PR review by Fable, 2026-12-28, input SHA `499fc8b`: no findings.
- Human review of the PR (shared step 4), 2026-12-28. Paw: "I approve it". The PR is approved; the answer gives no merge order and no deploy order.
- Merge order (shared step 8), 2026-12-28. Paw: "You merge", as the answer to "Who merges PR #233, with no deploy?". The agent merges, and there is no deploy. The docket is closed here, before the merge.

## Questions
