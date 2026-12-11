import { afterEach, describe, expect, it, vi } from 'vitest';
import { dateTimeFormatter, formatDateTime, formatInstant, parseUtc, utcIso } from './dateTime';

const CPH = 'Europe/Copenhagen';
const DA_PATTERN = /^\d{2}\.\d{2}\.\d{4} \d{2}\.\d{2}\.\d{2}$/;
const winter = Date.parse('2026-12-01T09:05:07Z');
const summer = Date.parse('2026-06-15T21:30:00Z');

afterEach(() => vi.unstubAllGlobals());

describe('parseUtc', () => {
	it('reads Z and offset designators', () => {
		expect(parseUtc('2026-12-01T09:05:07Z')).toBe(winter);
		expect(parseUtc('2026-12-01T10:05:07+01:00')).toBe(winter);
		expect(parseUtc('2026-12-01T10:05:07+0100')).toBe(winter);
	});

	it('reads a value with no zone designator as UTC (backend DateTime)', () => {
		expect(parseUtc('2026-12-01T09:05:07')).toBe(winter);
		expect(parseUtc('2026-12-01T09:05:07.123')).toBe(winter + 123);
	});

	it('is NaN for an invalid value', () => {
		expect(parseUtc('not a date')).toBeNaN();
		expect(parseUtc('')).toBeNaN();
	});
});

describe('formatInstant', () => {
	it('formats da-DK as dd.mm.yyyy hh.mm.ss in the given zone', () => {
		expect(formatInstant(winter, ['da-DK'], CPH)).toBe('01.12.2026 10.05.07');
		// Summer time (UTC+2).
		expect(formatInstant(summer, ['da-DK'], CPH)).toBe('15.06.2026 23.30.00');
	});

	it('formats en-US as M/D/YY h:mm:ss AM/PM with no comma', () => {
		// \s: some ICU versions put U+202F before AM/PM.
		expect(formatInstant(winter, ['en-US'], CPH)).toMatch(/^12\/1\/26 10:05:07\sAM$/);
		expect(formatInstant(summer, ['en-US'], CPH)).toMatch(/^6\/15\/26 11:30:00\sPM$/);
	});

	it('removes only the comma separator between the date and the time', () => {
		for (const locale of ['da-DK', 'en-US', 'en-GB', 'de-DE', 'ar']) {
			const intl = new Intl.DateTimeFormat([locale], {
				dateStyle: 'short',
				timeStyle: 'medium',
				timeZone: CPH
			}).format(winter);
			const ours = formatInstant(winter, [locale], CPH);
			expect(intl, locale).toMatch(/[,،]/);
			expect(ours, locale).not.toMatch(/[,،]/);
			// Only the separator changed: the text is the Intl text with the separator as one space.
			expect(ours, locale).toBe(intl.replace(/[,،] /, ' '));
		}
	});

	it('keeps the words of a separator and removes only its comma', () => {
		// The ICU text differs between versions (Node 22: bg `1.12.26 г., 10:05:07`, mk
		// `1.12.26, во 10:05:07`), so compare with the Intl text of this runtime: only the comma
		// and white space may change.
		const squash = (s: string) => s.replace(/[,،]/g, '').replace(/\s+/g, '');
		for (const locale of ['bg', 'mk']) {
			const intl = new Intl.DateTimeFormat([locale], {
				dateStyle: 'short',
				timeStyle: 'medium',
				timeZone: CPH
			}).format(winter);
			const ours = formatInstant(winter, [locale], CPH);
			expect(ours, locale).not.toMatch(/,/);
			expect(ours, locale).not.toMatch(/\s{2}/);
			expect(squash(ours), locale).toBe(squash(intl));
		}
	});

	it('keeps the Intl text for a locale whose separator has no comma', () => {
		for (const locale of ['sv-SE', 'ja-JP', 'fr-FR', 'ko-KR']) {
			const intl = new Intl.DateTimeFormat([locale], {
				dateStyle: 'short',
				timeStyle: 'medium',
				timeZone: CPH
			}).format(winter);
			expect(formatInstant(winter, [locale], CPH), locale).toBe(intl);
		}
	});
});

describe('dateTimeFormatter', () => {
	it('returns the same instance for the same locales and zone', () => {
		expect(dateTimeFormatter(['da-DK'], CPH)).toBe(dateTimeFormatter(['da-DK'], CPH));
		expect(dateTimeFormatter(['da-DK'], CPH)).not.toBe(dateTimeFormatter(['en-US'], CPH));
	});

	it('uses the short date and medium time style', () => {
		const options = dateTimeFormatter(['da-DK'], CPH).resolvedOptions();
		expect(options.dateStyle).toBe('short');
		expect(options.timeStyle).toBe('medium');
	});
});

describe('formatDateTime', () => {
	it('gives the empty text for a missing value', () => {
		expect(formatDateTime(null)).toBe('—');
		expect(formatDateTime(undefined)).toBe('—');
		expect(formatDateTime('')).toBe('—');
		expect(formatDateTime(null, 'never')).toBe('never');
	});

	it('gives an invalid value back unchanged', () => {
		expect(formatDateTime('not a date')).toBe('not a date');
	});

	it('reads a value with no zone designator as UTC', () => {
		expect(formatDateTime('2026-12-01T09:05:07')).toBe(formatDateTime('2026-12-01T09:05:07Z'));
	});

	it('follows navigator.languages in the local zone', () => {
		vi.stubGlobal('navigator', { languages: ['da-DK'] });
		const text = formatDateTime('2026-12-01T09:05:07Z');
		expect(text).toBe(formatInstant(winter, ['da-DK']));
		expect(text).toMatch(DA_PATTERN);
	});

	it('uses the runtime default when navigator.languages is empty or missing', () => {
		vi.stubGlobal('navigator', { languages: [] });
		expect(formatDateTime('2026-12-01T09:05:07Z')).toBe(formatInstant(winter));
		vi.stubGlobal('navigator', undefined);
		expect(formatDateTime('2026-12-01T09:05:07Z')).toBe(formatInstant(winter));
	});
});

describe('utcIso', () => {
	it('gives the full UTC ISO value', () => {
		expect(utcIso('2026-12-01T09:05:07')).toBe('2026-12-01T09:05:07.000Z');
		expect(utcIso('2026-12-01T10:05:07+01:00')).toBe('2026-12-01T09:05:07.000Z');
	});

	it('is empty for a missing or invalid value', () => {
		expect(utcIso(null)).toBe('');
		expect(utcIso(undefined)).toBe('');
		expect(utcIso('')).toBe('');
		expect(utcIso('not a date')).toBe('');
	});
});
