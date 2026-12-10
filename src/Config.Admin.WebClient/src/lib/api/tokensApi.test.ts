import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { setRuntimeConfigForTests } from '#lib/runtime-config.js';
import { resetSessionForTests } from '#lib/auth/session.svelte.js';
import {
	createToken,
	listAllTokens,
	listTokens,
	regenerateToken,
	revokeToken
} from './tokensApi';

vi.mock('$app/navigation', () => ({ goto: vi.fn() }));

type Call = { url: string; method: string; body: unknown };
let calls: Call[];
let nextResponse: Response;

beforeEach(() => {
	localStorage.clear();
	resetSessionForTests();
	setRuntimeConfigForTests({ adminApiUrl: 'http://api.test' });
	calls = [];
	nextResponse = new Response('{}');
	vi.stubGlobal(
		'fetch',
		vi.fn(async (input: string | URL, init?: RequestInit) => {
			calls.push({
				url: String(input),
				method: init?.method ?? 'GET',
				body: typeof init?.body === 'string' ? JSON.parse(init.body) : null
			});
			return nextResponse;
		})
	);
});

afterEach(() => {
	vi.unstubAllGlobals();
	setRuntimeConfigForTests(null);
	resetSessionForTests();
});

describe('tokensApi', () => {
	it('listTokens GETs api/tokens and returns the list', async () => {
		const tokens = [
			{
				id: 't1',
				name: 'laptop',
				scope: 'read',
				createdUtc: '2026-12-01T00:00:00Z',
				expiresUtc: '2026-12-31T00:00:00Z',
				lastUsedUtc: null
			}
		];
		nextResponse = new Response(JSON.stringify(tokens));
		const result = await listTokens();
		expect(calls).toEqual([{ url: 'http://api.test/api/tokens', method: 'GET', body: null }]);
		expect(result).toEqual({ ok: true, value: tokens });
	});

	it('createToken POSTs name, scope and expiresInDays', async () => {
		nextResponse = new Response(
			JSON.stringify({ id: 't1', name: 'laptop', scope: 'read+write', expiresUtc: 'x', token: 'cpat_abc' })
		);
		const result = await createToken({ name: 'laptop', scope: 'read+write', expiresInDays: 30 });
		expect(calls).toEqual([
			{
				url: 'http://api.test/api/tokens',
				method: 'POST',
				body: { name: 'laptop', scope: 'read+write', expiresInDays: 30 }
			}
		]);
		expect(result.ok && result.value.token).toBe('cpat_abc');
	});

	it('regenerateToken POSTs expiresInDays to api/tokens/{id}/regenerate', async () => {
		nextResponse = new Response(JSON.stringify({ expiresUtc: 'x', token: 'cpat_new' }));
		const result = await regenerateToken('a b/c', 7);
		expect(calls).toEqual([
			{
				url: 'http://api.test/api/tokens/a%20b%2Fc/regenerate',
				method: 'POST',
				body: { expiresInDays: 7 }
			}
		]);
		expect(result.ok && result.value.token).toBe('cpat_new');
	});

	it('revokeToken DELETEs api/tokens/{id}', async () => {
		nextResponse = new Response(null, { status: 200 });
		const result = await revokeToken('t1');
		expect(calls).toEqual([{ url: 'http://api.test/api/tokens/t1', method: 'DELETE', body: null }]);
		expect(result.ok).toBe(true);
	});

	it('listAllTokens GETs api/tokens/all', async () => {
		const all = [{ id: 't1', name: 'laptop', owner: 'anna', lastUsedUtc: null }];
		nextResponse = new Response(JSON.stringify(all));
		const result = await listAllTokens();
		expect(calls).toEqual([{ url: 'http://api.test/api/tokens/all', method: 'GET', body: null }]);
		expect(result).toEqual({ ok: true, value: all });
	});

	it('maps a 409 on create to an http error with status 409', async () => {
		nextResponse = new Response(JSON.stringify({ errors: ['A token with this name exists.'] }), {
			status: 409
		});
		const result = await createToken({ name: 'laptop', scope: 'read', expiresInDays: 30 });
		expect(result.ok).toBe(false);
		if (!result.ok) expect(result.error.status).toBe(409);
	});
});
