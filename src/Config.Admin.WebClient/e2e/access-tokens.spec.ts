import { expect, test, type Page } from '@playwright/test';
import { makeFixtures, mockAdminApi, seedSession, type Fixtures } from './mocks';

let fixtures: Fixtures;

const inDays = (days: number) => new Date(Date.now() + days * 86_400_000).toISOString();

test.beforeEach(async ({ page }) => {
	fixtures = makeFixtures();
	fixtures.mcpEnabled = true;
	fixtures.tokens = [
		{
			id: 'tok-laptop',
			name: 'laptop',
			scope: 'read',
			createdUtc: inDays(-5),
			expiresUtc: inDays(25),
			lastUsedUtc: null
		},
		{
			id: 'tok-old',
			name: 'old-box',
			scope: 'read+write',
			createdUtc: inDays(-60),
			expiresUtc: inDays(-1),
			lastUsedUtc: inDays(-2)
		}
	];
	fixtures.otherUsersTokens = [
		{ id: 'tok-bob', name: 'bob-ci', owner: 'bob', lastUsedUtc: null }
	];
	await mockAdminApi(page, fixtures);
});

const openUserMenu = (page: Page) =>
	page.getByRole('button', { name: 'anna' }).first().click();

test('user menu hides Access tokens when MCP is off; direct navigation says not enabled', async ({
	page
}) => {
	fixtures.mcpEnabled = false;
	await seedSession(page);
	await page.goto('/');
	await expect(page.getByRole('cell', { name: 'Database' })).toBeVisible();
	await openUserMenu(page);
	await expect(page.getByRole('menuitem', { name: 'Log out' })).toBeVisible();
	await expect(page.getByRole('menuitem', { name: 'Access tokens' })).toHaveCount(0);

	await page.goto('/access-tokens');
	await expect(page.getByText('Agent access is not enabled on this server')).toBeVisible();
	await expect(page.getByRole('button', { name: 'Create token' })).toHaveCount(0);
});

test('user menu shows Access tokens when MCP is on and opens the page', async ({ page }) => {
	await seedSession(page);
	await page.goto('/');
	await openUserMenu(page);
	await page.getByRole('menuitem', { name: 'Access tokens' }).click();
	await expect(page).toHaveURL(/\/access-tokens$/);
	await expect(page.getByRole('cell', { name: 'laptop' })).toBeVisible();
	await expect(page.getByText(/claude mcp add --transport http configservice http:\/\/localhost:34246\/mcp/)).toBeVisible();
	await expect(page.getByRole('link', { name: 'Connect an AI agent' })).toHaveAttribute(
		'href',
		'https://github.com/poteb/ConfigurationService#connect-an-ai-agent'
	);
	// The Access tokens page is not in the main menu.
	await expect(page.getByRole('link', { name: 'Access tokens' })).toHaveCount(0);
});

test('expired tokens are marked Expired', async ({ page }) => {
	await seedSession(page);
	await page.goto('/access-tokens');
	await expect(page.getByRole('row', { name: /old-box/ }).getByText('Expired')).toBeVisible();
	await expect(page.getByRole('row', { name: /laptop/ }).getByText('Expired')).toHaveCount(0);
});

test('create shows the value once; it is gone after the dialog closes', async ({ page }) => {
	await seedSession(page);
	await page.goto('/access-tokens');
	await page.getByRole('button', { name: 'Create token' }).click();
	await page.getByLabel('Name').fill('desktop');
	await page.getByLabel('Scope').selectOption('read+write');
	await page.getByRole('button', { name: 'Create', exact: true }).click();

	const value = page.getByLabel('Token value');
	await expect(value).toHaveValue('cpat_created_1');
	await expect(page.getByText('You will not see this value again')).toBeVisible();

	await page.getByRole('button', { name: 'Close' }).first().click();
	await expect(page.getByRole('cell', { name: 'desktop' })).toBeVisible();
	await expect(page.getByRole('row', { name: /desktop/ })).toContainText('read+write');
	await expect(page.getByLabel('Token value')).toHaveCount(0);
	expect(await page.content()).not.toContain('cpat_created_1');
	expect(await page.evaluate(() => JSON.stringify(localStorage))).not.toContain('cpat_');
});

test('create with an existing name shows the conflict message', async ({ page }) => {
	await seedSession(page);
	await page.goto('/access-tokens');
	await page.getByRole('button', { name: 'Create token' }).click();
	await page.getByLabel('Name').fill('Laptop');
	await page.getByRole('button', { name: 'Create', exact: true }).click();
	await expect(page.getByText('A token with this name exists.')).toBeVisible();
	expect(fixtures.issuedTokenValues).toHaveLength(0);
});

test('create rejects an invalid name before calling the API', async ({ page }) => {
	await seedSession(page);
	await page.goto('/access-tokens');
	await page.getByRole('button', { name: 'Create token' }).click();
	await page.getByLabel('Name').fill('my laptop');
	await page.getByRole('button', { name: 'Create', exact: true }).click();
	await expect(page.getByText('Token name may only contain letters, digits, and . - _')).toBeVisible();
	expect(fixtures.tokens).toHaveLength(2);
});

test('regenerate shows a new value', async ({ page }) => {
	await seedSession(page);
	await page.goto('/access-tokens');
	await page
		.getByRole('row', { name: /old-box/ })
		.getByRole('button', { name: 'Regenerate' })
		.click();
	await page.getByLabel('Expires in (days)').fill('10');
	await page.getByRole('button', { name: 'Regenerate', exact: true }).last().click();

	await expect(page.getByLabel('Token value')).toHaveValue('cpat_regenerated_1');
	await page.getByRole('button', { name: 'Close' }).first().click();
	// The regenerated token is no longer expired.
	await expect(page.getByRole('row', { name: /old-box/ }).getByText('Expired')).toHaveCount(0);
});

test('overlapping create and regenerate: each value is shown in turn, none is replaced', async ({
	page
}) => {
	// Hold the create response until released.
	let release!: () => void;
	const gate = new Promise<void>((resolve) => (release = resolve));
	await page.route('**/localhost:34246/api/tokens', async (route) => {
		if (route.request().method() === 'POST') await gate;
		await route.fallback();
	});
	await seedSession(page);
	await page.goto('/access-tokens');

	// A create is pending; its dialog is dismissed.
	await page.getByRole('button', { name: 'Create token' }).click();
	await page.getByLabel('Name').fill('desktop');
	await page.getByRole('button', { name: 'Create', exact: true }).click();
	await page.keyboard.press('Escape');
	await expect(page.getByRole('heading', { name: 'Create access token' })).toBeHidden();

	// A regenerate answers first.
	await page
		.getByRole('row', { name: /laptop/ })
		.getByRole('button', { name: 'Regenerate' })
		.click();
	await page.getByRole('button', { name: 'Regenerate', exact: true }).last().click();
	const value = page.getByLabel('Token value');
	await expect(value).toHaveValue('cpat_regenerated_1');

	// The create answers while the first value is shown: it waits in the queue.
	release();
	await expect(page.getByTestId('token-value-queue')).toHaveText(/One more token value/);
	await expect(page.getByRole('cell', { name: 'desktop' })).toBeVisible();
	await expect(value).toHaveValue('cpat_regenerated_1');

	await page.getByRole('button', { name: 'Close' }).first().click();
	await expect(page.getByRole('heading', { name: 'Token "desktop" created' })).toBeVisible();
	await expect(value).toHaveValue('cpat_created_2');
	await expect(page.getByTestId('token-value-queue')).toHaveCount(0);

	await page.getByRole('button', { name: 'Close' }).first().click();
	await expect(page.getByLabel('Token value')).toHaveCount(0);
	const html = await page.content();
	expect(html).not.toContain('cpat_regenerated_1');
	expect(html).not.toContain('cpat_created_2');
});

test('revoke removes the row after confirmation', async ({ page }) => {
	await seedSession(page);
	await page.goto('/access-tokens');
	await page.getByRole('row', { name: /laptop/ }).getByRole('button', { name: 'Revoke' }).click();
	await expect(page.getByText('Revoke the token "laptop"?', { exact: false })).toBeVisible();
	await page.getByRole('dialog').getByRole('button', { name: 'Revoke' }).click();
	await expect(page.getByRole('cell', { name: 'laptop' })).toHaveCount(0);
	expect(fixtures.tokens.map((t) => t.id)).toEqual(['tok-old']);
});

test('Admin sees All users with only name, owner and last used; can revoke there', async ({
	page
}) => {
	await seedSession(page, { role: 'Admin' });
	await page.goto('/access-tokens');
	await page.getByRole('tab', { name: 'All users' }).click();

	const panel = page.getByRole('tabpanel');
	await expect(panel.getByRole('cell', { name: 'bob-ci' })).toBeVisible();
	const headers = await panel.getByRole('columnheader').allTextContents();
	expect(headers.map((h) => h.trim())).toEqual(['Name', 'Owner', 'Last used', 'Actions']);
	await expect(panel.getByRole('button', { name: 'Regenerate' })).toHaveCount(0);

	await panel.getByRole('row', { name: /bob-ci/ }).getByRole('button', { name: 'Revoke' }).click();
	await page.getByRole('dialog').getByRole('button', { name: 'Revoke' }).click();
	await expect(panel.getByRole('cell', { name: 'bob-ci' })).toHaveCount(0);
	expect(fixtures.otherUsersTokens).toHaveLength(0);
});

test('a User role does not see the All users tab', async ({ page }) => {
	await seedSession(page, { role: 'User' });
	await page.goto('/access-tokens');
	await expect(page.getByRole('tab', { name: 'My tokens' })).toBeVisible();
	await expect(page.getByRole('cell', { name: 'laptop' })).toBeVisible();
	await expect(page.getByRole('tab', { name: 'All users' })).toHaveCount(0);
});
