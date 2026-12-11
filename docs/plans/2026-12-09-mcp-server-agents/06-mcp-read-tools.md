# Task 06 — MCP read tools

Jira DARK-47. Spec: `docs/plans/2026-12-09-mcp-server-agents-design.md`, sections *MCP tools*
(header lookup, parser contract, *Read tools*), *Encrypted headers*, *Computing the affected
set* step 2 (the reference scan, shared with task 07) and step 6 (agent-mode redaction in the
parser), *Authentication on `/mcp`* (scope check).
Depends on: task 02 (history ids, author columns), task 03 (`AgentsMayWrite`,
`GetSecretNames`), task 05 (MCP host, `AgentContext`, test host). Next: task 07.

## Goal

The eight read tools work end to end over `/mcp`, with redaction of encrypted content, the
header lookup rules and the scope check. The parser gets its redaction option, and a reference
scanner exists that task 07 reuses.

## Background (code facts)

- `Parser.Parse(json, application, environment, problems, ct, encryptionKey, rootId)`: parses the
  input as `JObject`, finds application/environment by id or case-insensitive name, walks every
  token (`HandleToken`); for a string property value that matches `\(\$ref:(?<ref>[^#]*)#(?<field>[^\)]*)\)`
  (parentheses form, replaced inside the string) or `\$ref:(?<ref>[^#]*)#(?<field>[^"]*)` (whole
  value), it calls `IDataProvider.GetConfiguration(name, appId, envId)`, decrypts when
  `configuration.IsJsonEncrypted`, `JObject.Parse`s it, `SelectToken(field)`; an empty field
  continues with the whole referenced object. Problems: "Reference could not be resolved, …",
  circular guard after 3 resolutions. Post-process: `MoveBaseChildrenToRoot` (root `Base`/`base`
  only), adds `generated_timestamp_utc`.
- `IAdminDataProvider.GetAllConfigurationHeaders` returns live headers with all sections (also
  soft-deleted sections), decrypted; it silently skips headers it cannot read.
- `ConfigurationMapper.ToApi` maps DbModel → API model; read tools return their own DTOs
  (simple records), not the REST models.

## Files

Create:
- `src/Config.Parser/ParseOptions.cs` (`Redact` flag) — or an optional parameter on `Parse`
- `src/Config.Admin.Api/Mcp/ReferenceScanner.cs`
- `src/Config.Admin.Api/Mcp/HeaderLookup.cs`
- `src/Config.Admin.Api/Mcp/AgentReadService.cs`
- `src/Config.Admin.Api/Mcp/Tools/ReadTools.cs` (one `[McpServerToolType]` class)
- `src/Config.Admin.Api/Mcp/Dtos/*.cs`
- tests: `src/Config.UnitTests/ParserRedactionTests.cs`, `src/Config.UnitTests/Mcp/ReferenceScannerTests.cs`,
  `AgentReadServiceTests.cs`, `McpReadToolsTests.cs` (integration)

Change:
- `src/Config.Parser/Parser.cs`, `src/Config.Shared/IParser.cs`
- `src/Config.Admin.Api/Mcp/McpServerSetup.cs` (register `ReadTools`, services)

## Steps

1. Parser redaction (tests first, `ParserRedactionTests` with `TestDataProvider` or an
   NSubstitute `IDataProvider`):
   - New optional argument `Func<string, string, string>? redactPlaceholder = null` on `Parse`
     (`(headerName, field) → placeholder text`). `null` = no redaction = today's behavior;
     existing `ParserTests` stay green and the public Config.Api is unchanged. The read tools pass
     the display form `(n, f) => $"<encrypted: {n}#{f}>"`; task 07 passes a form with a per-run
     random nonce, so a literal string in a configuration can never equal a placeholder (spec
     *Computing the affected set* step 6: placeholders keep their provenance), and renders the
     display form only at the response boundary.
   - With redaction, when the referenced section has `IsJsonEncrypted`: do not decrypt, do not
     parse; set the value to the placeholder (parentheses form: replace the match inside the
     string with the placeholder); do not continue into it (no nested refs, no problems from
     inside it).
   - `MoveBaseChildrenToRoot`: keep `Base`/`base` in place **only** when redaction is on and the
     value is a placeholder this parse produced (track the produced placeholder values in the
     parse); every other case behaves as today (a string `Base` is removed).
   - Tests: placeholder for whole value, path value, parentheses form, `Base` to an encrypted
     header kept with redaction, a plain string `Base` (for example an unresolved
     `"$ref:Missing#"`) still removed with redaction off **and** on, nested ref inside encrypted
     content not followed, non-encrypted unchanged.
2. `ReferenceScanner` (pure, tests first): input = list of (headerId, headerName, sections with
   `Json` already decrypted, `Deleted` flag). For each non-deleted section, `JToken.Parse` the
   JSON (unparseable → recorded as a scan error for that header), walk the string values of
   **properties** (the parser resolves only those; strings inside arrays are not references;
   JSON escapes are decoded by `JToken.Parse`), match both parser patterns, collect referenced
   names.
   Output: `References(headerId) → set of names`, `ReferencedBy(name) → set of header ids`,
   name matching ordinal-ignore-case, plus `Transitive(name or id)`. Tests: case-insensitive,
   escaped `$ref:`, parentheses form, soft-deleted section ignored, cycles terminate,
   dangling names kept.
3. `HeaderLookup`: resolve `name` or `id` among live headers; name match ordinal-ignore-case;
   more than one match → error listing the ids ("name 'X' matches several configurations: id1,
   id2; call again with id"); none → "configuration not found".
4. `AgentReadService` (scoped; tests with NSubstitute `IAdminDataProvider`, `ISecretDataAccess`,
   `IParser`): the only place that turns decrypted data into tool output. Rules:
   - drop soft-deleted sections from every result and count;
   - `isEncrypted(header)` = header flag or any non-deleted section flag;
   - encrypted header → no section `json`; per-section `isEncrypted`;
   - history entries: the same rule per entry (metadata only: `historyId`, `replacedUtc`,
     `updatedBy`, `changeNote`, `encrypted: true`);
   - `updatedBy` display: `"<user> (token: <name>)"` when `UpdatedByToken` is set, `"unknown"`
     when `UpdatedBy` is null.
5. Tools (`ReadTools`, each `[McpServerTool(ReadOnly = true)]` with a description that states the
   parser contract where relevant; every tool first calls `AgentContext.RequireScope("read")`,
   which accepts `read` and `read+write`):
   - `list_configurations(filter?)`, `list_applications()`, `list_environments()` (with
     `agentsMayWrite`), `get_configuration(name?, id?)`,
     `resolve_configuration(name?, id?, application, environment)` — input
     `{"Base":"$ref:<name>#"}` through `IParser.Parse(..., redactPlaceholder: display form)`,
     remove `generated_timestamp_utc`; encrypted header → `{encrypted: true, problems: []}`
     without calling the parser; unknown application/environment → tool error; when the
     selected header's name is shared by another live header (also when called by `id`), the
     name-based resolution is ambiguous → tool error listing the ids (never resolve a different
     header than the one selected);
   - `find_references(name?, id?)` — `ReferenceScanner` over `GetAllConfigurationHeaders`;
     `referencedBy` (direct), `referencedByTransitive`, `references`;
   - `list_secret_names()` — `ISecretDataAccess.GetSecretNames`;
   - `get_configuration_history(name?, id?, page = 1, pageSize = 10)` — max 50;
     `{current, entries}` from `GetConfiguration(id)` and `GetHeaderHistory`.
   - Output shapes exactly as the spec's read-tools table. Errors as MCP tool errors
     (`isError: true`) with plain text.
6. Integration tests (`McpReadToolsTests`, task 05 host, seed data through the SQLite-backed
   provider): each tool's shape; soft-deleted header and section absent; inactive header present
   with `isActive: false`; duplicate name → error with ids; encrypted header: no `json`, resolve
   `{encrypted: true}`; a non-encrypted header referencing an encrypted one shows
   `<encrypted: Enc#path>`; history entry that was encrypted → metadata only; **no tool output
   contains a known decrypted value** (seed `S3cr3t-Value` in an encrypted section and scan every
   tool result string for it); `read` token works on all read tools; `resolve_configuration` by
   id on a duplicated name → error; the raw JSON of a `get_configuration` result has no `$id`
   properties (the `ReferenceHandler.Preserve` setting in `Program.cs` must not reach the MCP
   serializer; if it does, give the MCP server its own serializer options).

## Acceptance checks

- All tests green, including the existing `ParserTests` and `DependencyGraphServiceTests`.
- `tools/list` shows the eight read tools with `readOnlyHint: true`.
- Tool results have no `$id` properties.
- The decrypted-value scan test passes for every read tool.
