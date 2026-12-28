import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { setRuntimeConfigForTests } from '#lib/runtime-config.js';
import { resetSessionForTests } from '#lib/auth/session.svelte.js';
import { applyRevert, getRevisions, previewRevert, setAgentsMayWrite, setColorGroup } from './adminApi';

vi.mock('$app/navigation', () => ({ goto: vi.fn() }));

type Call = { url: string; method: string; body: unknown };
let calls: Call[];

beforeEach(() => {
	localStorage.clear();
	resetSessionForTests();
	setRuntimeConfigForTests({ adminApiUrl: 'http://api.test' });
	calls = [];
	vi.stubGlobal(
		'fetch',
		vi.fn(async (input: string | URL, init?: RequestInit) => {
			calls.push({
				url: String(input),
				method: init?.method ?? 'GET',
				body: typeof init?.body === 'string' ? JSON.parse(init.body) : null
			});
			return new Response('{}');
		})
	);
});

afterEach(() => {
	vi.unstubAllGlobals();
	setRuntimeConfigForTests(null);
	resetSessionForTests();
});

describe('environment flag and revert helpers', () => {
	it('setAgentsMayWrite sends PUT Environments/{id}/agents-may-write {value}', async () => {
		await setAgentsMayWrite('env 1', true);
		expect(calls).toEqual([
			{ url: 'http://api.test/Environments/env%201/agents-may-write', method: 'PUT', body: { value: true } }
		]);
	});

	it('setColorGroup sends PUT Environments/{id}/color-group {value}', async () => {
		await setColorGroup('env 1', 'Staging');
		expect(calls).toEqual([
			{ url: 'http://api.test/Environments/env%201/color-group', method: 'PUT', body: { value: 'Staging' } }
		]);
	});

	it('getRevisions sends GET Configurations/{id}/revisions with paging', async () => {
		await getRevisions('cfg-1', 2, 10);
		expect(calls).toEqual([
			{ url: 'http://api.test/Configurations/cfg-1/revisions?page=2&pageSize=10', method: 'GET', body: null }
		]);
	});

	it('previewRevert sends POST Configurations/{id}/revert/preview {historyId, expectedVersion}', async () => {
		await previewRevert('cfg-1', 7, 4);
		expect(calls).toEqual([
			{
				url: 'http://api.test/Configurations/cfg-1/revert/preview',
				method: 'POST',
				body: { historyId: 7, expectedVersion: 4 }
			}
		]);
	});

	it('applyRevert sends POST Configurations/revert/apply {changeId}', async () => {
		await applyRevert('chg-1');
		expect(calls).toEqual([
			{ url: 'http://api.test/Configurations/revert/apply', method: 'POST', body: { changeId: 'chg-1' } }
		]);
	});
});
