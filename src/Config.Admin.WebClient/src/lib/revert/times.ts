/**
 * The times of a header history entry for the history panel and the Revert dialog. Kept out of
 * `preview.ts` (which the e2e tests load in Node) because it imports the date formatter at run
 * time. Every date goes through the shared formatter (`#lib/format/dateTime.js`).
 */
import { formatDateTime, utcIso } from '#lib/format/dateTime.js';

/** The times of a history entry: when its state was saved and when the next save replaced it. */
export type EntryTimes = { savedUtc?: string | null; replacedUtc?: string };

/**
 * "the version saved <savedPhrase>" in the Revert toast: `at <saved time>`, or, for a state saved
 * before saves recorded the author (no known save time), `before <replaced time>`. The Time cell
 * and the Revert dialog show the same times with `DateTime`.
 */
export function savedPhrase(entry: EntryTimes): string {
	if (entry.savedUtc) return `at ${formatDateTime(entry.savedUtc)}`;
	return entry.replacedUtc ? `before ${formatDateTime(entry.replacedUtc)}` : '';
}

/** The tooltip note of the Time cell: `Replaced at <time> (<UTC ISO>)`; '' without a replaced time. */
export function replacedNote(entry: EntryTimes): string {
	const iso = utcIso(entry.replacedUtc);
	return iso ? `Replaced at ${formatDateTime(entry.replacedUtc)} (${iso})` : '';
}
