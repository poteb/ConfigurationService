import { describe, expect, it } from 'vitest';
import { createRowTable } from './rowTable.svelte';

type Row = { id: string; name: string; key?: string; version?: string; isDeleted: boolean };

describe('setStoredKey', () => {
	const load = () => {
		const table = createRowTable<Row>();
		table.setSaved([
			{ id: '1', name: 'a', version: 'v1', isDeleted: false },
			{ id: '2', name: 'b', version: 'v1', isDeleted: false }
		]);
		return table;
	};

	it('shows and hides a key; that is no change', () => {
		const table = load();
		table.setStoredKey('1', 'csk_a', 'v2');
		expect(table.rows[0].key).toBe('csk_a');
		expect(table.savedRow('1')).toMatchObject({ key: 'csk_a', version: 'v2' });
		expect(table.dirty).toBe(false);
		table.setStoredKey('1', undefined);
		expect(table.rows[0].key).toBeUndefined();
		expect(table.savedRow('1')).toMatchObject({ key: undefined, version: 'v2' });
		expect(table.dirty).toBe(false);
		expect(table.savedRow('2')?.version).toBe('v1');
	});

	it('keeps an unsaved rename, and ignores an unknown row', () => {
		const table = load();
		table.rows[0].name = 'renamed';
		table.setStoredKey('1', 'csk_a', 'v1');
		table.setStoredKey('gone', 'csk_x', 'v1');
		expect(table.rows[0].name).toBe('renamed');
		expect(table.savedRow('1')?.name).toBe('a');
		expect(table.changed.map((row) => row.id)).toEqual(['1']);
	});
});

it('a new key on a row with a hidden key is a change, and is the stored key after the write', () => {
	const table = createRowTable<Row>();
	table.setSaved([{ id: '1', name: 'a', version: 'v1', isDeleted: false }]);
	table.rows[0].key = 'csk_new';
	expect(table.dirty).toBe(true);
	table.markWritten('1', { name: 'a', version: 'v2' });
	expect(table.dirty).toBe(false);
	expect(table.savedRow('1')).toMatchObject({ key: 'csk_new', version: 'v2' });
});

it('after a write, the stored name is exactly the one of the server', () => {
	const table = createRowTable<Row>();
	table.setSaved([{ id: '1', name: ' a', version: 'v1', isDeleted: false }]);
	table.rows[0].key = 'csk_new';
	table.markWritten('1', { name: ' a', version: 'v2' });
	expect(table.savedRow('1')?.name).toBe(' a');
	expect(table.rows[0].name).toBe(' a');
	// Without an answer of the server (Applications, Environments): the trimmed name that was sent.
	table.rows[0].name = 'b ';
	table.markWritten('1');
	expect(table.savedRow('1')?.name).toBe('b');
});
