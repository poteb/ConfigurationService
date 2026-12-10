/**
 * Pure helpers for the header history panel and the Revert dialog: diff lines, grouping,
 * pair and author labels, and the status texts of a preview result (field names as the
 * Admin API `PreviewResult`).
 */
import type { ApiError } from '#lib/api/client.js';

export type DiffEntry = {
	path?: string | null;
	op?: string | null;
	before?: unknown;
	after?: unknown;
};

export type Pair = { application?: string | null; environment?: string | null };

export type Change = {
	configuration?: string | null;
	encrypted?: boolean;
	pairs?: Pair[] | null;
	diff?: DiffEntry[] | null;
	newProblems?: string[] | null;
};

export type Preview = {
	changeId?: string | null;
	canApply?: boolean;
	refusals?: string[] | null;
	affectedEnvironments?: string[] | null;
	storedOnly?: boolean;
	changes?: Change[] | null;
	truncated?: boolean;
	omittedChanges?: number;
};

export const CONFLICT_MESSAGE =
	'This configuration was changed since you opened it; reload and try again';
export const ENCRYPTED_NOTE = 'Encrypted: the content is not shown.';

/** A JSON value as one line; `undefined` (no value) as an empty string. */
export function formatValue(value: unknown): string {
	if (value === undefined) return '';
	return JSON.stringify(value);
}

/** `changed $.A: 30 → 60`, `added $.B: "x"`, `removed $.C: true`. */
export function formatDiffEntry(entry: DiffEntry): string {
	const op = entry.op ?? 'changed';
	const path = entry.path ?? '$';
	if (op === 'changed')
		return `changed ${path}: ${formatValue(entry.before)} → ${formatValue(entry.after)}`;
	const value = op === 'removed' ? entry.before : entry.after;
	return value === undefined ? `${op} ${path}` : `${op} ${path}: ${formatValue(value)}`;
}

/** `App × Env`. */
export function pairLabel(pair: Pair): string {
	return `${pair.application ?? ''} × ${pair.environment ?? ''}`;
}

/** The server's display form (`jdoe` or `jdoe (token: laptop)`); `unknown` when there is no author. */
export function authorLabel(updatedBy: string | null | undefined): string {
	const label = updatedBy?.trim();
	return label ? label : 'unknown';
}

export type ChangeGroupEntry = {
	encrypted: boolean;
	pairs: string[];
	diffLines: string[];
	newProblems: string[];
};

export type ChangeGroup = { configuration: string; entries: ChangeGroupEntry[] };

/** The changes per configuration, in the order the API sent them. */
export function groupChanges(changes: Change[] | null | undefined): ChangeGroup[] {
	const groups: ChangeGroup[] = [];
	const byName = new Map<string, ChangeGroup>();
	for (const change of changes ?? []) {
		const name = change.configuration ?? '';
		let group = byName.get(name);
		if (!group) {
			group = { configuration: name, entries: [] };
			byName.set(name, group);
			groups.push(group);
		}
		group.entries.push({
			encrypted: change.encrypted === true,
			pairs: (change.pairs ?? []).map(pairLabel),
			diffLines: change.encrypted ? [] : (change.diff ?? []).map(formatDiffEntry),
			newProblems: change.newProblems ?? []
		});
	}
	return groups;
}

export type StatusLine = { kind: 'error' | 'warning' | 'info'; text: string };

/** Refusals first, then the truncation and stored-only notes. */
export function previewStatus(preview: Preview): StatusLine[] {
	const lines: StatusLine[] = (preview.refusals ?? []).map((text) => ({ kind: 'error', text }));
	if (preview.truncated) {
		const omitted = preview.omittedChanges ?? 0;
		lines.push({
			kind: 'warning',
			text: `${omitted} more ${omitted === 1 ? 'entry' : 'entries'} not shown`
		});
	}
	if (preview.storedOnly)
		lines.push({
			kind: 'info',
			text: 'This revert changes the stored configuration but no resolved output.'
		});
	else if (
		preview.canApply &&
		(preview.changes ?? []).length === 0 &&
		!preview.truncated
	)
		lines.push({ kind: 'info', text: 'No resolved output changes.' });
	return lines;
}

/**
 * The preview result of a refused preview (409 version conflict, 404 not found): the API sends
 * the preview body with the error status.
 */
export function previewFromError(error: ApiError): Preview | null {
	const body = error.body;
	if (body && typeof body === 'object' && 'canApply' in body) return body as Preview;
	return null;
}

/** The message for a failed preview or apply: a fixed text on 409, else the refusals or the error. */
export function revertErrorMessage(error: ApiError): string {
	if (error.status === 409) return CONFLICT_MESSAGE;
	if (error.errors && error.errors.length > 0) return error.errors.join('\n');
	return error.message;
}
