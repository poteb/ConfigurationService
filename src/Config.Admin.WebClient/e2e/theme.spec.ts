import { expect, test } from '@playwright/test';
import { makeFixtures, mockAdminApi, seedSession } from './mocks';

// The computer has the opposite theme, so a value that follows the computer fails the test.
for (const { computer, theme, expected } of [
	{ computer: 'dark', theme: 'Light', expected: 'light' },
	{ computer: 'light', theme: 'Dark', expected: 'dark' }
] as const) {
	test(`scroll bars and toasts use the app theme ${theme} on a ${computer} computer`, async ({
		page
	}) => {
		await mockAdminApi(page, makeFixtures());
		await seedSession(page);
		await page.emulateMedia({ colorScheme: computer });
		await page.goto('/EditConfiguration/cfg-database');

		// Pick the theme in the open app: the toasts must follow without a reload.
		await page.getByRole('button', { name: 'Theme: System' }).click();
		await page.getByRole('menuitem', { name: theme }).click();

		await page.getByLabel('Name').fill('Database2');
		await page.getByRole('button', { name: 'Save' }).first().click();
		await expect(page.locator('[data-sonner-toaster]')).toHaveAttribute(
			'data-sonner-theme',
			expected
		);
		await expect(page.locator('html')).toHaveCSS('color-scheme', expected);

		await page.reload();
		await expect(page.getByRole('button', { name: `Theme: ${theme}` })).toBeVisible();
		await expect(page.locator('html')).toHaveCSS('color-scheme', expected);
	});
}

test('theme System follows the computer', async ({ page }) => {
	await mockAdminApi(page, makeFixtures());
	await seedSession(page);
	await page.emulateMedia({ colorScheme: 'dark' });
	await page.goto('/');
	await expect(page.getByRole('button', { name: 'Theme: System' })).toBeVisible();
	await expect(page.locator('html')).toHaveCSS('color-scheme', 'dark');

	await page.emulateMedia({ colorScheme: 'light' });
	await expect(page.locator('html')).toHaveCSS('color-scheme', 'light');
});
