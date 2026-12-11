/** Pure helpers for the Access tokens page. */

export const TOKEN_NAME_MAX_LENGTH = 50;
export const DEFAULT_EXPIRY_DAYS = 30;
export const MAX_EXPIRY_DAYS = 90;

/**
 * Parses a backend timestamp. The API serializes `DateTime` values that may lack a zone
 * designator; those are UTC, so a missing zone is read as UTC (not local time).
 */
export function parseUtc(iso: string): number {
	const hasZone = /([zZ]|[+-]\d{2}:?\d{2})$/.test(iso);
	return Date.parse(hasZone ? iso : `${iso}Z`);
}

/** True when the token expiry is at or before `now`. An unparseable date counts as expired. */
export function isExpired(expiresUtc: string, now: Date = new Date()): boolean {
	const expires = parseUtc(expiresUtc);
	return Number.isNaN(expires) || expires <= now.getTime();
}

/** Formats a timestamp for display. */
export function formatUtc(iso: string): string {
	const ms = parseUtc(iso);
	return Number.isNaN(ms) ? iso : new Date(ms).toLocaleString();
}

/** "never" when the token has not been used. */
export function lastUsedLabel(lastUsedUtc: string | null | undefined): string {
	return lastUsedUtc ? formatUtc(lastUsedUtc) : 'never';
}

/** The README section on connecting an AI agent (the repository's README on GitHub). */
export const README_CONNECT_AGENT_URL =
	'https://github.com/poteb/ConfigurationService#connect-an-ai-agent';

/** The `claude mcp add` hint. Always a placeholder for the token, never the real value. */
export function claudeMcpAddCommand(apiBaseUrl: string): string {
	const base = apiBaseUrl.replace(/\/+$/, '');
	return `claude mcp add --transport http configservice ${base}/mcp --header "Authorization: Bearer <your token>"`;
}

/** Mirrors the backend TokenNameRules: trimmed, 1–50, ASCII letters, digits and `. - _`. */
export function validateTokenName(raw: string): string | null {
	const name = raw.trim();
	if (name.length === 0) return 'Token name is required.';
	if (name.length > TOKEN_NAME_MAX_LENGTH)
		return `Token name must be at most ${TOKEN_NAME_MAX_LENGTH} characters.`;
	if (!/^[A-Za-z0-9._-]+$/.test(name))
		return 'Token name may only contain letters, digits, and . - _';
	return null;
}

/** Expiry in whole days, 1–90. */
export function validateExpiryDays(days: number): string | null {
	if (!Number.isInteger(days) || days < 1 || days > MAX_EXPIRY_DAYS)
		return `Expiry must be a whole number of days from 1 to ${MAX_EXPIRY_DAYS}.`;
	return null;
}
