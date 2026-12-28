import { expect, test, type Page } from '@playwright/test';
import { makeFixtures, mockAdminApi, seedSession, type Fixtures } from './mocks';

/*
 * The per-section History panel shows the author and the change note of each entry (DARK-50).
 * The first test mirrors the Test02 proof: the agent save with McpChecklistProbe, then an older
 * entry with no stored author.
 */

const PROBE_NOTE = 'DARK-47 checklist M5: add test key McpChecklistProbe (will be reverted)';

let fixtures: Fixtures;

const entry = (json: string, extra: Record<string, unknown>) => ({
	headerId: 'cfg-database',
	id: 'sec-1',
	json,
	createdUtc: '2026-12-11T09:00:00Z',
	isActive: true,
	deleted: false,
	isJsonEncrypted: false,
	applications: '[]',
	environments: '[]',
	...extra
});

test.beforeEach(async ({ page }) => {
	fixtures = makeFixtures();
	await mockAdminApi(page, fixtures);
	await seedSession(page);
});

async function loadSectionHistory(page: Page) {
	await page.goto('/EditConfiguration/cfg-database');
	await page.getByRole('tab', { name: 'History' }).click();
	await expect(page.getByTestId('section-history-entry').first()).toBeVisible();
	return page.getByTestId('section-history-entry');
}

test('each entry shows its author; the agent entry also shows its change note', async ({ page }) => {
	fixtures.sectionHistory = [
		entry('{"A":1,"McpChecklistProbe":"M5"}', {
			updatedBy: 'Paw (token: Claude)',
			changeNote: PROBE_NOTE
		}),
		entry('{"A":1}', { updatedBy: 'unknown', changeNote: null })
	];

	const entries = await loadSectionHistory(page);
	await expect(entries).toHaveCount(2);

	await expect(entries.nth(0)).toContainText('Paw (token: Claude)');
	await expect(entries.nth(0).getByTestId('section-history-note')).toHaveText(PROBE_NOTE);

	await expect(entries.nth(1)).toContainText('unknown');
	await expect(entries.nth(1).getByTestId('section-history-note')).toHaveCount(0);

	// The note shows with the entry closed; opening it shows the JSON of that state.
	// Assert inside the JSON editor: the note text also names McpChecklistProbe and M5.
	await entries.nth(0).getByRole('button').click();
	const json = entries.nth(0).locator('.cm-content');
	await expect(json).toBeVisible();
	await expect(json).toContainText('"McpChecklistProbe"');
	await expect(json).toContainText('"M5"');
});

test('an entry without updatedBy (older API) shows unknown', async ({ page }) => {
	fixtures.sectionHistory = [entry('{"A":1}', {})];

	const entries = await loadSectionHistory(page);
	await expect(entries).toHaveCount(1);
	await expect(entries.nth(0)).toContainText('unknown');
	await expect(entries.nth(0).getByTestId('section-history-note')).toHaveCount(0);
});

test('a failed reload shows the error without the old entries; "Try again" loads them', async ({
	page
}) => {
	fixtures.sectionHistory = [entry('{"A":1}', {})];
	const entries = await loadSectionHistory(page);
	let fail = true;
	await page.route('**/localhost:34246/Configurations/history', (route) =>
		fail
			? route.fulfill({ status: 500, headers: { 'Access-Control-Allow-Origin': '*' }, body: '' })
			: route.fallback()
	);
	await page.getByRole('button', { name: 'Reload', exact: true }).click();
	await expect(page.getByRole('alert')).toBeVisible();
	await expect(entries).toHaveCount(0);
	await expect(page.getByText('No history.')).toHaveCount(0);
	fail = false;
	await page.getByRole('button', { name: 'Try again' }).click();
	await expect(entries).toHaveCount(1);
});
