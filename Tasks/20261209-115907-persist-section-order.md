# Persist Section Order

## Status
todo  <!-- todo | in progress | blocked | done -->

## Grade
Major

## Task
Jira DARK-49 (https://fragt.atlassian.net/browse/DARK-49)
Overlapping sections of a Configuration Header are resolved at random: the schema stores no section order, every section of a header gets the same `CreatedUtc`, and the resolution query orders by `CreatedUtc DESC`. Persist the section order: a new order column stores the editor order on save, resolution picks the first matching section in that order, and the admin UI keeps the order the user sees (CONTEXT.md: "Sections have an explicit order that affects resolution").

## Notes
- Start only after DARK-47 (MCP server, `Tasks/20261209-081259-mcp-server-agents.md`) is merged. DARK-47 changes the same save path (`SaveOptions`, write lock, `Version`), the resolution query and the CreateScripts numbering.
- DARK-47 treats overlapping sections as a problem ("overlapping sections for <application> × <environment>", spec *Affected environments* rule 5, *Open points* 3). This fix must update that rule to the new order rule, in the MCP affected-set calculator and the spec.
- Resolution query: `src/Config.DataProvider.SqlServer/DataProvider.cs` (around line 29, `ORDER BY c.[CreatedUtc] DESC`). Also check the File provider and Config.Api.
- Revert (DARK-47) does not restore section order today; decide whether it should once order exists.

## Questions
