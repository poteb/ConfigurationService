import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { setRuntimeConfigForTests } from '#lib/runtime-config.js';
import { resetSessionForTests } from '#lib/auth/session.svelte.js';
import { loadProvider, provider, resetProviderForTests } from './provider.svelte';

vi.mock('$app/navigation', () => ({ goto: vi.fn() }));

const stubFetch = (impl: (input: string | URL, init?: RequestInit) => Promise<Response>) => {
	const fn = vi.fn(impl);
	vi.stubGlobal('fetch', fn);
	return fn;
};

beforeEach(() => {
	localStorage.clear();
	resetSessionForTests();
	resetProviderForTests();
	setRuntimeConfigForTests({ adminApiUrl: 'http://api.test' });
});

afterEach(() => {
	vi.unstubAllGlobals();
	setRuntimeConfigForTests(null);
});

describe('provider store', () => {
	it('is not loaded and MCP off before the load', () => {
		expect(provider.loaded).toBe(false);
		expect(provider.mcpEnabled).toBe(false);
	});

	it('reads mcpEnabled true from api/auth/provider', async () => {
		const fn = stubFetch(async () => new Response('{"type":"local","mcpEnabled":true}'));
		await loadProvider();
		expect(String(fn.mock.calls[0][0])).toBe('http://api.test/api/auth/provider');
		expect(provider.loaded).toBe(true);
		expect(provider.mcpEnabled).toBe(true);
	});

	it('fails closed when the field is missing', async () => {
		stubFetch(async () => new Response('{"type":"local"}'));
		await loadProvider();
		expect(provider.loaded).toBe(true);
		expect(provider.mcpEnabled).toBe(false);
	});

	it('fails closed on an HTTP error', async () => {
		stubFetch(async () => new Response('', { status: 500 }));
		await loadProvider();
		expect(provider.loaded).toBe(true);
		expect(provider.mcpEnabled).toBe(false);
	});

	it('fails closed on a network error', async () => {
		stubFetch(async () => {
			throw new TypeError('failed to fetch');
		});
		await loadProvider();
		expect(provider.loaded).toBe(true);
		expect(provider.mcpEnabled).toBe(false);
	});

	it('loads only once', async () => {
		const fn = stubFetch(async () => new Response('{"type":"local","mcpEnabled":true}'));
		await Promise.all([loadProvider(), loadProvider()]);
		await loadProvider();
		expect(fn).toHaveBeenCalledTimes(1);
	});
});
