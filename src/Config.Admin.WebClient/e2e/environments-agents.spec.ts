import { expect, test } from '@playwright/test';
import { makeFixtures, mockAdminApi, seedSession, type Fixtures } from './mocks';

let fixtures: Fixtures;

test.beforeEach(async ({ page }) => {
	fixtures = makeFixtures();
	fixtures.environments = [
		{ id: 'env-1', name: 'Test', agentsMayWrite: false },
		{ id: 'env-2', name: 'Production', agentsMayWrite: true }
	];
	await mockAdminApi(page, fixtures);
});

test('Admin turns "Agents may write" on after a confirm and off without one', async ({ page }) => {
	await seedSession(page, { role: 'Admin' });
	await page.goto('/environments');
	await expect(page.getByRole('columnheader', { name: 'Agents may write' })).toBeVisible();
	await expect(page.getByTestId('agents-may-write-Test').getByText('No', { exact: true })).toBeVisible();
	await expect(page.getByTestId('agents-may-write-Production').getByText('Yes', { exact: true })).toBeVisible();

	const testFlag = page.getByRole('checkbox', { name: 'Agents may write: Test' });
	await expect(testFlag).not.toBeChecked();
	await testFlag.click();
	await expect(
		page.getByText(
			'Agents with a read+write token can then change configurations that affect this environment.'
		)
	).toBeVisible();
	await page.getByRole('button', { name: 'Turn on' }).click();

	await expect.poll(() => fixtures.agentsMayWriteRequests).toEqual([
		{ id: 'env-1', body: { value: true } }
	]);
	await expect(page.getByTestId('agents-may-write-Test').getByText('Yes', { exact: true })).toBeVisible();
	await expect(testFlag).toBeChecked();

	// Turning it off needs no confirm.
	const prodFlag = page.getByRole('checkbox', { name: 'Agents may write: Production' });
	await prodFlag.click();
	await expect.poll(() => fixtures.agentsMayWriteRequests.length).toBe(2);
	expect(fixtures.agentsMayWriteRequests[1]).toEqual({ id: 'env-2', body: { value: false } });
	await expect(page.getByTestId('agents-may-write-Production').getByText('No', { exact: true })).toBeVisible();
	await expect(prodFlag).not.toBeChecked();
});

test('cancelling the confirm leaves the flag off', async ({ page }) => {
	await seedSession(page, { role: 'Admin' });
	await page.goto('/environments');
	const testFlag = page.getByRole('checkbox', { name: 'Agents may write: Test' });
	await testFlag.click();
	await page.getByRole('button', { name: 'Cancel' }).click();
	await expect(testFlag).not.toBeChecked();
	await expect(page.getByTestId('agents-may-write-Test').getByText('No', { exact: true })).toBeVisible();
	expect(fixtures.agentsMayWriteRequests).toEqual([]);
});

test('a row with an unsaved rename cannot toggle the flag until it is saved or discarded', async ({ page }) => {
	await seedSession(page, { role: 'Admin' });
	await page.goto('/environments');
	const control = page.getByTestId('agents-may-write-control-env-1');
	const row = page.getByRole('row').filter({ has: control });
	await expect(control.getByRole('checkbox')).toBeEnabled();

	await row.getByRole('textbox').fill('Renamed');

	await expect(control.getByRole('checkbox')).toBeDisabled();
	await expect(control).toHaveAttribute('title', 'Save or discard your changes first');
	// The other, unchanged row can still toggle.
	await expect(page.getByTestId('agents-may-write-control-env-2').getByRole('checkbox')).toBeEnabled();

	await row.getByRole('textbox').fill('Test');
	await expect(control.getByRole('checkbox')).toBeEnabled();
	await expect(control).not.toHaveAttribute('title', /.+/);
	expect(fixtures.agentsMayWriteRequests).toEqual([]);
});

test('a User sees the flag but no control', async ({ page }) => {
	await seedSession(page, { role: 'User' });
	await page.goto('/environments');
	await expect(page.getByRole('columnheader', { name: 'Agents may write' })).toBeVisible();
	await expect(page.getByTestId('agents-may-write-Test').getByText('No', { exact: true })).toBeVisible();
	await expect(page.getByTestId('agents-may-write-Production').getByText('Yes', { exact: true })).toBeVisible();
	await expect(page.getByRole('checkbox')).toHaveCount(0);
});
