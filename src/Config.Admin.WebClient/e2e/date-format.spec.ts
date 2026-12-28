import { expect, test, type Locator, type Page } from '@playwright/test';
import { makeFixtures, mockAdminApi, seedSession, type Fixtures } from './mocks';

/*
 * DARK-51: every shown date uses the shared formatter (browser locale, local time zone,
 * short date + time with seconds, no comma between date and time) and has the UTC ISO value
 * as its tooltip. Backend values with no zone designator are UTC.
 */

const ISO = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z$/;
/** The UTC ISO value, then optionally a note line (DateTime `note`, for example "Replaced at …"). */
const ISO_TITLE = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z(\n.+)?$/;
const RAW_ISO = /\d{4}-\d{2}-\d{2}T/;

type Expected = {
	locale: string;
	pattern: RegExp;
	/** The expected text per input value (Europe/Copenhagen). */
	text: Record<string, string>;
};

const cases: Expected[] = [
	{
		locale: 'da-DK',
		pattern: /^\d{2}\.\d{2}\.\d{4} \d{2}\.\d{2}\.\d{2}$/,
		text: {
			headerCreated: '01.01.2026 01.00.00',
			revisionCurrent: '09.12.2026 11.00.00',
			revisionSaved: '09.12.2026 10.30.00',
			revisionOld: '01.12.2026 09.00.00',
			sectionHistory: '15.06.2026 23.30.00',
			annaLogin: '10.12.2026 08.15.30',
			annaCreated: '03.02.2026 05.05.06',
			bobCreated: '29.03.2026 03.30.00',
			inviteExpires: '21.12.2026 00.59.59',
			laptopExpires: '15.01.2027 13.00.00',
			oldExpires: '01.12.2026 00.00.00',
			oldLastUsed: '29.11.2026 11.20.30',
			bobLastUsed: '05.12.2026 17.45.00'
		}
	},
	{
		locale: 'en-US',
		// \s: some ICU versions put U+202F before AM/PM.
		pattern: /^\d{1,2}\/\d{1,2}\/\d{2} \d{1,2}:\d{2}:\d{2}\s(AM|PM)$/,
		text: {
			headerCreated: '1/1/26 1:00:00 AM',
			revisionCurrent: '12/9/26 11:00:00 AM',
			revisionSaved: '12/9/26 10:30:00 AM',
			revisionOld: '12/1/26 9:00:00 AM',
			sectionHistory: '6/15/26 11:30:00 PM',
			annaLogin: '12/10/26 8:15:30 AM',
			annaCreated: '2/3/26 5:05:06 AM',
			bobCreated: '3/29/26 3:30:00 AM',
			inviteExpires: '12/21/26 12:59:59 AM',
			laptopExpires: '1/15/27 1:00:00 PM',
			oldExpires: '12/1/26 12:00:00 AM',
			oldLastUsed: '11/29/26 11:20:30 AM',
			bobLastUsed: '12/5/26 5:45:00 PM'
		}
	}
];

function setUpFixtures(): Fixtures {
	const fixtures = makeFixtures();
	// Header createdUtc of "Database" is 2026-01-01T00:00:00Z (mocks.ts).
	fixtures.revisions = {
		current: { version: 4, updatedUtc: '2026-12-09T10:00:00', updatedBy: 'anna', changeNote: null },
		entries: [
			{
				historyId: 12,
				savedUtc: '2026-12-09T09:30:00',
				replacedUtc: '2026-12-09T10:00:00',
				updatedBy: 'anna',
				changeNote: null
			},
			// No known save time (DARK-52): "before <replaced time>".
			{
				historyId: 11,
				savedUtc: null,
				replacedUtc: '2026-12-01T08:00:00',
				updatedBy: 'bob',
				changeNote: null
			}
		]
	};
	fixtures.revertPreview = {
		status: 200,
		body: {
			changeId: 'chg-1',
			expiresUtc: '2026-12-10T12:15:00',
			canApply: true,
			refusals: [],
			affectedEnvironments: ['Test'],
			storedOnly: false,
			changes: [],
			truncated: false,
			omittedChanges: 0
		}
	};
	fixtures.sectionHistory = [
		{ createdUtc: '2026-06-15T21:30:00', json: '{"Host":"db00"}', applications: '[]', environments: '[]' }
	];
	fixtures.users = {
		users: [
			{
				id: 'u-anna',
				username: 'anna',
				role: 'Admin',
				deleted: false,
				isGuest: false,
				createdUtc: '2026-02-03T04:05:06Z',
				lastLoginUtc: '2026-12-10T07:15:30Z'
			},
			{
				id: 'u-bob',
				username: 'bob',
				role: 'User',
				deleted: false,
				isGuest: false,
				// The night of the switch to summer time.
				createdUtc: '2026-03-29T01:30:00Z',
				lastLoginUtc: null
			}
		],
		invites: [{ username: 'carl', role: 'User', createdBy: 'anna', expiresUtc: '2026-12-20T23:59:59' }]
	};
	fixtures.mcpEnabled = true;
	fixtures.tokens = [
		{
			id: 'tok-laptop',
			name: 'laptop',
			scope: 'read',
			createdUtc: '2026-12-01T12:00:00Z',
			expiresUtc: '2027-01-15T12:00:00Z',
			lastUsedUtc: null
		},
		{
			id: 'tok-old',
			name: 'old-box',
			scope: 'read+write',
			createdUtc: '2026-10-01T12:00:00Z',
			expiresUtc: '2026-11-30T23:00:00Z',
			lastUsedUtc: '2026-11-29T10:20:30Z'
		}
	];
	fixtures.otherUsersTokens = [
		{ id: 'tok-bob', name: 'bob-ci', owner: 'bob', lastUsedUtc: '2026-12-05T16:45:00Z' }
	];
	return fixtures;
}

/** Exactly `count` dates in `scope`, each in the locale pattern with the UTC ISO tooltip. */
async function expectDates(scope: Locator, pattern: RegExp, count: number) {
	const times = scope.locator('time');
	await expect(times).toHaveCount(count);
	for (const time of await times.all()) {
		await expect(time).toHaveText(pattern);
		await expect(time).toHaveAttribute('title', ISO_TITLE);
		await expect(time).toHaveAttribute('datetime', ISO);
		const title = (await time.getAttribute('title')) ?? '';
		await expect(time).toHaveAttribute('datetime', title.split('\n')[0]);
	}
}

async function expectNoRawIso(page: Page) {
	expect(await page.locator('main').innerText()).not.toMatch(RAW_ISO);
}

for (const c of cases) {
	test.describe(`dates in ${c.locale}`, () => {
		test.use({ locale: c.locale, timezoneId: 'Europe/Copenhagen' });

		let fixtures: Fixtures;

		test.beforeEach(async ({ page }) => {
			fixtures = setUpFixtures();
			await mockAdminApi(page, fixtures);
			await seedSession(page);
		});

		test('header editor, Version history and section History', async ({ page }) => {
			await page.goto('/EditConfiguration/cfg-database');
			const main = page.locator('main');
			// The first dev-server compile of the editor can be slow.
			await expect(main.getByRole('heading', { name: 'Database' })).toBeVisible({ timeout: 20_000 });
			await expect(main.getByText(`Created ${c.text.headerCreated}`)).toBeVisible();

			await page.getByRole('button', { name: 'Version history', exact: true }).click();
			const current = page.getByTestId('revision-current');
			await expect(current.locator('time')).toHaveText(c.text.revisionCurrent);
			await expect(current.locator('time')).toHaveAttribute('title', '2026-12-09T10:00:00.000Z');
			const entries = page.getByTestId('revision-entry');
			// The saved time; the tooltip has its UTC value and the replaced time (DARK-52).
			await expect(entries.nth(0).locator('time')).toHaveText(c.text.revisionSaved);
			await expect(entries.nth(0).locator('time')).toHaveAttribute(
				'title',
				`2026-12-09T09:30:00.000Z\nReplaced at ${c.text.revisionCurrent} (2026-12-09T10:00:00.000Z)`
			);
			await expect(entries.nth(1).locator('time')).toHaveText(c.text.revisionOld);
			await expect(entries.nth(1)).toContainText(`before ${c.text.revisionOld}`);

			await page.getByRole('button', { name: 'Close version history' }).click();
			await page.getByRole('tab', { name: 'History' }).click();
			await expect(main.getByText(c.text.sectionHistory)).toBeVisible();
			await expect(main.getByText(c.text.sectionHistory).locator('xpath=self::time')).toHaveAttribute(
				'title',
				'2026-06-15T21:30:00.000Z'
			);
			// Layout: the trigger (a justify-between flex box) has one label item plus its chevron
			// icons, so the text after the date stays next to it (not pushed apart).
			const label = page.getByTestId('section-history-label');
			const layout = await label.evaluate((span) => {
				const trigger = span.parentElement!;
				const time = span.querySelector('time')!;
				const range = document.createRange();
				range.setStartAfter(time);
				range.setEndAfter(span.lastChild!);
				const after = Array.from(range.getClientRects()).filter((r) => r.width > 0)[0];
				return {
					// Leave out the chevron icons (down and up; one is hidden).
					items: Array.from(trigger.children)
						.filter((e) => e.getAttribute('data-slot') !== 'accordion-trigger-icon')
						.map((e) => e.tagName.toLowerCase()),
					gap: after ? after.left - time.getBoundingClientRect().right : -1
				};
			});
			expect(layout.items).toEqual(['span']);
			expect(layout.gap).toBeGreaterThanOrEqual(0);
			expect(layout.gap).toBeLessThan(12);

			// Created + saved + 1 section history entry; with the version history also current + 2 entries.
			await expectDates(main, c.pattern, 3);
			await page.getByRole('button', { name: 'Version history', exact: true }).click();
			await expect(current).toBeVisible();
			await expectDates(main, c.pattern, 6);
			await expectNoRawIso(page);
		});

		test('Revert dialog and its toast', async ({ page }) => {
			await page.goto('/EditConfiguration/cfg-database');
			await page.getByRole('button', { name: 'Version history', exact: true }).click();
			await page.getByRole('button', { name: 'Revert to this version' }).first().click();

			const dialog = page.getByRole('dialog');
			const time = dialog.locator('time');
			await expect(dialog).toContainText(
				`Revert the configuration to the version saved at ${c.text.revisionSaved}.`
			);
			await expect(time).toHaveText(c.text.revisionSaved);
			await expect(time).toHaveAttribute('title', '2026-12-09T09:30:00.000Z');
			await expectDates(dialog, c.pattern, 1);

			await dialog.getByRole('button', { name: 'Revert', exact: true }).click();
			await expect(
				page.getByText(`Reverted to the version saved at ${c.text.revisionSaved}`, { exact: true })
			).toBeVisible();
		});

		test('Users page', async ({ page }) => {
			await page.goto('/users');
			const main = page.locator('main');
			const anna = main.getByRole('row').filter({ hasText: 'anna' }).first();
			await expect(anna.locator('time').nth(0)).toHaveText(c.text.annaLogin);
			await expect(anna.locator('time').nth(1)).toHaveText(c.text.annaCreated);
			const bob = main.getByRole('row').filter({ hasText: 'bob' });
			await expect(bob).toContainText('—');
			await expect(bob.locator('time')).toHaveText(c.text.bobCreated);
			const carl = main.getByRole('row').filter({ hasText: 'carl' });
			await expect(carl.locator('time')).toHaveText(c.text.inviteExpires);
			await expect(carl.locator('time')).toHaveAttribute('title', '2026-12-20T23:59:59.000Z');

			// anna: 2, bob: 1 (no last login), carl's invite: 1.
			await expectDates(main, c.pattern, 4);
			await expectNoRawIso(page);
		});

		test('Access tokens page, both tabs', async ({ page }) => {
			await page.goto('/access-tokens');
			const mine = page.getByRole('tabpanel');
			const laptop = mine.getByRole('row').filter({ hasText: 'laptop' });
			await expect(laptop.locator('time')).toHaveText(c.text.laptopExpires);
			await expect(laptop).toContainText('never');
			const old = mine.getByRole('row').filter({ hasText: 'old-box' });
			await expect(old.locator('time').nth(0)).toHaveText(c.text.oldExpires);
			await expect(old.locator('time').nth(1)).toHaveText(c.text.oldLastUsed);
			// 2 Expires + 1 Last used.
			await expectDates(mine, c.pattern, 3);
			await expectNoRawIso(page);

			await page.getByRole('tab', { name: 'All users' }).click();
			const all = page.getByRole('tabpanel');
			await expect(all.getByRole('row').filter({ hasText: 'bob-ci' }).locator('time')).toHaveText(
				c.text.bobLastUsed
			);
			await expect(all.getByRole('row').filter({ hasText: 'old-box' }).locator('time')).toHaveText(
				c.text.oldLastUsed
			);
			// old-box and bob-ci have a Last used; laptop shows "never".
			await expectDates(all, c.pattern, 2);
			await expectNoRawIso(page);
		});
	});
}
