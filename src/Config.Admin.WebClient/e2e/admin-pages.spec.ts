import { expect, test, type Locator, type Page } from '@playwright/test';
import { mockAdminApi, seedSession, workbenchFixtures, type Fixtures } from './mocks';

/*
 * The proof of the admin pages (DARK-66): the top bar of the editor on all eight pages, in light and
 * in dark mode, and a new row at the top of the three pages with rows.
 */

// The backgrounds of src/app.css.
const COLORS = {
	Light: { Test: 'rgb(31, 95, 191)', Production: 'rgb(166, 27, 18)' },
	Dark: { Test: 'rgb(130, 180, 255)', Production: 'rgb(255, 132, 120)' }
};

const PAGES = [
	{ title: 'Configurations', url: '/', actions: ['Refresh', 'Test all', 'New configuration'] },
	{ title: 'Secrets', url: '/secrets', actions: ['Refresh', 'New secret'] },
	{ title: 'Applications', url: '/applications', actions: ['Refresh', 'Add application', 'Save changes'] },
	{ title: 'Environments', url: '/environments', actions: ['Refresh', 'Add environment', 'Save changes'] },
	{ title: 'API keys', url: '/ApiKeys', actions: ['Refresh', 'Add API key', 'Save changes'] },
	{ title: 'Settings', url: '/Settings', actions: ['Refresh', 'Save changes'] },
	{ title: 'Users', url: '/users', actions: ['Invite user'] },
	{ title: 'Access tokens', url: '/access-tokens', actions: ['Create token'] }
];

const ROW_PAGES = [
	{ entity: 'application', url: '/applications', add: 'Add application' },
	{ entity: 'environment', url: '/environments', add: 'Add environment' },
	{ entity: 'API key', url: '/ApiKeys', add: 'Add API key' }
];

const background = (locator: Locator) =>
	locator.evaluate((element) => getComputedStyle(element).backgroundColor);

/** Every page gets more rows than fit in the window. */
function longFixtures(): Fixtures {
	const fixtures = workbenchFixtures();
	const numbers = Array.from({ length: 60 }, (_, i) => String(i + 1).padStart(2, '0'));
	fixtures.configurations.push(
		...numbers.map((n) => ({ ...structuredClone(fixtures.configurations[0]), id: `cfg-${n}`, name: `Config${n}` }))
	);
	fixtures.secrets.push(
		...numbers.map((n) => ({ ...structuredClone(fixtures.secrets[0]), id: `secret-${n}`, name: `Secret${n}` }))
	);
	// Sixty rows each, not in the order of the names.
	fixtures.applications = numbers.toReversed().map((n) => ({ id: `app-${n}`, name: `App${n}` }));
	fixtures.environments.push(
		...numbers
			.slice(fixtures.environments.length)
			.map((n) => ({ id: `env-${n}`, name: `Zone${n}`, agentsMayWrite: false, colorGroup: 'None' }))
	);
	fixtures.apiKeys = numbers.toReversed().map((n) => ({ name: `key-${n}`, key: `csk_${n}` }));
	fixtures.users.users = ['anna', ...numbers.map((n) => `user${n}`)].map((username) => ({
		id: `u-${username}`,
		username,
		role: 'User',
		deleted: false,
		isGuest: false,
		createdUtc: '2026-02-03T04:05:06Z',
		lastLoginUtc: null
	}));
	fixtures.mcpEnabled = true;
	fixtures.tokens = numbers.map((n) => ({
		id: `tok-${n}`,
		name: `token-${n}`,
		scope: 'read',
		createdUtc: '2026-02-03T04:05:06Z',
		expiresUtc: '2030-02-03T04:05:06Z',
		lastUsedUtc: null
	}));
	return fixtures;
}

const scrollToEnd = (page: Page) =>
	page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight));

async function expectNoSidewaysScroll(page: Page) {
	expect(
		await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)
	).toBeLessThanOrEqual(0);
}

for (const theme of ['Light', 'Dark'] as const) {
	test.describe(theme, () => {
		let fixtures: Fixtures;

		test.beforeEach(async ({ page }) => {
			fixtures = longFixtures();
			await mockAdminApi(page, fixtures);
			await seedSession(page);
			await page.addInitScript((value) => localStorage.setItem('theme-preference', value), theme);
		});

		for (const { title, url, actions } of PAGES) {
			test(`${title}: the title and the actions stay in view, with no sideways scroll`, async ({ page }) => {
				await page.setViewportSize({ width: 1440, height: 700 });
				await page.goto(url);
				const bar = page.getByTestId('page-bar');
				await expect(bar.getByRole('heading', { level: 1, name: title, exact: true })).toBeVisible();
				await expect(page.getByTestId('page-content').getByText('Loading…')).toHaveCount(0);
				const buttons = page.getByTestId('page-actions').locator('a, button:not([role="checkbox"])');
				await expect(buttons).toHaveText(actions);
				if (title !== 'Settings') {
					await expect(page.getByRole('row')).not.toHaveCount(0);
					await scrollToEnd(page);
					expect(await page.evaluate(() => window.scrollY)).toBeGreaterThan(200);
				}
				expect((await bar.boundingBox())?.y).toBe(0);
				await expect(buttons.last()).toBeInViewport({ ratio: 1 });
				await expectNoSidewaysScroll(page);

				await page.setViewportSize({ width: 390, height: 844 });
				await expect(bar.getByRole('heading', { level: 1 })).toBeVisible();
				await expectNoSidewaysScroll(page);
				expect(await background(page.locator('body'))).toBe(await background(bar));
				expect(await page.evaluate(() => document.documentElement.classList.contains('dark'))).toBe(
					theme === 'Dark'
				);
			});
		}

		for (const url of ['/', '/environments']) {
			test(`${url}: the environments have the color of their group`, async ({ page }) => {
				await page.goto(url);
				for (const group of ['Test', 'Production'] as const)
					expect(await background(page.locator(`main [data-color-group="${group}"]`).first())).toBe(
						COLORS[theme][group]
					);
			});
		}

		for (const { entity, url, add } of ROW_PAGES) {
			test(`a new ${entity} shows at the top with the cursor in its name`, async ({ page }) => {
				await page.goto(url);
				const names = page.getByPlaceholder('enter name');
				await expect(names).toHaveCount(60);
				await scrollToEnd(page);
				await page.getByRole('button', { name: add, exact: true }).click();

				const row = page.locator('tbody tr').first();
				await expect(names.first()).toBeFocused();
				await expect(row).toContainText('New. Enter a name');
				await expect(names.first()).toBeInViewport({ ratio: 1 });
				const bar = (await page.getByTestId('page-bar').boundingBox())!;
				expect((await names.first().boundingBox())!.y).toBeGreaterThanOrEqual(bar.y + bar.height);
				await expectNoSidewaysScroll(page);

				// Between two names of each list.
				const before = await names.nth(30).inputValue();
				const after = await names.nth(31).inputValue();
				await page.keyboard.type(`${before}x`);
				await page.getByRole('button', { name: 'Save changes' }).click();
				await expect(page.getByTestId('row-state')).toHaveCount(0);
				await expect(names).toHaveCount(61);
				await expect(names.nth(30)).toHaveValue(`${before}x`);
				await expect(names.nth(31)).toHaveValue(after);
			});
		}
	});
}
