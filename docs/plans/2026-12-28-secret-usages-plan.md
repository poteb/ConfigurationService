# Usages of a secret: plan

Date: 2026-12-28
Jira: DARK-62 (Minor, light mode). Branch: `DARK-62-secret-usages` (from `main`, 81c0f55).
Docket: `Tasks/20261228-093857-secret-usages.md`.

Paths: `api/` = `src/Config.Admin.Api/`, `tests/` = `src/Config.UnitTests/`, `web/` = `src/Config.Admin.WebClient/`.

## Short spec

### Goal

A user who opens a secret sees which configurations use it, and can open each of them.

### Scope

1. The dependency graph gets one vertex per secret and one edge per pair (configuration, secret) where a live section
   of the configuration has a `$refs:` reference to the secret.
2. EditSecret shows the "Used by" panel in the same place as EditConfiguration. Its links go to the configuration editor.

### Matching rules

A usage is a **text reference by name**. It follows the runtime rules, with the differences that the last column names.

| Step | Runtime (checked in the code) | Graph |
|---|---|---|
| Which strings | The client gives one bound string to `ResolveSecret` (`src/Config.Middleware/Config.Middleware.Net/SecretResolver.cs:21,47`) | Each string **value** in the parsed JSON of a section, also in arrays. Not property names, not comments |
| Pattern | `\$refs:(?<ref>[^#]*)#?[^"]*`, first match only, case-sensitive (`SecretResolver.cs:11,24,50`). Text before `$refs:` is allowed. The `#` is optional: without it the name is the rest of the string | The same: first match per string, `\$refs:(?<ref>[^#]*)`, case-sensitive |
| Name | SQL Server: `sh.[Name] = @name` (`src/Config.DataProvider.SqlServer/SecretDataAccess.cs:33`), with the collation of the database (`CreateScripts/07_SecretHeaders.sql` sets none). `=` ignores spaces at the end. File provider: `InvariantCultureIgnoreCase` (`src/Config.DataProvider.File/SecretDataAccess.cs:22`) | Ordinal, ignore case, after `TrimEnd(' ')` on both names (U+0020 only, as SQL Server). `ReferenceScanner` also uses ordinal-ignore-case (`api/Mcp/ReferenceScanner.cs`). A database with a case-sensitive or accent-insensitive collation would differ |
| Two secrets with one name | The query joins all live headers with the name | An edge to each of them |
| Deleted | Section and header must be live (`SecretDataAccess.cs:36,37`) | A deleted secret has no vertex. A deleted configuration section gives no usage |
| Application, environment, active flags | The secret section must cover the application and the environment and be active | **Not used.** A reference counts as a usage also when the secret does not cover it, or when a section is inactive. The `$ref:` usages work the same way today |

Consequences to accept:
- The runtime column is the SqlServer provider. The File provider (legacy) differs: its `GetSecret` takes the first match,
  checks neither `Deleted` nor `IsActive`, and does not ignore spaces at the end (`SecretDataAccess.cs:16-33`). The graph
  uses the rules of the last column for both providers.
- Usages are direct. When A has `$ref:B#Pwd` and B has the `$refs:`, only B is a usage. The `$ref:` usages do the same.
- A computed name (`$refs:($ref:X#name)#`) and a bare secret name without `$refs:` (the resolver accepts it) are not found.
- After a rename of a secret, "Used by" shows the references to the new name. References to the old name match nothing.

### Out of scope

The MCP tool `find_references`; a warning on the delete of a secret; the cache race (DARK-63); edges between a secret and
its applications and environments.

### Acceptance criteria (the proof, approved by Paw, 2026-12-28)

- **AC1** Unit tests: a configuration with `$refs:Name#` gives a usage of that secret; a deleted section gives none; the
  usages of configurations, applications and environments do not change.
- **AC2** E2e: EditSecret shows "Used by" with the configurations that use the secret, and a link to each of them.
- **AC3** Test site: EditSecret of a secret in use shows the correct configurations, compared with the configurations
  that contain its `$refs:` text. The usages on EditConfiguration, Applications and Environments are as before.
- **AC4** No secret value is in the graph, a log or an error. The graph build decrypts no secret value.

Where each part runs: TeamCity runs only the two builds and `npm test` (vitest). It runs neither the .NET unit tests nor
the e2e suite (CLAUDE.md, *TeamCity*). AC1 and AC2 thus run locally; the TeamCity part of the proof is two green builds.

## Background: code facts

- `api/Services/DependencyGraphService.cs`: `:19` pattern `\$ref:(?<ref>[^#]*)#`, which cannot match `$refs:`; `:35` removes
  deleted sections; `:51-88` vertices and edges for applications, environments and configurations; `:91-104` reference
  edges; `GetReferenceMap` (`:107`) removes double pairs and compares names with `==`. All of this stays as it is.
- **Encrypted JSON**: `GetAllConfigurationHeaders` decrypts each section and skips a header that it cannot read or decrypt
  (`src/Config.DataProvider.SqlServer/AdminDataProvider.cs:32-65`, `src/Config.DataProvider.File/AdminDataProvider.cs:29-47`).
  So the graph sees plain JSON, and references in encrypted sections count. The graph then tells which secret *names* an
  encrypted configuration uses, to users who can open that configuration decrypted: the policy `RealUser` guards
  `DependencyGraphController`, `ConfigurationsController` and `SecretsController`. A skipped header gives no usage, as today.
- **Secrets source**: `IAdminDataProvider.GetAllSecretHeaders` reads and decrypts every value, and skips a secret whose
  value it cannot decrypt (SqlServer `AdminDataProvider.cs:671-704`). That gives a false "No usages" and puts all values in
  memory. `ISecretDataAccess.GetSecretNames` decrypts nothing but gives no ids. Hence the new method in task 1.
- `ISecretDataAccess` has two implementations (SqlServer, File) and is registered for both providers (`api/Program.cs:77,89`).
  `DependencyGraphService` is made by DI (`api/Program.cs:95`) and in `tests/DependencyGraphServiceTests.cs:34,43`.
- **Deleted and renamed secrets**: the SQL delete removes the rows; a save can set `Deleted`. `SecretsController.cs:84,102`
  clears the graph cache on a save and on a delete, so no cache code changes here.
- **File provider**: it has the same graph code. Its admin login needs SqlServer, so it gets unit tests only.
- **Client**: only `UsagesPanel.svelte` reads the graph; it filters the edges on `toId` (`:41`) and keys the list on `fromId`
  (`:68`), so two edges for one pair would break the page: one edge per pair is a contract. The panel is used in
  `HeaderDetails.svelte:84` and in `NameTablePage.svelte:128` (Applications and Environments). New edges point only to
  secret ids, so those usages cannot change. Edges from a secret to its applications would change them: not added.
- **Generated API types**: `Vertex`, `Edge` and `DependencyGraphResponse` do not change, `Vertex.Type` is a string, so
  `generated.d.ts` stays as it is and `gen:api` is not needed.
- **Mock and server**: the e2e mock answers `edges` from a hand-written list with `fromId, toId, fromName, toName`
  (`web/e2e/mocks.ts`), and `vertices: []`. The client reads no vertices. The server JSON also has `id`.

## Tasks

### 1. Ids and names of the secrets, without values

- `ISecretDataAccess`: `Task<List<SecretName>> GetSecretIdsAndNames(CancellationToken)` with
  `public record SecretName(string Id, string Name)` in `Config.DataProvider.Interfaces`. Live headers only.
- SqlServer: `SELECT [Id], [Name] FROM [SecretHeaders] WHERE [Deleted] = 0 ORDER BY [Name]`. It needs the read right on
  `SecretHeaders`, which `GetSecretNames` and the Secrets page already use.
- File: the loop of `GetSecretNames`; `GetSecretNames` then takes its names from the new method (one loop, same result).
- Tests first, next to the `GetSecretNames` tests of both providers: live headers with their ids, deleted ones left out,
  values that cannot be decrypted do no harm.

Done when: the new and the existing `SecretDataAccess` tests pass.

### 2. Secrets in the graph

- New `api/Services/SecretReferences.cs`: a static, pure `IReadOnlySet<string>? NamesIn(string json)` with the matching
  rules above. JSON that does not parse gives `null`: such a section cannot be resolved at runtime either, so it gives no
  usage. The service then logs a warning with the header id and the section id only. It does not log the exception or its
  message, because that text can hold content of the section.
- `DependencyGraphService` gets two new constructor arguments: `ISecretDataAccess` and `ILogger<DependencyGraphService>`. After the existing loops it adds a
  vertex per secret (`Type` = `typeof(Model.Secret).ToString()`), then per configuration header one edge to each secret
  whose name is in the names of its live sections. The edge ids go in `Vertex.Edges` of both ends, as for the other edges.
- A comment says why there are no secret-to-application edges.
- Tests first:
  - `SecretReferencesTests`: plain; nested and in an array; without `#`; text before `$refs:`; two references in one string
    (first only); `$ref:` and `$REFS:` do not match; a property name does not match; escaped characters in a name
    (`\u00e6`); invalid JSON gives `null`.
  - `DependencyGraphServiceTests`: a usage (AC1); a deleted section gives none; the same secret in two sections gives one
    edge; other case matches; a space at the end matches, on the
    reference and on the secret name; two secrets with one name; a deleted secret has no vertex
    and no edge; an unknown name gives no edge; **no change**: one data set with `$ref:`, applications and environments,
    built with and without the secrets, gives the same edges to configurations, applications and environments, and a
    secret has no edge to its applications; invalid JSON gives no usage, the graph still builds, and the log has the two ids
    and no section content; `GetAllSecretHeaders` gets no call (AC4).
  - `tests/Mcp/DependencyGraphEndpointTests.cs`, HTTP `GET /DependencyGraph` on the test host (`AdminApiFactory`, a session
    from `FakeUserDataAccess.AddSession`): real DI and SQL (SQLite); a reference in an **encrypted** configuration is
    found; the edge JSON has the field names that the e2e mock uses; the secret value is not in the response; a secret with a
    stored value that cannot be decrypted still shows its usage (AC4).

Done when: all .NET tests pass.

### 3. "Used by" on EditSecret

- `HeaderDetails.svelte`: the condition becomes `!isNew`, the comment about secrets goes, and
  `editRoute={(g) => configurationDescriptor.editRoute(g)}`: the source of an edge is always a configuration.
  `UsagesPanel.svelte` does not change.
- E2e tests first:
  - `mocks.ts`: the workbench fixtures get edges that agree with their own JSON. `MessageBroker` has
    `$refs:DbPassword#` in all five sections, so there is one edge `cfg-broker` → `secret-1`. For `secret-broker`,
    `AppSettings` and `Database` get a `$refs:BrokerPassword#` in the workbench fixtures, with one edge each.
    A third secret, `UnusedSecret`, has no reference.
  - `workbench.spec.ts`: the test "the usages load without a click and do not hold the page" also runs for the secret page, with the
    expected links per page (three for the configuration, two for the secret). The comment at the top of the file changes: it
    says that the graph does not know secrets.
  - `workbench-functions.spec.ts`: the test at "a secret has a value field and no JSON, tests, history or usages" loses
    "or usages". New tests: a secret in use shows its configurations, each link has the `/EditConfiguration/<id>` address,
    and a click opens that configuration; `UnusedSecret` shows "No usages"; a new secret has no panel; the
    usages load again after a rename and save.

Done when: `npm run check`, `npm test`, `npm run build` and the full e2e suite pass (own `E2E_PORT`, one worker, `--retries=1`).

### 4. Docs

- `CONTEXT.md`, *Usage*: add secret to the entities, and the secret editor to the pages that load by themselves.

Order: 1, 2, 3, 4. Each task is one commit with green tests.

## Test site and rollout

- **Before** the deploy to test: save the answer of `GET /DependencyGraph` of the test site. After the deploy, compare its
  edges without the ids: the edges to configurations, applications and environments must be the same, except for changes
  that others made in between. The API keeps the graph for one day, so the saved answer can be old (DARK-63): check a
  difference against the configuration itself before you call it a regression.
- Compare "Used by" of at least two secrets in use, and one with no use, with the texts in `GET /Configurations`: parse the
  answer, skip the sections with `deleted: true` (the answer has them), and search the `json` of each other section for
  `$refs:` + the name + (`#` or the end of the string), ignoring case. Compare the distinct configuration names. Explain
  each difference (for example a property name, or a second reference in one string).
- Report names and counts only. The answer holds decrypted configurations, so it is not saved to a file.
- Both need a logged-in browser session on the test site. Paw logs in; the agent types no password.
- Deploy the Admin API first, then the WebClient: a new client on an old API shows "No usages" for every secret. The other
  way round is harmless. There is no database change. Rollback: the client first, then the API.
- TeamCity gates: Build Admin Api (pote) and Build Admin Client Svelte (pote).

## Parallel work

DARK-63 owns `DependencyGraphController.cs` and the places that clear the cache: this plan edits none of them. If DARK-63
also makes a `DependencyGraphService` in a test, the new constructor arguments need a small merge fix there.
DARK-64 changes the theme: no shared lines.
