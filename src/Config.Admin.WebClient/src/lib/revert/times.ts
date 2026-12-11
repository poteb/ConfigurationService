/**
 * The times of a header history entry for the history panel and the Revert dialog. Kept out of
 * `preview.ts` (which the e2e tests load in Node) because it imports `formatUtc` at run time.
 */
import { formatUtc } from '#lib/tokens/tokens.js';

/** The times of a history entry: when its state was saved and when the next save replaced it. */
export type EntryTimes = { savedUtc?: string | null; replacedUtc?: string };

/**
 * The Time cell of a history entry: when its state was saved, so the time, the author and the
 * change note of the row describe one save. A state saved before saves recorded the author has
 * no known save time: `before <replaced time>`.
 */
export function savedLabel(entry: EntryTimes): string {
	if (entry.savedUtc) return formatUtc(entry.savedUtc);
	return entry.replacedUtc ? `before ${formatUtc(entry.replacedUtc)}` : '—';
}

/** "the version saved <savedPhrase>" in the Revert dialog: `at <saved time>` or `before <replaced time>`. */
export function savedPhrase(entry: EntryTimes): string {
	if (entry.savedUtc) return `at ${formatUtc(entry.savedUtc)}`;
	return entry.replacedUtc ? `before ${formatUtc(entry.replacedUtc)}` : '';
}
