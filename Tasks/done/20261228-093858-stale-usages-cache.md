# Stale Usages Cache

## Status
done  <!-- todo | in progress | blocked | done -->

## Grade
Minor

## Task
Jira DARK-63 (https://fragt.atlassian.net/browse/DARK-63)
A build of the dependency graph that is in progress during a save can put the old graph in the cache after the save cleared it. The usages are then out of date until the next save, at most one day. A graph that was built from data older than the last save must never stay in the cache.

## Proof
Approved by Paw, 2026-12-28: Automated tests, run locally: the test that reproduces the fault fails before the fix and passes after it, and the full unit test run is green. TeamCity shows only a green build of the Admin Api. No check on the test site is needed. The fault: a graph build is in progress, a save clears the cache, the build ends, and the next read must give a new graph.

## Notes
- DARK-60 (PR #234) is merged. It clears the cache on a delete and loads usages automatically, which makes this bug more likely.
- Start point: `DependencyGraphController.cs`, and each place that clears the cache. Found by reading the code; not reproduced.
- Reviewers, permanent decision by Paw: Opus replaces Fable, and Astra replaces Sol. Plan review: Opus. PR reviews: Opus and Astra. Reviewer check 2026-12-28: the Codex CLI is signed in with ChatGPT, newest Astra id `gpt-6.3-astra`.
- Plan: `docs/plans/2026-12-28-stale-usages-cache-plan.md`. Branch: `DARK-63-stale-usages-cache` from 81c0f55. Baseline there: 903 unit tests passed.
- AI plan review (Opus, on e9d4dde): 0 blockers, 2 should-fix, 2 nitpicks, all accepted. The table is in the plan.
- `## Proof` names TeamCity, but no TeamCity configuration runs the .NET unit tests (`CLAUDE.md:118`). Question below.
- Human plan review, 2026-12-28. Question: "Which plans do you approve, with their corrected proof texts?" Paw: "DARK-62 and DARK-63. Both agents implement. The .NET tests run locally only". The proof has the corrected text.
- Merged `origin/main` e9cdf41 (PR #235, web client only) before the implementation.
- Proof, local, before the fix (5 new tests on the old controller): 2 failed, 3 passed. `Get_SaveDuringABuild_TheNextReadGivesANewGraph` failed because the next read took the old graph from the cache. `Get_AnOldBuildEndsAfterANewerOne_TheNewerGraphStays` failed too: the old graph replaced the newer one.
- Proof, local, after the fix: all 5 new tests passed. Full unit test run: 908 passed, 0 failed. `dotnet build src/Config.sln`: 0 errors.
- TeamCity gate: Build Admin Api #116 green on 1367819. A new build is needed after the fixes below.
- AI PR review (shared step 3) of 1367819, Opus and Astra (`gpt-6.3-astra`). Neither found an order that leaves an old graph in the cache:

  | Finding | By | Result |
  |---|---|---|
  | should-fix: a cancelled request can cache an incomplete graph, because the data provider skips each header that fails, also after a cancel. The old code did this too | Opus | Fixed: the graph of a cancelled request is not cached. The new test failed before this fix |
  | nitpick: no test has a save while two builds share a slot | Opus | Fixed: a new test |
  | blocker: two first reads find no slot at the same moment, A succeeds, B fails, and the slot of B stays empty | Astra | Rejected, as a deliberate relaxation of criterion 4: it needs two first reads at the same moment and a failed build, and it costs extra builds, never old data. A static lock for that is not worth it. The plan now says this. Paw can decide otherwise at the PR review |
  | should-fix: a test waits forever on an unexpected cache miss | Astra | Fixed: the tests check that a cached read starts no build, and each wait has a time limit |

- Review of the fix diff (1367819..d2f6865) by Astra, one round: 0 blockers, 1 should-fix, 2 nitpicks, all accepted. (1) A cancelled request keeps its earlier response; only the store is left out. (2) The text about the rejected blocker is corrected. (3) Every wait in the tests has a time limit.
- After the fixes: 7 new tests, full run 910 passed, 0 failed.
- Found, not part of this docket: `GetAllConfigurationHeaders` hides every error of a header (for example a timeout), so a graph can miss that header with no log line.
- TeamCity gate: Build Admin Api #117 (id 110778) green on b351f36, the last commit with code. The client build is not needed (only .NET code changes).
- Human PR review (shared step 4) and merge order, 2026-12-28. Question: "What do I do with PR 236 and PR 237?" Paw: "Approve both. I merge 236, update 237 with it, and deploy 237 to test. No prod, no merge of 237". This includes the relaxation of criterion 4. The main session read the code diff before the question: no findings.
- Deploy: no deploy of its own. The change goes to test and to prod with DARK-62 (PR #237), which changes the same Admin API. `main` has not moved since build #117.

Workflow feedback:
- Proof gate: the approved proof named TeamCity for .NET unit tests that TeamCity does not run. The rule to check the CI system first exists (*Proof gate*, item 1), but the check did not find this before the approval. Proposed change: before the proof question, the main conversation reads the CI section of the repo's agent file.

## Questions
