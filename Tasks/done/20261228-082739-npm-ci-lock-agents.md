# Npm Ci Lock Agents

## Status
done  <!-- todo | in progress | blocked | done -->

## Grade
Trivial

## Task
Jira DARK-59 (https://fragt.atlassian.net/browse/DARK-59)
`npm ci` for the Admin WebClient fails on TeamCity agent BuildSrv02, because its npm 10.9.2 rejects `package-lock.json`. Add one `overrides` entry for `runed` in `src/Config.Admin.WebClient/package.json`, so that these npm versions accept the lock file. The lock file does not change.

## Proof
Approved by Paw, 2026-12-28: the PR commit builds green in "Build Admin Client Svelte (pote)" (ConfigurationService_BuildAdminClientSveltePote) on BuildSrv02 and on BuildSrv03.

## Notes
- Decisions by Paw, 2026-12-28: fix = "Override + exclude"; grade = Trivial; proof = green on BuildSrv02 and BuildSrv03.
- Cause: `runed` 0.35.1 (under `bits-ui` and `svelte-toolbelt`) has an optional peer dependency on `@sveltejs/kit` `^2.21.0`, and the project uses kit 3.2.0 (since PR #217). Some npm versions then want kit 2 in the lock file, and `npm ci` stops with EUSAGE. Without the override, all tested npm 9 and 10 versions (9.9.4, 10.8.2, 10.9.2, 10.9.4) and some npm 11 versions (11.0.0, 11.3.0, 11.4.2, 11.6.1, 11.6.2) reject the lock file; 11.5.2, 11.6.0, 11.6.3, 11.6.4, 11.12.1 and 11.17.0 accept it.
- Remove the `runed` entry when `runed` accepts kit 3.
- TeamCity, outside this PR: the main session excluded two agents from the build configuration on 2026-12-28, with the agent requirements RQ_130 (BuildSrv06) and RQ_131 (TCAppBuildSrv01). Both are in the audit log. The compatible agents are now BuildSrv02, BuildSrv03 and BuildSrv04. The override does not help the two excluded agents: BuildSrv06 has node 22.16.0, and kit 3.2.0 needs 22.17 or later; TCAppBuildSrv01 has no npm.
- Local checks, 2026-12-28 (node 22.18.0, npm 11.6.4): `npm ci`, `npm run build`, `npm test` (135 passed) and `npm run check` (0 errors, 2 warnings in files that this change does not touch) pass. `npm@10.9.2 ci --dry-run --ignore-scripts` accepts the lock file. `package-lock.json` has no change.
- The proof cannot run locally: it needs the two TeamCity agents.
- PR gate: `ConfigurationService_BuildAdminApi` is not queued, because it builds only .NET code and this change does not touch .NET code.
- PR #231 (https://github.com/poteb/ConfigurationService/pull/231). Code commit `c95e4ef71d2bfc22aac0d08143210800903ce18f`.
- Proof, 2026-12-28, TeamCity: pass. `ConfigurationService_BuildAdminClientSveltePote` builds `c95e4ef` green on both agents, each with `npm ci`, the client build and 135 unit tests:
  - BuildSrv02: build #114 (id 110720).
  - BuildSrv03: build #115 (id 110721).
- AI PR review by Fable, 2026-12-28, input SHA `c95e4ef`: no blocker, no should-fix, 1 nitpick. Accepted: the cause note above now gives the tested npm versions. None rejected. The fix changes only this docket, so no new build is necessary.
- Seen, not changed: `npm audit` reports 1 high finding for `parse5` 7.0.0 - 8.1.0 (GHSA-wp8c-jm64-5g84). It was there before this change, because the lock file is the same as on `main`.
- Human review of the PR (shared step 4), 2026-12-28. Paw: "Approve, you merge". The PR is approved, and the main session merges it before any deploy. No deploy is ordered. The docket is closed here, before the merge.

Workflow feedback:
- Shared step 2: `CLAUDE.md` names both TeamCity configurations as the gate for each PR, but the dispatch prompt left out `ConfigurationService_BuildAdminApi`, because the change has no .NET code. Proposal: `CLAUDE.md` says which changed paths need which configuration.

## Questions
