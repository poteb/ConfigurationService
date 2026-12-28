# Stale usages cache — plan

Date: 2026-12-28
Jira: DARK-63 (Minor, light mode). Branch: `DARK-63-stale-usages-cache` (from `origin/main`, 81c0f55).
Docket: `Tasks/20261228-093858-stale-usages-cache.md`.
Approved by Paw, 2026-12-28, with the corrected proof text.

## Short spec

### Goal

A graph that was built from data older than the last save never stays in the cache.

### Cause

`src/Config.Admin.Api/Controllers/DependencyGraphController.cs`: line 31 reads the cache, line 35
builds the graph, and line 36 stores it for one day. A save that commits and clears the cache between
the reads of the build and line 36 has no effect on line 36: the old graph goes in after the clear.

### Background (checked on 81c0f55)

- The clear is `IMemoryCache.Remove(DependencyGraphService.CacheName)`. It is in
  `Changes/ConfigurationChangeService.cs:233`, `Controllers/ApplicationsController.cs:55,73`,
  `Controllers/ConfigurationsController.cs:136,176`, `Controllers/EnvironmentsController.cs:71,143`
  and `Controllers/SecretsController.cs:84,102`.
- Each clear comes after the write returned. In the SQL Server provider the write returns after its
  commit (`src/Config.DataProvider.SqlServer/AdminDataProvider.cs:201,257,458,475,521,537,649,668`).
- Two writes to environments do not clear: "Agents may write" and the color group
  (`Controllers/EnvironmentsController.cs:94,121`). The graph contains neither value.
- Only `DependencyGraphController` reads the cache entry. `IMemoryCache` is one instance per process
  (`Program.cs:28`, `AddMemoryCache`).
- The graph is built only from the environments, applications and configurations that the build reads
  after it starts (`Services/DependencyGraphService.cs:30-32`).

### The solution: put the place in the cache before the build

At a cache miss, the controller puts an empty holder object (a "slot") in the cache **before** the
build reads any data, or takes the empty slot that is already there. When the build ends, it writes
the graph into the slot that it has. It does not touch the cache again. A clear removes the slot. A
build that then ends writes into a slot that no later reader can find.

```csharp
var slot = _memoryCache.Get<CachedGraph>(DependencyGraphService.CacheName);
if (slot?.Response is { } cached)
    return Ok(cached);

// The slot is in the cache before the build reads data, and the build never writes to the cache after that. So a
// save that clears the cache during the build removes the slot, and the old graph cannot come back (DARK-63).
if (slot == null)
{
    slot = new CachedGraph();
    _memoryCache.Set(DependencyGraphService.CacheName, slot, TimeSpan.FromDays(1));
}
var response = await _dependencyGraphService.GetDependencyGraphAsync(cancellationToken);
// The data provider skips a header that it cannot read, also after a cancel: that graph can be incomplete.
if (!cancellationToken.IsCancellationRequested)
    slot.Response = response;
return Ok(response);
```

`CachedGraph` is a private nested class with one `volatile` field, `DependencyGraphResponse? Response`.
A slot with no graph counts as a miss.

| Case | Result |
|---|---|
| A clear between the start and the end of the build (the bug) | The clear removes the slot. The next read builds again |
| A clear in the short time between a check and the store | Not possible: there is no check and no store after the build |
| The write is committed, the clear has not run yet, a build with old data ends | The old graph is visible for that short time. Then the clear removes it |
| The write is committed, the clear has not run yet, a build starts | It reads the new data. The clear removes its slot: one extra build, no old data |
| Two builds at the same time, no save | They share one slot. The first one that ends fills it. When two first reads each make a slot at the same moment, one slot stays; both are safe, because each was made before its build read data. When the build of the slot that stays then fails, the next reads build again until one build ends well (extra builds, no old data) |
| Two builds in one slot with a commit between their reads | The clear of that write removes the slot, whichever graph is in it |
| An old build ends after a build that started after the clear | The old build has the removed slot. It cannot replace the newer graph |
| The build fails or the request is cancelled (also when the build still returns a graph) | The slot stays empty, so the next read builds again. Another build in the same slot can still fill it |

The request that runs during a save can still return the old graph to its own caller, as today. Only
the cache is guaranteed.

### Alternatives, not chosen

- A generation counter or a cancellation token: it needs a new shared service and a change at all nine
  clear places. A counter also needs a lock for the time between the check and the store.
- One shared build (`Task`) in the cache: a cancelled request would then cancel the other readers, and
  the build uses services that belong to one request.

### Scope

In: `DependencyGraphController.cs` and a new test file for it.

Out: more than one server instance; secret usages (DARK-62); the web client; the API contract; the
one-day time (it now counts from the start of the build, not the end); the nine clear places. Also out:
a write that reports an error although the database committed it (for example, the connection is lost
during the commit). The clear does not run then, as today.

### Acceptance criteria

1. A build is in progress, a save clears the cache, the build ends: the next read gives a new graph.
2. With no save, the second read comes from the cache (one build).
3. A build that started before a save and ends after a newer build does not replace the newer graph.
4. After a failed build, the next read builds again. When two builds overlap and only one fails, the next
   read comes from the cache. (Not when both first reads found no slot at the same moment: see the case table.)
5. All unit tests pass. The API response and the web client do not change.
6. **Proof** (approved by Paw, 2026-12-28): automated tests, run locally: the test that reproduces the
   fault (criterion 1) fails before the fix and passes after it, and the full unit test run is green.
   TeamCity shows only a green build of the Admin Api. No check on the test site is needed.

## Tasks

### Task 1 — the tests

Create `src/Config.UnitTests/Controllers/DependencyGraphControllerTests.cs` (NUnit, NSubstitute). It
uses a real `MemoryCache` and a substitute `IDependencyGraphService` whose builds end when the test
says so (`TaskCompletionSource`). The save is a real `ConfigurationsController.Insert` on the same
cache with a substitute data provider, so the test uses the real clear.

One test per criterion 1 to 3, and two for criterion 4 (one failed build; two overlapping builds). For criterion 3: build A starts, save, build B starts and ends, A ends,
the next read gives B with no third build.

Done: the test of criterion 1 fails on the present controller because the read gives the old graph.
The other tests can pass or fail; write each result to the docket's `## Notes`.

### Task 2 — the fix

Change `DependencyGraphController.Get` as shown above, and remove the two dead comment lines after the
store. Keep the BOM and the CRLF line ends.

Done: `dotnet test src/Config.UnitTests/Config.UnitTests.csproj` is green (903 tests before, plus the
new ones), and `dotnet build src/Config.sln` is green. Tests and fix go in one commit, so each
commit on the branch is green.

### Task 3 — self-review and PR

Review the diff, write the proof result to the docket, open the PR. PR gate: the TeamCity build "Build
Admin Api (pote)" (only .NET code changes). Rollback: deploy the previous Admin Api release; there is
no data change.

## AI plan review (Opus, 2026-12-28, on e9d4dde)

0 blockers, 2 should-fix, 2 nitpicks. All accepted, none rejected.

| Finding | Result |
|---|---|
| should-fix: each miss replaced the slot of a build in progress, so a good graph could get lost, and overlapping reads could each do a full build | Changed: a read uses the empty slot that is there. One more test |
| should-fix: the TeamCity part of the approved proof cannot run | Paw approved the corrected text |
| nitpick: "the last one that started stays" is not always true | Changed: the case table |
| nitpick: `AddMemoryCache` is on line 28 | Changed |

## Changes after the PR review (2026-12-28)

- A cancelled request does not fill the slot. `AdminDataProvider.GetAllConfigurationHeaders`
  (`src/Config.DataProvider.SqlServer/AdminDataProvider.cs:41-62`) skips each header that fails, also
  because of a cancel, so the build can return an incomplete graph with no error.
- The case of two first reads at the same moment, of which one fails, is now written down. This is a
  relaxation of criterion 4 as Paw approved it. It costs extra builds, never old data.
- Two more tests: a save while two builds share a slot, and a cancelled request.
