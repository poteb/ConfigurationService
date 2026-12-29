import { expect, test } from '@playwright/test';
import { makeFixtures, mockAdminApi, seedSession, type Fixtures } from './mocks';

let fixtures: Fixtures;

test.beforeEach(async ({ page }) => {
	fixtures = makeFixtures();
	fixtures.environments = [
		{ id: 'env-1', name: 'Test', agentsMayWrite: false, colorGroup: 'Test' },
		{ id: 'env-2', name: 'Live', agentsMayWrite: false }
	];
	await mockAdminApi(page, fixtures);
	await seedSession(page, { role: 'User' });
	await page.goto('/environments');
});

test('a User sets the color group; it is saved at once and the chip follows', async ({ page }) => {
	const cell = page.getByTestId('color-group-env-2');
	await expect(page.getByTestId('color-group-env-1').locator('[data-color-group="Test"]')).toHaveText('Test');
	await expect(cell.locator('[data-color-group="None"]')).toHaveText('Live');
	await page.getByRole('button', { name: 'Color group: Live' }).click();
	await page.getByRole('option', { name: 'Production' }).click();
	await expect(cell.locator('[data-color-group="Production"]')).toHaveText('Live');
	expect(fixtures.colorGroupRequests).toEqual([{ id: 'env-2', body: { value: 'Production' } }]);
});

test('an error keeps the old group and shows a message', async ({ page }) => {
	fixtures.colorGroupFails = true;
	await page.getByRole('button', { name: 'Color group: Live' }).click();
	await page.getByRole('option', { name: 'Staging' }).click();
	await expect(page.getByText('The Admin API returned HTTP 500')).toBeVisible();
	await expect(page.getByTestId('color-group-env-2').locator('[data-color-group="None"]')).toBeVisible();
});

test('a pending rename blocks the color group', async ({ page }) => {
	const row = page.getByRole('row').filter({ has: page.getByTestId('color-group-env-2') });
	await row.getByRole('textbox').fill('Renamed');
	await expect(page.getByRole('button', { name: 'Color group: Renamed' })).toBeDisabled();
});

test('an unsaved environment cannot get a color group', async ({ page }) => {
	await page.getByRole('button', { name: 'Add environment', exact: true }).click();
	await expect(page.getByRole('button', { name: /^Color group:/ }).first()).toBeDisabled();
});
