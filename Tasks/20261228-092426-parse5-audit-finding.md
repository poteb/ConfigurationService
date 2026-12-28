# Parse5 Audit Finding

## Status
in progress  <!-- todo | in progress | blocked | done -->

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

## Questions
