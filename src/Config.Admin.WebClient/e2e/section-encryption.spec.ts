import { expect, test } from '@playwright/test';
import { makeFixtures, mockAdminApi, seedSession } from './mocks';

/*
 * A section can be encrypted by its own flag, with the header flag and `encryptAllJson` off. The
 * editor must send that flag back unchanged: the server stores a section without it as plain text.
 */
test('a save keeps the encryption of a section that has only its own flag', async ({ page }) => {
	const fixtures = makeFixtures();
	fixtures.configurations[0].configurations[0].isJsonEncrypted = true;
	await mockAdminApi(page, fixtures);
	await seedSession(page);

	await page.goto('/EditConfiguration/cfg-database');
	await page.getByLabel('Name', { exact: true }).fill('Database2');
	await page.getByRole('button', { name: 'Save configuration' }).click();

	await expect.poll(() => fixtures.savedConfigurations.length).toBe(1);
	const saved = fixtures.savedConfigurations[0] as {
		isJsonEncrypted: boolean;
		configurations: { isJsonEncrypted: boolean }[];
	};
	expect(saved.isJsonEncrypted).toBe(false);
	expect(saved.configurations[0].isJsonEncrypted).toBe(true);
});
