import { expect, test, type Page } from '@playwright/test';
import { mockAdminApi, seedSession, workbenchFixtures, type Fixtures } from './mocks';

/* Every function of the old editor page works in the workbench (DARK-60). */

const URL = '/EditConfiguration/cfg-broker';

let fixtures: Fixtures;

test.beforeEach(async ({ page }) => {
	fixtures = workbenchFixtures();
	await mockAdminApi(page, fixtures);
	await seedSession(page);
});

const cards = (page: Page) => page.getByTestId('section-card');
const state = (page: Page, card: number) => cards(page).nth(card).getByTestId('section-state');
const status = (page: Page) => page.getByTestId('editor-status');
const button = (page: Page, name: string) => page.getByRole('button', { name, exact: true });
// The editable one: the test results have read-only editors.
const jsonEditor = (page: Page) => page.locator('.cm-content[contenteditable="true"]');
const nameInput = (page: Page) => page.getByLabel('Name', { exact: true });

async function open(page: Page, url = URL) {
	await page.goto(url);
	await expect(cards(page).first()).toBeVisible({ timeout: 20_000 });
}

async function setJson(page: Page, json: string) {
	await jsonEditor(page).click();
	await page.keyboard.press('Control+a');
	await page.keyboard.insertText(json);
}

type Saved = {
	name: string;
	createdUtc: string;
	isJsonEncrypted: boolean;
	configurations: { id: string; json: string; deleted: boolean; isJsonEncrypted: boolean; environments: string }[];
};
const saved = (at = 0) => fixtures.savedConfigurations[at] as Saved;

/** Holds the requests to `path` until the returned function is called. */
async function hold(page: Page, path: string, method: string) {
	let release!: () => void;
	const gate = new Promise<void>((resolve) => (release = resolve));
	await page.route(`**/localhost:34246${path}`, async (route) => {
		if (route.request().method() === method) await gate;
		await route.fallback();
	});
	return release;
}

test('the top bar names what is unsaved and why Save is off', async ({ page }) => {
	await open(page);
	await expect(button(page, 'Save configuration')).toBeDisabled();
	await expect(status(page)).toHaveCount(0);

	await cards(page).nth(1).click();
	await setJson(page, '{"A": 1}');
	await expect(status(page)).toHaveText('Unsaved change in section 2');
	await expect(state(page, 1)).toHaveText('Edited, tests not run');
	await expect(button(page, 'Save configuration')).toBeEnabled();

	await setJson(page, '{"A": ');
	await expect(status(page)).toHaveText('Invalid JSON in section 2');
	await expect(state(page, 1)).toHaveText('Invalid JSON');
	await expect(button(page, 'Save configuration')).toBeDisabled();

	await setJson(page, '{"A": 1}');
	await nameInput(page).fill('Database');
	await expect(status(page)).toHaveText('The name already exists');
	await expect(page.getByText('Already exists', { exact: true })).toBeVisible();
	await nameInput(page).fill('Broker2');
	await expect(status(page)).toHaveText('Unsaved changes');
});

test('discard goes back to the saved state after a confirm', async ({ page }) => {
	await open(page);
	await expect(button(page, 'Discard changes')).toHaveCount(0);
	await nameInput(page).fill('Broker2');
	await button(page, 'Delete section').click();
	await button(page, 'Discard changes').click();
	await button(page, 'Cancel').click();
	await expect(nameInput(page)).toHaveValue('Broker2');
	await button(page, 'Discard changes').click();
	await button(page, 'Discard').click();
	await expect(nameInput(page)).toHaveValue('MessageBroker');
	await expect(state(page, 0)).toHaveText('Tests not run');
	await expect(status(page)).toHaveCount(0);
});

test('section undo restores only that section and keeps a forced encryption', async ({ page }) => {
	await open(page);
	const undo = button(page, 'Undo section changes');
	await expect(undo).toBeDisabled();
	await setJson(page, '{"A": 1}');
	await page.getByRole('checkbox', { name: 'Encryption' }).click();
	await undo.click();
	await expect(jsonEditor(page)).toContainText('mq-dev');
	await expect(page.getByRole('checkbox', { name: 'Encrypt this section' })).toBeChecked();
	await expect(page.getByRole('checkbox', { name: 'Encrypt this section' })).toBeDisabled();
	await button(page, 'Save configuration').click();
	await expect.poll(() => fixtures.savedConfigurations.length).toBe(1);
	expect(saved().configurations.map((c) => c.isJsonEncrypted)).toEqual([true, true, true, true, true]);
});

test('a deleted section stays in the list until the save; then the next one is selected', async ({ page }) => {
	await open(page);
	await cards(page).nth(1).click();
	await button(page, 'Delete section').click();
	await expect(cards(page)).toHaveCount(5);
	await expect(state(page, 1)).toHaveText('Deleted on save');
	await expect(page.getByTestId('section-deleted')).toBeVisible();
	await expect(jsonEditor(page)).toHaveCount(0);
	await button(page, 'Undo section delete').click();
	await expect(jsonEditor(page)).toContainText('mq-test');
	// An edit made before the delete must not replace the stored JSON.
	await setJson(page, '{"broken": ');

	await button(page, 'Delete section').click();
	await button(page, 'Save configuration').click();
	await expect(cards(page)).toHaveCount(4);
	const deleted = saved().configurations.filter((c) => c.deleted);
	expect(deleted.map((c) => c.id)).toEqual(['sec-2']);
	expect(deleted[0].json).toContain('mq-test');
	expect(deleted[0].environments).toContain('Test01');
	await expect(jsonEditor(page)).toContainText('mq-staging');
	await expect(status(page)).toHaveCount(0);

	// The server returns the stored deleted section; the page does not show it.
	await page.reload();
	await expect(cards(page)).toHaveCount(4);
	await expect(page.getByText('Deleted on save')).toHaveCount(0);
});

test('duplicate and add select the new section', async ({ page }) => {
	await open(page);
	await cards(page).nth(1).click();
	await button(page, 'Duplicate section').click();
	await expect(cards(page)).toHaveCount(6);
	await expect(cards(page).nth(2)).toHaveAttribute('aria-current', 'true');
	await expect(page.getByTestId('section-band')).toContainText('Section 3 of 6');
	await expect(button(page, 'Undo section changes')).toBeDisabled();
	await page.getByRole('tab', { name: 'History' }).click();
	await expect(page.getByText('This section is not saved yet.')).toBeVisible();
	await page.getByRole('tab', { name: 'JSON' }).click();

	await page.getByTestId('editor-sections').getByRole('button', { name: 'Add section' }).click();
	await expect(cards(page).nth(6)).toHaveAttribute('aria-current', 'true');
	await expect(state(page, 6)).toHaveText('Empty JSON');
	await expect(page.getByTestId('section-band')).toHaveText(/^\s*Section 7 of 7/);
	await expect(status(page)).toHaveText('Unsaved changes in sections 3, 7');
});

test('reorder keeps the selected section', async ({ page }) => {
	await open(page);
	await button(page, 'Reorder sections').click();
	const item = page.getByRole('dialog').getByRole('listitem').first();
	await item.focus();
	await page.keyboard.press('Enter');
	await page.keyboard.press('ArrowDown');
	await page.keyboard.press('Enter');
	await button(page, 'Apply').click();
	await expect(cards(page).nth(1)).toContainText('Autotest');
	await expect(cards(page).nth(1)).toHaveAttribute('aria-current', 'true');
	await expect(status(page)).toHaveText('Unsaved changes');
});

test('the environments and applications of a section change through "Change"', async ({ page }) => {
	await open(page);
	await cards(page).nth(2).click();
	await button(page, 'Change section environments').click();
	await page.getByRole('option', { name: 'Facility_North' }).click();
	await page.keyboard.press('Escape');
	await expect(page.getByTestId('section-band')).toContainText('Staging and Production');
	await expect(page.getByTestId('section-environments')).toContainText('Facility_North');

	await button(page, 'Change section applications').click();
	await button(page, 'Select all').click();
	await page.keyboard.press('Escape');
	await expect(page.getByRole('region', { name: 'Not covered' })).toContainText('0 applications');
});

test('Test all runs every section with one section open; an edit makes its result old', async ({ page }) => {
	await open(page);
	await button(page, 'Test all sections').click();
	await expect(state(page, 0)).toHaveText('12 of 12 tests passed');
	await expect(state(page, 1)).toHaveText('12 of 12 tests passed');
	await expect(state(page, 2)).toHaveText('2 of 2 tests passed');
	await expect(state(page, 3)).toHaveText('4 of 4 tests failed');
	await expect(state(page, 4)).toHaveText('2 of 2 tests passed');

	await cards(page).nth(3).click();
	await page.getByRole('tab', { name: 'Tests' }).click();
	await expect(page.getByTestId('test-result')).toHaveCount(4);
	await expect(page.getByText('Reference not found: MissingConfig').first()).toBeVisible();

	// The open tab stays for the next section.
	await cards(page).nth(2).click();
	await expect(page.getByRole('tab', { name: 'Tests' })).toHaveAttribute('aria-selected', 'true');
	await page.getByRole('tab', { name: 'JSON' }).click();
	await setJson(page, '{"A": 1}');
	await expect(state(page, 2)).toHaveText('Edited, tests not run');
	await page.getByRole('tab', { name: 'Tests' }).click();
	await expect(page.getByText('The section was edited after the last run.')).toBeVisible();
	await button(page, 'Run section tests').click();
	await expect(state(page, 2)).toHaveText('2 of 2 tests passed');
});

test('test progress shows on the card', async ({ page }) => {
	const release = await hold(page, '/Configuration', 'POST');
	await open(page);
	await button(page, 'Test all sections').click();
	await expect(state(page, 0)).toHaveText('Running 0 of 12 tests');
	await expect(state(page, 4)).toHaveText('Tests waiting');
	await expect(button(page, 'Test all sections')).toBeDisabled();
	release();
	await expect(state(page, 4)).toHaveText('2 of 2 tests passed');
});

test('undo in the JSON editor never brings back the JSON of another section', async ({ page }) => {
	await open(page);
	await setJson(page, '{"First": 1}');
	await cards(page).nth(1).click();
	const editor = jsonEditor(page);
	await expect(editor).toContainText('mq-test');
	await editor.click();
	await page.keyboard.press('Control+z');
	await page.keyboard.press('Control+z');
	await expect(editor).toContainText('mq-test');
	await expect(cards(page).nth(1)).not.toContainText('Edited');
});

test('undo in the JSON editor survives a tab change and the version history', async ({ page }) => {
	await open(page);
	await setJson(page, '{"First": 1}');
	await page.getByRole('tab', { name: 'Tests' }).click();
	await page.getByRole('tab', { name: 'JSON' }).click();
	await button(page, 'Version history').click();
	await expect(page.getByRole('heading', { name: 'Version history' })).toBeFocused();
	await expect(jsonEditor(page)).toBeHidden();
	await button(page, 'Close version history').click();
	await jsonEditor(page).click();
	await page.keyboard.press('Control+z');
	await expect(jsonEditor(page)).toContainText('mq-dev');
});

test('the version history opens in place of the section; a section closes it', async ({ page }) => {
	await open(page);
	await expect(page.getByTestId('current-version')).toHaveText('Version 14');
	await button(page, 'Version history').click();
	await expect(page.getByTestId('revision-current')).toBeVisible();
	await expect(page.getByTestId('section-band')).toBeHidden();
	await cards(page).nth(1).click();
	await expect(page.getByTestId('revision-current')).toHaveCount(0);
	await expect(page.getByTestId('section-band')).toContainText('Section 2 of 5');
});

test('during a save the editor is locked; the selection and "Created" stay', async ({ page }) => {
	const release = await hold(page, '/Configurations', 'POST');
	await open(page);
	const created = page.getByText(/^Created /);
	const before = (await created.textContent()) ?? '';
	await cards(page).nth(2).click();
	await nameInput(page).fill('Broker2');
	await button(page, 'Save configuration').click();
	await expect(button(page, 'Saving…')).toBeDisabled();
	for (const id of ['editor-actions', 'editor-sections', 'editor-section', 'editor-fields'])
		await expect(page.getByTestId(id)).toHaveAttribute('inert');
	release();
	await expect(page.getByText('Configuration saved')).toBeVisible();
	await expect(page.getByTestId('editor-fields')).not.toHaveAttribute('inert');
	await expect(cards(page).nth(2)).toHaveAttribute('aria-current', 'true');
	await expect(created).toHaveText(before);
	expect(fixtures.savedConfigurations).toHaveLength(1);
	await expect.poll(() => fixtures.revisionsRequests).toBe(2);
	// References are by name, so the usages load again after a rename.
	await expect.poll(() => fixtures.dependencyGraphRequests).toBe(2);
});

test('a save error stays in the top bar and keeps the edit and the deleted section', async ({ page }) => {
	fixtures.saveErrors = ['Error one', 'Error two'];
	await open(page);
	await nameInput(page).fill('Broker2');
	await cards(page).nth(1).click();
	await button(page, 'Delete section').click();
	await button(page, 'Save configuration').click();
	const alert = page.getByRole('alert');
	await expect(alert).toContainText('Error one');
	await expect(alert).toContainText('Error two');
	await expect(nameInput(page)).toHaveValue('Broker2');
	await expect(cards(page)).toHaveCount(5);
	await expect(state(page, 1)).toHaveText('Deleted on save');
	await expect(button(page, 'Save configuration')).toBeEnabled();
});

test('the usages say so when they fail, and load on "Try again"', async ({ page }) => {
	fixtures.dependencyGraphFails = true;
	await open(page);
	const usedBy = page.getByRole('region', { name: 'Used by' });
	await expect(usedBy).toContainText('Could not find the usages.');
	fixtures.dependencyGraphFails = false;
	await usedBy.getByRole('button', { name: 'Try again' }).click();
	await expect(usedBy.getByRole('link')).toHaveCount(3);
});

test('coverage is not available when the applications fail to load', async ({ page }) => {
	await page.route('**/localhost:34246/Applications', (route) => route.fulfill({ status: 500, body: '' }));
	await open(page);
	const panel = page.getByRole('region', { name: 'Not covered' });
	await expect(panel).toContainText('applications: not available');
	await expect(panel).toContainText('2 environments');
	// "Select all" of an empty list would remove every application.
	await expect(button(page, 'Change section applications')).toHaveCount(0);
	await expect(button(page, 'Change section environments')).toBeVisible();
});

test('a configuration that fails to load shows the error and no form', async ({ page }) => {
	await page.goto('/EditConfiguration/unknown');
	await expect(page.locator('main').getByRole('alert').or(page.locator('main .mb-4'))).toBeVisible({ timeout: 20_000 });
	await expect(page.getByTestId('editor-fields')).toHaveCount(0);
	await expect(button(page, 'Save configuration')).toHaveCount(0);
});

test('a new configuration: only what applies to it, focus on the name, then the saved page', async ({ page }) => {
	await open(page, '/EditConfiguration');
	await expect(nameInput(page)).toBeFocused();
	await expect(status(page)).toHaveText('Enter a name to save');
	for (const name of ['Duplicate', 'Delete', 'Version history'])
		await expect(button(page, name)).toHaveCount(0);
	await expect(page.getByRole('region', { name: 'Used by' })).toHaveCount(0);
	await expect(page.getByRole('tab')).toHaveText(['JSON', 'Tests']);
	await nameInput(page).fill('Brand new');
	await setJson(page, '{"A": 1}');
	await button(page, 'Save configuration').click();
	await expect(page).toHaveURL(/EditConfiguration\/.+/);
	await expect(page.getByRole('heading', { name: 'Brand new' })).toBeVisible();
	await expect(button(page, 'Duplicate')).toBeVisible();
});

test('duplicate and delete of the configuration', async ({ page }) => {
	await open(page);
	await button(page, 'Duplicate').click();
	await page.getByRole('dialog').getByRole('button', { name: /Duplicate|OK|Save/ }).click();
	await expect.poll(() => fixtures.savedConfigurations.length).toBe(1);
	expect(saved().name).toBe('MessageBroker COPY');
	await button(page, 'Delete').click();
	await page.getByRole('dialog').getByRole('button', { name: /Delete/ }).last().click();
	await expect(page.getByRole('cell', { name: 'AppSettings' })).toBeVisible();
});

test('a duplicate leaves out a section that is marked as deleted', async ({ page }) => {
	await open(page);
	await cards(page).nth(1).click();
	await button(page, 'Delete section').click();
	await button(page, 'Duplicate').click();
	await page.getByRole('dialog').getByRole('button', { name: /Duplicate|OK|Save/ }).click();
	await expect.poll(() => fixtures.savedConfigurations.length).toBe(1);
	expect(saved().configurations).toHaveLength(4);
	expect(saved().configurations.some((c) => c.environments.includes('Test02'))).toBe(false);
});

test('a secret has a value field and no JSON, tests or history', async ({ page }) => {
	await open(page, '/EditSecret/secret-broker');
	await expect(page.getByRole('tab')).toHaveCount(0);
	await expect(button(page, 'Test all sections')).toHaveCount(0);
	await cards(page).nth(1).click();
	await page.getByLabel('Secret value').fill('changed');
	await expect(state(page, 1)).toHaveText('Edited');
	await expect(status(page)).toHaveText('Unsaved change in section 2');
	await button(page, 'Save secret').click();
	await expect.poll(() => fixtures.savedSecrets.length).toBe(1);
	expect((fixtures.savedSecrets[0] as { secrets: { value: string }[] }).secrets[1].value).toBe('changed');
});

test('a secret shows the configurations that use it, with a link to each of them', async ({ page }) => {
	await open(page, '/EditSecret/secret-broker');
	const links = page.getByRole('region', { name: 'Used by' }).getByRole('link');
	await expect(links).toHaveText(['Database', 'AppSettings']);
	await expect(links.nth(0)).toHaveAttribute('href', '/EditConfiguration/cfg-database');
	await expect(links.nth(1)).toHaveAttribute('href', '/EditConfiguration/cfg-appsettings');
	await links.nth(1).click();
	await expect(page).toHaveURL(/\/EditConfiguration\/cfg-appsettings$/);
	await expect(page.getByRole('heading', { name: 'AppSettings' })).toBeVisible();
	await expect(jsonEditor(page)).toContainText('$refs:BrokerPassword#');
});

test('a secret without usages says so; a new secret has no usages panel', async ({ page }) => {
	await page.goto('/EditSecret/secret-unused');
	const usedBy = page.getByRole('region', { name: 'Used by' });
	await expect(usedBy).toContainText('No usages', { timeout: 20_000 });
	await page.goto('/EditSecret');
	await expect(nameInput(page)).toBeFocused({ timeout: 20_000 });
	await expect(usedBy).toHaveCount(0);
});

test('the usages of a secret load again after a rename', async ({ page }) => {
	await open(page, '/EditSecret/secret-broker');
	const usedBy = page.getByRole('region', { name: 'Used by' });
	await expect(usedBy.getByRole('link')).toHaveCount(2);
	// References are by name: the server finds none for the new name.
	fixtures.dependencyEdges = [];
	await nameInput(page).fill('Renamed');
	await button(page, 'Save secret').click();
	await expect(usedBy).toContainText('No usages');
	expect(fixtures.dependencyGraphRequests).toBe(2);
});

test('a deleted section of a secret is sent as deleted', async ({ page }) => {
	await open(page, '/EditSecret/secret-broker');
	await page.getByLabel('Secret value').fill('');
	await button(page, 'Delete section').click();
	await button(page, 'Save secret').click();
	await expect(cards(page)).toHaveCount(4);
	const { secrets } = fixtures.savedSecrets[0] as {
		secrets: { id: string; value: string; deleted: boolean }[];
	};
	expect(secrets.filter((s) => s.deleted).map((s) => [s.id, s.value])).toEqual([['sec-1', 'value-1']]);
});

test('names that occur twice show twice in the list of what is missing', async ({ page }) => {
	fixtures.applications.push({ id: 'app-double', name: 'Service17' });
	await open(page);
	await button(page, 'Show what is missing').click();
	await page.getByLabel('Filter what is missing').fill('service17');
	await expect(
		page.getByRole('list', { name: 'Applications not covered' }).getByRole('listitem')
	).toHaveText(['Service17', 'Service17']);
});

test('the setting that encrypts all locks both checkboxes', async ({ page }) => {
	fixtures.encryptAllJson = true;
	await open(page);
	for (const name of ['Encryption', 'Encrypt this section']) {
		await expect(page.getByRole('checkbox', { name })).toBeChecked();
		await expect(page.getByRole('checkbox', { name })).toBeDisabled();
	}
});

for (const width of [390, 768, 1024, 1440])
	test(`no sideways scroll at ${width} px, and the top bar stays`, async ({ page }) => {
		await page.setViewportSize({ width, height: 844 });
		await open(page);
		await nameInput(page).fill('A_configuration_with_a_very_long_name_that_has_no_spaces_at_all');
		expect(
			await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)
		).toBe(0);
		await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight));
		await expect(button(page, 'Save configuration')).toBeInViewport();
	});
