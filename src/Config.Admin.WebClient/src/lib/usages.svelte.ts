import { getDependencyGraph } from '#lib/api/adminApi.js';

export type Usage = { id: string; name: string };

/**
 * The configurations that use each application or environment, for a full page with one request.
 * The graph has no edges from secrets to them, so a row without usages can still be in use.
 */
export function createUsages() {
	let state = $state<'loading' | 'ready' | 'failed'>('loading');
	let byTarget = $state.raw(new Map<string, Usage[]>());
	// The answer of an older request is dropped.
	let request = 0;

	return {
		get state() {
			return state;
		},
		of: (id: string): Usage[] => byTarget.get(id) ?? [],
		async load(): Promise<void> {
			const mine = ++request;
			state = 'loading';
			const result = await getDependencyGraph();
			if (mine !== request) return;
			if (!result.ok) {
				// No old counts next to "Not available".
				byTarget = new Map();
				state = 'failed';
				return;
			}
			const next = new Map<string, Map<string, Usage>>();
			for (const { fromId, fromName, toId } of result.value.edges ?? []) {
				if (!fromId || !toId) continue;
				const users = next.get(toId) ?? new Map<string, Usage>();
				next.set(toId, users.set(fromId, { id: fromId, name: fromName ?? '' }));
			}
			byTarget = new Map(
				[...next].map(([id, users]) => [
					id,
					[...users.values()].toSorted((a, b) => a.name.localeCompare(b.name))
				])
			);
			state = 'ready';
		}
	};
}
