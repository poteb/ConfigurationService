import type { NamedItem, Section } from './types';

/** Names are not unique, so the id goes with it. */
export type UncoveredItem = { id: string; name: string };

/** The applications or environments that no active section covers (CONTEXT.md: Unhandled). */
export function uncovered(
	all: NamedItem[],
	sections: Section[],
	scope: 'applications' | 'environments'
): UncoveredItem[] {
	const covered = new Set(
		sections.filter((s) => s.isActive && !s.deleted).flatMap((s) => s[scope].map((item) => item.id))
	);
	return all
		.filter((item) => !covered.has(item.id))
		.map(({ id, name }) => ({ id, name }))
		.toSorted((a, b) => a.name.localeCompare(b.name));
}

export function filterByName(items: UncoveredItem[], filter: string): UncoveredItem[] {
	const wanted = filter.trim().toLowerCase();
	return wanted === '' ? items : items.filter((i) => i.name.toLowerCase().includes(wanted));
}
