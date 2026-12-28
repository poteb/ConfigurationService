import { expect, test, type Locator, type Page } from '@playwright/test';
import { mockAdminApi, seedSession, workbenchFixtures, type Fixtures } from './mocks';

/*
 * The proof of the editor workbench (DARK-60): the four complaints about the old page, each in light
 * and in dark mode, on both editor pages. Usages exist only for a configuration: the dependency
 * graph does not know secrets.
 */

// The backgrounds of src/app.css.
const COLORS = {
	Light: {
		Development: 'rgb(205, 233, 228)',
		Test: 'rgb(31, 95, 191)',
		Staging: 'rgb(255, 194, 71)',
		Production: 'rgb(166, 27, 18)'
	},
	Dark: {
		Development: 'rgb(23, 66, 62)',
		Test: 'rgb(130, 180, 255)',
		Staging: 'rgb(255, 194, 71)',
		Production: 'rgb(255, 132, 120)'
	}
};

const PAGES = [
	{ entity: 'configuration', url: '/EditConfiguration/cfg-broker' },
	{ entity: 'secret', url: '/EditSecret/secret-broker' }
];

const background = (locator: Locator) =>
	locator.evaluate((element) => getComputedStyle(element).backgroundColor);

async function open(page: Page, url: string, theme: string) {
	await page.addInitScript((value) => localStorage.setItem('theme-preference', value), theme);
	await page.goto(url);
	await expect(page.getByTestId('section-card')).toHaveCount(5, { timeout: 20_000 });
}

for (const theme of ['Light', 'Dark'] as const) {
	for (const { entity, url } of PAGES) {
		test.describe(`${entity}, ${theme}`, () => {
			let fixtures: Fixtures;

			test.beforeEach(async ({ page }) => {
				fixtures = workbenchFixtures();
				await mockAdminApi(page, fixtures);
				await seedSession(page);
			});

			test('the header actions are in the top bar only; section actions name the section', async ({
				page
			}) => {
				await open(page, url, theme);
				await page.getByLabel('Name', { exact: true }).fill('Renamed');
				const actions = page.getByTestId('editor-actions');
				for (const name of ['Discard changes', 'Duplicate', 'Delete', `Save ${entity}`]) {
					await expect(actions.getByRole('button', { name, exact: true })).toBeVisible();
					await expect(page.getByRole('button', { name, exact: true })).toHaveCount(1);
				}
				const band = page.getByTestId('section-band').getByRole('button');
				await expect(band).toHaveText([
					'Undo section changes',
					'Duplicate section',
					'Delete section'
				]);
				for (const name of ['Reorder sections', 'Add section'])
					await expect(
						page.getByTestId('editor-sections').getByRole('button', { name, exact: true })
					).toBeVisible();
			});

			test('what is not covered shows as counts, with the full list on request', async ({ page }) => {
				await open(page, url, theme);
				const panel = page.getByRole('region', { name: 'Not covered' });
				await expect(panel).toContainText('43 applications');
				await expect(panel).toContainText('2 environments');
				await expect(page.getByText('Service17')).toHaveCount(0);

				await panel.getByRole('button', { name: 'Show what is missing' }).click();
				const applications = panel.getByRole('list', { name: 'Applications not covered' });
				await expect(applications.getByRole('listitem')).toHaveCount(43);
				await expect(
					panel.getByRole('list', { name: 'Environments not covered' }).getByRole('listitem')
				).toHaveText(['Sandbox', 'Training']);
				await panel.getByLabel('Filter what is missing').fill('service17');
				await expect(applications.getByRole('listitem')).toHaveText(['Service17']);

				await panel.getByRole('button', { name: 'Hide the list' }).click();
				await expect(applications).toHaveCount(0);
			});

			if (entity === 'configuration')
				test('the usages load without a click and do not hold the page', async ({ page }) => {
					let release!: () => void;
					const gate = new Promise<void>((resolve) => (release = resolve));
					await page.route('**/localhost:34246/DependencyGraph', async (route) => {
						await gate;
						await route.fallback();
					});
					await open(page, url, theme);
					const usedBy = page.getByRole('region', { name: 'Used by' });
					await expect(usedBy).toContainText('Finding usages');
					await page.getByLabel('Name', { exact: true }).fill('Editable before the usages');

					release();
					await expect(usedBy.getByRole('link')).toHaveText([
						'OrderPipeline',
						'TrackingIngest',
						'RouteSync'
					]);
				});

			test('environments and the section band have the color of their group', async ({ page }) => {
				await open(page, url, theme);
				const colors = COLORS[theme];
				const cards = page.getByTestId('section-card');
				const chip = (card: number, name: string) =>
					cards.nth(card).locator('[data-color-group]', { hasText: name });
				expect(await background(chip(0, 'Autotest'))).toBe(colors.Development);
				expect(await background(chip(1, 'Test02'))).toBe(colors.Test);
				expect(await background(chip(2, 'Staging'))).toBe(colors.Staging);
				expect(await background(chip(4, 'Facility_North'))).toBe(colors.Production);

				const band = page.getByTestId('section-band');
				expect(await background(band)).toBe(colors.Development);
				await cards.nth(4).click();
				await expect(band).toContainText('Production');
				await expect(band).toContainText('Section 5 of 5');
				expect(await background(band)).toBe(colors.Production);

				// Two groups: a color per chip, and the band has the group nearest to production.
				await cards.nth(3).click();
				await expect(band).toContainText('Test and Staging');
				expect(await background(band)).toBe(colors.Staging);
				expect(await background(chip(3, 'Test01'))).toBe(colors.Test);
				expect(await background(chip(3, 'Staging'))).toBe(colors.Staging);
			});
		});
	}
}
