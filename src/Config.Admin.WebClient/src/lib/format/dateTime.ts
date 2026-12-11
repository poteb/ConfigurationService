/**
 * The one date-time formatter of the Admin WebClient. Every shown date goes through here:
 * browser locale (`navigator.languages`), local time zone, short date + time with seconds.
 */

const OPTIONS: Intl.DateTimeFormatOptions = { dateStyle: 'short', timeStyle: 'medium' };

const DATE_PARTS = new Set<string>(['year', 'month', 'day', 'weekday', 'era', 'relatedYear', 'yearName']);
const TIME_PARTS = new Set<string>(['hour', 'minute', 'second', 'fractionalSecond', 'dayPeriod']);
/** Comma, Arabic comma, full-width comma, ideographic comma. */
const COMMA = /[,،，、]/;
const COMMAS = /[,،，、]/g;

const formatters = new Map<string, Intl.DateTimeFormat>();

/**
 * Parses a backend timestamp. The API serializes `DateTime` values that may lack a zone
 * designator; those are UTC, so a missing zone is read as UTC (not local time).
 * NaN when the value is invalid.
 */
export function parseUtc(iso: string): number {
	const hasZone = /([zZ]|[+-]\d{2}:?\d{2})$/.test(iso);
	return Date.parse(hasZone ? iso : `${iso}Z`);
}

function browserLocales(): readonly string[] | undefined {
	const languages = typeof navigator === 'undefined' ? undefined : navigator?.languages;
	return languages && languages.length > 0 ? languages : undefined;
}

/** The formatter for the locales and zone, cached per key. Defaults: runtime locale, local zone. */
export function dateTimeFormatter(locales?: readonly string[], timeZone?: string): Intl.DateTimeFormat {
	const key = `${locales?.join(',') ?? ''}|${timeZone ?? ''}`;
	let formatter = formatters.get(key);
	if (!formatter) {
		formatter = new Intl.DateTimeFormat(locales as string[] | undefined, {
			...OPTIONS,
			...(timeZone ? { timeZone } : {})
		});
		formatters.set(key, formatter);
	}
	return formatter;
}

/**
 * Formats an instant. The separator between the date part and the time part loses its comma
 * (`01.12.2026, 10.05.07` → `01.12.2026 10.05.07`); words in the separator stay (Bulgarian
 * `1.12.26 г., 10:05:07` → `1.12.26 г. 10:05:07`), and all other text is as `Intl` `format`
 * gives it. `formatToParts` only finds where the separator is: some engines put U+202F
 * before AM/PM in the parts but a plain space in `format`, so the parts are not joined.
 */
export function formatInstant(ms: number, locales?: readonly string[], timeZone?: string): string {
	const formatter = dateTimeFormatter(locales, timeZone);
	const parts = formatter.formatToParts(ms);
	const joined = parts.map((p) => p.value).join('');
	const formatted = formatter.format(ms);
	// Same length: offsets from the parts are valid in `format` (else use the parts' text).
	const text = formatted.length === joined.length ? formatted : joined;

	let lastDate = -1;
	parts.forEach((p, i) => {
		if (DATE_PARTS.has(p.type)) lastDate = i;
	});
	const firstTime = parts.findIndex((p) => TIME_PARTS.has(p.type));
	if (lastDate < 0 || firstTime <= lastDate) return text;

	const between = parts.slice(lastDate + 1, firstTime);
	if (!between.every((p) => p.type === 'literal')) return text;
	const separator = between.map((p) => p.value).join('');
	if (!COMMA.test(separator)) return text;

	const dateEnd = parts.slice(0, lastDate + 1).reduce((n, p) => n + p.value.length, 0);
	const timeStart = dateEnd + separator.length;
	// Remove only the comma; keep any word, and join with single spaces.
	const withoutComma = separator.replace(COMMAS, '').replace(/\s+/g, ' ');
	const newSeparator = withoutComma.trim() ? withoutComma : ' ';
	return `${text.slice(0, dateEnd)}${newSeparator}${text.slice(timeStart)}`;
}

/**
 * Formats a backend timestamp in the browser locale and the local time zone.
 * A missing value gives `empty`; an invalid value is given back unchanged.
 */
export function formatDateTime(iso: string | null | undefined, empty = '—'): string {
	if (!iso) return empty;
	const ms = parseUtc(iso);
	return Number.isNaN(ms) ? iso : formatInstant(ms, browserLocales());
}

/** The full UTC ISO value (tooltip and `datetime`); empty for a missing or invalid value. */
export function utcIso(iso: string | null | undefined): string {
	if (!iso) return '';
	const ms = parseUtc(iso);
	return Number.isNaN(ms) ? '' : new Date(ms).toISOString();
}
