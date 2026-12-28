import { beforeEach, describe, expect, it, vi } from 'vitest';
import { newSection, type Section } from '#lib/model/types.js';
import { createSectionTests } from './sectionTests.svelte';

type Call = { json: string; resolve: (problems?: string[]) => void };
let calls: Call[] = [];

vi.mock('#lib/api/adminApi.js', () => ({
	parseConfiguration: (request: { inputJson: string }) =>
		new Promise((resolve) => {
			calls.push({
				json: atob(request.inputJson),
				resolve: (problems = []) => resolve({ ok: true, value: { problems, outputJson: '' } })
			});
		})
}));

const flush = () => new Promise((resolve) => setTimeout(resolve));

function section(id: string, environments = 1): Section {
	const named = (name: string) => ({ id: name, name, isDeleted: false, isSelected: false });
	return {
		...newSection('h', 0),
		id,
		json: `"${id}"`,
		applications: [named('app')],
		environments: Array.from({ length: environments }, (_, i) => named(`env${i}`))
	};
}

beforeEach(() => {
	calls = [];
});

describe('section tests', () => {
	it('goes from not run, over running with progress, to passed or failed', async () => {
		const tests = createSectionTests();
		const s = section('a', 2);
		expect(tests.view(s)).toEqual({ state: 'not-run' });
		const run = tests.run(s);
		expect(tests.view(s)).toEqual({ state: 'running', done: 0, total: 2 });
		expect(tests.busy).toBe(true);
		calls[0].resolve();
		await flush();
		expect(tests.view(s)).toEqual({ state: 'running', done: 1, total: 2 });
		calls[1].resolve(['Reference not found']);
		await run;
		expect(tests.view(s)).toMatchObject({ state: 'failed', failed: 1, total: 2 });
		expect(tests.busy).toBe(false);
	});

	it('is stale while the section differs from what was tested, also after an edit during the run', async () => {
		const tests = createSectionTests();
		const s = section('a');
		const run = tests.run(s);
		s.json = '"edited"';
		calls[0].resolve();
		await run;
		expect(tests.view(s)).toEqual({ state: 'stale' });
		s.json = '"a"';
		expect(tests.view(s)).toMatchObject({ state: 'passed', total: 1 });
	});

	it('drops the late result of a replaced run', async () => {
		const tests = createSectionTests();
		const s = section('a');
		const first = tests.run(s);
		const second = tests.run(s);
		calls[0].resolve(['old problem']);
		await first;
		expect(tests.view(s)).toMatchObject({ state: 'running' });
		calls[1].resolve();
		await second;
		expect(tests.view(s)).toMatchObject({ state: 'passed' });
	});

	it('has no tests without an application and environment pair', async () => {
		const tests = createSectionTests();
		const s = section('a', 0);
		await tests.run(s);
		expect(calls).toHaveLength(0);
		expect(tests.view(s)).toEqual({ state: 'empty' });
	});

	it('runs all active sections, 4 at a time; a waiting section is tested as it is at its turn', async () => {
		const tests = createSectionTests();
		const sections = ['a', 'b', 'c', 'd', 'e', 'f', 'g'].map((id) => section(id));
		sections[6].deleted = true;
		const all = tests.runAll(() => sections);
		expect(calls.map((c) => c.json)).toEqual(['"a"', '"b"', '"c"', '"d"']);
		expect(tests.view(sections[4])).toEqual({ state: 'queued' });
		sections[4].json = '"edited"';
		sections[5].deleted = true;
		calls[0].resolve();
		calls[1].resolve();
		await flush();
		expect(calls.slice(4).map((c) => c.json)).toEqual(['"edited"']);
		for (const call of calls) call.resolve();
		await all;
		expect(tests.view(sections[4])).toMatchObject({ state: 'passed' });
		expect(tests.view(sections[6])).toEqual({ state: 'not-run' });
		expect(tests.busy).toBe(false);
	});

	it('starts nothing more after dispose', async () => {
		const tests = createSectionTests();
		const sections = ['a', 'b', 'c', 'd', 'e'].map((id) => section(id));
		const all = tests.runAll(() => sections);
		tests.dispose();
		for (const call of calls) call.resolve();
		await all;
		expect(calls).toHaveLength(4);
	});
});
