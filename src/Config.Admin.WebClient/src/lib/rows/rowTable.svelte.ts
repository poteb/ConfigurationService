import { tick } from 'svelte';
import { plural, rowProblem, rowState, type EditRow } from './editRows';

/**
 * The rows of an edit table and what is stored of them. The rows are sorted only when they are
 * loaded or discarded, never while the user types; a new row goes to the top.
 */
export function createRowTable<R extends EditRow>() {
	let rows = $state<R[]>([]);
	let saved = $state.raw(new Map<string, R>());

	const byName = (list: R[]) => list.toSorted((a, b) => a.name.localeCompare(b.name));
	const copy = (list: Iterable<R>) => [...list].map((row) => ({ ...row }));

	const changed = $derived(rows.filter((row) => rowState(row, saved.get(row.id)) !== 'same'));
	const firstProblem = $derived(
		changed.map((row) => rowProblem(row, rows, saved.get(row.id))).find(Boolean) ?? ''
	);

	return {
		get rows() {
			return rows;
		},
		/** The new, changed and deleted rows. */
		get changed() {
			return changed;
		},
		get dirty() {
			return changed.length > 0;
		},
		get canSave() {
			return changed.length > 0 && firstProblem === '';
		},
		/** The status of the top bar. */
		get status(): { status: string; tone: 'warn' | 'bad' } {
			if (changed.length === 0) return { status: '', tone: 'warn' };
			const count = plural(changed.length, 'unsaved change');
			return firstProblem
				? { status: `${count}. ${firstProblem}`, tone: 'bad' }
				: { status: count, tone: 'warn' };
		},
		savedRow: (id: string): R | undefined => saved.get(id),
		problem: (row: R): string => rowProblem(row, rows, saved.get(row.id)),
		/** The list as it is stored now. */
		setSaved(list: R[]) {
			rows = byName(copy(list));
			saved = new Map(copy(list).map((row) => [row.id, row]));
		},
		discard() {
			rows = byName(copy(saved.values()));
		},
		add(row: R) {
			rows.unshift(row);
			void focusName(row.id);
		},
		/** Marks a stored row, or takes the mark away. A new row was never stored, so it just goes. */
		toggleDelete(row: R) {
			if (saved.has(row.id)) row.isDeleted = !row.isDeleted;
			else rows = rows.filter((r) => r.id !== row.id);
		},
		/**
		 * The stored key of a row as the server gave it, or undefined to take it off the page. No change for
		 * the user: the row and what is stored of it get the same key.
		 */
		setStoredKey(id: string, key: string | undefined, version?: string) {
			const row = rows.find((r) => r.id === id);
			const stored = saved.get(id);
			if (!row || !stored) return;
			row.key = key;
			saved = new Map(saved).set(id, { ...stored, key, version: version ?? stored.version });
		},
		/**
		 * After a successful write of this row, so that a save that stops half-way knows the rest. `stored`
		 * is what the server says it stored: an old name can have an outer space that must stay.
		 */
		markWritten(id: string, stored?: { name: string; version: string }) {
			const row = rows.find((r) => r.id === id);
			if (!row) return;
			const next = new Map(saved);
			if (row.isDeleted) {
				next.delete(id);
				rows = rows.filter((r) => r.id !== id);
			} else {
				if (stored) Object.assign(row, stored);
				else row.name = row.name.trim();
				if (row.key !== undefined) row.key = row.key.trim();
				next.set(id, $state.snapshot(row) as R);
			}
			saved = next;
		}
	};
}

export const nameFieldId = (rowId: string) => `name-${rowId}`;

/** To the top by hand: a row that the browser scrolls to can end up under the sticky top bar. */
async function focusName(rowId: string) {
	await tick();
	const field = document.getElementById(nameFieldId(rowId));
	field?.closest('[data-slot="table-container"]')?.scrollTo({ left: 0 });
	window.scrollTo({ top: 0 });
	field?.focus({ preventScroll: true });
}
