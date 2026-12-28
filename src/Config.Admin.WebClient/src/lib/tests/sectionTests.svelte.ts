import type { Section } from '#lib/model/types.js';
import { runSectionTests, type SectionTestResult } from './testRunner';

export type SectionTestView =
	| { state: 'empty' | 'not-run' | 'stale' | 'queued' }
	| { state: 'running'; done: number; total: number }
	| { state: 'passed' | 'failed'; failed: number; total: number; results: SectionTestResult[] };

type Run = {
	no: number;
	/** What was tested: a result is valid only while the section still has this key. */
	key: string;
	phase: 'queued' | 'running' | 'done';
	done: number;
	total: number;
	results: SectionTestResult[];
};

const CONCURRENCY = 4;

function keyOf(section: Section): string {
	return JSON.stringify([
		section.json,
		section.applications.map((a) => a.id),
		section.environments.map((e) => e.id)
	]);
}

const pairs = (section: Section) => section.applications.length * section.environments.length;

/**
 * The section test results of one editor page. They are here and not in the Tests tab, because only
 * the selected section is mounted while "Test all sections" runs and shows every section.
 */
export function createSectionTests() {
	const runs = $state<Record<string, Run>>({});
	const aborts = new Map<string, AbortController>();
	let lastNo = 0;
	let disposed = false;

	function start(section: Section, phase: Run['phase']): number {
		aborts.get(section.id)?.abort();
		aborts.delete(section.id);
		const no = ++lastNo;
		runs[section.id] = { no, key: keyOf(section), phase, done: 0, total: pairs(section), results: [] };
		return no;
	}

	/** Runs the tests of one section on a snapshot of it. A newer run of the section replaces this one. */
	async function run(section: Section): Promise<void> {
		if (disposed || pairs(section) === 0) return;
		const no = start(section, 'running');
		const abort = new AbortController();
		aborts.set(section.id, abort);
		const id = section.id;
		const isCurrent = () => !disposed && runs[id]?.no === no;
		const results = await runSectionTests($state.snapshot(section), {
			signal: abort.signal,
			onProgress: (done) => {
				if (isCurrent()) runs[id].done = done;
			}
		});
		if (!isCurrent()) return;
		runs[id].results = results;
		runs[id].phase = 'done';
	}

	/**
	 * Runs every active section, a few at a time. A waiting section is read again when its turn comes,
	 * so an edit made meanwhile is tested too.
	 */
	async function runAll(getSections: () => Section[]): Promise<void> {
		const queue = getSections()
			.filter((s) => !s.deleted && pairs(s) > 0)
			.map((s) => ({ id: s.id, no: start(s, 'queued') }));
		const workers = Array.from({ length: Math.min(CONCURRENCY, queue.length) }, async () => {
			for (let next = queue.shift(); next && !disposed; next = queue.shift()) {
				const { id, no } = next;
				if (runs[id]?.no !== no) continue;
				const section = getSections().find((s) => s.id === id);
				if (section && !section.deleted && pairs(section) > 0) await run(section);
				else delete runs[id];
			}
		});
		await Promise.all(workers);
	}

	function view(section: Section): SectionTestView {
		if (pairs(section) === 0) return { state: 'empty' };
		const current = runs[section.id];
		if (!current) return { state: 'not-run' };
		if (current.phase === 'queued') return { state: 'queued' };
		if (current.key !== keyOf(section)) return { state: 'stale' };
		if (current.phase === 'running')
			return { state: 'running', done: current.done, total: current.total };
		const failed = current.results.filter((r) => r.problems.length > 0).length;
		return {
			state: failed > 0 ? 'failed' : 'passed',
			failed,
			total: current.results.length,
			results: current.results
		};
	}

	return {
		run,
		runAll,
		view,
		get busy(): boolean {
			return Object.values(runs).some((r) => r.phase !== 'done');
		},
		dispose(): void {
			disposed = true;
			for (const abort of aborts.values()) abort.abort();
		}
	};
}

export type SectionTests = ReturnType<typeof createSectionTests>;
