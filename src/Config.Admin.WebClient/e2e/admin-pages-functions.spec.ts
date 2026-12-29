import { expect, test, type Locator, type Page } from '@playwright/test';
import { makeFixtures, mockAdminApi, seedSession, workbenchFixtures, type Fixtures } from './mocks';

let fixtures: Fixtures;

test.beforeEach(async ({ page }) => {
	fixtures = makeFixtures();
	fixtures.applications = [
		{ id: 'app-2', name: 'Beta' },
		{ id: 'app-1', name: 'Alpha' },
		{ id: 'app-3', name: 'Gamma' }
	];
	await mockAdminApi(page, fixtures);
	await seedSession(page);
});

const button = (scope: Page | Locator, name: string) => scope.getByRole('button', { name, exact: true });
const save = (page: Page) => button(page, 'Save changes');
const status = (page: Page) => page.getByTestId('page-status');
const names = (page: Page) => page.getByPlaceholder('enter name');
const rows = (page: Page) => page.locator('tbody tr');
const requests = () => fixtures.writes.map((w) => w.request);
const barAlert = (page: Page) => page.getByTestId('page-bar').getByRole('alert');

async function expectNames(page: Page, expected: string[]) {
	await expect(names(page)).toHaveCount(expected.length);
	for (const [i, name] of expected.entries()) await expect(names(page).nth(i)).toHaveValue(name);
}

async function add(page: Page, entity: string, name: string) {
	await button(page, `Add ${entity}`).click();
	await expect(names(page).first()).toBeFocused();
	await names(page).first().fill(name);
}

test.describe('rows (Applications)', () => {
	test.beforeEach(async ({ page }) => {
		await page.goto('/applications');
		await expectNames(page, ['Alpha', 'Beta', 'Gamma']);
	});

	test('Save is off with no change, and for an empty or a duplicate name', async ({ page }) => {
		await expect(save(page)).toBeDisabled();
		await add(page, 'application', '');
		await expect(status(page)).toHaveText('1 unsaved change. Enter a name');
		await expect(save(page)).toBeDisabled();
		await names(page).first().fill(' bETA ');
		await expect(rows(page).first().getByTestId('row-state')).toHaveText('New. This name already exists');
		await expect(save(page)).toBeDisabled();
		await names(page).first().fill('Delta');
		await expect(status(page)).toHaveText('1 unsaved change');
		await expect(save(page)).toBeEnabled();
	});

	test('only the changed rows are sent, with trimmed names', async ({ page }) => {
		await names(page).nth(1).fill('Beta2 ');
		await expect(rows(page).nth(1).getByTestId('row-state')).toHaveText('Renamed from Beta');
		await add(page, 'application', ' Aaa ');
		await save(page).click();
		await expect(page.getByText('Applications saved')).toBeVisible();
		await expectNames(page, ['Aaa', 'Alpha', 'Beta2', 'Gamma']);
		expect(fixtures.writes.map((w) => (w.body as { name: string }).name)).toEqual(['Aaa', 'Beta2']);
	});

	test('a delete asks first; cancel keeps the changes', async ({ page }) => {
		await button(rows(page).nth(1), 'Delete').click();
		await expect(rows(page).nth(1).getByTestId('row-state')).toHaveText('Deleted on save');
		await save(page).click();
		const dialog = page.getByRole('dialog', { name: 'Delete 1 application?' });
		await expect(dialog).toContainText('Beta. Configurations and secrets lose it. This cannot be undone.');
		await button(dialog, 'Cancel').click();
		expect(fixtures.writes).toEqual([]);
		await expect(status(page)).toHaveText('1 unsaved change');

		await save(page).click();
		await button(dialog, 'Save and delete').click();
		await expectNames(page, ['Alpha', 'Gamma']);
		expect(requests()).toEqual(['DELETE /Applications app-2']);
	});

	test('undo, remove and discard', async ({ page }) => {
		await button(rows(page).first(), 'Delete').click();
		await button(rows(page).first(), 'Undo').click();
		await expect(status(page)).toHaveText('');
		await add(page, 'application', 'Delta');
		await button(rows(page).first(), 'Remove').click();
		await expectNames(page, ['Alpha', 'Beta', 'Gamma']);

		await names(page).first().fill('Changed');
		await expect(button(page, 'Refresh')).toHaveCount(0);
		await button(page, 'Discard changes').click();
		await button(page.getByRole('dialog'), 'Discard').click();
		await expectNames(page, ['Alpha', 'Beta', 'Gamma']);
		await expect(button(page, 'Refresh')).toBeVisible();
		expect(fixtures.writes).toEqual([]);
	});

	test('a new row can take the name of a deleted one: the delete goes first', async ({ page }) => {
		await button(rows(page).first(), 'Delete').click();
		await add(page, 'application', 'Alpha');
		await save(page).click();
		await button(page.getByRole('dialog'), 'Save and delete').click();
		await expectNames(page, ['Alpha', 'Beta', 'Gamma']);
		expect(requests()[0]).toBe('DELETE /Applications app-1');
		expect(requests()).toHaveLength(2);
	});

	test('a rename goes before the new row that takes the old name, also when it fails', async ({ page }) => {
		fixtures.failing.add('POST /Applications app-1');
		await names(page).first().fill('Omega');
		await add(page, 'application', 'Alpha');
		await save(page).click();
		await expect(barAlert(page)).toBeVisible();
		expect(fixtures.writes).toEqual([]);
		fixtures.failing.clear();
		await save(page).click();
		await expectNames(page, ['Alpha', 'Beta', 'Gamma', 'Omega']);
		expect(requests()[0]).toBe('POST /Applications app-1');
	});

	for (const checkNames of [true, false])
		test(`a chain of renames is saved from its end, ${checkNames ? 'with' : 'without'} the name rule of the server`, async ({
			page
		}) => {
			fixtures.checkNames = checkNames;
			await names(page).nth(0).fill('Beta');
			await names(page).nth(1).fill('Gamma');
			await names(page).nth(2).fill('Omega');
			await save(page).click();
			await expect(page.getByText('Applications saved')).toBeVisible();
			await expectNames(page, ['Beta', 'Gamma', 'Omega']);
			expect(requests()).toEqual([
				'POST /Applications app-3',
				'POST /Applications app-2',
				'POST /Applications app-1'
			]);
		});

	test('a name that another user has taken: the message of the server shows, and the row stays', async ({
		page
	}) => {
		fixtures.applications.push({ id: 'app-9', name: 'Taken' });
		await add(page, 'application', 'taken');
		await save(page).click();
		await expect(barAlert(page)).toHaveText('An application named "Taken" already exists.');
		await expect(status(page)).toHaveText('1 unsaved change');
		await names(page).first().fill('Free');
		await save(page).click();
		await expectNames(page, ['Alpha', 'Beta', 'Free', 'Gamma', 'Taken']);
	});

	test('rows that swap their names are not sent', async ({ page }) => {
		await names(page).nth(0).fill('Beta');
		await names(page).nth(1).fill('Alpha');
		await save(page).click();
		await expect(barAlert(page)).toContainText('swap their names');
		expect(fixtures.writes).toEqual([]);
	});

	test('a save that stops half-way keeps only the rest, and the second save sends the rest', async ({
		page
	}) => {
		fixtures.failing.add('POST /Applications app-3');
		await button(rows(page).first(), 'Delete').click();
		await names(page).nth(1).fill('Beta2 ');
		await names(page).nth(2).fill('Gamma2');
		await save(page).click();
		await button(page.getByRole('dialog'), 'Save and delete').click();
		await expect(barAlert(page)).toContainText('Saved 2 of 3 changes.');
		await expectNames(page, ['Beta2', 'Gamma2']);
		await expect(status(page)).toHaveText('1 unsaved change');

		fixtures.failing.clear();
		await save(page).click();
		await expect(page.getByText('Applications saved')).toBeVisible();
		await expect(barAlert(page)).toHaveCount(0);
		expect(requests()).toEqual([
			'DELETE /Applications app-1',
			'POST /Applications app-2',
			'POST /Applications app-3'
		]);
	});

	test('a failed Refresh keeps the rows, with the error in the bar', async ({ page }) => {
		fixtures.failing.add('GET /Applications');
		await button(page, 'Refresh').click();
		await expect(barAlert(page)).toBeInViewport();
		await expect(page.getByRole('alert')).toHaveCount(1);
		await expectNames(page, ['Alpha', 'Beta', 'Gamma']);
		await expect(button(page, 'Add application')).toBeEnabled();
	});

	test('when only the reload after a save fails, nothing is unsaved', async ({ page }) => {
		await names(page).first().fill('Alpha2');
		fixtures.failing.add('GET /Applications');
		await save(page).click();
		await expect(barAlert(page)).toBeVisible();
		await expect(status(page)).toHaveText('');
		await expect(names(page).first()).toHaveValue('Alpha2');
		await expect(save(page)).toBeDisabled();
	});
});

test('an old duplicate name does not block another change', async ({ page }) => {
	fixtures.applications.push({ id: 'app-4', name: 'alpha' });
	await page.goto('/applications');
	await expect(names(page)).toHaveCount(4);
	await add(page, 'application', 'Delta');
	await expect(status(page)).toHaveText('1 unsaved change');
	await save(page).click();
	await expect(names(page)).toHaveCount(5);
});

test.describe('usages', () => {
	const NUMBERS = Array.from({ length: 103 }, (_, i) => String(i + 1).padStart(3, '0'));

	test.beforeEach(() => {
		fixtures.dependencyEdges = [
			...NUMBERS.map((n) => ({
				fromId: `cfg-${n}`,
				fromName: `Config${n}`,
				toId: 'app-1',
				toName: 'Alpha'
			})),
			{ fromId: 'cfg-database', fromName: 'Database', toId: 'app-2', toName: 'Beta' }
		];
	});

	const cell = (page: Page, i: number) => rows(page).nth(i).getByTestId('used-by');

	test('one request for the page and none after a save; Refresh asks again', async ({ page }) => {
		await page.goto('/applications');
		await expect(cell(page, 0)).toHaveText('103 configurations');
		await expect(cell(page, 1)).toHaveText('1 configuration');
		await expect(cell(page, 2)).toHaveText('No configurations');
		expect(fixtures.dependencyGraphRequests).toBe(1);

		await names(page).nth(1).fill('Beta2');
		await save(page).click();
		await expect(page.getByText('Applications saved')).toBeVisible();
		await expect(cell(page, 1)).toHaveText('1 configuration');
		expect(fixtures.dependencyGraphRequests).toBe(1);

		await button(page, 'Refresh').click();
		await expect.poll(() => fixtures.dependencyGraphRequests).toBe(2);
	});

	test('the count opens the names, with a filter and links', async ({ page }) => {
		await page.goto('/applications');
		await button(cell(page, 0), '103 configurations').click();
		const dialog = page.getByRole('dialog', { name: '103 configurations use Alpha' });
		await expect(dialog.getByRole('link')).toHaveCount(103);
		await dialog.getByLabel('Filter names').fill('fig042');
		await expect(dialog.getByRole('link')).toHaveText(['Config042']);
		await page.keyboard.press('Escape');

		await names(page).nth(2).fill('Unsaved');
		await button(cell(page, 1), '1 configuration').click();
		const one = page.getByRole('dialog', { name: '1 configuration uses Beta' });
		await expect(one.getByLabel('Filter names')).toHaveCount(0);
		await one.getByRole('link', { name: 'Database' }).click();
		await expect(page.getByText('You have unsaved changes')).toBeVisible();
		await expect(one).toHaveCount(0);
		await button(page, 'Leave').click();
		await expect(page).toHaveURL(/EditConfiguration\/cfg-database/);
	});

	test('a deleted row says how many configurations lose it', async ({ page }) => {
		await page.goto('/applications');
		await expect(cell(page, 0)).toHaveText('103 configurations');
		await button(rows(page).first(), 'Delete').click();
		await expect(rows(page).first().getByTestId('row-state')).toHaveText(
			'Deleted on save. 103 configurations lose it'
		);
		await save(page).click();
		await expect(page.getByRole('dialog')).toContainText('Alpha (103 configurations)');
	});

	test('a failure has Try again, and does not hold the page', async ({ page }) => {
		fixtures.dependencyGraphFails = true;
		await page.goto('/applications');
		await expect(cell(page, 0)).toHaveText('Not available');
		await expect(save(page)).toBeDisabled();
		await button(rows(page).first(), 'Delete').click();
		await save(page).click();
		await expect(page.getByRole('dialog')).toContainText('that use a row is not known now');
		await button(page, 'Cancel').click();
		await button(rows(page).first(), 'Undo').click();
		fixtures.dependencyGraphFails = false;
		await button(page, 'Try again').click();
		await expect(cell(page, 0)).toHaveText('103 configurations');
		await expect(button(page, 'Try again')).toHaveCount(0);

		// A failed Refresh leaves no old counts.
		fixtures.dependencyGraphFails = true;
		await button(page, 'Refresh').click();
		await expect(cell(page, 0)).toHaveText('Not available');
	});
});

test('Environments: a renamed row cannot be changed at once; after a half-way save it can', async ({ page }) => {
	fixtures.environments = [
		{ id: 'env-1', name: 'One', agentsMayWrite: false, colorGroup: 'Test' },
		{ id: 'env-2', name: 'Two', agentsMayWrite: false, colorGroup: 'None' }
	];
	fixtures.failing.add('POST /Environments env-2');
	await page.goto('/environments');
	// A space at the end is no change, so nothing is locked.
	await names(page).nth(0).fill('One ');
	await expect(status(page)).toHaveText('');
	await expect(button(page, 'Color group: One')).toBeEnabled();
	await names(page).nth(0).fill('One1');
	await names(page).nth(1).fill('Two2');
	await expect(button(page, 'Color group: One1')).toBeDisabled();
	await save(page).click();
	await expect(barAlert(page)).toContainText('Saved 1 of 2 changes.');
	await expect(button(page, 'Color group: One1')).toBeEnabled();
	await expect(button(page, 'Color group: Two2')).toBeDisabled();
	await expect(page.getByTestId('agents-may-write-control-env-1').getByRole('checkbox')).toBeEnabled();
	await expect(page.getByTestId('agents-may-write-control-env-2').getByRole('checkbox')).toBeDisabled();
});

test('Environments: an error of a color group shows in the bar only', async ({ page }) => {
	fixtures.colorGroupFails = true;
	await page.goto('/environments');
	await button(page, 'Color group: Test').click();
	await page.getByRole('option', { name: 'Staging' }).click();
	await expect(barAlert(page)).toBeInViewport();
	await expect(page.getByRole('alert')).toHaveCount(1);
});

test.describe('API keys', () => {
	test.beforeEach(() => {
		fixtures.apiKeys = [
			{ name: 'zeta ', key: 'csk_z' },
			{ name: 'alpha', key: 'csk_a' },
			{ name: 'mid', key: 'csk_m' }
		];
	});

	const keys = (page: Page) => page.getByLabel('Key', { exact: true });
	const showKey = async (page: Page, row: number, key: string) => {
		await button(rows(page).nth(row), 'Show').click();
		await expect(rows(page).nth(row).getByLabel('Key', { exact: true })).toHaveValue(key);
	};
	const saveAndDelete = async (page: Page) => {
		await save(page).click();
		await button(page.getByRole('dialog'), 'Save and delete').click();
	};
	const clipboard = (page: Page) => page.evaluate(() => navigator.clipboard.readText());
	const otherUser = (name: string, key: string) => {
		fixtures.apiKeys = fixtures.apiKeys.map((k) => (k.name === name ? { name, key } : k));
	};

	test('sorted by name with hidden keys; a save sends one call for each change', async ({ page }) => {
		await page.goto('/ApiKeys');
		await expectNames(page, ['alpha', 'mid', 'zeta ']);
		await expect(page.getByTestId('hidden-key')).toHaveCount(3);
		await expect(keys(page)).toHaveCount(0);
		await add(page, 'API key', ' new ');
		await expect(keys(page)).toHaveValue(/^csk_.{20,}/);
		await showKey(page, 1, 'csk_a');
		await keys(page).nth(1).fill('csk_a2 ');
		await expect(rows(page).nth(1).getByTestId('row-state')).toHaveText('Key changed');
		await button(rows(page).nth(2), 'Delete').click();
		await save(page).click();
		const dialog = page.getByRole('dialog', { name: 'Delete 1 API key?' });
		await expect(dialog).toContainText('Applications that use this key can no longer get their configuration.');
		await button(dialog, 'Save and delete').click();
		await expectNames(page, ['alpha', 'new', 'zeta ']);
		await expect(page.getByTestId('hidden-key')).toHaveCount(3);
		expect(requests()).toEqual(['POST /ApiKeys/delete', 'POST /ApiKeys/change', 'POST /ApiKeys/add']);
		expect(fixtures.writes[1].body).toMatchObject({ name: 'alpha', newName: null, newKey: 'csk_a2' });
		expect(fixtures.apiKeys).toEqual([
			{ name: 'zeta ', key: 'csk_z' },
			{ name: 'alpha', key: 'csk_a2' },
			{ name: 'new', key: expect.stringMatching(/^csk_/) }
		]);
		await expect(status(page)).toHaveText('');
	});

	test('a rename does not send the key; a space in a key is no change', async ({ page }) => {
		await page.goto('/ApiKeys');
		await showKey(page, 1, 'csk_m');
		await keys(page).fill('csk_m ');
		await expect(status(page)).toHaveText('');
		await names(page).nth(1).fill('mid2');
		await save(page).click();
		await expect(page.getByText('API keys saved')).toBeVisible();
		expect(fixtures.writes).toHaveLength(1);
		expect(fixtures.writes[0].body).toMatchObject({ name: 'mid', newName: 'mid2', newKey: null });
		expect(fixtures.apiKeys[2]).toEqual({ name: 'mid2', key: 'csk_m' });
	});

	test('Show and Hide are no change; Hide takes the key off the page', async ({ page }) => {
		await page.goto('/ApiKeys');
		await showKey(page, 0, 'csk_a');
		await expect(status(page)).toHaveText('');
		await button(rows(page).first(), 'Hide').click();
		await expect(page.getByTestId('hidden-key')).toHaveCount(3);
		await showKey(page, 0, 'csk_a');
		await keys(page).fill('csk_other');
		await expect(button(rows(page).first(), 'Hide')).toHaveCount(0);
		expect(fixtures.keyRequests).toEqual(['show alpha', 'show alpha']);
	});

	test('Copy without Show, and of a key that the page has', async ({ page, context }) => {
		await context.grantPermissions(['clipboard-read', 'clipboard-write']);
		await page.goto('/ApiKeys');
		await button(rows(page).nth(1), 'Copy').click();
		await expect(page.getByText('Key copied to clipboard')).toBeVisible();
		expect(await clipboard(page)).toBe('csk_m');
		await expect(page.getByTestId('hidden-key')).toHaveCount(3);
		await button(rows(page).nth(1), 'Generate new').click();
		const generated = await keys(page).inputValue();
		await button(rows(page).nth(1), 'Copy').click();
		await expect.poll(() => clipboard(page)).toBe(generated);
		expect(fixtures.keyRequests).toEqual(['copy mid']);
	});

	test('Show and Copy of a renamed row give its own key', async ({ page, context }) => {
		await context.grantPermissions(['clipboard-read', 'clipboard-write']);
		await page.goto('/ApiKeys');
		await button(rows(page).nth(1), 'Delete').click();
		await names(page).first().fill('mid');
		await button(rows(page).first(), 'Copy').click();
		await expect.poll(() => clipboard(page)).toBe('csk_a');
		await showKey(page, 0, 'csk_a');
		await expect(names(page).first()).toHaveValue('mid');
		await saveAndDelete(page);
		await expectNames(page, ['mid', 'zeta ']);
		expect(fixtures.keyRequests).toEqual(['copy alpha', 'show alpha']);
		expect(fixtures.apiKeys).toContainEqual({ name: 'mid', key: 'csk_a' });
	});

	test('a key that is gone: the message of the server', async ({ page }) => {
		await page.goto('/ApiKeys');
		await expectNames(page, ['alpha', 'mid', 'zeta ']);
		fixtures.apiKeys = [];
		await button(rows(page).first(), 'Show').click();
		await expect(barAlert(page)).toHaveText('The API key "alpha" does not exist any more.');
		await button(rows(page).nth(1), 'Copy').click();
		await expect(barAlert(page)).toHaveText('The API key "mid" does not exist any more.');
		await expect(page.getByTestId('hidden-key')).toHaveCount(3);
	});

	test('a refused row does not stop the others; Discard loads the current list', async ({ page }) => {
		await page.goto('/ApiKeys');
		await button(rows(page).first(), 'Generate new').click();
		const generated = await keys(page).inputValue();
		await names(page).nth(1).fill('mid2');
		await button(rows(page).nth(2), 'Delete').click();
		otherUser('alpha', 'csk_other');
		await saveAndDelete(page);
		await expect(barAlert(page)).toHaveText(
			'Saved 2 of 3 changes.\nThe API key "alpha" was changed or deleted after you loaded it.\nDiscard changes to load the current list.'
		);
		// The edit stays, so that the user can still copy the new key.
		await expectNames(page, ['alpha', 'mid2']);
		await expect(keys(page)).toHaveValue(generated);
		await expect(status(page)).toHaveText('1 unsaved change');
		expect(fixtures.apiKeys).toEqual([
			{ name: 'alpha', key: 'csk_other' },
			{ name: 'mid2', key: 'csk_m' }
		]);

		await button(page, 'Discard changes').click();
		await button(page.getByRole('dialog'), 'Discard').click();
		await expect(status(page)).toHaveText('');
		await expect(page.getByTestId('hidden-key')).toHaveCount(2);
		await button(rows(page).first(), 'Generate new').click();
		await save(page).click();
		await expect(page.getByText('API keys saved')).toBeVisible();
	});

	test('a row that was written in a refused save can be changed again', async ({ page }) => {
		await page.goto('/ApiKeys');
		await button(rows(page).first(), 'Generate new').click();
		await names(page).nth(1).fill('mid2');
		otherUser('alpha', 'csk_other');
		await save(page).click();
		await expect(barAlert(page)).toContainText('Saved 1 of 2 changes.');
		await names(page).nth(1).fill('mid3');
		await save(page).click();
		await expect(barAlert(page)).toContainText('Saved 1 of 2 changes.');
		expect(fixtures.apiKeys.map((k) => k.name)).toEqual(['zeta ', 'alpha', 'mid3']);
	});

	test('a late answer of Show does not replace a new key or a newer version', async ({ page }) => {
		await page.goto('/ApiKeys');
		let answer = () => {};
		fixtures.keyAnswer = new Promise((resolve) => (answer = resolve));
		await button(rows(page).first(), 'Show').click();
		await button(rows(page).nth(1), 'Show').click();
		await expect.poll(() => fixtures.keyRequests).toEqual(['show alpha', 'show mid']);
		await button(rows(page).first(), 'Generate new').click();
		const generated = await keys(page).inputValue();
		await names(page).nth(1).fill('mid2');
		// Alpha is refused, so the list is not loaded again and mid2 keeps its row.
		otherUser('alpha', 'csk_other');
		await save(page).click();
		await expect(barAlert(page)).toContainText('Saved 1 of 2 changes.');
		answer();
		await expect(button(rows(page).nth(1), 'Show')).toBeEnabled();
		await expect(rows(page).nth(1).getByTestId('hidden-key')).toBeVisible();
		await expect(keys(page)).toHaveValue(generated);
		await names(page).nth(1).fill('mid3');
		await save(page).click();
		await expect.poll(() => fixtures.apiKeys.map((k) => k.name)).toContain('mid3');
	});

	/** Holds the answers with a key until the returned function is called. */
	const holdKeyAnswers = () => {
		let answer = () => {};
		fixtures.keyAnswer = new Promise((resolve) => (answer = resolve));
		return () => answer();
	};

	test('a late answer of Show does not give a new version to a row that is marked for delete', async ({ page }) => {
		await page.goto('/ApiKeys');
		await expectNames(page, ['alpha', 'mid', 'zeta ']);
		otherUser('alpha', 'csk_other');
		const answer = holdKeyAnswers();
		await button(rows(page).first(), 'Show').click();
		await button(rows(page).first(), 'Delete').click();
		await save(page).click();
		const answered = page.waitForResponse('**/ApiKeys/show');
		answer();
		await answered;
		await button(page.getByRole('dialog'), 'Save and delete').click();
		await expect(barAlert(page)).toContainText('The API key "alpha" was changed or deleted');
		expect(fixtures.apiKeys).toContainEqual({ name: 'alpha', key: 'csk_other' });
	});

	test('a late Copy does not replace a newer one on the clipboard', async ({ page, context }) => {
		await context.grantPermissions(['clipboard-read', 'clipboard-write']);
		await page.goto('/ApiKeys');
		const answerAlpha = holdKeyAnswers();
		await button(rows(page).first(), 'Copy').click();
		await expect.poll(() => fixtures.keyRequests).toEqual(['copy alpha']);
		const answerMid = holdKeyAnswers();
		await button(rows(page).nth(1), 'Copy').click();
		await expect.poll(() => fixtures.keyRequests).toEqual(['copy alpha', 'copy mid']);
		await button(rows(page).nth(1), 'Generate new').click();
		const generated = await keys(page).inputValue();
		// At once, while the old request still runs.
		await button(rows(page).nth(1), 'Copy').click();
		await expect.poll(() => clipboard(page)).toBe(generated);
		answerAlpha();
		await expect(button(rows(page).first(), 'Copy')).toBeEnabled();
		expect(await clipboard(page)).toBe(generated);
		answerMid();
		// With the stored key back, Copy is off until the old request is done.
		await button(page, 'Discard changes').click();
		await button(page.getByRole('dialog'), 'Discard').click();
		await expect(button(rows(page).nth(1), 'Copy')).toBeEnabled();
		expect(await clipboard(page)).toBe(generated);
		await expect(page.getByText('not copied')).toHaveCount(0);
	});

	test('a late Copy after a save of a new key does not give the old key', async ({ page, context }) => {
		await context.grantPermissions(['clipboard-read', 'clipboard-write']);
		await page.goto('/ApiKeys');
		await page.evaluate(() => navigator.clipboard.writeText('before'));
		const answer = holdKeyAnswers();
		await button(rows(page).first(), 'Copy').click();
		await expect.poll(() => fixtures.keyRequests).toEqual(['copy alpha']);
		await button(rows(page).first(), 'Generate new').click();
		await save(page).click();
		await expect(page.getByText('API keys saved')).toBeVisible();
		await expect(page.getByTestId('hidden-key')).toHaveCount(3);
		answer();
		await expect(page.getByText('The key was not copied: the row changed. Copy it again.')).toBeVisible();
		expect(await clipboard(page)).toBe('before');
	});

	test('a late failure of Copy does not hide the result of a save', async ({ page }) => {
		await page.goto('/ApiKeys');
		const answer = holdKeyAnswers();
		await button(rows(page).first(), 'Copy').click();
		await expect.poll(() => fixtures.keyRequests).toEqual(['copy alpha']);
		await button(rows(page).first(), 'Generate new').click();
		otherUser('alpha', 'csk_other');
		await save(page).click();
		await expect(barAlert(page)).toContainText('Saved 0 of 1 change.');
		fixtures.emptyKeyAnswers = true;
		answer();
		await expect(page.getByText('The key was not copied: the row changed. Copy it again.')).toBeVisible();
		await expect(barAlert(page)).toContainText('Saved 0 of 1 change.');
	});

	test('a partly refused save keeps the exact stored name of a row', async ({ page }) => {
		fixtures.apiKeys = [
			{ name: 'a', key: 'csk_1' },
			{ name: ' a', key: 'csk_2' },
			{ name: 'b', key: 'csk_b' }
		];
		await page.goto('/ApiKeys');
		await expect(names(page)).toHaveCount(3);
		const at = (await names(page).evaluateAll((list) => list.map((n) => (n as HTMLInputElement).value))).indexOf(' a');
		await button(rows(page).nth(at), 'Generate new').click();
		await button(rows(page).nth(2), 'Generate new').click();
		const generated = await keys(page).first().inputValue();
		otherUser('b', 'csk_other');
		await save(page).click();
		await expect(barAlert(page)).toContainText('Saved 1 of 2 changes.');
		await button(rows(page).nth(at), 'Hide').click();
		await showKey(page, at, generated);
		await button(rows(page).nth(at), 'Delete').click();
		await saveAndDelete(page);
		await expect(names(page)).toHaveCount(2);
		expect(fixtures.apiKeys).toEqual([
			{ name: 'a', key: 'csk_1' },
			{ name: 'b', key: 'csk_other' }
		]);
	});

	test('an empty answer is an error, and the row can be used again', async ({ page }) => {
		await page.goto('/ApiKeys');
		fixtures.emptyKeyAnswers = true;
		await button(rows(page).first(), 'Show').click();
		await expect(barAlert(page)).toHaveText('The Admin API sent an incomplete answer.');
		await expect(button(rows(page).first(), 'Show')).toBeEnabled();
		await names(page).first().fill('alpha2');
		await save(page).click();
		await expect(barAlert(page)).toContainText('Saved 0 of 1 change.\nThe Admin API sent an incomplete answer.');
		// The page cannot know what is stored, so Discard asks the server.
		fixtures.emptyKeyAnswers = false;
		await button(page, 'Discard changes').click();
		await button(page.getByRole('dialog'), 'Discard').click();
		await expectNames(page, ['alpha2', 'mid', 'zeta ']);
	});

	test('a key that is too long is refused; the other rows are saved', async ({ page }) => {
		await page.goto('/ApiKeys');
		await add(page, 'API key', 'long');
		await keys(page).fill('æ'.repeat(184));
		await names(page).nth(2).fill('mid2');
		await save(page).click();
		await expect(barAlert(page)).toHaveText('Saved 1 of 2 changes.\nThe key is too long.');
		await expect(names(page).first()).toHaveValue('long');
		expect(fixtures.apiKeys.map((k) => k.name)).toEqual(['zeta ', 'alpha', 'mid2']);
	});

	test('new keys for two names that differ only in a space are no name swap', async ({ page }) => {
		fixtures.apiKeys = [
			{ name: 'a', key: 'csk_1' },
			{ name: ' a', key: 'csk_2' }
		];
		await page.goto('/ApiKeys');
		await button(rows(page).first(), 'Generate new').click();
		await button(rows(page).nth(1), 'Generate new').click();
		await save(page).click();
		await expect(page.getByText('API keys saved')).toBeVisible();
		expect(fixtures.apiKeys.map((k) => k.name)).toEqual(['a', ' a']);
		expect(fixtures.apiKeys.some((k) => ['csk_1', 'csk_2'].includes(k.key))).toBe(false);
	});

	test('a swap of two names is not sent', async ({ page }) => {
		await page.goto('/ApiKeys');
		await names(page).first().fill('tmp');
		await names(page).nth(1).fill('alpha');
		await names(page).first().fill('mid');
		await save(page).click();
		await expect(barAlert(page)).toContainText('Two or more rows swap their names.');
		expect(fixtures.writes).toEqual([]);
	});

	test('the answer of an older Admin API is a failed load, not an empty list', async ({ page }) => {
		await page.route('**/localhost:34246/ApiKeys', (route) =>
			route.fulfill({ json: { apiKeys: { keys: [{ name: 'old', key: 'k' }] } }, headers: { 'Access-Control-Allow-Origin': '*' } })
		);
		await page.goto('/ApiKeys');
		await expect(page.getByText('The Admin API sent no list of API keys.')).toBeVisible();
		await expect(save(page)).toHaveCount(0);
	});

	test('the buttons of a delete with many long names stay in view', async ({ page }) => {
		fixtures.apiKeys = Array.from({ length: 12 }, (_, i) => ({ name: `${i}${'x'.repeat(198)}`, key: 'k' }));
		await page.setViewportSize({ width: 390, height: 700 });
		await page.goto('/ApiKeys');
		await expect(names(page)).toHaveCount(12);
		for (let i = 0; i < 12; i++) await button(rows(page).nth(i), 'Delete').click();
		await save(page).click();
		await expect(button(page.getByRole('dialog'), 'Save and delete')).toBeInViewport({ ratio: 1 });
	});

	test('an empty key blocks the save; Generate new repairs it', async ({ page }) => {
		await page.goto('/ApiKeys');
		await showKey(page, 0, 'csk_a');
		await keys(page).fill('');
		await expect(status(page)).toHaveText('1 unsaved change. Enter a key or generate one');
		await expect(save(page)).toBeDisabled();
		await button(rows(page).first(), 'Generate new').click();
		await expect(save(page)).toBeEnabled();
	});

	test('a server error stops the save and keeps the rest', async ({ page }) => {
		fixtures.failing.add('POST /ApiKeys/add');
		await page.goto('/ApiKeys');
		await add(page, 'API key', 'new');
		await add(page, 'API key', 'new2');
		await button(rows(page).nth(2), 'Generate new').click();
		await save(page).click();
		await expect(barAlert(page)).toHaveText('Saved 1 of 3 changes.\nThe Admin API returned HTTP 500');
		await expectNames(page, ['new2', 'new', 'alpha', 'mid', 'zeta ']);
		await expect(status(page)).toHaveText('2 unsaved changes');
		expect(requests()).toEqual(['POST /ApiKeys/change']);
	});

	test('a failed load has no Save that can delete all keys', async ({ page }) => {
		fixtures.failing.add('GET /ApiKeys');
		await page.goto('/ApiKeys');
		await expect(page.getByRole('alert')).toHaveCount(1);
		await expect(save(page)).toHaveCount(0);
		await expect(button(page, 'Add API key')).toHaveCount(0);
		fixtures.failing.clear();
		await button(page, 'Try again').click();
		await expectNames(page, ['alpha', 'mid', 'zeta ']);
		expect(fixtures.writes).toEqual([]);
	});
});

test.describe('Settings', () => {
	const box = (page: Page) => page.getByRole('checkbox', { name: 'Encrypt all configurations' });

	test('save, discard and the guard', async ({ page }) => {
		await page.goto('/Settings');
		await expect(save(page)).toBeDisabled();
		await box(page).click();
		await expect(status(page)).toHaveText('Unsaved changes');
		await page.getByRole('link', { name: 'Secrets' }).click();
		await expect(page.getByText('You have unsaved changes')).toBeVisible();
		await button(page, 'Cancel').click();
		await button(page, 'Discard changes').click();
		await button(page.getByRole('dialog'), 'Discard').click();
		await expect(box(page)).not.toBeChecked();

		await box(page).click();
		await save(page).click();
		await expect(page.getByText('Settings saved')).toBeVisible();
		await expect(box(page)).toBeChecked();
		await expect(status(page)).toHaveText('');
		expect(fixtures.writes).toEqual([{ request: 'POST /Settings', body: { encryptAllJson: true } }]);
	});

	test('Discard clears the error of a failed save', async ({ page }) => {
		fixtures.failing.add('POST /Settings');
		await page.goto('/Settings');
		await box(page).click();
		await save(page).click();
		await expect(barAlert(page)).toContainText('The settings were not saved.');
		await button(page, 'Discard changes').click();
		await button(page.getByRole('dialog'), 'Discard').click();
		await expect(barAlert(page)).toHaveCount(0);
	});

	test('a failed load has no Save that can turn the encryption off', async ({ page }) => {
		fixtures.encryptAllJson = true;
		fixtures.failing.add('GET /Settings');
		await page.goto('/Settings');
		await expect(button(page, 'Try again')).toBeVisible();
		await expect(save(page)).toHaveCount(0);
		await expect(box(page)).toHaveCount(0);
		fixtures.failing.clear();
		await button(page, 'Try again').click();
		await expect(box(page)).toBeChecked();
	});
});

for (const { title, url, get } of [
	{ title: 'Configurations', url: '/', get: 'GET /Configurations' },
	{ title: 'Secrets', url: '/secrets', get: 'GET /Secrets' },
	{ title: 'Applications', url: '/applications', get: 'GET /Applications' },
	{ title: 'Environments', url: '/environments', get: 'GET /Environments' },
	{ title: 'Users', url: '/users', get: 'GET /api/users' }
]) {
	test(`${title}: after a failed load only the error and Try again show`, async ({ page }) => {
		fixtures.failing.add(get);
		await page.goto(url);
		await expect(page.getByRole('alert')).toHaveCount(1);
		await expect(page.getByRole('table')).toHaveCount(0);
		await expect(page.getByTestId('page-actions')).toHaveCount(0);
		fixtures.failing.clear();
		await button(page, 'Try again').click();
		await expect(page.getByRole('table')).toBeVisible();
		await expect(page.getByRole('alert')).toHaveCount(0);
	});
}

test.describe('lists', () => {
	test.beforeEach(() => {
		const { failing } = fixtures;
		Object.assign(fixtures, workbenchFixtures(), { failing });
	});

	test('chips by group, at most eight, and the rest as a number', async ({ page }) => {
		await page.goto('/');
		const row = page.getByRole('row').filter({ has: page.getByRole('link', { name: 'MessageBroker' }) });
		await expect(row.locator('[data-color-group]')).toHaveCount(8);
		await expect(row.locator('[data-color-group]').first()).toHaveAttribute('data-color-group', 'Production');
		await expect(row.getByText('+1', { exact: true })).toHaveAttribute('title', 'Development');
	});

	test('an inactive configuration, the count, and a filter with no match', async ({ page }) => {
		fixtures.configurations[0].isActive = false;
		await page.goto('/');
		await expect(status(page)).toHaveText('3 of 3');
		await expect(page.getByRole('row', { name: /Database/ })).toContainText('Inactive');
		await expect(button(page, 'Reset filters')).toHaveCount(0);
		await page.getByPlaceholder('Search').fill('nothing');
		await expect(page.getByText('No configurations match the filters.')).toBeVisible();
		await expect(status(page)).toHaveText('0 of 3');
		await button(page, 'Reset filters').click();
		await expect(status(page)).toHaveText('3 of 3');
	});

	test('the environment filter goes to the URL', async ({ page }) => {
		await page.goto('/');
		await button(page, 'Environment: all').click();
		await page.getByRole('option', { name: 'Staging' }).click();
		await expect(page).toHaveURL(/[?&]env=Staging/);
		await expect(status(page)).toHaveText('1 of 3');
		await expect(page.getByRole('cell', { name: 'MessageBroker' })).toBeVisible();
	});

	test('the state of the tests is text, with the problems in a tooltip', async ({ page }) => {
		let release!: () => void;
		const gate = new Promise<void>((resolve) => (release = resolve));
		let problems: string[] = [];
		await page.route('**/localhost:34246/Configuration', async (route) => {
			if (route.request().method() === 'OPTIONS') return route.fallback();
			await gate;
			await route.fulfill({
				json: { outputJson: '', problems },
				headers: { 'Access-Control-Allow-Origin': '*' }
			});
		});
		await page.goto('/');
		const row = (name: string) => page.getByRole('row', { name: new RegExp(name) });
		await button(row('Database'), 'Run tests').click();
		await expect(row('Database')).toContainText('Running…');
		release();
		await expect(row('Database')).toContainText('Passed');
		problems = ['First problem', 'Second problem'];
		await button(row('AppSettings'), 'Run tests').click();
		await row('AppSettings').getByText('2 problems').hover();
		await expect(page.getByText('First problem').first()).toBeVisible();
	});

	test('without the environments and applications the list still shows, and the bar says it', async ({ page }) => {
		fixtures.failing.add('GET /Environments');
		fixtures.failing.add('GET /Applications');
		await page.goto('/');
		await expect(page.getByRole('cell', { name: 'MessageBroker' })).toBeVisible();
		await expect(barAlert(page)).toContainText('Could not load the environments');
		await expect(barAlert(page)).toContainText('Could not load the applications');
	});

	test('an empty answer for the environments is an error too', async ({ page }) => {
		await page.route('**/localhost:34246/Environments', (route) =>
			route.fulfill({ status: 204, headers: { 'Access-Control-Allow-Origin': '*' } })
		);
		await page.goto('/');
		await expect(page.getByRole('cell', { name: 'MessageBroker' })).toBeVisible();
		await expect(barAlert(page)).toContainText('Could not load the environments');
	});

	test('a configuration without a name still has its link', async ({ page }) => {
		fixtures.configurations[0].name = ' ';
		await page.goto('/');
		await page.getByRole('link', { name: '(no name)' }).click();
		await expect(page).toHaveURL(/EditConfiguration\/cfg-database/);
	});
});

test.describe('Users', () => {
	const user = (username: string, more = {}) => ({
		id: `u-${username}`,
		username,
		role: 'User',
		deleted: false,
		isGuest: false,
		createdUtc: '2026-02-03T04:05:06Z',
		lastLoginUtc: null,
		...more
	});
	const row = (page: Page, name: string) =>
		page.getByRole('row').filter({ has: page.getByText(name, { exact: true }) });

	test.beforeEach(async ({ page }) => {
		fixtures.users.users = [
			user('anna', { role: 'Admin' }),
			user('ben'),
			user('dave', { deleted: true }),
			user('guest', { isGuest: true })
		];
		fixtures.users.invites = [
			{ username: 'erik', role: 'User', createdBy: 'anna', expiresUtc: '2030-01-01T00:00:00Z' }
		];
		await page.goto('/users');
		await expect(row(page, 'ben')).toBeVisible();
	});

	test('what each user can have done to them', async ({ page }) => {
		await expect(status(page)).toHaveText('3 users, 1 pending invite');
		await expect(row(page, 'dave')).toHaveCount(0);
		await page.getByRole('checkbox', { name: 'Show deleted' }).click();
		await expect(status(page)).toHaveText('4 users, 1 pending invite');

		await expect(row(page, 'anna').first()).toContainText('(you)');
		await expect(row(page, 'anna').first().getByRole('button')).toHaveText(['Reset link']);
		await expect(row(page, 'ben').getByRole('button')).toHaveText(['Reset link', 'Delete']);
		await expect(page.getByLabel('Role: ben')).toHaveValue('User');
		await expect(row(page, 'guest').getByRole('button')).toHaveCount(0);
		await expect(page.getByLabel('Role: guest')).toHaveCount(0);
		await expect(row(page, 'dave')).toContainText('Deleted');
		await expect(row(page, 'dave').getByRole('button')).toHaveText(['Restore', 'Delete permanently']);
		await expect(page.getByLabel('Role: dave')).toHaveCount(0);
	});

	test('delete, restore and delete permanently', async ({ page }) => {
		const dialog = page.getByRole('dialog');
		await button(row(page, 'ben'), 'Delete').click();
		await expect(dialog).toContainText('Delete ben? The user can be restored later.');
		await button(dialog, 'Cancel').click();
		expect(fixtures.writes).toEqual([]);
		await button(row(page, 'ben'), 'Delete').click();
		await button(dialog, 'Delete').click();
		await expect(row(page, 'ben')).toHaveCount(0);

		await page.getByRole('checkbox', { name: 'Show deleted' }).click();
		await button(row(page, 'ben'), 'Restore').click();
		await expect(page.getByText('ben restored')).toBeVisible();
		await button(row(page, 'dave'), 'Delete permanently').click();
		await expect(dialog).toContainText(
			'Permanently delete dave? This frees the username and cannot be undone.'
		);
		await button(dialog, 'Delete permanently').click();
		await expect(row(page, 'dave')).toHaveCount(0);
	});

	test('a role that the server refuses goes back; one that it accepts stays', async ({ page }) => {
		await page.getByLabel('Role: anna').selectOption('User');
		await expect(page.getByText('Cannot demote the last admin.')).toBeVisible();
		await expect(page.getByLabel('Role: anna')).toHaveValue('Admin');
		await page.getByLabel('Role: ben').selectOption('Admin');
		await expect(page.getByText('ben is now Admin')).toBeVisible();
		await expect(page.getByLabel('Role: ben')).toHaveValue('Admin');
	});

	test('a role can go back when the reload after it failed', async ({ page }) => {
		fixtures.failing.add('GET /api/users');
		await page.getByLabel('Role: ben').selectOption('Admin');
		await expect(barAlert(page)).toBeVisible();
		await page.getByLabel('Role: ben').selectOption('User');
		await expect(page.getByText('ben is now User')).toBeVisible();
		expect(fixtures.writes.map((w) => (w.body as { role: string }).role)).toEqual(['Admin', 'User']);
	});

	test('a reload that ends during a role change does not hide the new role', async ({ page }) => {
		const gate = () => {
			let open!: () => void;
			return { closed: new Promise<void>((resolve) => (open = resolve)), open: () => open() };
		};
		const firstReload = gate();
		const secondWrite = gate();
		let reloads = 0;
		await page.route('**/localhost:34246/api/users', async (route) => {
			if (route.request().method() !== 'GET') return route.fallback();
			if (++reloads === 1) await firstReload.closed;
			else fixtures.failing.add('GET /api/users');
			await route.fallback();
		});
		await page.getByLabel('Role: ben').selectOption('Admin');
		await expect(page.getByText('ben is now Admin')).toBeVisible();
		await page.route('**/api/users/ben/role', async (route) => {
			if (route.request().method() === 'PUT') await secondWrite.closed;
			await route.fallback();
		});
		await page.getByLabel('Role: ben').selectOption('User');
		const answered = page.waitForResponse('**/localhost:34246/api/users');
		firstReload.open();
		await answered;
		// The reload has the role from before the second change.
		await expect(page.getByTestId('page-content').locator('..')).toHaveAttribute('aria-busy', 'false');
		secondWrite.open();
		await expect(page.getByText('ben is now User')).toBeVisible();
		await expect(barAlert(page)).toBeVisible();
		await expect(page.getByLabel('Role: ben')).toHaveValue('User');
	});

	test('invite, reset link, and a revoke that asks first', async ({ page }) => {
		await button(row(page, 'ben'), 'Reset link').click();
		const link = page.getByRole('dialog', { name: 'Reset link for ben' });
		await expect(link.getByRole('textbox')).toHaveValue(/\/redeem#token=link-token$/);
		await page.keyboard.press('Escape');

		await button(page, 'Invite user').click();
		await page.getByLabel('Username').fill('ben');
		await button(page, 'Create invite link').click();
		await expect(page.getByText('That username is already taken.')).toBeVisible();
		await page.getByLabel('Username').fill('frida');
		await button(page, 'Create invite link').click();
		await expect(page.getByRole('dialog', { name: 'Invite link' })).toBeVisible();
		await page.keyboard.press('Escape');
		await expect(status(page)).toHaveText('3 users, 2 pending invites');

		await button(row(page, 'erik'), 'Revoke').click();
		const dialog = page.getByRole('dialog', { name: 'Revoke invite' });
		await button(dialog, 'Cancel').click();
		await expect(row(page, 'erik')).toBeVisible();
		await button(row(page, 'erik'), 'Revoke').click();
		await button(dialog, 'Revoke').click();
		await expect(row(page, 'erik')).toHaveCount(0);
	});
});

test.describe('Access tokens', () => {
	test.beforeEach(() => {
		fixtures.mcpEnabled = true;
		fixtures.otherUsersTokens = [{ id: 'tok-bob', name: 'bob-ci', owner: 'bob', lastUsedUtc: null }];
	});

	test('Create token is on both tabs, and then My tokens opens', async ({ page }) => {
		await page.goto('/access-tokens');
		await page.getByRole('tab', { name: 'All users' }).click();
		await expect(page.getByRole('cell', { name: 'bob-ci' })).toBeVisible();
		await button(page, 'Create token').click();
		await page.getByLabel('Name').fill('desktop');
		await button(page, 'Create').click();
		await page.getByRole('button', { name: 'Close' }).first().click();
		await expect(page.getByRole('tab', { name: 'My tokens' })).toHaveAttribute('aria-selected', 'true');
		await expect(page.getByRole('cell', { name: 'desktop' })).toBeVisible();
	});

	test('a tab that fails to load does not hide the other', async ({ page }) => {
		fixtures.failing.add('GET /api/tokens/all');
		await page.goto('/access-tokens');
		await expect(page.getByText('You have no access tokens.')).toBeVisible();
		await expect(page.getByRole('alert')).toHaveCount(0);
		await page.getByRole('tab', { name: 'All users' }).click();
		await expect(page.getByRole('alert')).toHaveCount(1);
		fixtures.failing.clear();
		await button(page, 'Try again').click();
		await expect(page.getByRole('cell', { name: 'bob-ci' })).toBeVisible();
	});
});
