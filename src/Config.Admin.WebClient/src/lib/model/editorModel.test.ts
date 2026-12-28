import { describe, expect, it } from 'vitest';
import { filterByName, uncovered } from './coverage';
import { cloneHeader } from './mappers';
import { isSectionChanged, unsavedText } from './sectionChanges';
import { newHeader, newSection, type NamedItem } from './types';

const item = (id: string): NamedItem => ({ id, name: id.toUpperCase(), isDeleted: false, isSelected: false });

function headerWithSections(count: number) {
	const header = newHeader();
	header.sections = Array.from({ length: count }, (_, i) => newSection(header.id, i));
	return header;
}

describe('coverage', () => {
	it('lists what no active section covers, by name; a deleted section covers nothing', () => {
		const header = headerWithSections(2);
		header.sections[0].applications = [item('b')];
		header.sections[1].applications = [item('a')];
		header.sections[1].deleted = true;
		expect(uncovered([item('c'), item('b'), item('a')], header.sections, 'applications')).toEqual([
			{ id: 'a', name: 'A' },
			{ id: 'c', name: 'C' }
		]);
	});

	it('an inactive section covers nothing', () => {
		const header = headerWithSections(1);
		header.sections[0].environments = [item('a')];
		header.sections[0].isActive = false;
		expect(uncovered([item('a')], header.sections, 'environments')).toHaveLength(1);
	});

	it('filters names without case', () => {
		expect(filterByName([item('orderapi'), item('billing')], ' Api ')).toEqual([item('orderapi')]);
		expect(filterByName([item('orderapi'), item('billing')], '')).toHaveLength(2);
	});
});

describe('section changes', () => {
	it('ignores the position; a section without an original is changed', () => {
		const section = newSection('h', 0);
		expect(isSectionChanged({ ...section, index: 4 }, section)).toBe(false);
		expect(isSectionChanged({ ...section, json: '{}' }, section)).toBe(true);
		expect(isSectionChanged(section, undefined)).toBe(true);
	});

	it('names the changed sections', () => {
		const saved = headerWithSections(4);
		const header = cloneHeader(saved);
		header.sections[1].json = '{}';
		expect(unsavedText(header, saved)).toBe('Unsaved change in section 2');
		header.sections[3].deleted = true;
		expect(unsavedText(header, saved)).toBe('Unsaved changes in sections 2, 4');
		header.sections.push(newSection(header.id, 4));
		expect(unsavedText(header, saved)).toBe('Unsaved changes in sections 2, 4, 5');
	});

	it('names no section when the header or the order changed too', () => {
		const saved = headerWithSections(2);
		const renamed = cloneHeader(saved);
		renamed.name = 'x';
		renamed.sections[0].json = '{}';
		expect(unsavedText(renamed, saved)).toBe('Unsaved changes');
		const reordered = cloneHeader(saved);
		reordered.sections.reverse();
		expect(unsavedText(reordered, saved)).toBe('Unsaved changes');
	});
});
