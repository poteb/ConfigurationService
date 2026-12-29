/** A row of a table that the user edits and then saves. Only API keys have a `key`. */
export type EditRow = { id: string; name: string; key?: string; isDeleted: boolean };
/** The row as it is stored. */
export type SavedRow = { name: string; key?: string };

export type RowState = 'new' | 'changed' | 'deleted' | 'same';

/** A space at the end alone is no change; a stored name that has one can still be corrected. */
const sameText = (now: string, saved: string) => now === saved || now.trim() === saved;

const isRenamed = (row: EditRow, saved: SavedRow | undefined) =>
	!saved || !sameText(row.name, saved.name);
const isKeyChanged = (row: EditRow, saved: SavedRow | undefined) =>
	row.key !== undefined && (saved?.key === undefined || !sameText(row.key, saved.key));

export function rowState(row: EditRow, saved: SavedRow | undefined): RowState {
	if (!saved) return 'new';
	if (row.isDeleted) return 'deleted';
	return isRenamed(row, saved) || isKeyChanged(row, saved) ? 'changed' : 'same';
}

/**
 * Why this row blocks a save, or an empty text. Only what the user changed can block: stored data
 * can hold an old duplicate, because the server does not check the names. It takes the first match
 * without regard to case (Parser.cs), so a duplicate can resolve to the wrong one.
 */
export function rowProblem(row: EditRow, rows: EditRow[], saved: SavedRow | undefined): string {
	if (row.isDeleted) return '';
	if (isRenamed(row, saved)) {
		const name = row.name.trim().toLowerCase();
		if (name === '') return 'Enter a name';
		if (rows.some((r) => r.id !== row.id && !r.isDeleted && r.name.trim().toLowerCase() === name))
			return 'This name already exists';
	}
	if (row.key?.trim() === '' && rowState(row, saved) !== 'same') return 'Enter a key or generate one';
	return '';
}

/**
 * The order to save new and renamed rows, one call at a time: a row that gives up a name goes before
 * the row that takes it. So a save that stops half-way never leaves two rows with one name. Null when
 * there is no such order, because rows swap their names.
 */
export function writeOrder<R extends EditRow>(
	rows: R[],
	savedRow: (id: string) => SavedRow | undefined
): R[] | null {
	const normal = (name: string | undefined) => name?.trim().toLowerCase();
	const ordered: R[] = [];
	let waiting = rows;
	while (waiting.length > 0) {
		const free = waiting.filter(
			(row) =>
				!waiting.some((r) => r.id !== row.id && normal(savedRow(r.id)?.name) === normal(row.name))
		);
		if (free.length === 0) return null;
		ordered.push(...free);
		waiting = waiting.filter((row) => !free.includes(row));
	}
	return ordered;
}

/** "New", "Renamed from X. Key changed", "Deleted on save"; empty when nothing changed. */
export function stateText(row: EditRow, saved: SavedRow | undefined): string {
	const state = rowState(row, saved);
	if (state === 'new') return 'New';
	if (state === 'deleted') return 'Deleted on save';
	if (state === 'same' || !saved) return '';
	return [
		isRenamed(row, saved) ? `Renamed from ${saved.name || '(no name)'}` : '',
		isKeyChanged(row, saved) ? 'Key changed' : ''
	]
		.filter(Boolean)
		.join('. ');
}

export const plural = (count: number, one: string, many = `${one}s`) =>
	`${count} ${count === 1 ? one : many}`;
