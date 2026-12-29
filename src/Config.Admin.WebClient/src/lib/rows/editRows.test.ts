import { describe, expect, it } from 'vitest';
import { rowProblem, rowState, stateText, writeOrder, type EditRow } from './editRows';
import { createRowTable } from './rowTable.svelte';

const row = (id: string, name: string, more: Partial<EditRow> = {}): EditRow => ({
	id,
	name,
	isDeleted: false,
	...more
});

describe('rowState', () => {
	it('names the state of a row', () => {
		expect(rowState(row('1', ''), undefined)).toBe('new');
		expect(rowState(row('1', 'A'), { name: 'A' })).toBe('same');
		expect(rowState(row('1', 'B'), { name: 'A' })).toBe('changed');
		expect(rowState(row('1', 'A', { isDeleted: true }), { name: 'A' })).toBe('deleted');
		expect(rowState(row('1', 'A', { key: 'k2' }), { name: 'A', key: 'k1' })).toBe('changed');
	});

	it('a space at the end alone is no change, but a stored one can be corrected', () => {
		expect(rowState(row('1', 'A '), { name: 'A' })).toBe('same');
		expect(rowState(row('1', 'A '), { name: 'A ' })).toBe('same');
		expect(rowState(row('1', 'A'), { name: 'A ' })).toBe('changed');
	});
});

describe('rowProblem', () => {
	it('blocks an empty and a duplicate name, without regard to case and spaces', () => {
		const rows = [row('1', ' '), row('2', 'Test'), row('3', ' tEST ')];
		expect(rowProblem(rows[0], rows, undefined)).toBe('Enter a name');
		expect(rowProblem(rows[2], rows, { name: 'Old' })).toBe('This name already exists');
	});

	it('compares names as the server does', () => {
		const rows = [row('1', 'Caf\u00e9'), row('2', 'CAFE\u0301'), row('3', '\u200b')];
		expect(rowProblem(rows[1], rows, undefined)).toBe('This name already exists');
		expect(rowProblem(rows[2], rows, undefined)).toBe('Enter a name');
		const sigma = [row('1', 'Test\u03c3'), row('2', 'Test\u03c2')];
		expect(rowProblem(sigma[1], sigma, undefined)).toBe('This name already exists');
	});

	it('an old duplicate and an old empty name do not block', () => {
		const rows = [row('1', 'Test'), row('2', 'Test'), row('3', '')];
		expect(rows.map((r) => rowProblem(r, rows, { name: r.name }))).toEqual(['', '', '']);
	});

	it('the name of a deleted row is free, and a deleted row has no problem', () => {
		const rows = [row('1', 'Test', { isDeleted: true }), row('2', 'Test')];
		expect(rowProblem(rows[1], rows, undefined)).toBe('');
		expect(rowProblem(rows[0], rows, { name: 'Test' })).toBe('');
	});

	it('a row can change only the case of its own name', () => {
		const rows = [row('1', 'TEST')];
		expect(rowProblem(rows[0], rows, { name: 'Test' })).toBe('');
	});

	it('blocks an empty key that is new or changed', () => {
		const rows = [row('1', 'a', { key: '' })];
		expect(rowProblem(rows[0], rows, undefined)).toBe('Enter a key or generate one');
		expect(rowProblem(rows[0], rows, { name: 'a', key: 'k' })).toBe('Enter a key or generate one');
		expect(rowProblem(rows[0], rows, { name: 'a', key: '' })).toBe('');
		expect(rowProblem(rows[0], rows, { name: 'old', key: '' })).toBe('Enter a key or generate one');
	});
});

describe('writeOrder', () => {
	const saved = new Map([
		['1', { name: 'A' }],
		['2', { name: 'B' }]
	]);
	const ids = (rows: EditRow[]) => writeOrder(rows, (id) => saved.get(id))?.map((r) => r.id);

	it('a row that gives up a name goes before the row that takes it', () => {
		expect(ids([row('new', 'a '), row('1', 'B'), row('2', 'C')])).toEqual(['2', '1', 'new']);
		expect(ids([row('1', 'B'), row('2', 'C')])).toEqual(['2', '1']);
		expect(ids([row('1', 'a')])).toEqual(['1']);
	});

	it('rows that swap their names have no order', () => {
		expect(ids([row('1', 'B'), row('2', 'A')])).toBeUndefined();
	});
});

it('stateText names every change', () => {
	expect(stateText(row('1', 'B', { key: 'k2' }), { name: 'A', key: 'k1' })).toBe(
		'Renamed from A. Key changed'
	);
	expect(stateText(row('1', 'A'), { name: 'A' })).toBe('');
});

describe('createRowTable', () => {
	function table() {
		const t = createRowTable<EditRow>();
		t.setSaved([row('b', 'B'), row('a', 'A')]);
		return t;
	}
	const names = (t: ReturnType<typeof table>) => t.rows.map((r) => r.name);

	it('sorts at load, and puts new rows at the top, the newest first', () => {
		const t = table();
		expect(names(t)).toEqual(['A', 'B']);
		t.add(row('z', 'Z'));
		t.add(row('y', ''));
		expect(names(t)).toEqual(['', 'Z', 'A', 'B']);
		expect(t.status).toEqual({ status: '2 unsaved changes. Enter a name', tone: 'bad' });
		expect(t.canSave).toBe(false);
	});

	it('delete marks a stored row and removes a new one', () => {
		const t = table();
		t.add(row('z', 'Z'));
		t.toggleDelete(t.rows[0]);
		expect(t.dirty).toBe(false);
		t.toggleDelete(t.rows[0]);
		expect(t.changed.map((r) => r.id)).toEqual(['a']);
		t.toggleDelete(t.rows[0]);
		expect(t.dirty).toBe(false);
	});

	it('after a written row only the rest is unsaved', () => {
		const t = table();
		t.rows[0].name = 'A2 ';
		t.rows[1].isDeleted = true;
		t.add(row('z', 'Z'));
		t.markWritten('b');
		t.markWritten('a');
		expect(names(t)).toEqual(['Z', 'A2']);
		expect(t.savedRow('a')?.name).toBe('A2');
		expect(t.changed.map((r) => r.id)).toEqual(['z']);
	});

	it('discard goes back to what is stored, also after a half-way save', () => {
		const t = table();
		t.rows[0].name = 'X';
		t.markWritten('a');
		t.rows[0].name = 'Y';
		t.rows[1].isDeleted = true;
		t.discard();
		expect(names(t)).toEqual(['B', 'X']);
		expect(t.dirty).toBe(false);
	});
});
