import { expect, it } from 'vitest';
import { ok, type ApiResult } from './api/client';
import { createPageState } from './pageState.svelte';

it('drops the answer of an older load', async () => {
	const page = createPageState();
	const stored: string[] = [];
	const store = (value: string) => void stored.push(value);
	let answerOld!: (result: ApiResult<string>) => void;
	const old = page.run(() => new Promise<ApiResult<string>>((resolve) => (answerOld = resolve)), store);
	expect(await page.run(async () => ok('new'), store)).toBe(true);
	answerOld(ok('old'));
	expect(await old).toBe(false);
	expect(stored).toEqual(['new']);
	expect(page.load).toBe('ready');
	expect(page.busy).toBe(false);
});

it('an empty answer is a failed load', async () => {
	const page = createPageState();
	expect(await page.run(async () => ok(undefined), () => {})).toBe(false);
	expect(page.load).toBe('failed');
});
