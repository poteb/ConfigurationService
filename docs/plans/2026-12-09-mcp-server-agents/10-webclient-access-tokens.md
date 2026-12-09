# Task 10 — WebClient: Access tokens page

Jira DARK-47. Spec: `docs/plans/2026-12-09-mcp-server-agents-design.md`, sections *UI: "Access
tokens" page*, *REST endpoints* (tokens, `mcpEnabled`), *Lifecycle* (create, regenerate,
revoke, expired tokens), *Developer docs* (the `claude mcp add` hint).
Depends on: task 04 (token endpoints, `mcpEnabled`), task 05 (running API for manual check).
Next: none (task 11 is independent).

## Goal

A Real User manages own Personal Access Tokens from the **user menu**; an Admin also sees an
"All users" tab. The page is hidden when MCP is off.

## Background (code facts)

- SvelteKit static SPA, Svelte 5 runes, Tailwind + shadcn-svelte components in
  `src/lib/components/ui/` (`dialog`, `table`, `button`, `input`, `select`, `badge`, `alert`,
  `dropdown-menu`, `sonner` for toasts), dialogs in `src/lib/components/dialogs/`
  (`ConfirmDialog.svelte`).
- API helpers in `src/lib/api/client.ts` (`getJson`, `postJson`, `deleteJson`, `seg`,
  `ApiResult`). Auth endpoints are hand-typed in `src/lib/api/authApi.ts` (for example
  `getProvider`, `ProviderResponse = { type: string }`, `TokenResponse`); follow that file for the
  token endpoints (no `gen:api` needed for this task).
- `src/lib/components/UserMenu.svelte` has dropdown items (change password, logout).
  `src/lib/auth/session.svelte.ts` holds the session (`role`, `username`).
- Users admin page: `src/routes/users/+page.svelte` (Admin-only page pattern, list + dialogs).
- Unit tests: Vitest (`*.test.ts` next to the code, jsdom). E2E: Playwright in `e2e/` with mocked
  routes (`e2e/mocks.ts`, `makeFixtures()`), no real backend.

## Files

Create:
- `src/Config.Admin.WebClient/src/lib/api/tokensApi.ts` (+ `tokensApi.test.ts`)
- `src/Config.Admin.WebClient/src/lib/tokens/tokens.ts` (pure helpers: expiry label, expired
  check, `claudeMcpAddCommand(baseUrl)`) + `tokens.test.ts`
- `src/Config.Admin.WebClient/src/routes/access-tokens/+page.svelte`
- `src/Config.Admin.WebClient/src/lib/components/dialogs/TokenValueDialog.svelte` (shows the
  value once, copy button, "You will not see this value again")
- `src/Config.Admin.WebClient/e2e/access-tokens.spec.ts`

Change:
- `src/Config.Admin.WebClient/src/lib/api/authApi.ts` (`ProviderResponse` gets
  `mcpEnabled?: boolean`)
- `src/Config.Admin.WebClient/src/lib/components/UserMenu.svelte` (item "Access tokens", only
  when `mcpEnabled`)
- nothing calls `getProvider` today (it is only defined in `authApi.ts`): add the load in
  `src/routes/+layout.ts` (after the runtime config is loaded) or a small store
  `src/lib/stores/provider.ts`, and keep `mcpEnabled` there. Fail closed: an error or a missing
  field means `mcpEnabled = false`; while loading, the menu item is hidden and direct navigation
  to `/access-tokens` waits for the result, then shows "Not available" when off.
- `src/Config.Admin.WebClient/e2e/mocks.ts` (token routes, provider with `mcpEnabled`)

## Steps

1. `tokensApi.ts` (tests first with a mocked `fetch`, as `client.test.ts` does):
   `listTokens()` → `GET api/tokens`; `createToken({name, scope, expiresInDays})` →
   `POST api/tokens`; `regenerateToken(id, expiresInDays)` → `POST api/tokens/{id}/regenerate`;
   `revokeToken(id)` → `DELETE api/tokens/{id}`; `listAllTokens()` → `GET api/tokens/all`.
   Types: `TokenInfo {id, name, scope, createdUtc, expiresUtc, lastUsedUtc}`,
   `CreatedToken {id, name, scope, expiresUtc, token}`, `RegeneratedToken {expiresUtc, token}`,
   `AdminTokenInfo {id, name, owner, lastUsedUtc}`.
2. `tokens.ts` helpers + tests: `isExpired(expiresUtc, now)`, `lastUsedLabel` ("never" when
   null), `claudeMcpAddCommand(apiBaseUrl)` → `claude mcp add --transport http configservice
   <apiBaseUrl>/mcp --header "Authorization: Bearer <your token>"` (never the real value), name
   rule check mirroring the backend (1–50, letters, digits, `. - _`).
3. Page `/access-tokens`:
   - Tabs: **My tokens** (everyone), **All users** (only when the session role is `Admin`).
     `src/lib/components/ui/` has no `tabs` component: add the shadcn-svelte `tabs` component
     (`npx shadcn-svelte@latest add tabs`, the way the other `ui/` components were added), or use
     two buttons with `aria-pressed` if the CLI is not available.
   - My tokens: table name, scope, expiry (badge "Expired" when past), last used; actions
     Regenerate (dialog: expiry days, default 30, 1–90), Revoke (`ConfirmDialog`). Create button
     → dialog with name, scope select (`read` / `read+write`), expiry days (default 30, max 90);
     on success open `TokenValueDialog` with the value; the value lives only in that dialog's
     state and is cleared when it closes (never stored in a store or localStorage).
   - All users: table name, owner, last used — no scope, no expiry; action Revoke (confirm). No
     regenerate.
   - Hint box: the `claude mcp add` command from the helper, and "See README: Connect an AI
     agent".
   - Errors with the existing `ErrorBanner`; 409 on create → "a token with this name exists".
4. User menu: add "Access tokens" (navigates to `/access-tokens`) only when `mcpEnabled` is
   true. Direct navigation to `/access-tokens` with MCP off shows "Agent access is not enabled
   on this server".
5. E2E (`access-tokens.spec.ts`, mocked routes): menu item hidden when `mcpEnabled` false and
   shown when true; create shows the value once and the list does not contain it after close;
   regenerate shows a new value; revoke removes the row; Admin sees "All users" with only name,
   owner, last used columns; a `User` role does not see the tab.
6. Run `npm run check`, `npm test`, `npm run test:e2e`, `npm run build`.

## Acceptance checks

- All WebClient checks and tests green; .NET tests untouched.
- The token value is visible only in the one-time dialog and never persisted client-side.
- Page reachable only from the user menu (not the main menu), hidden when MCP is off.
