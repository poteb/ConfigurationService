import { describe, expect, it } from 'vitest';
import {
	claudeMcpAddCommand,
	isExpired,
	lastUsedLabel,
	validateExpiryDays,
	validateTokenName
} from './tokens';

describe('isExpired', () => {
	const now = new Date('2026-12-09T12:00:00Z');

	it('is false for a future expiry', () => {
		expect(isExpired('2026-12-10T00:00:00Z', now)).toBe(false);
	});

	it('is true for a past expiry and at the exact instant', () => {
		expect(isExpired('2026-12-01T00:00:00Z', now)).toBe(true);
		expect(isExpired('2026-12-09T12:00:00Z', now)).toBe(true);
	});

	it('treats a date without a zone as UTC (backend DateTime)', () => {
		expect(isExpired('2026-12-09T11:59:00', now)).toBe(true);
		expect(isExpired('2026-12-09T12:01:00', now)).toBe(false);
	});

	it('treats an unparseable date as expired', () => {
		expect(isExpired('not a date', now)).toBe(true);
	});
});

describe('lastUsedLabel', () => {
	it('is "never" when null or missing', () => {
		expect(lastUsedLabel(null)).toBe('never');
		expect(lastUsedLabel(undefined)).toBe('never');
	});

	it('formats a timestamp', () => {
		expect(lastUsedLabel('2026-12-01T10:00:00Z')).toBe(
			new Date('2026-12-01T10:00:00Z').toLocaleString()
		);
	});
});

describe('claudeMcpAddCommand', () => {
	it('builds the command with the /mcp URL and a placeholder token', () => {
		expect(claudeMcpAddCommand('https://admin.example')).toBe(
			'claude mcp add --transport http configservice https://admin.example/mcp --header "Authorization: Bearer <your token>"'
		);
	});

	it('does not double the slash when the base ends with one', () => {
		expect(claudeMcpAddCommand('http://localhost:34246/')).toContain(
			' http://localhost:34246/mcp '
		);
	});
});

describe('validateTokenName', () => {
	it('accepts letters, digits and . - _ up to 50 characters', () => {
		expect(validateTokenName('laptop-1.work_A')).toBeNull();
		expect(validateTokenName('a'.repeat(50))).toBeNull();
	});

	it('trims before checking', () => {
		expect(validateTokenName('  laptop  ')).toBeNull();
	});

	it('rejects empty, too long and other characters', () => {
		expect(validateTokenName('   ')).toBe('Token name is required.');
		expect(validateTokenName('a'.repeat(51))).toBe('Token name must be at most 50 characters.');
		expect(validateTokenName('my laptop')).toBe(
			'Token name may only contain letters, digits, and . - _'
		);
		expect(validateTokenName('æble')).not.toBeNull();
	});
});

describe('validateExpiryDays', () => {
	it('accepts whole numbers 1–90', () => {
		expect(validateExpiryDays(1)).toBeNull();
		expect(validateExpiryDays(90)).toBeNull();
	});

	it('rejects values outside 1–90 and fractions', () => {
		expect(validateExpiryDays(0)).not.toBeNull();
		expect(validateExpiryDays(91)).not.toBeNull();
		expect(validateExpiryDays(1.5)).not.toBeNull();
		expect(validateExpiryDays(Number.NaN)).not.toBeNull();
	});
});
