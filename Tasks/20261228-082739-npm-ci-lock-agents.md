# Npm Ci Lock Agents

## Status
in progress  <!-- todo | in progress | blocked | done -->

## Grade
Trivial

## Task
Jira DARK-59 (https://fragt.atlassian.net/browse/DARK-59)
`npm ci` for the Admin WebClient fails on TeamCity agent BuildSrv02, because its npm 10.9.2 rejects `package-lock.json`. Add one `overrides` entry for `runed` in `src/Config.Admin.WebClient/package.json`, so that these npm versions accept the lock file. The lock file does not change.

## Proof
Approved by Paw, 2026-12-28: the PR commit builds green in "Build Admin Client Svelte (pote)" (ConfigurationService_BuildAdminClientSveltePote) on BuildSrv02 and on BuildSrv03.

## Notes
- Decisions by Paw, 2026-12-28: fix = "Override + exclude"; grade = Trivial; proof = green on BuildSrv02 and BuildSrv03.
- Cause: `runed` 0.35.1 (under `bits-ui` and `svelte-toolbelt`) has an optional peer dependency on `@sveltejs/kit` `^2.21.0`, and the project uses kit 3.2.0 (since PR #217). Some npm versions (for example 10.9.2) then want kit 2 in the lock file, and `npm ci` stops with EUSAGE. Newer npm versions (for example 11.12.1 and 11.17.0) accept the lock file.
- Remove the `runed` entry when `runed` accepts kit 3.
- TeamCity, outside this PR: the main session excludes two agents from the build configuration. The override does not help them: BuildSrv06 has node 22.16.0, and kit 3.2.0 needs 22.17 or later; TCAppBuildSrv01 has no npm.
- Local checks, 2026-12-28 (node 22.18.0, npm 11.6.4): `npm ci`, `npm run build`, `npm test` (135 passed) and `npm run check` (0 errors, 2 warnings in files that this change does not touch) pass. `npm@10.9.2 ci --dry-run --ignore-scripts` accepts the lock file. `package-lock.json` has no change.
- The proof cannot run locally: it needs the two TeamCity agents.
- PR gate: `ConfigurationService_BuildAdminApi` is not queued, because it builds only .NET code and this change does not touch .NET code.

## Questions
