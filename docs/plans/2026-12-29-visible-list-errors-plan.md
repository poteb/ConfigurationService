# Visible list errors — plan

Date: 2026-12-29
Jira: DARK-65 (Minor, light mode). Branch: `DARK-65-visible-list-errors` (from `origin/main`, 19a1331).
Docket: `Tasks/20261229-073306-visible-list-errors.md`.
Approved by Paw, 2026-12-29.

## Short spec

### Goal

An error in the list of configurations or secrets is visible, and a passing fault never gives an
incomplete list that looks complete.

### Cause

Four loops catch every exception of a header and skip the header, with no log line:

- `src/Config.DataProvider.SqlServer/AdminDataProvider.cs:58` (configurations) and `:697` (secrets)
- `src/Config.DataProvider.File/AdminDataProvider.cs:40` (configurations) and `:265` (secrets)

### The rule

| Fault of one header | Result |
|---|---|
| The content cannot be decrypted (wrong key, damaged text) | Skip the header, log one warning with its id |
| File provider: the file is not valid JSON, or holds no header | The same |
| Cancel | Goes up |
| Database error (timeout, lost connection) | Goes up |
| File provider: the file cannot be read (locked, no access, moved or deleted since the listing) | Goes up |
| File provider: a file in the folder that is not `<id>.txt` (`x.bak`, `x.old.txt`) | Not a header: not in the list, no warning |

The warning has the header id only: no name, no JSON, no secret value, no exception object or text.

### Background (checked on 19a1331)

Callers of `GetAllConfigurationHeaders`:

- `Controllers/ConfigurationsController.cs:40` (list page): `catch (Exception)` logs the error and
  returns a problem response. After a database fault the page shows an error, not a partial list.
- `Services/DependencyGraphService.cs:37`: does not catch. `DependencyGraphController.Get` logs, returns
  a problem response and leaves the cache slot empty, so an incomplete graph is not cached.
- `Mcp/AgentReadService.cs:190` and `Mcp/Tools/WriteTools.cs:86`: do not catch. The tool call fails; today
  the agent gets a wrong "not found" or an incomplete list.
- `Changes/SnapshotLoader.cs:34`: depends on the skip, for undecryptable content only. It compares the
  list with `GetLiveHeaderIds` and refuses the load with the ids that are missing. That stays. After a
  database fault, the error now goes up; today the message wrongly says that the header must be fixed.

Caller of `GetAllSecretHeaders`: `Controllers/SecretsController.cs:39` (list page), as the configuration
list. The dependency graph reads secrets with `GetSecretIdsAndNames`, which does not change.

No caller needs the skip for a database error or a cancel.

Only `Config.Admin.Api` registers the two `AdminDataProvider` classes (`Program.cs:78,90`), through the
service container, so a new `ILogger` parameter needs no change there. The other places that
construct them are in the test project: `File/FileAdminDataProviderTests.cs:39`, and
`SqlServer/SqliteAdminDataProvider.cs` with its users (`SqlServer/SqlServerAdminDataProviderTests.cs:37`,
`Controllers/SectionHistoryEndpointTests.cs:45`, the subclass in
`Changes/ConfigurationChangeServiceTests.cs:61`, and the container in `Mcp/AdminApiFactory.cs:58`).
`SqliteAdminDataProvider` takes an `ILogger<AdminDataProvider>` and passes it on, so the container can
make it.

### The solution

The size of the `try` makes the rule, not a list of exception types. In the SqlServer provider, all
database reads move out of the `try`; only the decryption stays in it:

```csharp
header.Configurations = configurations;
try
{
    EncryptionHandler.Decrypt(header.Configurations, _encryptionSettings.JsonEncryptionKey);
}
catch (Exception)
{
    // Without the exception: its text can hold content.
    _logger.LogWarning("Configuration header {HeaderId} cannot be decrypted and is not in the list", header.Id);
    continue;
}
result.Add(header);
```

`EncryptionHandler.Decrypt` works in memory only: no database, no file, no cancellation token
(`src/Config.Encryption/EncryptionHandler.cs`). So `catch (Exception)` there cannot hide a passing
fault or a cancel, and a list of types (`CryptographicException`, `FormatException`, ...) would only
add the risk that one bad header breaks the full list.

In the File provider, the read of the file moves out of the `try`; the parse and the decryption stay in
it. `GetConfiguration(id)` and `GetSecret(id)` share the parse with the list through a private method,
and keep their behaviour.

The File provider lists every file in the folder (`FileHandler.cs:35,200`), but reads only `<id>.txt`
(`:40,222`). A stray file (`x.bak`) gives `FileNotFoundException`, which the old loop hid. That is a
permanent fault, so the two lists and `GetLiveHeaderIds` (`AdminDataProvider.cs:162`) use only `.txt` files.

Accepted: a save in the File provider moves the old file before it writes the new one, so a list at that
moment can fail once. Today the header is then missing with no sign.

Both classes get an `ILogger<AdminDataProvider>` constructor parameter. Both projects get a reference to
`Microsoft.Extensions.Logging.Abstractions`.

### Scope

In: the four loops, their constructors, the comments that describe the skip
(`IAdminDataProvider.cs`, `DependencyGraphController.cs:44`, `Changes/SnapshotLoader.cs:10`,
`SecretDataAccess.cs:52` in the File provider, `DependencyGraphControllerTests.cs:120`), and tests. The
check for a cancel in `DependencyGraphController` and its test stay: the File provider still hides a
cancel in its applications and environments.

Out:

- The same pattern in the File provider's `ApplicationDataAccess.cs:29,47` and
  `EnvironmentDataAccess.cs:27,45`.
- A message in the web client that says a header is missing.
- The controllers: they log every exception as an error, also a cancel. They do this today for a cancel
  in the reads of applications and environments; now also for one in the list.
- A wrong key that by chance gives readable but wrong text.

### Acceptance criteria

For configurations and for secrets, in both providers:

1. A header that cannot be decrypted is not in the list, the other headers are, and there is exactly one
   warning. It has the id, no exception object, and no content.
2. SqlServer: a database error in the reads of one header goes up. File: a file access error goes up.
3. A cancel during the loop goes up.
4. The existing tests pass; the API contract does not change.
5. **Proof** (approved by Paw, 2026-12-29): unit tests for both lists show criteria 1 to 3. The new
   tests fail on the old code, and the full `dotnet test` run passes locally. In test and prod: only a
   read-only check that the list pages load, because the faults cannot be made there safely.

## Tasks

### Task 1 — the logger parameter

Add the package reference and the constructor parameter to both providers, and update the test
constructors. Add one shared `RecordingLogger<T>` in the test project that keeps level, text and
exception. Done: the build is green and the existing tests pass.

### Task 2 — the tests

In `SqlServerAdminDataProviderTests` and `FileAdminDataProviderTests`, per list:

- Undecryptable: a value of 32 zero bytes in base64 (a configuration section also needs
  `IsJsonEncrypted = 1`), next to a good header. This fails on the old code
  because there is no warning.
- Database error: drop the table with the applications of a section, so the read inside the loop fails.
  File: `IFileHandler` throws `IOException` for one file.
- Cancel: the token is cancelled during the loop, not before it, because a token that is cancelled
  before the call also stops the old code. SqlServer: a SQLite function in a view that replaces the
  applications table cancels the token; the next read then throws. The test
  gets the `SqliteConnection` from a command of the wrapped connection. File: `IFileHandler` cancels and throws.

File only: text that is not valid JSON is skipped with one warning; a file without `.txt` is not read.

Done: the tests fail on the old loops. Write the result to the docket.

### Task 3 — the fix

Change the four loops and the comments. Keep the BOM and the CRLF line ends. Done: the new tests and
the full `dotnet test src/Config.UnitTests/Config.UnitTests.csproj` run pass, and
`dotnet build src/Config.sln` is green. Tests and fix go in one commit.

### Task 4 — self-review and PR

PR gate: the TeamCity build "Build Admin Api (pote)" (only .NET code changes). Rollback: deploy the
previous Admin Api release; there is no data change.

## AI plan review (Opus, 2026-12-29, on af33953)

0 blockers, 2 should-fix, 4 nitpicks. All accepted, none rejected.

| Finding | Result |
|---|---|
| should-fix: a stray file in the folder of the File provider breaks the list permanently | Changed: only `.txt` files. The overlap with a save is an accepted passing error |
| should-fix: the list of places that construct the provider is incomplete | Changed |
| nitpick: three more comments describe the old rule | Added to the scope |
| nitpick: the plan does not say if the cancel check in the controller stays | It stays, with the reason |
| nitpick: the SQLite cancel test needs the inner connection | Route added |
| nitpick: the undecryptable configuration needs `IsJsonEncrypted = 1` | Added |
