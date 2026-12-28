import { describe, expect, it } from 'vitest';
import { bandGroup, bandTitle, byGroupThenName, toColorGroup, type ColorGroup } from './colorGroups';

describe('color groups', () => {
	it('shows an unknown or missing value as None', () => {
		expect(toColorGroup('Staging')).toBe('Staging');
		expect(toColorGroup('staging')).toBe('None');
		expect(toColorGroup('Facilities')).toBe('None');
		expect(toColorGroup(undefined)).toBe('None');
	});

	it('gives the band the group nearest to production', () => {
		expect(bandGroup(['Test', 'Production', 'Development'])).toBe('Production');
		expect(bandGroup(['None', 'Development'])).toBe('Development');
		expect(bandGroup([])).toBe('None');
	});

	it('names every group of the section in the title, without None', () => {
		expect(bandTitle(['Production', 'None', 'Test', 'Test'])).toBe('Test and Production');
		expect(bandTitle(['None'])).toBe('');
	});

	it('sorts nearest to production first, then by name', () => {
		const items: { name: string; group: ColorGroup }[] = [
			{ name: 'b', group: 'Test' },
			{ name: 'x', group: 'None' },
			{ name: 'a', group: 'Test' },
			{ name: 'z', group: 'Production' }
		];
		expect(items.toSorted(byGroupThenName).map((i) => i.name)).toEqual(['z', 'a', 'b', 'x']);
	});
});
