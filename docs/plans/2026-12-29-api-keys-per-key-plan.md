# API keys per key — plan

Date: 2026-12-29
Jira: DARK-68 (Minor, light mode). Branch: `DARK-68-api-keys-per-key` (from `origin/main`, e581f4c).
Docket: `Tasks/20261229-094704-api-keys-per-key.md`.
Waits for the review by Paw.

Paths: `api/` = `src/Config.Admin.Api/`, `sql/` = `src/Config.DataProvider.SqlServer/`,
`ifc/` = `src/Config.DataProvider.Interfaces/`, `web/` = `src/Config.Admin.WebClient/`.

## Short spec

### Goal

The list of API keys sends no key. Each add, change and delete is one call for one key, and a call on a key that
another user changed or deleted is refused. A lost key stops an application, so no step may lose one silently.

### Today

- `GET ApiKeys` sends all names and keys (`api/Controllers/ApiKeysController.cs:27`). `POST ApiKeys` replaces the
  full list (`:42`; `sql/AdminDataProvider.cs:597`: delete all, insert all, no lock), so the last save wins.
- The table has only `[Name]` NVARCHAR(200), the primary key, and `[Key]` NVARCHAR(500), encrypted
  (`sql/CreateScripts/11_ApiKeys.sql`). There is no id and no version.
- The audit row has id "0", action "Save" and no name (`ApiKeysController.cs:47`).
- `Config.Api` reads the keys only through `IDataProvider.GetApiKeys` (`src/Config.Auth/ApiKeyValidation.cs:16`).

### The calls

All are `POST` with the name in the JSON body, all need `RealUser`. A name can hold `/`, `%`, `+`, a space or be
empty; in a route or a query it needs encoding rules that IIS and the router handle differently, and it goes into
the IIS log. A body has none of that. `POST` with a verb in the route is in use already (`Configurations/delete/...`).

| Call | Body | Answer |
|---|---|---|
| `GET ApiKeys` | | `{ keys: [{ name, version }] }` |
| `POST ApiKeys/show`, `POST ApiKeys/copy` | `{ name }` | 200 `{ key, version }`; 404 when the name is not stored |
| `POST ApiKeys/add` | `{ name, key }` | 200 `{ name, version }`, as stored |
| `POST ApiKeys/change` | `{ name, version, newName, newKey }`; `null` = stays | 200 `{ name, version }`, as stored |
| `POST ApiKeys/delete` | `{ name, version }` | 200 |

`show` and `copy` do the same work; they differ only in the action of the audit row.

Refusals, body `{ errors: ["..."] }` (the client shows this, `web/src/lib/api/client.ts:89-97`). Nothing is written:

| Case | Status | Text |
|---|---|---|
| Change or delete: name not stored, or another version | 409 | `The API key "X" was changed or deleted after you loaded it.` |
| Add or change: another row has the name | 409 | `An API key named "X" already exists.` |
| New or changed name: empty / over 200 characters | 400 | `The name must not be empty.` / `The name is too long (at most 200 characters).` |
| Change with no new name and no new key | 400 | `There is nothing to change.` (no write, no audit row) |
| New key: empty / too long | 400 | `The key must not be empty.` / `The key is too long.` |
| Show or copy: name not stored | 404 | `The API key "X" does not exist any more.` |
| All other errors | 500 | A fixed text for each call, never `ex.Message` |

### Decisions

1. **Version = a keyed hash, no database script.** `version` = HMAC-SHA256 over the length of the name, the name and
   the decrypted key, as base64url. The HMAC key is derived from `JsonEncryptionKey` with a fixed label
   (HMAC-SHA256 of the label), so the encryption key itself is not used for two things.
   - Without the server's secret, a user cannot test guesses of a weak key against it. A plain hash permits that.
   - The name is in it, so two rows with an equal key have different versions. The ciphertext cannot be sent: its IV
     is fixed (`src/Config.Encryption/EncryptionHandler.cs:13`), so equal keys show.
   - It is the same after a restart and on each server. ASP.NET Data Protection keys are in memory only here.
   - It uses the decrypted key, so an old plaintext row gives a version too, and a later encryption of the same key
     is no false conflict.
   - Limit: "A to B and back to A" by another user is not seen. The stored data is then what the user loaded.
2. **Check under the lock.** Each write takes `AcquireConfigurationWriteLock` (`sql/AdminDataProvider.cs:436`) in its
   transaction, then reads all rows, finds the row by its exact name (ordinal), compares the version, and
   writes that one row. The lock is shared with configuration writes; key writes are rare and short.
3. **Rename** is an `UPDATE` of `[Name]` and, only with a new key, `[Key]`. It is one row, so the key is never absent,
   and a rename does not touch the stored key.
4. **Name rule** = that of applications and environments (`ifc/EntityNames.cs`): trimmed, no case, not empty, not
   taken; an unchanged name is not checked or trimmed. The page has the same rule (`web/src/lib/rows/editRows.ts`).
   The collation of the primary key can find more names equal than C# does. So the write also asks the database:
   `SELECT [Name] ... WHERE [Name] = @newName`; an answer other than the row itself is "already exists".
5. **Key rule**: a new key is trimmed (an HTTP header has no outer spaces, so such a key never matches) and not empty.
   "Too long" is: the encrypted text is over 500 characters (367 bytes of key is the maximum). No `maxlength` in the
   page: it cuts a pasted key silently.
6. **Audit.** `EntityType` "ApiKeys"; `EntityId` "0" as today, because the column is NVARCHAR(36)
   (`sql/CreateScripts/13_AuditLog.sql`) and a name can have 200 characters. `Content` is JSON with names only:
   `{"name":"a"}`, for a change `{"name":"a","newName":"b","keyChanged":true}`. Actions: `Show`, `Copy`, `Add`, `Change`, `Delete`.
   - A write: the audit row is in the same transaction (`AuditLogInTransaction`). When it fails, nothing is written, 500.
   - Show and copy: the audit row is written **before** the key is sent. When it fails, no key, 500. The table is in the
     same database as the keys, so this costs almost no availability. The helper `AuditLogger.AuditLog` cannot be used:
     it hides a failure (`api/Helpers/AuditLogger.cs`).
   - A key that the page already has (shown, or not saved) is copied without a call, so that copy has no audit row.
7. **No leak.** A resource filter on the controller sets `Cache-Control: no-store`, so it covers every answer of the controller,
   the automatic 400 for a bad body included. A 401, 403 or 405 does not reach it and holds no key. No log line, audit row
   or error text gets a request body, a key or a version.
8. **Different shape of the list** (`keys` at the top, not `apiKeys.keys`), so that an old page and an old API fail
   safely. See *Deploy order*.
9. **File provider: `NotSupportedException`** for the new methods, as for "Agents may write"
   (`src/Config.DataProvider.File/AdminDataProvider.cs:206`). The Admin API cannot start with it (`api/Program.cs:166-182`,
   `File/UserDataAccess.cs`), so code there can never run. `GetApiKeys` stays; Config.Api uses it.

### The page

- Show, Copy, change and delete send the **stored** name and version of the row (`table.savedRow(row.id)`), never the text of
  the name field. With an unsaved rename, the field can hold the name of another key.
- A stored key shows as "Hidden", with **Show** and **Copy**. The field has a fixed text, not a number of dots that
  follows the length. **Show** gets the key and makes the field editable; **Hide** removes it from the page again
  (only while it is not edited). To type a key by hand: Show or Generate new first.
- **Copy** without Show gets the key and puts it on the clipboard. The key does not go into the page state.
- A new or generated key that is not saved is visible, and Show/Copy need no call. After a save the list is loaded
  again and all keys are hidden.
- **Show** also takes over the version that comes with the key: the user now edits what is stored now, not
  what was stored at the load. Copy does not.
- An answer of Show is dropped when the row is gone, has a key already, a save runs, or the stored version of the row is no
  longer the one from the start of the call (a save that ended in between and did not reload).
- **Clipboard.** Firefox and Safari permit a write only shortly after a click, and Safari refuses it after an awaited
  call. So the page calls `navigator.clipboard.write([new ClipboardItem({ 'text/plain': <promise> })])` directly in the click. The promise does the
  call and gives a `Blob` (`text/plain`), which more browser versions accept than a string. MDN and WebKit document a promise as value.
  `write` fails in the same way for a failed call and a refused clipboard, so the result of the call is kept apart. When `ClipboardItem` is
  missing: wait for the key, then `writeText`. When the clipboard refuses: "Could not copy. Use Show and copy the key by
  hand." A failed call shows the message of the server instead. HTTPS is needed today too (`crypto.randomUUID`).
- **Save** sends only changed rows: deletes, then rows with only a new key, then the new and renamed rows in the order of
  `writeOrder`, as `NameTablePage.svelte`. `writeOrder` does not get the key-only rows: two old names that differ only in an outer
  space would wait for each other, and the page would report a name swap that is not there. A swap of two names is refused with the same text as there. (Today one save can do it.)
- **A refused row (400, 409) does not stop the save.** The other rows are independent, and a stop would hold back their
  keys. The server still refuses each follow-up that depends on the refused row (a name that is not free). Every other error
  (network, 500, 401) stops the save. The bar then says `Saved 2 of 3 changes.` and the message of each refused row.
  Written rows are marked as written with their new version; the rest stay as unsaved changes.
- **After a 409** nothing is overwritten and the edits stay, so a generated key can still be copied. The bar adds
  "Discard changes to load the current list." After a refused or stopped save, *Discard changes* loads the list again
  (today it goes back to the old load, which would give the same 409).
- When the answer of a write is lost, a second save gives 409 although the first one worked. The reload shows it.

### Deploy order

Admin API first, then the client at once. No order loses a key; between the two, the page only shows an error:

| | New API | Old API |
|---|---|---|
| New page | Works | The list has no `keys`: failed load, no Save |
| Old page, loaded now | The list has no `apiKeys.keys`: "The Admin API sent no list of API keys.", no Save (`web/src/routes/ApiKeys/+page.svelte:35`) | As today |
| Old page, open since before | Save fails and nothing is written; the edits stay on the page. The API gives 405, but the browser sends a preflight first and that fails, so the text is probably "Could not reach the Admin API". This is not an outage | As today |

The stored data does not change, so both parts can go back to the old version. Config.Api needs no deploy. Between the
stop of the old Admin API and the start of the new one there is one instance per environment, so no old full-list save
runs next to a new call.

### Out of scope

Rights per role, a database script, hashing of the stored keys, the encryption with its fixed IV, `Config.Api`,
warnings for equal or weak keys, and a merge of two edits of one key.

### Acceptance criteria

1. The calls and refusals in the tables above, over HTTP. A guest gets 403, no session 401, on each call.
2. The list has names and versions only; no key, part of a key or ciphertext, also not in an error, a log or an audit row.
3. Two users change different keys: both succeed. A second change or delete with an old version: 409, the row and the
   audit log stay as they are.
4. When the audit row cannot be written, a change is not stored and a show gives no key.
5. The page: Show, Hide, Copy without Show, copy of an unsaved key, a partly refused save, and Discard after a 409.
6. Config.Api accepts a key that was added or changed with the new calls, and an old plaintext row that was renamed.
7. Proof (approved by Paw, 2026-12-29):
   - Local: .NET unit tests, vitest and e2e tests are green (no CI system runs the .NET or e2e tests).
   - Test environment: the list response has no key; Show and Copy give the correct key; a second change of the same key
     gets 409; the audit log has names only.
   - Prod, read only: the list response has no key, and the names are the same as before the deploy.

## Tasks

### 1. Version and rules

- `src/Config.Encryption/ApiKeyVersion.cs`: `static string Compute(string name, string key, string encryptionKey)` (decision 1).
- `ifc/EntityNames.cs`: `CheckApiKey(storedName, name, storedNames)`, "An API key", with the stored name as the id, and the
  200 characters. New kind `TooLong` in `EntityNameErrorKind`; `api/Helpers/EntityNameResults.cs` gives 400 for each kind
  other than `Taken`, so it needs no change.
- `ifc/ApiKeyException.cs`: kinds `Changed` (409) and `Invalid` (400: the key, or nothing to change), message for the user, never a key.

Tests: the version differs for another key, another name and another encryption key; the border between name and key counts
(`"ab"+"c"` is not `"a"+"bc"`); it is stable. `EntityNamesTests`: the API key cases.

### 2. Provider — `ifc/IAdminDataProvider.cs`, `sql/AdminDataProvider.cs`

`SaveApiKeys` goes away, in the interface, both providers, `IFileHandler`, `TestDataProvider`, with its tests and the unused
`EncryptionHandler.Encrypt(ApiKeys)`. New:

```csharp
Task<List<ApiKeyInfo>> GetApiKeyInfos(CancellationToken ct);                 // record ApiKeyInfo(string Name, string Version)
Task<ApiKeyValue?> GetApiKey(string name, CancellationToken ct);             // record ApiKeyValue(string Key, string Version)
Task<ApiKeyInfo> AddApiKey(string name, string key, ApiKeyAudit audit, CancellationToken ct);
Task<ApiKeyInfo> ChangeApiKey(string name, string version, string? newName, string? newKey, ApiKeyAudit audit, CancellationToken ct);
Task DeleteApiKey(string name, string version, ApiKeyAudit audit, CancellationToken ct);
delegate Task ApiKeyAudit(DbConnection connection, DbTransaction transaction, string storedName);
```

`audit` is called after the write and before the commit, with the name as it is now stored (for a delete: the deleted
name). When it throws, the transaction rolls back. The controller gives the audit; the provider calls it.
Order in a write: lock, read, version, name rule, key rule, database name check, write, audit, commit.

Tests on SQLite (`SqlServerAdminDataProviderTests`): each rule, the lock is taken before the read (a subclass changes the row
inside `AcquireConfigurationWriteLock`, and the call gets `Changed`), other rows byte-equal after each write, a rename keeps
the stored `[Key]` text (also a plaintext one), audit failure rolls back, and `DataProvider.GetApiKeys` reads the result
(criterion 6). SQLite has no primary key on this test table (`InMemorySqlConnectionFactory.cs:140`): add it as in the script.
One manual check on LocalDB with the script-11 table: 20 parallel changes of one key with one version give one success and 19
refusals; 20 parallel adds of different names give 20 rows; a name that only the collation finds equal gives "already exists".

### 3. Controller — `api/Controllers/ApiKeysController.cs`

The calls, `no-store`, fixed error texts and the audit of decision 6. Request and response models in
`src/Config.Admin.Api.Model/RequestResponse/`; `Model/ApiKeys.cs`, `ApiKeysResponse.ApiKeys` and `Mappers/ApiKeysMapper.cs` go away.

Tests: new `Mcp/ApiKeyEndpointTests.cs` on `AdminApiFactory`: criteria 1-4, `POST /ApiKeys` gives 405, names with `/`, `%`,
a space and an empty old name, `no-store` on a 200, a 409 and the automatic 400, and the audit row of each action. One test sends a marker
key through every call and refusal, and looks for the marker and its ciphertext in each answer (other than show and copy), in all
audit rows and in the log.

### 4. Client

- Types: `src/Config.UnitTests/Mcp/OpenApiDocumentExport.cs` writes the OpenAPI document from the test host, with no database; then
  `npx openapi-typescript <document> -o src/lib/api/generated.d.ts`. `web/src/lib/api/adminApi.ts`: the six calls.
- `web/src/lib/clipboard.ts`: `copyText(text: string | Promise<string>)` (see *Clipboard*).
- `web/src/lib/rows/rowTable.svelte.ts`: `setStoredKey(id, key | undefined, version?)` changes the row and its saved copy together
  (Show, Hide). `editRows.ts`: an undefined `key` already means "not known, not changed"; export `isRenamed` and `isKeyChanged`, so
  that the save sends `null` for what did not change.
- `web/src/routes/ApiKeys/+page.svelte`: *The page*. The answer of a write sets the row's name and version **before** `markWritten`,
  which copies the row to the saved state.

Tests: vitest for the row functions and `clipboard.ts` (a promise that fails, no `ClipboardItem`). E2e: `e2e/mocks.ts` stores per
key with a version and refuses as the server does; the seven API key tests in `admin-pages-functions.spec.ts:332-425` move to the
new calls; new tests for criterion 5, a Show answer that comes after Generate new or after
a partly refused save that wrote the row, Show and Copy of a row with an unsaved rename (its own key), and a new key for both of
two rows whose names differ only in an outer space. The clipboard is read in Chromium.
By hand before the PR: Copy without Show in Firefox. Safari cannot be tested on Windows; say so in the PR.

### 5. Docs

`CLAUDE.md`, *Key domain concepts*: one line on `ApiKeyVersion`, the calls per key and "names only" in the audit.

### Order and proof

1 → 2 → 3 → 4 → 5, with a commit at each green step. Tasks 2 and 3 are one commit: the removal of `SaveApiKeys` breaks the controller.

- **Test**: with a temporary key `dark68-test`: add, show, copy, change, change again with the old version (409), delete.
  Audit: `SELECT [Username], [Action], [Content] FROM [AuditLog] WHERE [EntityType] = 'ApiKeys' ORDER BY [Id] DESC`. This needs a login
  on the test site and read access to the test database; for what the agent does not have, Paw runs it.
- **Prod**: `SELECT [Name] FROM [ApiKeys] ORDER BY [Name]` before and after the deploy. It reads names only: the old
  `GET ApiKeys` sends the keys, so it is not used for the "before" list. After the deploy: `GET ApiKeys` only, no Show.
  This needs read access to the prod database and a login on the prod Admin API; for what the agent does not have, Paw runs it.

## AI plan review (Opus, 2026-12-29)

No blockers. 3 should-fix and 6 nitpicks, all accepted:

| # | Severity | Finding | Change |
|---|---|---|---|
| 1 | should-fix | With an unsaved rename, Show or Copy can get the key of another row | The stored name and version are sent; e2e test |
| 2 | should-fix | A late Show answer can put an old version back after a save | Dropped when the stored version changed; e2e test |
| 3 | should-fix | `writeOrder` can report a swap for two rows with only a new key | Key-only rows go apart; e2e test |
| 4 | nitpick | The old page gets a failed preflight, not a 405 | *Deploy order* |
| 5 | nitpick | `no-store` in the actions does not cover the automatic 400 | Resource filter, claim limited |
| 6 | nitpick | A change with nothing to change is not defined | 400, no audit row |
| 7 | nitpick | A string promise and one failure for two causes | `Blob`; the result of the call is kept apart |
| 8 | nitpick | `gen:api` needs no database | `OpenApiDocumentExport` |
| 9 | nitpick | The prod proof names no rights | Added |
