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
	if (isKeyChanged(row, saved) && row.key?.trim() === '') return 'Enter a key or generate one';
	return '';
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
