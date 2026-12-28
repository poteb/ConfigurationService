# Stale Usages Cache

## Status
in progress  <!-- todo | in progress | blocked | done -->

## Grade
Minor

## Task
Jira DARK-63 (https://fragt.atlassian.net/browse/DARK-63)
A build of the dependency graph that is in progress during a save can put the old graph in the cache after the save cleared it. The usages are then out of date until the next save, at most one day. A graph that was built from data older than the last save must never stay in the cache.

## Proof
Approved by Paw, 2026-12-28: automated tests (local and TeamCity). One test reproduces the fault: a graph build is in progress, a save clears the cache, the build ends, and the next read must give a new graph. It fails before the fix and passes after it. No check on the test site is needed for this docket.

## Notes
- DARK-60 (PR #234) is merged. It clears the cache on a delete and loads usages automatically, which makes this bug more likely.
- Start point: `DependencyGraphController.cs`, and each place that clears the cache. Found by reading the code; not reproduced.
- Reviewers, permanent decision by Paw: Opus replaces Fable, and Astra replaces Sol. Plan review: Opus. PR reviews: Opus and Astra. Reviewer check 2026-12-28: the Codex CLI is signed in with ChatGPT, newest Astra id `gpt-6.3-astra`.
- Plan: `docs/plans/2026-12-28-stale-usages-cache-plan.md`. Branch: `DARK-63-stale-usages-cache` from 81c0f55. Baseline there: 903 unit tests passed.

## Questions
