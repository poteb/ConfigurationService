import { describe, expect, it } from 'vitest';
import { formatUtc } from '#lib/tokens/tokens.js';
import { savedLabel, savedPhrase } from './times';

describe('saved time of a history entry', () => {
	it('is the time the state was saved', () => {
		const entry = { savedUtc: '2026-12-09T09:30:00Z', replacedUtc: '2026-12-09T10:00:00Z' };
		expect(savedLabel(entry)).toBe(formatUtc('2026-12-09T09:30:00Z'));
		expect(savedPhrase(entry)).toBe(`at ${formatUtc('2026-12-09T09:30:00Z')}`);
	});

	it('is before the replaced time when the save time is not known', () => {
		const entry = { savedUtc: null, replacedUtc: '2026-12-01T08:00:00' };
		expect(savedLabel(entry)).toBe(`before ${formatUtc('2026-12-01T08:00:00')}`);
		expect(savedPhrase(entry)).toBe(`before ${formatUtc('2026-12-01T08:00:00')}`);
	});

	it('has a dash (label) or nothing (phrase) without any time', () => {
		expect(savedLabel({})).toBe('—');
		expect(savedPhrase({})).toBe('');
	});
});
