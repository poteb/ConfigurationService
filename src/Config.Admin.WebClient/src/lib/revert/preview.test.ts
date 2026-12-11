import { describe, expect, it } from 'vitest';
import {
	CONFLICT_MESSAGE,
	authorLabel,
	formatDiffEntry,
	formatValue,
	groupChanges,
	pairLabel,
	previewFromError,
	previewStatus,
	revertErrorMessage
} from './preview';

describe('formatValue', () => {
	it('writes JSON values on one line', () => {
		expect(formatValue(30)).toBe('30');
		expect(formatValue('x')).toBe('"x"');
		expect(formatValue(null)).toBe('null');
		expect(formatValue({ a: [1, 2] })).toBe('{"a":[1,2]}');
	});

	it('writes no value as an empty string', () => {
		expect(formatValue(undefined)).toBe('');
	});
});

describe('formatDiffEntry', () => {
	it('formats a changed entry with before and after', () => {
		expect(formatDiffEntry({ path: '$.A', op: 'changed', before: 30, after: 60 })).toBe(
			'changed $.A: 30 → 60'
		);
	});

	it('formats an added entry with its new value', () => {
		expect(formatDiffEntry({ path: '$.B', op: 'added', after: 'x' })).toBe('added $.B: "x"');
	});

	it('formats a removed entry with its old value', () => {
		expect(formatDiffEntry({ path: '$.C', op: 'removed', before: true })).toBe('removed $.C: true');
	});

	it('formats an entry without a value as the op and the path', () => {
		expect(formatDiffEntry({ path: '$', op: 'removed' })).toBe('removed $');
	});
});

describe('labels', () => {
	it('labels a pair as App × Env', () => {
		expect(pairLabel({ application: 'Billing', environment: 'test' })).toBe('Billing × test');
	});

	it('keeps the server display form of the author', () => {
		expect(authorLabel('jdoe')).toBe('jdoe');
		expect(authorLabel('jdoe (token: laptop)')).toBe('jdoe (token: laptop)');
	});

	it('shows unknown without an author', () => {
		expect(authorLabel(null)).toBe('unknown');
		expect(authorLabel(undefined)).toBe('unknown');
		expect(authorLabel('  ')).toBe('unknown');
		expect(authorLabel('unknown')).toBe('unknown');
	});
});

describe('groupChanges', () => {
	it('groups entries by configuration in the order of the API', () => {
		const groups = groupChanges([
			{
				configuration: 'Database',
				encrypted: false,
				pairs: [{ application: 'Billing', environment: 'test' }],
				diff: [{ path: '$.Timeout', op: 'changed', before: 30, after: 60 }],
				newProblems: []
			},
			{
				configuration: 'AppSettings',
				encrypted: false,
				pairs: [{ application: 'Billing', environment: 'prod' }],
				diff: [{ path: '$.Conn', op: 'added', after: 'db01' }],
				newProblems: ['Reference not found: Missing']
			},
			{
				configuration: 'Database',
				encrypted: false,
				pairs: [
					{ application: 'Shop', environment: 'test' },
					{ application: 'Shop', environment: 'prod' }
				],
				diff: [{ path: '$', op: 'removed', before: { Timeout: 30 } }],
				newProblems: []
			}
		]);

		expect(groups.map((g) => g.configuration)).toEqual(['Database', 'AppSettings']);
		expect(groups[0].entries).toEqual([
			{
				encrypted: false,
				pairs: ['Billing × test'],
				diffLines: ['changed $.Timeout: 30 → 60'],
				newProblems: []
			},
			{
				encrypted: false,
				pairs: ['Shop × test', 'Shop × prod'],
				diffLines: ['removed $: {"Timeout":30}'],
				newProblems: []
			}
		]);
		expect(groups[1].entries[0].newProblems).toEqual(['Reference not found: Missing']);
	});

	it('shows no diff lines for an encrypted entry', () => {
		const groups = groupChanges([
			{
				configuration: 'Secrets',
				encrypted: true,
				pairs: [{ application: 'A', environment: 'E' }],
				diff: [{ path: '$.X', op: 'changed', before: 1, after: 2 }],
				newProblems: []
			}
		]);
		expect(groups[0].entries[0]).toEqual({
			encrypted: true,
			pairs: ['A × E'],
			diffLines: [],
			newProblems: []
		});
	});

	it('handles a missing list', () => {
		expect(groupChanges(null)).toEqual([]);
		expect(groupChanges(undefined)).toEqual([]);
	});
});

describe('previewStatus', () => {
	it('lists the refusals as errors', () => {
		expect(
			previewStatus({ canApply: false, refusals: ['history entry not found for this configuration'] })
		).toEqual([{ kind: 'error', text: 'history entry not found for this configuration' }]);
	});

	it('says how many entries are not shown when truncated', () => {
		expect(previewStatus({ canApply: true, truncated: true, omittedChanges: 3, changes: [] })).toEqual([
			{ kind: 'warning', text: '3 more entries not shown' }
		]);
		expect(previewStatus({ canApply: true, truncated: true, omittedChanges: 1, changes: [] })).toEqual([
			{ kind: 'warning', text: '1 more entry not shown' }
		]);
	});

	it('explains a stored-only change', () => {
		expect(previewStatus({ canApply: true, storedOnly: true, changes: [] })).toEqual([
			{ kind: 'info', text: 'This revert changes the stored configuration but no resolved output.' }
		]);
	});

	it('says when an applicable preview has no changes', () => {
		expect(previewStatus({ canApply: true, storedOnly: false, changes: [] })).toEqual([
			{ kind: 'info', text: 'No resolved output changes.' }
		]);
	});

	it('has no status lines for an applicable preview with changes', () => {
		expect(
			previewStatus({
				canApply: true,
				refusals: [],
				changes: [{ configuration: 'Database', pairs: [], diff: [], newProblems: [] }]
			})
		).toEqual([]);
	});
});

describe('errors', () => {
	it('reads the preview result from a refused preview', () => {
		const body = { canApply: false, refusals: ['version conflict'] };
		expect(previewFromError({ kind: 'http', status: 409, message: 'x', body })).toEqual(body);
		expect(previewFromError({ kind: 'http', status: 500, message: 'x', body: { title: 'oops' } })).toBeNull();
		expect(previewFromError({ kind: 'network', message: 'x' })).toBeNull();
	});

	it('shows the fixed conflict message on 409', () => {
		expect(
			revertErrorMessage({ kind: 'http', status: 409, message: 'version conflict', errors: ['version conflict'] })
		).toBe(CONFLICT_MESSAGE);
	});

	it('shows the refusals on other statuses', () => {
		expect(
			revertErrorMessage({
				kind: 'http',
				status: 422,
				message: 'a\nb',
				errors: ['new problem: Reference not found', 'second']
			})
		).toBe('new problem: Reference not found\nsecond');
		expect(revertErrorMessage({ kind: 'network', message: 'Could not reach the Admin API' })).toBe(
			'Could not reach the Admin API'
		);
	});
});
