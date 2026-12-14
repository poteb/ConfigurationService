import { describe, expect, it } from 'vitest';
import { formatDateTime } from '#lib/format/dateTime.js';
import { replacedNote, savedPhrase } from './times';

describe('saved time of a history entry', () => {
	it('is the time the state was saved', () => {
		const entry = { savedUtc: '2026-12-09T09:30:00Z', replacedUtc: '2026-12-09T10:00:00Z' };
		expect(savedPhrase(entry)).toBe(`at ${formatDateTime('2026-12-09T09:30:00Z')}`);
	});

	it('is before the replaced time when the save time is not known', () => {
		const entry = { savedUtc: null, replacedUtc: '2026-12-01T08:00:00' };
		expect(savedPhrase(entry)).toBe(`before ${formatDateTime('2026-12-01T08:00:00')}`);
	});

	it('is empty without any time', () => {
		expect(savedPhrase({})).toBe('');
	});
});

describe('replacedNote', () => {
	it('gives the replaced time in the shared format and as UTC ISO (no zone = UTC)', () => {
		expect(replacedNote({ replacedUtc: '2026-12-09T10:00:00' })).toBe(
			`Replaced at ${formatDateTime('2026-12-09T10:00:00Z')} (2026-12-09T10:00:00.000Z)`
		);
	});

	it('is empty without a valid replaced time', () => {
		expect(replacedNote({})).toBe('');
		expect(replacedNote({ replacedUtc: 'not a date' })).toBe('');
	});
});
