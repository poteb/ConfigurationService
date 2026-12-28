import { expect, test, type Page } from '@playwright/test';
import { CONFLICT_MESSAGE } from '../src/lib/revert/preview';
import { makeFixtures, mockAdminApi, seedSession, type Fixtures } from './mocks';

let fixtures: Fixtures;

const previewBody = {
	changeId: 'chg-1',
	expiresUtc: '2026-12-10T12:15:00',
	canApply: true,
	refusals: [],
	affectedEnvironments: ['Test'],
	storedOnly: false,
	changes: [
		{
			configuration: 'Database',
			encrypted: false,
			pairs: [{ application: 'DemoApp', environment: 'Test' }],
			diff: [{ path: '$.Host', op: 'changed', before: 'db01', after: 'db00' }],
			newProblems: []
		}
	],
	truncated: false,
	omittedChanges: 0
};

test.beforeEach(async ({ page }) => {
	fixtures = makeFixtures();
	fixtures.revisions = {
		current: {
			version: 4,
			updatedUtc: '2026-12-09T10:00:00',
			updatedBy: 'jdoe (token: laptop)',
			changeNote: null
		},
		entries: [
			// An agent save at 09:30, replaced by the current state at 10:00.
			{
				historyId: 12,
				savedUtc: '2026-12-09T09:30:00Z',
				replacedUtc: '2026-12-09T10:00:00',
				updatedBy: 'anna (token: claude)',
				changeNote: 'Host moved'
			},
			// Saved before saves recorded the author: no known save time.
			{
				historyId: 11,
				savedUtc: null,
				replacedUtc: '2026-12-01T08:00:00',
				updatedBy: 'unknown',
				changeNote: null
			}
		]
	};
	fixtures.revertPreview = { status: 200, body: previewBody };
	await mockAdminApi(page, fixtures);
	await seedSession(page);
});

async function openHistory(page: Page) {
	await page.goto('/EditConfiguration/cfg-database');
	await page.getByRole('button', { name: 'Version history', exact: true }).click();
	await expect(page.getByTestId('revision-current')).toBeVisible();
}

test('history is closed and loads once: current state first, then entries with authors', async ({
	page
}) => {
	await page.goto('/EditConfiguration/cfg-database');
	await expect(page.getByRole('button', { name: 'Version history', exact: true })).toBeVisible();
	// The details show the version, so the first page loads after the page is shown.
	await expect(page.getByTestId('current-version')).toHaveText('Version 4');
	expect(fixtures.revisionsRequests).toBe(1);
	await expect(page.getByTestId('revision-current')).toHaveCount(0);

	await page.getByRole('button', { name: 'Version history', exact: true }).click();
	const rows = page.getByRole('row');
	await expect(page.getByTestId('revision-current')).toBeVisible();
	// The header row, then Current, then the entries newest first.
	await expect(rows.nth(1)).toHaveAttribute('data-testid', 'revision-current');
	await expect(rows.nth(1)).toContainText('jdoe (token: laptop)');
	await expect(rows.nth(1)).toContainText('Version 4');
	await expect(rows.nth(2)).toContainText('anna');
	await expect(rows.nth(2)).toContainText('Host moved');
	await expect(rows.nth(3)).toContainText('unknown');
	await expect(page.getByRole('button', { name: 'Revert to this version' })).toHaveCount(2);
	expect(fixtures.revisionsRequests).toBe(1);
});

test('a row shows when its state was saved (with the author and note of that save), not when it was replaced', async ({
	page
}) => {
	await openHistory(page);
	// Dates are <time> elements (DARK-51); `datetime` is the UTC value of the shown time.
	const agentRow = page.getByTestId('revision-entry').first();
	await expect(agentRow).toContainText('anna (token: claude)');
	await expect(agentRow).toContainText('Host moved');
	const savedTime = agentRow.locator('time');
	await expect(savedTime).toHaveCount(1);
	await expect(savedTime).toHaveAttribute('datetime', '2026-12-09T09:30:00.000Z');
	// The replaced time is in the tooltip only.
	await expect(savedTime).toHaveAttribute('title', /\nReplaced at .+ \(2026-12-09T10:00:00\.000Z\)$/);
	const saved = (await savedTime.textContent()) ?? '';

	const olderRow = page.getByTestId('revision-entry').nth(1);
	await expect(olderRow.locator('time')).toHaveAttribute('datetime', '2026-12-01T08:00:00.000Z');
	const olderReplaced = (await olderRow.locator('time').textContent()) ?? '';
	await expect(olderRow).toContainText(`before ${olderReplaced}`);

	await agentRow.getByRole('button', { name: 'Revert to this version' }).click();
	const dialog = page.getByRole('dialog');
	await expect(dialog).toContainText(`Revert the configuration to the version saved at ${saved}.`);
	await expect(dialog.locator('time')).toHaveAttribute('datetime', '2026-12-09T09:30:00.000Z');
});

test('revert shows the preview diff and applies it', async ({ page }) => {
	await openHistory(page);
	await page.getByRole('button', { name: 'Revert to this version' }).first().click();

	const dialog = page.getByRole('dialog');
	await expect(dialog.getByText('changed $.Host: "db01" → "db00"')).toBeVisible();
	await expect(dialog.getByText('DemoApp × Test')).toBeVisible();
	await expect(dialog.getByText('Affected environments:')).toBeVisible();
	expect(fixtures.revertPreviewRequests).toEqual([
		{ id: 'cfg-database', body: { historyId: 12, expectedVersion: 4 } }
	]);

	const revisionsBefore = fixtures.revisionsRequests;
	await dialog.getByRole('button', { name: 'Revert', exact: true }).click();
	await expect.poll(() => fixtures.revertApplyRequests).toEqual([{ changeId: 'chg-1' }]);
	await expect(page.getByText(/Reverted to the version saved at/)).toBeVisible();
	await expect(dialog).toBeHidden();
	await expect.poll(() => fixtures.revisionsRequests).toBeGreaterThan(revisionsBefore);
});

test('after a revert the editor stays locked until the reverted version has loaded, also when the dialog is dismissed', async ({
	page
}) => {
	// Hold the editor's reload of the header (the GET after the apply) until released.
	let release!: () => void;
	const gate = new Promise<void>((resolve) => (release = resolve));
	await page.route('**/localhost:34246/Configurations/cfg-database', async (route) => {
		if (route.request().method() === 'GET' && fixtures.revertApplyRequests.length > 0) await gate;
		await route.fallback();
	});
	await openHistory(page);
	const fields = page.getByTestId('editor-fields');
	const lockedParts = ['editor-actions', 'editor-sections', 'editor-section'].map((id) =>
		page.getByTestId(id)
	);
	await expect(fields).not.toHaveAttribute('inert');

	await page.getByRole('button', { name: 'Revert to this version' }).first().click();
	const dialog = page.getByRole('dialog');
	await dialog.getByRole('button', { name: 'Revert', exact: true }).click();
	await expect.poll(() => fixtures.revertApplyRequests.length).toBe(1);

	// The dialog stays open and busy while the editor reloads; the stale form cannot be edited.
	await expect(dialog.getByRole('button', { name: 'Reloading…' })).toBeDisabled();
	await expect(dialog.getByText('Reverted. Reloading the configuration…')).toBeVisible();
	await expect(fields).toHaveAttribute('inert');
	for (const part of lockedParts) await expect(part).toHaveAttribute('inert');
	await expect(page.getByTestId('revert-reloading')).toBeVisible();

	// Dismissing the dialog does not unlock the editor.
	await page.keyboard.press('Escape');
	await expect(dialog).toBeHidden();
	await expect(fields).toHaveAttribute('inert');
	for (const part of lockedParts) await expect(part).toHaveAttribute('inert');

	release();
	await expect(fields).not.toHaveAttribute('inert');
	for (const part of lockedParts) await expect(part).not.toHaveAttribute('inert');
	await expect(page.getByTestId('revert-reloading')).toHaveCount(0);
	await expect(page.getByLabel('Name', { exact: true })).toBeEditable();
});

test('after a revert the dialog closes once the editor has reloaded', async ({ page }) => {
	let release!: () => void;
	const gate = new Promise<void>((resolve) => (release = resolve));
	await page.route('**/localhost:34246/Configurations/cfg-database', async (route) => {
		if (route.request().method() === 'GET' && fixtures.revertApplyRequests.length > 0) await gate;
		await route.fallback();
	});
	await openHistory(page);
	await page.getByRole('button', { name: 'Revert to this version' }).first().click();
	const dialog = page.getByRole('dialog');
	await dialog.getByRole('button', { name: 'Revert', exact: true }).click();
	await expect(dialog.getByRole('button', { name: 'Reloading…' })).toBeVisible();

	release();
	await expect(dialog).toBeHidden();
	await expect(page.getByTestId('editor-fields')).not.toHaveAttribute('inert');
});

test('a version conflict on apply shows the reload message', async ({ page }) => {
	fixtures.revertApply = {
		status: 409,
		body: { refusals: ['version conflict: the configuration was changed by bob'] }
	};
	await openHistory(page);
	await page.getByRole('button', { name: 'Revert to this version' }).first().click();
	const dialog = page.getByRole('dialog');
	await dialog.getByRole('button', { name: 'Revert', exact: true }).click();
	await expect(dialog.getByText(CONFLICT_MESSAGE)).toBeVisible();
	await expect(dialog.getByRole('button', { name: 'Revert', exact: true })).toBeDisabled();
});

test('a version conflict on preview shows the reload message', async ({ page }) => {
	fixtures.revertPreview = {
		status: 409,
		body: { canApply: false, refusals: ['version conflict'], changes: [] }
	};
	await openHistory(page);
	await page.getByRole('button', { name: 'Revert to this version' }).first().click();
	const dialog = page.getByRole('dialog');
	await expect(dialog.getByText(CONFLICT_MESSAGE)).toBeVisible();
	await expect(dialog.getByRole('button', { name: 'Revert', exact: true })).toBeDisabled();
});

test('other apply refusals are shown', async ({ page }) => {
	fixtures.revertApply = {
		status: 422,
		body: { refusals: ['new problem in Billing × Test: Reference not found'] }
	};
	await openHistory(page);
	await page.getByRole('button', { name: 'Revert to this version' }).first().click();
	const dialog = page.getByRole('dialog');
	await dialog.getByRole('button', { name: 'Revert', exact: true }).click();
	await expect(dialog.getByText('new problem in Billing × Test: Reference not found')).toBeVisible();
});

test('a refused preview cannot be applied', async ({ page }) => {
	fixtures.revertPreview = {
		status: 200,
		body: { ...previewBody, changeId: undefined, canApply: false, refusals: ['the configuration is the same'] }
	};
	await openHistory(page);
	await page.getByRole('button', { name: 'Revert to this version' }).first().click();
	const dialog = page.getByRole('dialog');
	await expect(dialog.getByText('the configuration is the same')).toBeVisible();
	await expect(dialog.getByRole('button', { name: 'Revert', exact: true })).toBeDisabled();
});

test('Revert to this version is disabled while the editor has unsaved changes', async ({ page }) => {
	await openHistory(page);
	await expect(page.getByRole('button', { name: 'Revert to this version' }).first()).toBeEnabled();
	await page.getByLabel('Name').fill('Database changed');
	await expect(page.getByRole('button', { name: 'Revert to this version' }).first()).toBeDisabled();
	await page.getByRole('button', { name: 'Revert to this version' }).first().locator('..').hover();
	await expect(page.getByText('Save or discard your changes first').first()).toBeVisible();
});

test('when the reverted version does not load, the old form stays locked until a retry works', async ({
	page
}) => {
	let fail = true;
	await page.route('**/localhost:34246/Configurations/cfg-database', async (route) => {
		if (route.request().method() === 'GET' && fixtures.revertApplyRequests.length > 0 && fail)
			return route.fulfill({
				status: 500,
				headers: { 'Access-Control-Allow-Origin': '*' },
				body: ''
			});
		await route.fallback();
	});
	await openHistory(page);
	await page.getByRole('button', { name: 'Revert to this version' }).first().click();
	await page.getByRole('dialog').getByRole('button', { name: 'Revert', exact: true }).click();
	await expect(page.getByText('The reverted version could not be loaded.')).toBeVisible();
	await expect(page.getByTestId('editor-fields')).toHaveAttribute('inert');
	await expect(page.getByTestId('editor-actions')).toHaveAttribute('inert');
	await expect(page.getByRole('button', { name: 'Revert to this version' }).first()).toBeDisabled();

	fail = false;
	await page.getByRole('button', { name: 'Try again' }).click();
	await expect(page.getByTestId('editor-fields')).not.toHaveAttribute('inert');
	await expect(page.getByText('The reverted version could not be loaded.')).toHaveCount(0);
});

test('an opened section history loads again after a revert', async ({ page }) => {
	let requests = 0;
	page.on('request', (r) => {
		if (r.method() === 'POST' && r.url().endsWith('/Configurations/history')) requests++;
	});
	await page.goto('/EditConfiguration/cfg-database');
	await page.getByRole('tab', { name: 'History' }).click();
	await expect.poll(() => requests).toBe(1);
	await page.getByRole('button', { name: 'Version history', exact: true }).click();
	await page.getByRole('button', { name: 'Revert to this version' }).first().click();
	await page.getByRole('dialog').getByRole('button', { name: 'Revert', exact: true }).click();
	await expect.poll(() => requests).toBe(2);
});
